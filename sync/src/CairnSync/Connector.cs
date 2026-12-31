using Cairn.Client;
using Cairn.Mods;

namespace CairnSync;

internal enum ConnectStep { Idle, Starting, Waiting }

/// <summary>What signing in needs of the network, so that tests can do without.</summary>
internal interface IServers
{
    /// <summary>Without HTTPS too: a test setting.</summary>
    bool AllowHttp { get; }
    ISignInApi SignIn(string server);
    /// <summary>What the server says of itself. Throws when it is none.</summary>
    Task<ServerLimits> InfoAsync(string server, CancellationToken cancel);
    Task SignOutAsync(Connection connection, CancellationToken cancel);
    /// <summary>The calls for sending, with the connection's token.</summary>
    IServerApi Files(Connection connection);
    IChangesApi Changes(Connection connection);
    ILinksApi Links(Connection connection);
}

/// <summary>
/// Signing one profile in, one at a time, for the settings panel: what it shows is <see cref="Step"/>, <see cref="Started"/> and
/// <see cref="Problem"/>, and <see cref="Changed"/> says when to look again, on any thread. Game-free.
/// </summary>
internal sealed class Connector(Connections connections, IServers servers, string version, string computerName, Action<string> log, Func<long>? now = null)
{
    private readonly object _lock = new();
    private readonly Func<long> _now = now ?? (() => DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    private CancellationTokenSource? _running;

    public ConnectStep Step { get; private set; }
    /// <summary>The profile that is being signed in.</summary>
    public GameProfile? Profile { get; private set; }
    /// <summary>While <see cref="ConnectStep.Waiting"/>.</summary>
    public SignInStarted? Started { get; private set; }
    /// <summary>The key of the text that says what went wrong last, or null.</summary>
    public string? Problem { get; private set; }
    /// <summary>What goes into that text: with "connect.other_address" the address to enter. Else empty.</summary>
    public string ProblemDetail { get; private set; } = "";
    public event Action? Changed;
    public event Action? Connected;
    /// <summary>With what the profile was connected to.</summary>
    public event Action<Connection>? Disconnected;

    /// <summary>Starts signing in. The task ends when that is over, and never fails.</summary>
    /// <param name="links">Also asks for the right to make public links. Only for a player who wants that: other mods can read the token.</param>
    public async Task ConnectAsync(GameProfile profile, string typed, bool links = false)
    {
        string? server = ServerAddress.Parse(typed, servers.AllowHttp);
        CancellationTokenSource mine;
        lock (_lock)
        {
            if (_running != null) return;
            if (server == null)
            {
                Problem = typed.Trim().StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? "connect.no_https" : "connect.bad_address";
                Tell();
                return;
            }
            _running = mine = new CancellationTokenSource();
            (Step, Profile, Started, Problem) = (ConnectStep.Starting, profile, null, null);
        }
        Tell();
        string? problem;
        string detail = "";
        try { problem = await SignInAsync(profile, server, links, mine.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { problem = null; }
        catch (ServerException e)
        {
            log($"Signing in failed: {(e.Reason.Length > 0 ? e.Reason : "status " + e.Status)}");
            (problem, detail) = (ProblemOf(e), e.Address);
        }
        catch (Exception e)
        {
            log($"Signing in failed: {e.GetType().Name}");
            problem = "connect.failed";
        }
        lock (_lock)
        {
            if (_running == mine) _running = null;
            (Step, Profile, Started, Problem, ProblemDetail) = (ConnectStep.Idle, null, null, problem, detail);
        }
        mine.Dispose();
        Tell();
    }

    private async Task<string?> SignInAsync(GameProfile profile, string server, bool links, CancellationToken cancel)
    {
        // First, as it also says whether there is a Cairn Server at all.
        var info = await servers.InfoAsync(server, cancel).ConfigureAwait(false);
        // A server without links doesn't know the right and would refuse. Who had it keeps it.
        bool asked = links || connections.Of(profile) is { Links: true };
        links = asked && info.Features.Contains("links");
        var request = new SignInRequest
        {
            ClientName = "cairn-sync", ClientVersion = version, ComputerId = connections.ComputerId, ComputerName = computerName,
            ProfileLabel = "Profile " + profile.Number, ProfileKey = Connections.KeyOf(profile), Links = links,
        };
        var answer = await new SignIn(servers.SignIn(server), servers.AllowHttp, serverAddress: server).RunAsync(request, started =>
        {
            lock (_lock) (Step, Started) = (ConnectStep.Waiting, started);
            Tell();
        }, cancel).ConfigureAwait(false);
        if (answer.State == SignInOutcome.Refused) return "connect.refused";
        if (answer.State != SignInOutcome.Done) return "connect.expired";
        // Signing in again as the same user goes on where it stopped: runs played meanwhile are new too.
        var before = connections.Of(profile);
        long since = before != null && before.Server == server && before.UserId == answer.UserId ? before.Since : _now();
        var made = new Connection(server, info.ServerId, answer.Token, answer.UserId, answer.UserName) { Since = since, Links = asked ? links : null };
        // Cancelled in the last moment, or no place to keep it: the token must not stay behind on the server.
        if (cancel.IsCancellationRequested || !connections.Set(profile, made))
        {
            await TrySignOutAsync(made).ConfigureAwait(false);
            cancel.ThrowIfCancellationRequested();
            return "connect.not_saved";
        }
        log($"{Connections.KeyOf(profile)} is connected.");
        // Signed in again while the old token still worked: it isn't needed any more.
        if (before is { Ended: false } && before.Server == server) await TrySignOutAsync(before).ConfigureAwait(false);
        if (before != null && before.UserId != answer.UserId) Disconnected?.Invoke(before);
        Connected?.Invoke();
        return null;
    }

    public void Cancel() { lock (_lock) _running?.Cancel(); }

    /// <summary>Forgets the connection here, whatever the server says, and ends it there.</summary>
    public async Task DisconnectAsync(GameProfile profile)
    {
        if (connections.Of(profile) is not { } old) return;
        lock (_lock) Problem = connections.Set(profile, null) ? null : "connect.not_saved";
        Tell();
        if (Problem != null) return;
        log($"{Connections.KeyOf(profile)} is disconnected.");
        Disconnected?.Invoke(old);
        if (await TrySignOutAsync(old).ConfigureAwait(false)) return;
        lock (_lock) Problem = "connect.still_listed";
        Tell();
    }

    /// <summary>When the page is opened again, the last problem is old.</summary>
    public void Forget() { lock (_lock) if (_running == null) Problem = null; }

    private async Task<bool> TrySignOutAsync(Connection connection)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try { await servers.SignOutAsync(connection, limit.Token).ConfigureAwait(false); return true; }
        catch (Exception e) { log($"The server was not told of a sign-out: {e.GetType().Name}"); return false; }
    }

    private static string ProblemOf(ServerException e) => e switch
    {
        { Reason: ServerException.OtherAddress } => "connect.other_address",
        { Reason: ServerException.NotCairn or ServerException.TooLarge } or { Reason: "", Status: >= 300 and < 500 and not 429 } => "connect.not_cairn",
        { Status: 0 } => "connect.unreachable",
        { Reason: "CLIENT_TOO_OLD" } => "connect.too_old",
        { Reason: "NO_SIGN_IN" } => "connect.no_sign_in",
        { Status: 429 } => "connect.too_often",
        _ => "connect.failed",
    };

    private void Tell() => Changed?.Invoke();
}
