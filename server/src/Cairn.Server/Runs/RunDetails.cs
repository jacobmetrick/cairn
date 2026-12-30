using Cairn.Server.Data;
using Cairn.Server.Files;
using Cairn.Tape;
using Cairn.V1;
using Microsoft.EntityFrameworkCore;

namespace Cairn.Server.Runs;

/// <summary>How the server knows which player of a run the user is. The numbers are in the database.</summary>
public enum SeatFrom : short
{
    /// <summary>It doesn't: the run is found by its facts only, and counts in no statistics about cards.</summary>
    Unknown = 0,
    /// <summary>There was only one player.</summary>
    Alone = 1,
    /// <summary>The user's tape says it.</summary>
    Tape = 2,
    /// <summary>One of the players is one that another run's tape has shown to be the user.</summary>
    KnownPlayer = 3,
}

/// <summary>
/// Works out the details of runs for search and statistics from the stored files, in the background: right after an upload, and all of them again after an
/// update that reads more. Whatever changes a run's files or marks sets <see cref="RunRow.DetailsBy"/> to 0 and wakes this. The details are no part of the
/// run that clients sync, so nothing here gives a run a new change number.
/// </summary>
public sealed class RunDetails(IDbContextFactory<CairnDb> databases, IFileStore files, FileReading reading, ServerIdentity identity, CairnOptions options, TimeProvider clock, ILogger<RunDetails> log) : BackgroundService
{
    private const int Batch = 200;
    private readonly SemaphoreSlim _work = new(0, 1), _one = new(1, 1);
    /// <summary>Runs whose files can't be read at all. Until the next start they are left alone, so that they don't keep the others waiting.</summary>
    private readonly HashSet<Guid> _failed = [];
    private readonly HashSet<Guid> _users = [];

    /// <summary>The version of <see cref="RunEntry"/>. Tests put another here.</summary>
    internal int Version { get; set; } = RunEntry.Version;

    /// <summary>There is something to do. Call it after the change is in the database.</summary>
    /// <param name="user">Given: which Steam accounts are known to be this user's may have changed too.</param>
    public void Wake(Guid? user = null)
    {
        if (user is { } id) lock (_users) _users.Add(id);
        try { _work.Release(); }
        catch (SemaphoreFullException) { } // it is awake already
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        // What was left undone when the server last stopped.
        await RetryAsync(async () =>
        {
            await using var db = await databases.CreateDbContextAsync(stop);
            var users = await db.RunFiles.Where(f => f.Players != null).Select(f => f.UserId).Distinct().ToListAsync(stop);
            lock (_users) _users.UnionWith(users);
        }, stop);
        while (!stop.IsCancellationRequested)
        {
            await RetryAsync(async () =>
            {
                int count = await CatchUpAsync(stop);
                if (count >= Batch) log.LogInformation("Worked out the details of {Count} run(s)", count);
            }, stop);
            await _work.WaitAsync(stop);
        }
    }

    /// <summary>The database may be away for a while.</summary>
    private async Task RetryAsync(Func<Task> work, CancellationToken stop)
    {
        while (true)
        {
            try { await work(); return; }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Working out the details of runs stopped; it goes on in a minute"); }
            await Task.Delay(TimeSpan.FromMinutes(1), stop);
        }
    }

    /// <summary>How many of a user's runs have been read, and how many there are, without the trash.</summary>
    public async Task<(int Read, int All)> ProgressAsync(CairnDb db, Guid user, CancellationToken cancel)
    {
        var runs = db.Runs.Where(r => r.UserId == user && r.TrashedAt == null);
        return (await runs.CountAsync(r => r.DetailsBy >= Version, cancel), await runs.CountAsync(cancel));
    }

    /// <summary>Does all there is to do. Returns how many runs it was.</summary>
    internal async Task<int> CatchUpAsync(CancellationToken cancel)
    {
        await _one.WaitAsync(cancel);
        try
        {
            for (int count = 0; ;)
            {
                Guid[] failed = [.. _failed];
                List<(Guid User, Guid Run)> runs;
                await using (var db = await databases.CreateDbContextAsync(cancel))
                    runs = (await db.Runs.Where(r => r.DetailsBy < Version && !failed.Contains(r.RunId)).OrderBy(r => r.DetailsBy).Take(Batch).Select(r => new { r.UserId, r.RunId }).ToListAsync(cancel)).ConvertAll(r => (r.UserId, r.RunId));
                foreach (var (user, run) in runs)
                {
                    try
                    {
                        await WorkOutAsync(user, run, cancel);
                        count++;
                    }
                    // One run's files must not keep the others waiting. If it is the database, the next question to it fails too, and all is tried again.
                    catch (Exception e) when (e is not OperationCanceledException and not Npgsql.NpgsqlException { IsTransient: true })
                    {
                        _failed.Add(run);
                        log.LogError(e, "The details of run {Run} can't be worked out; the next start tries again", run);
                    }
                }
                Guid[] users;
                lock (_users) { users = [.. _users]; _users.Clear(); }
                foreach (var user in users) await CompareAsync(user, cancel);
                if (runs.Count == 0 && users.Length == 0) return count;
            }
        }
        finally { _one.Release(); }
    }

