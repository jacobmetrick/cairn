using System.Buffers.Text;
using System.Data;
using System.Text;
using Cairn.Server.Data;
using Cairn.Server.Files;
using Cairn.Server.Protocol;
using Cairn.V1;
using Google.Protobuf.WellKnownTypes;
using Microsoft.EntityFrameworkCore;

namespace Cairn.Server.Runs;

/// <summary>Shows a user their runs: lists, one run, what changed, and which files are worth sending.</summary>
public sealed class RunReader(IDbContextFactory<CairnDb> databases, ServerIdentity identity, CairnOptions options)
{
    private const int DefaultPage = 50;

    internal int Page(int asked) => Math.Clamp(asked <= 0 ? DefaultPage : asked, 1, options.Limits.MaxPageSize);

    public async Task<ListRunsResponse> ListAsync(Guid user, ListRunsRequest request, CancellationToken cancel)
    {
        int size = Page(request.PageSize);
        await using var db = await databases.CreateDbContextAsync(cancel);
        var runs = db.Runs.Where(r => r.UserId == user);
        // A branch is listed below its first run, unless that isn't in this list.
        runs = request.Trash ? runs.Where(r => r.TrashedAt != null) : runs.Where(r => r.TrashedAt == null && !db.Runs.Any(root => root.RunId == r.BranchRootRun && root.TrashedAt == null));
        if (PageToken.Read(request.PageToken, request.Trash) is var (time, id))
            runs = runs.Where(r => EF.Functions.LessThan(ValueTuple.Create(r.ListTime, r.RunId), ValueTuple.Create(time, id)));
        var page = await runs.OrderByDescending(r => r.ListTime).ThenByDescending(r => r.RunId).Take(size + 1).ToListAsync(cancel);
        bool more = page.Count > size;
        if (more) page.RemoveAt(size);

        var ids = page.ConvertAll(r => (Guid?)r.RunId);
        var branches = request.Trash ? [] : await db.Runs.Where(r => r.UserId == user && r.TrashedAt == null && ids.Contains(r.BranchRootRun)).OrderByDescending(r => r.ListTime).ThenByDescending(r => r.RunId).ToListAsync(cancel);
        var shown = await ShowAsync(db, user, [.. page, .. branches], cancel);
        var answer = new ListRunsResponse { NextPageToken = more ? PageToken.Write(page[^1], request.Trash) : "" };
        foreach (var run in page) answer.Runs.Add(new ListedRun { Run = shown[run.RunId], Branches = { branches.Where(b => b.BranchRootRun == run.RunId).Select(b => shown[b.RunId]) } });
        return answer;
    }

    public async Task<Run?> GetAsync(Guid user, string run, CancellationToken cancel)
    {
        if (!Guid.TryParse(run, out var id)) return null;
        await using var db = await databases.CreateDbContextAsync(cancel);
        return await db.Runs.SingleOrDefaultAsync(r => r.UserId == user && r.RunId == id, cancel) is { } row ? (await ShowAsync(db, user, [row], cancel))[id] : null;
    }

    /// <summary>What is new since a number, oldest first. A run is there once, as it is now.</summary>
    public async Task<ListChangesResponse> ChangesAsync(Guid user, long after, int pageSize, CancellationToken cancel)
    {
        int size = Page(pageSize);
        await using var db = await databases.CreateDbContextAsync(cancel);
        // One view of the database for all the questions below: the last number must fit what was read.
        await using var view = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancel);
        long last = await db.Users.Where(u => u.UserId == user).Select(u => u.ChangeCounter).SingleAsync(cancel);
        if (after < 0) throw CairnError.BadRequest("after can't be negative.");
        if (after > last) throw CairnError.AfterTooHigh();
        var runs = await db.Runs.Where(r => r.UserId == user && r.ChangeNumber > after).OrderBy(r => r.ChangeNumber).Take(size + 1).ToListAsync(cancel);
        var gone = await db.PurgedRuns.Where(r => r.UserId == user && r.ChangeNumber > after).OrderBy(r => r.ChangeNumber).Take(size + 1).ToListAsync(cancel);
        var numbers = runs.Select(r => r.ChangeNumber).Concat(gone.Select(r => r.ChangeNumber)).Order().Take(size + 1).ToList();
        bool more = numbers.Count > size;
        long upTo = more ? numbers[size - 1] : last;

