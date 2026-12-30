using Cairn.Server.Accounts;
using Cairn.Server.Data;
using Cairn.Server.Runs;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Cairn.Server;

/// <summary>What the host runs on the server itself: <c>cairn-server COMMAND</c>, beside the running server or without it. No command: the server starts.</summary>
internal static class HostCommands
{
    public const string Migrate = "--migrate-only";

    private const string Help = """
        cairn-server                       Start the server
        cairn-server --migrate-only        Bring the database up to date, then end
        cairn-server healthy               Whether the running server works, for Docker
        cairn-server pause-cleanup [HOURS] Before a backup: delete no files for a while (6 hours)
        cairn-server resume-cleanup        After it
        cairn-server restored              After restoring a backup: clients sync from the start, everybody signs in again, and public links end
        cairn-server export USER FILE.zip  Write everything a user stores into a file. USER is an ID or a name
        """;

    /// <summary>The exit code, or null if this is not a command and the server should start.</summary>
    public static async Task<int?> RunAsync(string[] args, IServiceProvider services, TextWriter output)
    {
        switch (args)
        {
            case ["help" or "--help"]:
                await output.WriteLineAsync(Help);
                return 0;
            case [Migrate]:
                await StartAsync();
                return await SayAsync("The database is up to date.");
            case ["healthy"]:
                // The image has no other program that could ask.
                using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) })
                {
                    string port = services.GetRequiredService<IConfiguration>()["HTTP_PORTS"]?.Split(';')[0] ?? "8080";
                    try { return await SayAsync(await http.GetStringAsync($"http://127.0.0.1:{port}/healthz")); }
                    catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return await SayAsync("The server doesn't answer, or can't reach its database.", 1); }
                }
            case ["pause-cleanup", .. var rest] when rest.Length <= 1:
                if (!double.TryParse(rest.FirstOrDefault() ?? "6", out double hours) || hours is <= 0 or > 240) return await SayAsync("Give a number of hours, up to 240.", 2);
                await ChangeAsync(DateTime.UtcNow.AddHours(hours), null);
                return await SayAsync($"No files are deleted for {hours} hour(s). Run resume-cleanup when the backup is done.");
            case ["resume-cleanup"]:
                await ChangeAsync(null, null);
                return await SayAsync("Files that nobody needs are deleted again.");
            case ["restored"]:
                await StartAsync();
                await ChangeAsync(null, Guid.NewGuid());
                await using (var db = await services.GetRequiredService<IDbContextFactory<CairnDb>>().CreateDbContextAsync())
                {
                    // The backup may hold tokens that were ended since, of a stolen computer for one, and admins who are none any more.
                    await db.SignIns.ExecuteDeleteAsync();
                    await db.Tokens.ExecuteDeleteAsync();
                    await db.Links.ExecuteDeleteAsync(); // and links that were withdrawn since
                    await db.Users.ExecuteUpdateAsync(s => s.SetProperty(u => u.IsAdmin, false));
                }
                return await SayAsync("The server has a new ID, so clients will sync from the start, everybody has to sign in again, and all public links have ended. Users you blocked since the backup are not blocked now. Restart the server if it is running.");
            case ["export", var who, var file]:
                await StartAsync();
                var export = services.GetRequiredService<Export>();
                if (await export.FindUserAsync(who, default) is not { } user) return await SayAsync("There is no such user, or more than one with this name. The ID always works.", 1);
                await using (var stream = new FileStream(file, FileMode.CreateNew)) await export.WriteAsync(user, stream, default);
                return await SayAsync($"Wrote {file}");
#if DEBUG
            case [DevToken.Command, var name]:
                await StartAsync();
                return await SayAsync(await DevToken.MakeAsync(services, name));
#endif
            case [var word, ..] when !word.StartsWith('-') && !word.Contains('='):
                return await SayAsync($"There is no command {word}.\n\n{Help}", 2);
            default:
                return null;
        }

        async Task<int> SayAsync(string text, int code = 0)
        {
            await output.WriteLineAsync(text);
            return code;
        }

        Task StartAsync() => services.GetRequiredService<DatabaseStartup>().StartingAsync(CancellationToken.None);

        async Task ChangeAsync(DateTime? pausedUntil, Guid? newId)
        {
            await using var db = await services.GetRequiredService<IDbContextFactory<CairnDb>>().CreateDbContextAsync();
            try
            {
                await db.ServerState.ExecuteUpdateAsync(s => s.SetProperty(r => r.CleanupPausedUntil, pausedUntil));
                if (newId is { } id) await db.ServerState.ExecuteUpdateAsync(s => s.SetProperty(r => r.ServerId, id));
            }
            catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UndefinedTable) { throw new StartupException("The database is empty. Start the server once first."); }
        }
    }
}
