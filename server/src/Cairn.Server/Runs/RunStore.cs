using Cairn.Server.Data;
using Cairn.Server.Files;
using Cairn.Server.Protocol;
using Cairn.V1;
using Microsoft.EntityFrameworkCore;

namespace Cairn.Server.Runs;

/// <summary>Turns uploaded files into runs and changes them: registering, grouping, the trash, deleting for good. Everything acts on one user's files.</summary>
public sealed class RunStore(IDbContextFactory<CairnDb> databases, IFileStore files, FileReading reading, CleanUp cleanUp, RunDetails details, RunReader reader, CairnOptions options, TimeProvider clock, ILogger<RunStore> log)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private TimeSpan Tolerance => TimeSpan.FromMinutes(options.CoopStartToleranceMinutes);

    // ---- Registering ----

    public Task<RegisterResult> RegisterTapeAsync(Guid user, string? computer, RegisterTape item, CancellationToken cancel) =>
        RegisterAsync(user, item.Sha256, item.FileName, ".cairn", reading.ReadTapeAsync,
            (change, hash, read) => PlaceTapeAsync(change, hash, read, item, computer, cancel), cancel);

    public Task<RegisterResult> RegisterRunFileAsync(Guid user, RegisterRunFile item, CancellationToken cancel) =>
        RegisterAsync(user, item.Sha256, item.FileName, ".run", reading.ReadRunFileAsync,
            (change, hash, read) => PlaceRunFileAsync(change, hash, ((Inspected.ReadRunFile)read).Facts, item, cancel), cancel);

    private async Task<RegisterResult> RegisterAsync(Guid user, string sha256, string name, string extension, Func<Func<Task<byte[]?>>, CancellationToken, Task<Inspected?>> read,
        Func<RunChange, FileHash, Inspected, Task<RegisterResult>> place, CancellationToken cancel)
    {
        if (!FileNames.IsPlain(name, extension)) return Result(RegisterOutcome.BadName, message: $"A file name without folders that ends in {extension} is needed.");
        if (!FileHash.TryParse(sha256, out var hash)) return Result(RegisterOutcome.NotSent);
        await using var db = await databases.CreateDbContextAsync(cancel);
        if (!await db.UserFiles.AnyAsync(f => f.UserId == user && f.Sha256 == hash.Bytes, cancel)) return Result(RegisterOutcome.NotSent);
        if (await RegisteredAsync(db, user, hash, cancel) is { } there) return there;

        // One that was broken stays so until the readers learn more: asking again costs nothing.
        if (await db.UploadProblems.Where(p => p.UserId == user && p.Sha256 == hash.Bytes && p.ReadBy == reading.Version).Select(p => p.Message).FirstOrDefaultAsync(cancel) is { } known) return Result(RegisterOutcome.Broken, message: known);
        var inspected = await read(() => ReadBytesAsync(hash.Bytes, cancel), cancel) ?? throw new FileNotFoundException("The database lists a file that is not in the data folder.");
        switch (inspected)
        {
            case Inspected.Unfinished:
                return Result(RegisterOutcome.Unfinished);
            case Inspected.Broken broken:
                long size = await db.Files.Where(f => f.Sha256 == hash.Bytes).Select(f => f.SizeBytes).SingleOrDefaultAsync(cancel);
                await db.Database.ExecuteSqlAsync($"insert into upload_problems (user_id, at, sha256, size_bytes, reason, message, read_by) values ({user}, {Now}, {hash.Bytes}, {size}, 'BROKEN', {broken.Message}, {reading.Version}) on conflict (user_id, sha256) do update set at = excluded.at, message = excluded.message, read_by = excluded.read_by", cancel);
                return Result(RegisterOutcome.Broken, message: broken.Message);
        }

        var facts = Facts(inspected);
        await using var change = await RunChange.BeginAsync(db, user, facts is { Coop: true } ? facts.MatchKey() : null, Now, Tolerance, cancel);
        // Again under the lock: it may have been registered, or cleaned up, meanwhile.
        if (await RegisteredAsync(db, user, hash, cancel) is { } now) return now;
        if (!await db.UserFiles.AnyAsync(f => f.UserId == user && f.Sha256 == hash.Bytes, cancel)) return Result(RegisterOutcome.NotSent);
        var result = await place(change, hash, inspected);
        await change.CommitAsync();
        details.Wake();
        return result;
    }

    private async Task<byte[]?> ReadBytesAsync(byte[] sha256, CancellationToken cancel)
    {
        await using var stream = files.Open(new FileHash(sha256));
        if (stream == null) return null;
        byte[] bytes = new byte[stream.Length];
        await stream.ReadExactlyAsync(bytes, cancel);
        return bytes;
    }

    private static RunFacts? Facts(Inspected inspected) => inspected switch { Inspected.ReadTape t => t.Facts, Inspected.ReadRunFile r => r.Facts, _ => null };

    private static RegisterResult Result(RegisterOutcome outcome, RunRow? run = null, string message = "") => new() { Outcome = outcome, RunId = run?.RunId.ToString() ?? "", Message = message };

    /// <summary>The answer for a file that is part of a run already.</summary>
    private static async Task<RegisterResult?> RegisteredAsync(CairnDb db, Guid user, FileHash hash, CancellationToken cancel)
    {
        var run = await db.Runs.Where(r => r.UserId == user && (db.Tapes.Any(t => t.RunId == r.RunId && t.UserId == user && t.Sha256 == hash.Bytes) || db.RunFiles.Any(f => f.RunId == r.RunId && f.UserId == user && f.Sha256 == hash.Bytes)))
            .SingleOrDefaultAsync(cancel);
        return run == null ? null : Result(run.TrashedAt != null ? RegisterOutcome.InTrash : RegisterOutcome.AlreadyThere, run);
    }

    private async Task<RegisterResult> PlaceTapeAsync(RunChange change, FileHash hash, Inspected inspected, RegisterTape item, string? computer, CancellationToken cancel)
    {
        var db = change.Db;
        var tape = inspected as Inspected.ReadTape;
        if (await MarkedAsync(change, item.Again, cancel, (PurgeMarkRow.TapeFile, hash.Bytes), (PurgeMarkRow.TapeContent, tape?.ContentHash)))
        {
            await DropFileAsync(change, hash.Bytes, cancel);
            return Result(RegisterOutcome.Purged);
        }

        if (tape != null && await db.Tapes.AsTracking().SingleOrDefaultAsync(t => t.UserId == change.User && t.ContentHash == tape.ContentHash, cancel) is { } same)
        {
            var its = await RunAsync(change, same.RunId, cancel);
            if (same.Recompressed || !tape.Recompressed)
            {
                await DropFileAsync(change, hash.Bytes, cancel); // the copy the server has is as good or better
                return Result(its.TrashedAt != null ? RegisterOutcome.InTrash : RegisterOutcome.AlreadyThere, its);
            }
            byte[] lesser = same.Sha256;
            (same.Sha256, same.Recompressed, same.ReadBy) = (hash.Bytes, true, reading.Version);
            its.DetailsBy = 0;
            await change.TouchAsync(its);
            await db.SaveChangesAsync(cancel);
            await DropFileAsync(change, lesser, cancel);
            return Result(its.TrashedAt != null ? RegisterOutcome.InTrash : RegisterOutcome.Replaced, its);
        }

        var row = new TapeRow
        {
            TapeId = Guid.NewGuid(), UserId = change.User, Sha256 = hash.Bytes, FileName = item.FileName, NotMine = item.NotMine, ComputerId = computer, UploadedAt = change.Now,
            State = (short)TapeState.NotReadYet, ReadBy = reading.Version,
        };
        var run = tape != null && tape.Branch == null ? await FindAsync(change, tape.Facts, runFile: false, null, cancel) : null;
        if (run == null)
        {
            run = new RunRow { RunId = Guid.NewGuid(), UserId = change.User, ListTime = change.Now };
            db.Runs.Add(run);
        }
        row.RunId = run.RunId;
        db.Tapes.Add(row);
        if (tape != null) Fill(run, row, tape, await db.RunFiles.AnyAsync(f => f.UserId == change.User && f.RunId == run.RunId, cancel));
        await FinishAsync(change, run, row, tape?.Facts, cancel);
        return Result(run.TrashedAt != null ? RegisterOutcome.InTrash : tape == null ? RegisterOutcome.AddedNotRead : RegisterOutcome.Added, run);
    }

    /// <summary>Writes what was read from a tape into its row and its run.</summary>
    private static void Fill(RunRow run, TapeRow row, Inspected.ReadTape tape, bool hasRunFile)
    {
        (row.State, row.ContentHash, row.Recompressed, row.Seat, row.WithoutAccountIds, row.RecorderVersion, row.Floors) =
            ((short)TapeState.Read, tape.ContentHash, tape.Recompressed, tape.Seat, tape.WithoutAccountIds, tape.RecorderVersion, tape.Floors);
        if (tape.Branch is { } branch) (run.BranchTime, run.BranchSourceFile, run.BranchSourceHash) = (Time(branch.Time), branch.SourceFile, branch.SourceHash);
        Combine(run, tape.Facts, wins: !hasRunFile && (run.Seed == null || (tape.Facts.Floor ?? 0) > (run.Floor ?? 0)));
    }

    private async Task<RegisterResult> PlaceRunFileAsync(RunChange change, FileHash hash, RunFacts facts, RegisterRunFile item, CancellationToken cancel)
    {
        var db = change.Db;
        if (await MarkedAsync(change, item.Again, cancel, (PurgeMarkRow.RunFile, facts.RunFileKey())))
        {
            await DropFileAsync(change, hash.Bytes, cancel);
            return Result(RegisterOutcome.Purged);
        }
        var origin = item.Origin == RunFileOrigin.Original ? RunFileOrigin.Original : RunFileOrigin.Mod;

        var run = await FindAsync(change, facts, runFile: true, null, cancel);
        if (run != null && await db.RunFiles.AsTracking().SingleOrDefaultAsync(f => f.UserId == change.User && f.RunId == run.RunId, cancel) is { } same)
        {
            if (origin != RunFileOrigin.Original || same.Origin == (short)RunFileOrigin.Original)
            {
                await DropFileAsync(change, hash.Bytes, cancel);
                return Result(run.TrashedAt != null ? RegisterOutcome.InTrash : RegisterOutcome.AlreadyThere, run);
            }
            byte[] lesser = same.Sha256;
            (same.Sha256, same.Origin, same.FileName, same.ReadBy) = (hash.Bytes, (short)origin, item.FileName, reading.Version);
            Combine(run, facts, wins: true);
            run.DetailsBy = 0;
            await change.TouchAsync(run);
            await db.SaveChangesAsync(cancel);
            await DropFileAsync(change, lesser, cancel);
            return Result(run.TrashedAt != null ? RegisterOutcome.InTrash : RegisterOutcome.Replaced, run);
        }
        if (run == null)
        {
            run = new RunRow { RunId = Guid.NewGuid(), UserId = change.User, ListTime = change.Now };
            db.Runs.Add(run);
        }
        db.RunFiles.Add(new RunFileRow
        {
            RunFileId = Guid.NewGuid(), UserId = change.User, RunId = run.RunId, Sha256 = hash.Bytes, FileName = item.FileName, Origin = (short)origin, NotMine = item.NotMine, UploadedAt = change.Now, ReadBy = reading.Version,
        });
        Combine(run, facts, wins: true); // the game's own account of the run
        await FinishAsync(change, run, null, facts, cancel);
        return Result(run.TrashedAt != null ? RegisterOutcome.InTrash : RegisterOutcome.Added, run);
    }

    // ---- Grouping ----

    /// <summary>
    /// The user's entry for the run these facts are of, the nearest in time. Two run files are one run only if they have the same start: every
    /// computer writes one per run, under its start time.
    /// </summary>
    private async Task<RunRow?> FindAsync(RunChange change, RunFacts facts, bool runFile, Guid? except, CancellationToken cancel)
    {
        byte[] key = facts.MatchKey();
        var start = Time(facts.StartTime);
        var same = await change.Db.Runs.AsTracking().Where(r => r.UserId == change.User && r.MatchKey == key && r.RunId != except).ToListAsync(cancel);
        if (facts.Coop) same = same.Where(r => RunFacts.SameCoopRun(r.StartTime!.Value, r.Acts ?? [], start, facts.Acts, Tolerance)).ToList();
        if (runFile && facts.Coop && same.Count > 0)
        {
            var ids = same.ConvertAll(r => r.RunId);
            var withFile = await change.Db.RunFiles.Where(f => f.UserId == change.User && ids.Contains(f.RunId)).Select(f => f.RunId).ToListAsync(cancel);
            same = same.Where(r => !withFile.Contains(r.RunId) || r.StartTime == start).ToList();
        }
        return same.OrderBy(r => (r.StartTime!.Value - start).Duration()).ThenBy(r => r.ChangeNumber).FirstOrDefault();
    }

    /// <summary>Puts facts into a run. The run file's win over a tape's, and a tape that got further over one that didn't; gaps are always filled.</summary>
    private static void Combine(RunRow run, RunFacts facts, bool wins)
    {
        if (wins || run.Seed == null)
        {
            (run.Seed, run.StartTime, run.Characters, run.PlayerCount, run.Ascension) = (facts.Seed, Time(facts.StartTime), facts.Characters, facts.PlayerCount, facts.Ascension);
            (run.GameMode, run.Custom, run.GameVersion) = (facts.GameMode, facts.Custom, facts.GameVersion);
            if (facts.Acts.Length > 0 || run.Acts == null) run.Acts = facts.Acts;
            if (facts.Modifiers.Length > 0 || run.Modifiers == null) run.Modifiers = facts.Modifiers;
            if (facts.Result != RunResult.Unspecified) run.Result = (short)facts.Result;
            run.Floor = facts.Floor ?? run.Floor;
        }
        run.Result ??= facts.Result == RunResult.Unspecified ? null : (short)facts.Result;
        run.Floor ??= facts.Floor;
        run.Score = facts.Score ?? run.Score;
        run.RunTimeSeconds = facts.RunTimeSeconds ?? run.RunTimeSeconds;
        if (run.Acts is { Length: 0 }) run.Acts = facts.Acts;
        run.MatchKey = run.BranchTime != null ? null : facts.MatchKey();
        run.ListTime = run.BranchTime ?? run.StartTime!.Value;
    }

    /// <summary>After a file was added: joins entries that it shows to be one run, connects branches, and lets the clients know.</summary>
    /// <param name="before">The run as clients know it, when a file was only read again. If it is still the same, nobody hears of it.</param>
    private async Task FinishAsync(RunChange change, RunRow run, TapeRow? tape, RunFacts? added, CancellationToken cancel, Run? before = null)
    {
        bool news = before == null;
        if (news)
        {
            run.DetailsBy = 0;
            await change.TouchAsync(run);
        }
        await change.Db.SaveChangesAsync(cancel);
        // Compared as a whole, not by a list of columns that somebody would have to keep up to date.
        if (!news && !before!.Equals(await reader.ShowAsync(change.Db, run, cancel)))
        {
            news = true;
            run.DetailsBy = 0;
            await change.TouchAsync(run);
        }
        if (added != null) news |= await JoinAsync(change, run, Time(added.StartTime), cancel);
        if (tape?.ContentHash != null) await ConnectBranchesAsync(change, run, tape, cancel);
        if (news) await change.TouchTeammatesAsync(run);
    }

    /// <summary>Takes in the user's other entries that match this one now. A co-op file (<paramref name="added"/>: its start) can lie between two that were too
    /// far apart from each other. False: there were none.</summary>
    private async Task<bool> JoinAsync(RunChange change, RunRow run, DateTime added, CancellationToken cancel)
    {
        if (run.MatchKey == null) return false;
        bool joined = false;
        var db = change.Db;
        var others = await db.Runs.AsTracking().Where(r => r.UserId == change.User && r.MatchKey == run.MatchKey && r.RunId != run.RunId).ToListAsync(cancel);
        foreach (var other in others)
        {
            if (run.PlayerCount > 1 && !new[] { run.StartTime!.Value, added }.Any(start => RunFacts.SameCoopRun(start, run.Acts ?? [], other.StartTime!.Value, other.Acts ?? [], Tolerance))) continue;
            var ids = new[] { run.RunId, other.RunId };
            if (await db.RunFiles.CountAsync(f => f.UserId == change.User && ids.Contains(f.RunId), cancel) > 1) continue; // two run files: two runs
            await MergeAsync(change, from: other, into: run, cancel);
            joined = true;
        }
        return joined;
    }

    private static async Task MergeAsync(RunChange change, RunRow from, RunRow into, CancellationToken cancel)
    {
        var db = change.Db;
        // The run file's account of the run stays, whichever entry it was in.
        if (await db.RunFiles.AnyAsync(f => f.UserId == change.User && f.RunId == from.RunId, cancel))
        {
            (into.Seed, into.StartTime, into.Characters, into.GameMode, into.Custom, into.GameVersion, into.ListTime) = (from.Seed, from.StartTime, from.Characters, from.GameMode, from.Custom, from.GameVersion, from.ListTime);
            (into.Acts, into.Modifiers, into.Result, into.Floor) = (from.Acts, from.Modifiers, from.Result, from.Floor);
        }
        await db.Tapes.Where(t => t.UserId == change.User && t.RunId == from.RunId).ExecuteUpdateAsync(s => s.SetProperty(t => t.RunId, into.RunId), cancel);
        await db.RunFiles.Where(f => f.UserId == change.User && f.RunId == from.RunId).ExecuteUpdateAsync(s => s.SetProperty(f => f.RunId, into.RunId), cancel);
        foreach (var branch in await db.Runs.AsTracking().Where(r => r.UserId == change.User && (r.BranchSourceRun == from.RunId || r.BranchRootRun == from.RunId)).ToListAsync(cancel))
        {
            if (branch.BranchSourceRun == from.RunId) branch.BranchSourceRun = into.RunId;
            if (branch.BranchRootRun == from.RunId) branch.BranchRootRun = into.RunId;
            await change.TouchAsync(branch);
        }
        if (from.TrashedAt == null) into.TrashedAt = null; // nothing goes to the trash by itself
        (into.Result, into.Floor, into.Score, into.RunTimeSeconds) = (into.Result ?? from.Result, into.Floor ?? from.Floor, into.Score ?? from.Score, into.RunTimeSeconds ?? from.RunTimeSeconds);
        into.DetailsBy = 0;
        KeepNotes(from, into);
        await change.TouchAsync(into);
        db.Runs.Remove(from);
        await change.GoneAsync(from, into.RunId);
        await db.SaveChangesAsync(cancel);
    }

    /// <summary>What the user wrote about either entry stays.</summary>
    private static void KeepNotes(RunRow from, RunRow into)
    {
        into.Starred |= from.Starred;
        if (from.Note.Length > 0 && from.Note != into.Note) into.Note = into.Note.Length == 0 ? from.Note : Plain.Note(into.Note + "\n\n" + from.Note, 1000);
    }

    /// <summary>
    /// Finds the run a branch was taken over from, and the branches that waited for this run. By the recording's hash; if the source grew after the
    /// hand-off, that differs, and its file name and the seed decide.
    /// </summary>
    private static async Task ConnectBranchesAsync(RunChange change, RunRow run, TapeRow tape, CancellationToken cancel)
    {
        var db = change.Db;
        if (run.BranchTime != null && run.BranchSourceRun == null)
        {
            var from = await db.Tapes.Where(t => t.UserId == change.User && t.RunId != run.RunId && (t.ContentHash == run.BranchSourceHash || (t.FileName == run.BranchSourceFile && db.Runs.Any(r => r.RunId == t.RunId && r.Seed == run.Seed))))
                .OrderByDescending(t => t.ContentHash == run.BranchSourceHash).ThenBy(t => t.UploadedAt).Select(t => (Guid?)t.RunId).FirstOrDefaultAsync(cancel);
            if (from != null) await ConnectAsync(change, run, await RunAsync(change, from.Value, cancel), cancel);
        }
        var waiting = await db.Runs.AsTracking().Where(r => r.UserId == change.User && r.RunId != run.RunId && r.BranchTime != null && r.BranchSourceRun == null
            && (r.BranchSourceHash == tape.ContentHash || (r.BranchSourceFile == tape.FileName && r.Seed == run.Seed))).ToListAsync(cancel);
        foreach (var branch in waiting) await ConnectAsync(change, branch, run, cancel);
        await db.SaveChangesAsync(cancel);
    }

    private static async Task ConnectAsync(RunChange change, RunRow branch, RunRow source, CancellationToken cancel)
    {
        var root = source.BranchRootRun ?? source.RunId;
        if (root == branch.RunId) return; // made-up tapes that name each other
        (branch.BranchSourceRun, branch.BranchRootRun) = (source.RunId, root);
        await change.TouchAsync(branch);
        foreach (var below in await change.Db.Runs.AsTracking().Where(r => r.UserId == change.User && r.BranchRootRun == branch.RunId).ToListAsync(cancel)) below.BranchRootRun = root;
    }

    private static Task<RunRow> RunAsync(RunChange change, Guid run, CancellationToken cancel) => change.Db.Runs.AsTracking().SingleAsync(r => r.UserId == change.User && r.RunId == run, cancel);

    // ---- Reading again after an update ----

    /// <summary>Reads all files that an older reader has read. A tape that can be read now finds its run. Returns how many files it was.</summary>
    public async Task<int> ReadAgainAsync(CancellationToken cancel)
    {
        int count = 0;
        for (var seen = Guid.Empty; ; )
        {
            await using var db = await databases.CreateDbContextAsync(cancel);
            var tape = await db.Tapes.Where(t => t.ReadBy < reading.Version && t.TapeId > seen).OrderBy(t => t.TapeId).FirstOrDefaultAsync(cancel);
            if (tape == null) break;
            seen = tape.TapeId;
            try
            {
                if (await reading.ReadTapeAsync(() => ReadBytesAsync(tape.Sha256, cancel), cancel) is not { } again) continue;
                await PlaceAgainAsync(db, tape, again, cancel);
                count++;
            }
            catch (Exception e) when (OnlyThisOne(e)) { log.LogError(e, "Tape {Tape} can't be read again; the next start tries again", tape.TapeId); }
        }
        for (var seen = Guid.Empty; ; )
        {
            await using var db = await databases.CreateDbContextAsync(cancel);
            var file = await db.RunFiles.Where(f => f.ReadBy < reading.Version && f.RunFileId > seen).OrderBy(f => f.RunFileId).FirstOrDefaultAsync(cancel);
            if (file == null) break;
            seen = file.RunFileId;
            try
            {
                if (await reading.ReadRunFileAsync(() => ReadBytesAsync(file.Sha256, cancel), cancel) is not { } read) continue;
                await PlaceAgainAsync(db, file, read, cancel);
                count++;
            }
            catch (Exception e) when (OnlyThisOne(e)) { log.LogError(e, "Run file {File} can't be read again; the next start tries again", file.RunFileId); }
        }
        details.Wake();
        return count;

        // One bad file must not keep the others from being read. If the database is away, there is no use in going on.
        static bool OnlyThisOne(Exception e) => e is not OperationCanceledException and not Npgsql.NpgsqlException { IsTransient: true };
    }

    private async Task PlaceAgainAsync(CairnDb db, RunFileRow seen, Inspected read, CancellationToken cancel)
    {
        await using var change = await RunChange.BeginAsync(db, seen.UserId, read is Inspected.ReadRunFile { Facts.Coop: true } r ? r.Facts.MatchKey() : null, Now, Tolerance, cancel);
        if (await db.RunFiles.AsTracking().SingleOrDefaultAsync(f => f.RunFileId == seen.RunFileId, cancel) is not { } row) return;
        row.ReadBy = reading.Version;
        if (read is Inspected.ReadRunFile known)
        {
            var run = await RunAsync(change, row.RunId, cancel);
            var before = await reader.ShowAsync(db, run, cancel);
            Combine(run, known.Facts, wins: true);
            await FinishAsync(change, run, null, known.Facts, cancel, before);
        }
        await change.CommitAsync();
    }

    private async Task PlaceAgainAsync(CairnDb db, TapeRow seen, Inspected read, CancellationToken cancel)
    {
        var tape = read as Inspected.ReadTape;
        await using var change = await RunChange.BeginAsync(db, seen.UserId, tape is { Facts.Coop: true } ? tape.Facts.MatchKey() : null, Now, Tolerance, cancel);
        if (await db.Tapes.AsTracking().SingleOrDefaultAsync(t => t.TapeId == seen.TapeId, cancel) is not { } row) return;
        row.ReadBy = reading.Version;
        if (tape != null)
        {
            var run = await RunAsync(change, row.RunId, cancel);
            // While it couldn't be read, the same recording may have come in another compression, or been deleted for good.
            var same = await db.Tapes.SingleOrDefaultAsync(t => t.UserId == change.User && t.TapeId != row.TapeId && t.ContentHash == tape.ContentHash, cancel);
            if (same != null || await MarkedAsync(change, false, cancel, (PurgeMarkRow.TapeContent, tape.ContentHash)))
            {
                db.Tapes.Remove(row);
                await db.SaveChangesAsync(cancel);
                await DropFileAsync(change, row.Sha256, cancel);
                if (!await db.Tapes.AnyAsync(t => t.UserId == change.User && t.RunId == run.RunId, cancel) && !await db.RunFiles.AnyAsync(f => f.UserId == change.User && f.RunId == run.RunId, cancel))
                {
                    if (same != null && (run.Starred || run.Note.Length > 0))
                    {
                        var stays = await RunAsync(change, same.RunId, cancel);
                        KeepNotes(run, stays);
                        await change.TouchAsync(stays);
                    }
                    db.Runs.Remove(run);
                    await change.GoneAsync(run, same?.RunId);
                }
            }
            else
            {
                var before = await reader.ShowAsync(db, run, cancel);
                Fill(run, row, tape, await db.RunFiles.AnyAsync(f => f.UserId == change.User && f.RunId == run.RunId, cancel));
                await FinishAsync(change, run, row, tape.Facts, cancel, before);
            }
        }
        await change.CommitAsync();
    }

    // ---- Marks, the trash, deleting for good ----

    public Task<List<string>> SetTrashAsync(Guid user, IEnumerable<string> runs, bool trash, CancellationToken cancel) => ForEachAsync(user, runs, async (change, run) =>
    {
        if (run.TrashedAt != null == trash) return;
        run.TrashedAt = trash ? change.Now : null;
        await change.TouchAsync(run);
        await change.TouchTeammatesAsync(run);
    }, cancel);

    public async Task<List<string>> SetMineAsync(Guid user, IReadOnlyCollection<string> tapes, IReadOnlyCollection<string> runFiles, bool notMine, CancellationToken cancel)
    {
        var missing = new List<string>();
        await using var db = await databases.CreateDbContextAsync(cancel);
        foreach (var (text, isTape) in tapes.Select(t => (t, true)).Concat(runFiles.Select(f => (f, false))))
        {
            Guid id = Guid.TryParse(text, out var parsed) ? parsed : Guid.Empty;
            var run = isTape ? await db.Tapes.Where(t => t.UserId == user && t.TapeId == id).Select(t => (Guid?)t.RunId).SingleOrDefaultAsync(cancel)
                : await db.RunFiles.Where(f => f.UserId == user && f.RunFileId == id).Select(f => (Guid?)f.RunId).SingleOrDefaultAsync(cancel);
            var notFound = run == null ? [text] : await ForEachAsync(user, [run.Value.ToString()], async (change, row) =>
            {
                int changed = isTape ? await change.Db.Tapes.Where(t => t.UserId == user && t.TapeId == id && t.NotMine != notMine).ExecuteUpdateAsync(s => s.SetProperty(t => t.NotMine, notMine), cancel)
                    : await change.Db.RunFiles.Where(f => f.UserId == user && f.RunFileId == id && f.NotMine != notMine).ExecuteUpdateAsync(s => s.SetProperty(f => f.NotMine, notMine), cancel);
                if (changed == 0) return;
                row.DetailsBy = 0;
                await change.TouchAsync(row);
                await change.TouchTeammatesAsync(row);
            }, cancel);
            if (notFound.Count > 0) missing.Add(text);
        }
        return missing;
    }

    public const int LongestNote = 1000;

    /// <summary>A star, a note or both. Null: stays as it is. False: there is no such run.</summary>
    public async Task<bool> AnnotateAsync(Guid user, string run, bool? starred, string? note, CancellationToken cancel)
    {
        if (note?.Length > LongestNote) throw CairnError.BadRequest($"A note may have {LongestNote} characters.");
        return (await ForEachAsync(user, [run], async (change, row) =>
        {
            var before = (row.Starred, row.Note);
            (row.Starred, row.Note) = (starred ?? row.Starred, note == null ? row.Note : Plain.Note(note, LongestNote));
            if ((row.Starred, row.Note) != before) await change.TouchAsync(row);
        }, cancel)).Count == 0;
    }

    public async Task<List<string>> PurgeAsync(Guid user, IEnumerable<string> runs, CancellationToken cancel)
    {
        var bytes = new List<byte[]>();
        var missing = await ForEachAsync(user, runs, (change, run) => PurgeAsync(change, run, bytes, cancel), cancel);
        await cleanUp.DeleteUnusedAsync(bytes, cancel);
        return missing;
    }

    public async Task<int> EmptyTrashAsync(Guid user, DateTime before, CancellationToken cancel)
    {
        await using var db = await databases.CreateDbContextAsync(cancel);
        var runs = await db.Runs.Where(r => r.UserId == user && r.TrashedAt < before).Select(r => r.RunId).ToListAsync(cancel);
        var bytes = new List<byte[]>();
        int purged = 0;
        await ForEachAsync(user, runs.Select(r => r.ToString()), async (change, run) =>
        {
            if (!(run.TrashedAt < before)) return; // restored meanwhile
            await PurgeAsync(change, run, bytes, cancel);
            purged++;
        }, cancel);
        await cleanUp.DeleteUnusedAsync(bytes, cancel);
        return purged;
    }

    private static async Task PurgeAsync(RunChange change, RunRow run, List<byte[]> bytes, CancellationToken cancel)
    {
        var db = change.Db;
        var user = change.User;
        var tapes = await db.Tapes.Where(t => t.UserId == user && t.RunId == run.RunId).ToListAsync(cancel);
        var runFile = await db.RunFiles.SingleOrDefaultAsync(f => f.UserId == user && f.RunId == run.RunId, cancel);
        var marks = tapes.Select(t => t.ContentHash is { } content ? (PurgeMarkRow.TapeContent, content) : (PurgeMarkRow.TapeFile, t.Sha256)).ToList();
        // The run file's own start time: the run's is the file's, whenever it has one.
        if (runFile != null) marks.Add((PurgeMarkRow.RunFile, FactsOf(run).RunFileKey()));
        foreach (var (kind, mark) in marks) await db.Database.ExecuteSqlAsync($"insert into purge_marks (user_id, kind, mark, purged_at) values ({user}, {kind}, {mark}, {change.Now}) on conflict do nothing", cancel);

        await change.TouchTeammatesAsync(run);
        await ReleaseBranchesAsync(change, run, cancel);
        await db.SaveChangesAsync(cancel);
        await db.Runs.Where(r => r.RunId == run.RunId).ExecuteDeleteAsync(cancel); // its tapes and run file go with it
        db.Entry(run).State = EntityState.Detached;
        byte[][] hashes = [.. tapes.Select(t => t.Sha256), .. runFile != null ? [runFile.Sha256] : Array.Empty<byte[]>()];
        await db.UserFiles.Where(f => f.UserId == user && hashes.Contains(f.Sha256)).ExecuteDeleteAsync(cancel);
        await change.GoneAsync(run, null);
        bytes.AddRange(hashes);
    }

    private static RunFacts FactsOf(RunRow run) => new()
    {
        Seed = run.Seed ?? "", StartTime = new DateTimeOffset(run.StartTime ?? DateTime.UnixEpoch).ToUnixTimeSeconds(), Characters = run.Characters ?? [], PlayerCount = run.PlayerCount ?? 1, Ascension = run.Ascension ?? 0, GameMode = run.GameMode ?? "",
    };

    /// <summary>A run that others were taken over from goes. Those right below lose their source; each chain keeps together below its first run.</summary>
    private static async Task ReleaseBranchesAsync(RunChange change, RunRow gone, CancellationToken cancel)
    {
        var below = await change.Db.Runs.AsTracking().Where(r => r.UserId == change.User && r.RunId != gone.RunId && (r.BranchSourceRun == gone.RunId || r.BranchRootRun == gone.RunId)).ToListAsync(cancel);
        foreach (var branch in below.Where(r => r.BranchSourceRun == gone.RunId).ToList())
        {
            branch.BranchSourceRun = null;
            await change.TouchAsync(branch);
            if (gone.BranchRootRun != null) continue; // it was in the middle: all still belong to the first run
            branch.BranchRootRun = null;
            SetRoot(branch.RunId, branch.RunId);
        }

        void SetRoot(Guid source, Guid root)
        {
            foreach (var next in below.Where(r => r.BranchSourceRun == source && r.BranchRootRun != root))
            {
                next.BranchRootRun = root;
                SetRoot(next.RunId, root);
            }
        }
    }

    /// <summary>True: this was deleted for good and stays away. With <paramref name="again"/> the marks are forgotten instead.</summary>
    private static async Task<bool> MarkedAsync(RunChange change, bool again, CancellationToken cancel, params (short Kind, byte[]? Mark)[] marks)
    {
        foreach (var (kind, mark) in marks.Where(m => m.Mark != null))
        {
            var found = change.Db.PurgeMarks.Where(m => m.UserId == change.User && m.Kind == kind && m.Mark == mark);
            if (again) await found.ExecuteDeleteAsync(cancel);
            else if (await found.AnyAsync(cancel)) return true;
        }
        return false;
    }

    /// <summary>The user no longer has this file: it was a lesser copy. The space is free at once, the bytes go with the next clean-up.</summary>
    private static Task DropFileAsync(RunChange change, byte[] sha256, CancellationToken cancel) => change.Db.UserFiles.Where(f => f.UserId == change.User && f.Sha256 == sha256).ExecuteDeleteAsync(cancel);

    /// <summary>One change per run, so that a long list doesn't lock everybody out. Returns the IDs that are no runs of this user.</summary>
    private async Task<List<string>> ForEachAsync(Guid user, IEnumerable<string> runs, Func<RunChange, RunRow, Task> act, CancellationToken cancel)
    {
        var missing = new List<string>();
        foreach (string text in runs.Distinct())
        {
            await using var db = await databases.CreateDbContextAsync(cancel);
            Guid id = Guid.TryParse(text, out var parsed) ? parsed : Guid.Empty;
            var seen = await db.Runs.Where(r => r.UserId == user && r.RunId == id).Select(r => new { r.MatchKey, r.PlayerCount }).SingleOrDefaultAsync(cancel);
            if (seen == null) { missing.Add(text); continue; }
            await using var change = await RunChange.BeginAsync(db, user, seen.PlayerCount > 1 ? seen.MatchKey : null, Now, Tolerance, cancel);
            if (await db.Runs.AsTracking().SingleOrDefaultAsync(r => r.UserId == user && r.RunId == id, cancel) is not { } run) { missing.Add(text); continue; }
            await act(change, run);
            await change.CommitAsync();
        }
        details.Wake(user); // what a mark or a deleted run says about the user's accounts may count no more
        return missing;
    }

    private static DateTime Time(long unix) => DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime;
}