    // ---- One run ----

    /// <summary>The files a run's details come from. Equal ones give the same details, but for what is known about the user's accounts.</summary>
    private sealed record Sources(bool Coop, bool NotMine, Guid? RunFile, string Files, int? Seat, IReadOnlyList<byte[]> Tapes, byte[]? RunFileHash)
    {
        public bool Same(Sources other) => (Coop, NotMine, RunFile, Files, Seat) == (other.Coop, other.NotMine, other.RunFile, other.Files, other.Seat);
    }

    private static async Task<Sources?> SourcesAsync(CairnDb db, Guid user, Guid run, CancellationToken cancel)
    {
        if (await db.Runs.Where(r => r.UserId == user && r.RunId == run).Select(r => new { r.PlayerCount }).SingleOrDefaultAsync(cancel) is not { } row) return null;
        var tapes = await db.Tapes.Where(t => t.UserId == user && t.RunId == run && t.State == (short)TapeState.Read)
            .Select(t => new { t.TapeId, t.Sha256, t.NotMine, t.Seat, Size = db.Files.Where(f => f.Sha256 == t.Sha256).Select(f => f.SizeBytes).Single() }).ToListAsync(cancel);
        var file = await db.RunFiles.Where(f => f.UserId == user && f.RunId == run).Select(f => new { f.RunFileId, f.Sha256, f.NotMine }).SingleOrDefaultAsync(cancel);
        // A friend's tape beside one's own says nothing about oneself. If all of it is somebody else's, it is about them.
        bool notMine = tapes.All(t => t.NotMine) && file?.NotMine != false && (tapes.Count > 0 || file != null);
        var own = tapes.Where(t => notMine || !t.NotMine).OrderByDescending(t => t.Size).ThenBy(t => t.TapeId).ToList();
        var seats = own.Select(t => t.Seat).Distinct().ToList();
        string all = string.Join(' ', own.Select(t => Convert.ToHexString(t.Sha256)).Append(file == null ? "" : Convert.ToHexString(file.Sha256)));
        return new Sources(row.PlayerCount > 1, notMine, file?.RunFileId, all, seats.Count == 1 ? seats[0] : null, own.ConvertAll(t => t.Sha256), file?.Sha256);
    }

    private sealed record Found(RunEntry? Entry, byte[]? TapeOwner = null);

    private async Task WorkOutAsync(Guid user, Guid run, CancellationToken cancel)
    {
        while (true)
        {
            Sources? sources;
            List<byte[]> known;
            await using (var db = await databases.CreateDbContextAsync(cancel))
            {
                sources = await SourcesAsync(db, user, run, cancel);
                known = await KnownPlayersAsync(db, user, cancel);
            }
            if (sources == null) return; // deleted or joined with another meanwhile

            Found? found = null;
            byte[]? tape = null;
            if (sources.RunFileHash is { } file) found = await reading.ReadAsync(bytes => new Found(RunEntry.Read(bytes, ids => Own(ids, sources, known))), () => ReadBytesAsync(file, cancel), cancel);
            else
                foreach (byte[] hash in sources.Tapes)
                {
                    found = await reading.ReadAsync(bytes => FromTape(bytes, sources), () => ReadBytesAsync(hash, cancel), cancel);
                    tape = hash;
                    if (found?.Entry != null) break;
                }
            // Reading takes a moment, and nobody waits for it. Under the user's lock, see whether it is still about the same files.
            await using var write = await databases.CreateDbContextAsync(cancel);
            await using var change = await LockAsync(write, user, cancel);
            if (await SourcesAsync(write, user, run, cancel) is not { } now) return;
            if (!now.Same(sources)) continue;
            await WriteAsync(write, user, run, sources, found?.Entry, tape, found?.TapeOwner, cancel);
            await change.CommitAsync();
            if (sources.Coop) lock (_users) _users.Add(user);
            return;
        }
    }