        runs.RemoveAll(r => r.ChangeNumber > upTo);
        var shown = await ShowAsync(db, user, runs, cancel);
        var answer = new ListChangesResponse { ServerId = identity.Id.ToString(), NextAfter = upTo, More = more };
        answer.Changes.AddRange(runs.Select(r => new Change { Number = r.ChangeNumber, Run = shown[r.RunId] })
            .Concat(gone.Where(g => g.ChangeNumber <= upTo).Select(g => new Change { Number = g.ChangeNumber, Purged = new PurgedRun { RunId = g.RunId.ToString(), MergedIntoRunId = g.MergedInto?.ToString() ?? "" } }))
            .OrderBy(c => c.Number));
        return answer;
    }

    public async Task<CheckFilesResponse> CheckAsync(Guid user, IReadOnlyList<CheckFile> files, CancellationToken cancel)
    {
        byte[][] hashes = Hashes(files.Select(f => f.Sha256)), contents = Hashes(files.Select(f => f.ContentHash));
        await using var db = await databases.CreateDbContextAsync(cancel);
        var tapes = await db.Tapes.Where(t => t.UserId == user && (hashes.Contains(t.Sha256) || contents.Contains(t.ContentHash!)))
            .Select(t => new { t.Sha256, t.ContentHash, t.Recompressed, Trash = db.Runs.Any(r => r.RunId == t.RunId && r.TrashedAt != null) }).ToListAsync(cancel);
        var runFiles = await db.RunFiles.Where(f => f.UserId == user && hashes.Contains(f.Sha256)).Select(f => new { f.Sha256, Trash = db.Runs.Any(r => r.RunId == f.RunId && r.TrashedAt != null) }).ToListAsync(cancel);
        var marks = (await db.PurgeMarks.Where(m => m.UserId == user && ((m.Kind == PurgeMarkRow.TapeFile && hashes.Contains(m.Mark)) || (m.Kind == PurgeMarkRow.TapeContent && contents.Contains(m.Mark)))).Select(m => m.Mark).ToListAsync(cancel)).ConvertAll(Hex).ToHashSet();
        var sent = (await db.UserFiles.Where(f => f.UserId == user && hashes.Contains(f.Sha256)).Select(f => f.Sha256).ToListAsync(cancel)).ConvertAll(Hex).ToHashSet();
        var bySha = tapes.Select(t => (Key: Hex(t.Sha256), t.Trash)).Concat(runFiles.Select(f => (Key: Hex(f.Sha256), f.Trash))).ToDictionary(f => f.Key, f => f.Trash);
        var byContent = tapes.Where(t => t.ContentHash != null).ToDictionary(t => Hex(t.ContentHash!), t => (t.Trash, t.Recompressed));
        return new CheckFilesResponse { States = { files.Select(State) } };

        FileState State(CheckFile file)
        {
            if (bySha.TryGetValue(file.Sha256, out bool trash)) return trash ? FileState.InTrash : FileState.Registered;
            if (marks.Contains(file.Sha256) || marks.Contains(file.ContentHash)) return FileState.Purged;
            // The same recording in another compression: only a better one is worth sending.
            if (byContent.TryGetValue(file.ContentHash, out var same) && (same.Recompressed || !file.Recompressed)) return same.Trash ? FileState.InTrash : FileState.Registered;
            return sent.Contains(file.Sha256) ? FileState.Sent : FileState.Needed;
        }

        static byte[][] Hashes(IEnumerable<string> texts) => texts.Select(t => FileHash.TryParse(t, out var hash) ? hash.Bytes : null).OfType<byte[]>().ToArray();
    }

    /// <summary>What the trash of a user takes up.</summary>
    public static async Task<long> TrashBytesAsync(CairnDb db, Guid user, CancellationToken cancel)
    {
        var trash = db.Runs.Where(r => r.UserId == user && r.TrashedAt != null).Select(r => r.RunId);
        return await db.Tapes.Where(t => t.UserId == user && trash.Contains(t.RunId)).Select(t => t.Sha256).Concat(db.RunFiles.Where(f => f.UserId == user && trash.Contains(f.RunId)).Select(f => f.Sha256))
            .Join(db.Files, sha => sha, f => f.Sha256, (_, f) => f.SizeBytes < UserFiles.LeastBytes ? UserFiles.LeastBytes : f.SizeBytes).SumAsync(cancel);
    }

    // ---- As the API shows it ----

    /// <summary>One run as it is in this change, for comparing. Its own unsaved facts count, those of its files don't.</summary>
    internal async Task<Run> ShowAsync(CairnDb db, RunRow run, CancellationToken cancel) => (await ShowAsync(db, run.UserId, [run], cancel))[run.RunId];

    internal async Task<Dictionary<Guid, Run>> ShowAsync(CairnDb db, Guid user, IReadOnlyList<RunRow> rows, CancellationToken cancel)
    {
        var ids = rows.Select(r => r.RunId).ToList();
        var tapes = (await db.Tapes.Where(t => t.UserId == user && ids.Contains(t.RunId))
            .Select(t => new { Tape = t, Size = db.Files.Where(f => f.Sha256 == t.Sha256).Select(f => f.SizeBytes).Single(), Computer = db.Computers.Where(c => c.UserId == user && c.ComputerId == t.ComputerId).Select(c => c.Name).SingleOrDefault() }).ToListAsync(cancel)).ToLookup(t => t.Tape.RunId);
        var runFiles = await db.RunFiles.Where(f => f.UserId == user && ids.Contains(f.RunId)).Select(f => new { File = f, Size = db.Files.Where(b => b.Sha256 == f.Sha256).Select(b => b.SizeBytes).Single() }).ToDictionaryAsync(f => f.File.RunId, cancel);
        var seats = await OtherSeatsAsync(db, user, rows, cancel);

        var shown = new Dictionary<Guid, Run>();
        foreach (var row in rows)
        {
            var run = new Run { RunId = row.RunId.ToString(), Facts = Facts(row), ChangeNumber = row.ChangeNumber, TrashTime = Time(row.TrashedAt), Starred = row.Starred, Note = row.Note };
            var own = tapes[row.RunId].OrderByDescending(t => t.Size).ThenBy(t => t.Tape.TapeId).ToList();
            run.Tapes.AddRange(own.Select(t => Show(t.Tape, t.Size, t.Computer)));
            if (runFiles.TryGetValue(row.RunId, out var file))
                run.RunFile = new RunFile { RunFileId = file.File.RunFileId.ToString(), File = new StoredFile { Sha256 = Hex(file.File.Sha256), SizeBytes = file.Size }, FileName = file.File.FileName, Origin = (RunFileOrigin)file.File.Origin, NotMine = file.File.NotMine, UploadTime = Time(file.File.UploadedAt) };
            // A seat the user has too isn't news.
            var had = own.Select(t => t.Tape.Seat).ToHashSet();
            // And a player has one seat, whatever they upload.
            run.OtherSeats.AddRange(seats[row.RunId].Where(s => !had.Contains(s.Seat)).GroupBy(s => s.User.UserId).Select(g => g.MinBy(s => s.Seat)).OrderBy(s => s!.Seat).ThenBy(s => s!.User.UserId, StringComparer.Ordinal));
            if (row.BranchTime != null) run.Branch = new Branch { SourceRunId = row.BranchSourceRun?.ToString() ?? "", SourceFileName = row.BranchSourceFile ?? "", BranchTime = Time(row.BranchTime) };
            shown[row.RunId] = run;
        }
        return shown;
    }

    /// <summary>Teammates' own seats of these co-op runs. Only that they exist, and whose they are: nothing here opens them (design 4.4).</summary>
    internal async Task<ILookup<Guid, OtherSeat>> OtherSeatsAsync(CairnDb db, Guid user, IReadOnlyList<RunRow> rows, CancellationToken cancel)
    {
        var coop = rows.Where(r => r.MatchKey != null && r.PlayerCount > 1).ToList();
        if (coop.Count == 0) return Array.Empty<(Guid, OtherSeat)>().ToLookup(x => x.Item1, x => x.Item2);
        var keys = coop.Select(r => r.MatchKey!).ToArray();
        var found = await (from r in db.Runs
                           join t in db.Tapes on new { r.UserId, r.RunId } equals new { t.UserId, t.RunId }
                           join u in db.Users on r.UserId equals u.UserId
                           where keys.Contains(r.MatchKey!) && r.UserId != user && r.TrashedAt == null && !t.NotMine && t.Seat != null
                           select new { r.MatchKey, r.StartTime, r.Acts, t.Seat, u.UserId, u.DisplayName }).Distinct().ToListAsync(cancel);
        var tolerance = TimeSpan.FromMinutes(options.CoopStartToleranceMinutes);
        var byKey = found.ToLookup(f => Hex(f.MatchKey!)); // statistics ask for thousands of runs at once
        return (from row in coop
                from f in byKey[Hex(row.MatchKey!)]
                where RunFacts.SameCoopRun(row.StartTime!.Value, row.Acts ?? [], f.StartTime!.Value, f.Acts ?? [], tolerance)
                select (row.RunId, f.UserId, f.DisplayName, Seat: f.Seat!.Value)).Distinct().ToLookup(x => x.RunId, x => new OtherSeat { User = new User { UserId = x.UserId.ToString(), DisplayName = x.DisplayName }, Seat = x.Seat });
    }

    private static V1.RunFacts? Facts(RunRow row)
    {
        if (row.Seed == null) return null;
        var facts = new V1.RunFacts
        {
            Seed = row.Seed, StartTime = Time(row.StartTime), PlayerCount = row.PlayerCount ?? 1, Ascension = row.Ascension ?? 0, GameMode = row.GameMode ?? "", Custom = row.Custom ?? false,
            Characters = { row.Characters ?? [] }, Acts = { row.Acts ?? [] }, Modifiers = { row.Modifiers ?? [] }, Result = (RunResult)(row.Result ?? 0), GameVersion = row.GameVersion ?? "",
        };
        if (row.Floor is int floor) facts.Floor = floor;
        if (row.Score is long score) facts.Score = score;
        if (row.RunTimeSeconds is int seconds) facts.RunTimeSeconds = seconds;
        return facts;
    }

    private static V1.Tape Show(TapeRow row, long size, string? computer)
    {
        var tape = new V1.Tape
        {
            TapeId = row.TapeId.ToString(), File = new StoredFile { Sha256 = Hex(row.Sha256), SizeBytes = size }, FileName = row.FileName, ContentHash = row.ContentHash == null ? "" : Hex(row.ContentHash),
            State = (TapeState)row.State, NotMine = row.NotMine, WithoutAccountIds = row.WithoutAccountIds, RecorderVersion = row.RecorderVersion, UploadTime = Time(row.UploadedAt),
        };
        if (row.Seat is int seat) tape.Seat = seat;
        if (computer != null) tape.Computer = new Computer { Id = row.ComputerId, Name = computer };
        return tape;
    }

    private static string Hex(byte[] bytes) => Convert.ToHexStringLower(bytes);
    private static Timestamp? Time(DateTime? utc) => utc == null ? null : Timestamp.FromDateTime(DateTime.SpecifyKind(utc.Value, DateTimeKind.Utc));

    /// <summary>Where a page ended. Opaque to clients.</summary>
    private static class PageToken
    {
        public static string Write(RunRow last, bool trash) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes($"{(trash ? "t" : "r")}|{last.ListTime.Ticks}|{last.RunId}"));

        public static (DateTime, Guid)? Read(string token, bool trash)
        {
            if (token.Length == 0) return null;
            try
            {
                string[] parts = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(token)).Split('|');
                if (parts.Length == 3 && parts[0] == (trash ? "t" : "r") && long.TryParse(parts[1], out long ticks) && ticks is >= 0 and <= 3155378975999999999 && Guid.TryParse(parts[2], out var id)) return (new DateTime(ticks, DateTimeKind.Utc), id);
            }
            catch (FormatException) { }
            throw CairnError.BadRequest("This page token doesn't belong to this list.");
        }
    }
}
