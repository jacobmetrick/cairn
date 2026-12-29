using System.Buffers.Binary;
using Cairn.Server.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Cairn.Server.Runs;

/// <summary>
/// One change to one user's runs, in one transaction (database document, section 2). It takes its locks in one order, so that no two changes wait for
/// each other: the co-op run's key first, then the rows of everybody it concerns, sorted. While it holds a user's row, that user's numbers go up one
/// after another, and a client that syncs misses none.
/// </summary>
public sealed class RunChange : IAsyncDisposable
{
    private readonly IDbContextTransaction _transaction;
    private readonly CancellationToken _cancel;

    public CairnDb Db { get; }
    public Guid User { get; }
    public DateTime Now { get; }
    private readonly TimeSpan _tolerance;

    private RunChange(CairnDb db, IDbContextTransaction transaction, Guid user, DateTime now, TimeSpan tolerance, CancellationToken cancel) =>
        (Db, _transaction, User, Now, _tolerance, _cancel) = (db, transaction, user, now, tolerance, cancel);

    /// <param name="coopKey">The match key of the co-op run it is about, if it is one: teammates' entries change with it.</param>
    public static async Task<RunChange> BeginAsync(CairnDb db, Guid user, byte[]? coopKey, DateTime now, TimeSpan tolerance, CancellationToken cancel)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancel);
        var concerned = new List<Guid> { user };
        if (coopKey != null)
        {
            // Two teammates who register at the same moment must see each other: one of them waits here.
            await db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock({1}, {BinaryPrimitives.ReadInt32LittleEndian(coopKey)})", cancel);
            concerned.AddRange(await db.Runs.Where(r => r.MatchKey == coopKey && r.UserId != user).Select(r => r.UserId).Distinct().ToListAsync(cancel));
        }
        Guid[] ids = concerned.ToArray();
        await db.Database.ExecuteSqlAsync($"select 1 from users where user_id = any({ids}) order by user_id for update", cancel);
        return new RunChange(db, transaction, user, now, tolerance, cancel);
    }

    /// <summary>The next change number of a user whose row this change holds.</summary>
    public async Task<long> NextNumberAsync(Guid user) =>
        (await Db.Database.SqlQuery<long>($"update users set change_counter = change_counter + 1 where user_id = {user} returning change_counter").ToListAsync(_cancel)).Single();

    /// <summary>Clients will hear of this run.</summary>
    public async Task TouchAsync(RunRow run) => run.ChangeNumber = await NextNumberAsync(run.UserId);

    /// <summary>The other users' entries of a co-op run, as far as they are the same run.</summary>
    public async Task<List<RunRow>> TeammatesAsync(RunRow run)
    {
        if (run.MatchKey == null || run.PlayerCount is null or < 2) return [];
        var same = await Db.Runs.AsTracking().Where(r => r.MatchKey == run.MatchKey && r.UserId != run.UserId).ToListAsync(_cancel);
        return same.Where(r => RunFacts.SameCoopRun(r.StartTime!.Value, r.Acts ?? [], run.StartTime!.Value, run.Acts ?? [], _tolerance)).ToList();
    }

    /// <summary>A seat appeared, changed or went: the teammates' clients will hear of it.</summary>
    public async Task TouchTeammatesAsync(RunRow run)
    {
        foreach (var mate in await TeammatesAsync(run)) await TouchAsync(mate);
    }

    /// <summary>A run is gone. <paramref name="mergedInto"/>: its files are in another now.</summary>
    public async Task GoneAsync(RunRow run, Guid? mergedInto)
    {
        Db.PurgedRuns.Add(new PurgedRunRow { UserId = User, RunId = run.RunId, MergedInto = mergedInto, ChangeNumber = await NextNumberAsync(User), PurgedAt = Now });
    }

    public async Task CommitAsync()
    {
        await Db.SaveChangesAsync(_cancel);
        await _transaction.CommitAsync(_cancel);
    }

    public ValueTask DisposeAsync() => _transaction.DisposeAsync();
}
