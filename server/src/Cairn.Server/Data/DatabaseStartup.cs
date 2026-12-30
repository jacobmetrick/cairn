using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Cairn.Server.Data;

/// <summary>
/// Before the server listens: waits for Postgres, brings the tables up to date and reads the server's ID. One server at a time does it, by an
/// advisory lock. A database newer than this server stops the start: an older server could damage what it doesn't know.
/// </summary>
public sealed class DatabaseStartup(IDbContextFactory<CairnDb> databases, CairnOptions options, ServerIdentity identity, ILogger<DatabaseStartup> log) : IHostedLifecycleService
{
    /// <summary>Any fixed number that nothing else in this database uses.</summary>
    private const long LockNumber = 0x436169726E01;

    public async Task StartingAsync(CancellationToken cancel)
    {
        await using var db = await databases.CreateDbContextAsync(cancel);
        await OpenAsync(db, cancel);
        // The lock belongs to this connection, which stays open until the end.
        await db.Database.ExecuteSqlAsync($"select pg_advisory_lock({LockNumber})", cancel);
        try
        {
            // EF Core's list of changes. Made first: looking for it in an empty database would write errors to the log that are none.
            await db.GetService<IHistoryRepository>().CreateIfNotExistsAsync(cancel);
            string[] known = db.Database.GetMigrations().ToArray();
            string[] applied = (await db.Database.GetAppliedMigrationsAsync(cancel)).ToArray();
            string[] unknown = applied.Except(known).ToArray();
            if (unknown.Length > 0) throw new StartupException($"The database is newer than this server ({CairnServer.Version}): it has {unknown[^1]}. Start the newer server, or restore a backup from before its update.");
            string[] missing = known.Except(applied).ToArray();
            if (missing.Length > 0 && !options.AutoMigrate) throw new StartupException($"The database needs {missing.Length} change(s) first. Make a backup, then start the server once with --migrate-only.");
            if (missing.Length > 0)
            {
                log.LogInformation("Changing the database: {Changes}", string.Join(", ", missing));
                await db.Database.MigrateAsync(cancel);
            }
            await db.Database.ExecuteSqlAsync($"insert into server_state (only_row, server_id) values (true, {Guid.NewGuid()}) on conflict do nothing", cancel);
            byte[] key = RandomNumberGenerator.GetBytes(32);
            await db.Database.ExecuteSqlAsync($"update server_state set player_key = {key} where player_key is null", cancel);
            var state = await db.ServerState.SingleAsync(cancel);
            (identity.Id, identity.PlayerKey) = (state.ServerId, state.PlayerKey!);
        }
        finally
        {
            await db.Database.ExecuteSqlAsync($"select pg_advisory_unlock({LockNumber})", CancellationToken.None);
        }
    }

    /// <summary>In a compose file the database may need longer to start than the server.</summary>
    private async Task OpenAsync(CairnDb db, CancellationToken cancel)
    {
        for (int left = options.DatabaseWaitSeconds; ; left--)
        {
            try
            {
                await db.Database.OpenConnectionAsync(cancel);
                return;
            }
            catch (Exception e) when (left > 0 && e is NpgsqlException { IsTransient: true })
            {
                if (left == options.DatabaseWaitSeconds) log.LogInformation("Waiting for the database");
                await Task.Delay(TimeSpan.FromSeconds(1), cancel);
            }
        }
    }

    public Task StartAsync(CancellationToken cancel) => Task.CompletedTask;
    public Task StartedAsync(CancellationToken cancel) => Task.CompletedTask;
    public Task StoppingAsync(CancellationToken cancel) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancel) => Task.CompletedTask;
    public Task StoppedAsync(CancellationToken cancel) => Task.CompletedTask;
}

/// <summary>The host has to do something before the server can start. The message says what.</summary>
public sealed class StartupException(string message) : Exception(message);
