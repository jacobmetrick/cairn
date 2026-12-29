using Cairn.Server.Data;
using Microsoft.EntityFrameworkCore;

namespace Cairn.Server.Files;

/// <summary>
/// Removes files that nobody registered within a day, and bytes that no user has any more. It stops while a backup is being made. Each file goes
/// under the same lock an upload of it takes, so one that is just being sent again stays (database document, section 4).
/// </summary>
public sealed class CleanUp(IDbContextFactory<CairnDb> databases, IFileStore store, TimeProvider clock, ILogger<CleanUp> log) : BackgroundService
{
    public static readonly TimeSpan TimeToRegister = TimeSpan.FromDays(1);
    private static readonly TimeSpan Every = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(Every);
        while (await timer.WaitForNextTickAsync(stop))
        {
            try { await RunAsync(stop); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "The clean-up failed; it tries again in an hour"); }
        }
    }

    /// <summary>One round. Returns how many files were deleted.</summary>
    public async Task<int> RunAsync(CancellationToken cancel)
    {
        var old = clock.GetUtcNow().UtcDateTime - TimeToRegister;
        await using var db = await databases.CreateDbContextAsync(cancel);
        if (await PausedAsync(db, cancel)) return 0;
        // Phase 2 adds tapes and run files: only files that neither names are unregistered. Their foreign keys refuse anything else.
        await db.UserFiles.Where(f => f.SentAt < old).ExecuteDeleteAsync(cancel);

        int deleted = 0;
        foreach (byte[] sha in await db.Files.Where(f => !db.UserFiles.Any(u => u.Sha256 == f.Sha256)).Select(f => f.Sha256).ToListAsync(cancel))
            if (await DeleteAsync(db, new FileHash(sha), cancel)) deleted++;

        // Bytes without a row: an upload that ended between the two.
        foreach (var hash in store.OlderThan(old))
            if (!await db.Files.AnyAsync(f => f.Sha256 == hash.Bytes, cancel) && await DeleteAsync(db, hash, cancel)) deleted++;
        if (deleted > 0) log.LogInformation("Cleaned up {Count} file(s)", deleted);
        return deleted;
    }

    private async Task<bool> DeleteAsync(CairnDb db, FileHash hash, CancellationToken cancel)
    {
        await using var change = await db.Database.BeginTransactionAsync(cancel);
        await db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock({hash.LockNumber})", cancel);
        if (await PausedAsync(db, cancel) || await db.UserFiles.AnyAsync(f => f.Sha256 == hash.Bytes, cancel)) return false;
        store.Delete(hash);
        await db.Files.Where(f => f.Sha256 == hash.Bytes).ExecuteDeleteAsync(cancel);
        await change.CommitAsync(cancel);
        return true;
    }

    private async Task<bool> PausedAsync(CairnDb db, CancellationToken cancel)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return await db.ServerState.AnyAsync(s => s.CleanupPausedUntil > now, cancel);
    }
}