    /// <summary>As every change to a user's runs does, so that none of them wait for each other.</summary>
    private Task<RunChange> LockAsync(CairnDb db, Guid user, CancellationToken cancel) => RunChange.BeginAsync(db, user, null, clock.GetUtcNow().UtcDateTime, TimeSpan.FromMinutes(options.CoopStartToleranceMinutes), cancel);

    private async Task<byte[]?> ReadBytesAsync(byte[] sha256, CancellationToken cancel)
    {
        await using var stream = files.Open(new FileHash(sha256));
        if (stream == null) return null;
        byte[] bytes = new byte[stream.Length];
        await stream.ReadExactlyAsync(bytes, cancel);
        return bytes;
    }

    /// <summary>Which of the sorted players the user is: as the tape says, else the only one known to be the user.</summary>
    private int? Own(ulong[] ids, Sources sources, List<byte[]> known)
    {
        if (sources.Seat is int seat) return seat - 1;
        return sources.NotMine ? null : Only(ids.Select(identity.PlayerHash), known);
    }

    private static int? Only(IEnumerable<byte[]> players, List<byte[]> known)
    {
        var places = players.Select((p, i) => (Known: known.Any(k => k.AsSpan().SequenceEqual(p)), Place: i)).Where(p => p.Known).Take(2).ToList();
        return places.Count == 1 ? places[0].Place : null;
    }

    private Found FromTape(byte[] bytes, Sources sources)
    {
        var tape = TapeReader.Read(bytes);
        // Account IDs begin where the stand-ins end (format spec 5.14).
        byte[]? owner = tape.Header.GetUInt(142) is ulong id and > uint.MaxValue ? identity.PlayerHash(id) : null;
        return new Found(RunEntry.InTape(tape) is { } entry ? RunEntry.Read(entry, _ => sources.Seat - 1) : null, owner);
    }

    private async Task WriteAsync(CairnDb db, Guid user, Guid run, Sources sources, RunEntry? entry, byte[]? tape, byte[]? tapeOwner, CancellationToken cancel)
    {
        if (tape != null) await db.Tapes.Where(t => t.UserId == user && t.Sha256 == tape).ExecuteUpdateAsync(s => s.SetProperty(t => t.OwnPlayer, tapeOwner), cancel);
        byte[][]? players = entry is { Players.Length: > 1 } ? entry.Players.Select(identity.PlayerHash).ToArray() : null;
        if (sources.RunFile is { } file) await db.RunFiles.Where(f => f.UserId == user && f.RunFileId == file).ExecuteUpdateAsync(s => s.SetProperty(f => f.Players, players), cancel);

        await db.RunDetails.Where(d => d.UserId == user && d.RunId == run).ExecuteDeleteAsync(cancel); // the items and rooms go with it
        var from = !sources.Coop ? SeatFrom.Alone : sources.Seat != null ? SeatFrom.Tape : entry?.Own != null ? SeatFrom.KnownPlayer : SeatFrom.Unknown;
        bool own = entry?.Own != null;
        int? AtEnd(ItemKind kind) => own ? entry!.Items.Count(i => i.Kind == kind && i.How == ItemHow.AtEnd) : null;
        db.RunDetails.Add(new RunDetailRow
        {
            RunId = run, UserId = user, NotMine = sources.NotMine, SeatFrom = (short)from, OwnPlayer = from == SeatFrom.KnownPlayer ? players?[entry!.Own!.Value] : null,
            Character = own ? entry!.Character : null, EndedBy = entry?.EndedBy, Cards = AtEnd(ItemKind.Card), Relics = AtEnd(ItemKind.Relic), Badges = AtEnd(ItemKind.Badge),
        });
        await db.SaveChangesAsync(cancel);
        // Some 200 rows a run: as lists in one command each, which is much faster than one by one.
        if (entry?.Items is { Count: > 0 } items)
            await db.Database.ExecuteSqlAsync($"""
                insert into run_items (run_id, user_id, number, kind, how, what, floor, upgrade, extra)
                select {run}, {user}, n, kind, how, what, floor, upgrade, extra
                from unnest({items.Select(i => (short)i.Kind).ToArray()}, {items.Select(i => (short)i.How).ToArray()}, {items.Select(i => i.What).ToArray()}, {items.Select(i => i.Floor).ToArray()},
                    {items.Select(i => i.Upgrade).ToArray()}, {items.Select(i => i.Extra).ToArray()}) with ordinality as i (kind, how, what, floor, upgrade, extra, n)
                """, cancel);
        if (entry?.Rooms is { Count: > 0 } rooms)
            await db.Database.ExecuteSqlAsync($"""
                insert into run_rooms (run_id, user_id, number, floor, act, point, kind, what, turns, damage_taken, hp, max_hp, gold)
                select {run}, {user}, n, floor, act, point, kind, what, turns, damage_taken, hp, max_hp, gold
                from unnest({rooms.Select(r => r.Floor).ToArray()}, {rooms.Select(r => r.Act).ToArray()}, {rooms.Select(r => r.Point).ToArray()}, {rooms.Select(r => r.Kind).ToArray()}, {rooms.Select(r => r.What).ToArray()},
                    {rooms.Select(r => r.Turns).ToArray()}, {rooms.Select(r => r.DamageTaken).ToArray()}, {rooms.Select(r => r.Hp).ToArray()}, {rooms.Select(r => r.MaxHp).ToArray()}, {rooms.Select(r => r.Gold).ToArray()})
                    with ordinality as r (floor, act, point, kind, what, turns, damage_taken, hp, max_hp, gold, n)
                """, cancel);
        await db.Runs.Where(r => r.UserId == user && r.RunId == run).ExecuteUpdateAsync(s => s.SetProperty(r => r.DetailsBy, Version), cancel);
    }

    // ---- Which player is the user ----

    /// <summary>
    /// The players that are this user, by their hashes: whoever sat where the user's own tape was recorded. Only a run with its own tape says so, never one
    /// that was found through this list, so it doesn't matter in which order files come. Nothing is taken from somebody else's files, a run in the trash,
    /// a branch, or a run with the user's tapes of two seats. A user may have several accounts.
    /// </summary>
    private static async Task<List<byte[]>> KnownPlayersAsync(CairnDb db, Guid user, CancellationToken cancel)
    {
        var tapes = await (from t in db.Tapes
                           join r in db.Runs on new { t.UserId, t.RunId } equals new { r.UserId, r.RunId }
                           where t.UserId == user && !t.NotMine && t.Seat != null && r.TrashedAt == null && r.BranchTime == null
                           select new { t.RunId, t.Seat, t.OwnPlayer, Players = db.RunFiles.Where(f => f.UserId == user && f.RunId == t.RunId && !f.NotMine).Select(f => f.Players).SingleOrDefault() }).ToListAsync(cancel);
        var known = new List<byte[]>();
        foreach (var run in tapes.GroupBy(t => t.RunId).Where(g => g.Select(t => t.Seat).Distinct().Count() == 1))
        {
            var one = run.First();
            if (one.Players is { } players && one.Seat <= players.Length) known.Add(players[one.Seat!.Value - 1]);
            known.AddRange(run.Select(t => t.OwnPlayer).OfType<byte[]>());
        }
        return known.DistinctBy(Convert.ToHexString).ToList();
    }

    /// <summary>After what is known about a user's accounts may have changed: finds the co-op runs that have to be worked out again.</summary>
    private async Task CompareAsync(Guid user, CancellationToken cancel)
    {
        await using var db = await databases.CreateDbContextAsync(cancel);
        var known = await KnownPlayersAsync(db, user, cancel);
        var runs = await (from d in db.RunDetails
                          join f in db.RunFiles on new { d.UserId, d.RunId } equals new { f.UserId, f.RunId }
                          where d.UserId == user && !d.NotMine && (d.SeatFrom == (short)SeatFrom.Unknown || d.SeatFrom == (short)SeatFrom.KnownPlayer) && f.Players != null
                          select new { d.RunId, d.OwnPlayer, f.Players }).ToListAsync(cancel);
        // Two tapes of different seats leave a run open whatever is known: nothing changes for it, and it is not tried forever, as the result is compared.
        var other = runs.Where(r => !Same(r.OwnPlayer, Only(r.Players!, known) is int place ? r.Players![place] : null)).Select(r => r.RunId).ToList();
        if (other.Count == 0) return;
        await using var change = await LockAsync(db, user, cancel);
        await db.Runs.Where(r => r.UserId == user && other.Contains(r.RunId)).ExecuteUpdateAsync(s => s.SetProperty(r => r.DetailsBy, 0), cancel);
        await change.CommitAsync();

        static bool Same(byte[]? a, byte[]? b) => a == null ? b == null : b != null && a.AsSpan().SequenceEqual(b);
    }

    public override void Dispose()
    {
        _work.Dispose();
        _one.Dispose();
        base.Dispose();
    }
}
