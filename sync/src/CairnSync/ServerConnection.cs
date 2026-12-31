using System.Net;
using System.Net.Http;
using Cairn.Client;

namespace CairnSync;

/// <summary>The one place that makes an <see cref="HttpClient"/> (sync/t0.ps1), always for the server the player entered.</summary>
internal sealed class ServerConnection(string version) : IServers
{
    public bool AllowHttp => SyncConfig.Current.AllowHttp;

    /// <summary>The server's calls with a token, or without one. Each address keeps its connections open for the next call.</summary>
    public JsonServerApi Open(string server, string token)
    {
        lock (_clients)
        {
            if (!_clients.TryGetValue(server, out var http))
            {
                // No cookies, no redirects, and no web-level decompression (tapes are already Brotli, and responses are byte-capped).
                var handler = new SocketsHttpHandler
                {
                    AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.None,
                    ConnectTimeout = TimeSpan.FromSeconds(15), PooledConnectionLifetime = TimeSpan.FromMinutes(10),
                };
                _clients[server] = http = new HttpClient(handler) { BaseAddress = new Uri(server), Timeout = TimeSpan.FromMinutes(5) };
            }
            return new JsonServerApi(http, token, "cairn-sync/" + version);
        }
    }

    private readonly Dictionary<string, HttpClient> _clients = new();

    public IServerApi Files(Connection connection) => Open(connection.Server, connection.Token);

    public IChangesApi Changes(Connection connection) => Open(connection.Server, connection.Token);

    public ISignInApi SignIn(string server) => Open(server, "");

    public ILinksApi Links(Connection connection) => Open(connection.Server, connection.Token);

    public async Task<ServerLimits> InfoAsync(string server, CancellationToken cancel)
    {
        var limits = await Open(server, "").GetLimitsAsync(cancel).ConfigureAwait(false);
        return limits.ServerId.Length > 0 ? limits : throw new ServerException(ServerException.NotCairn, 0, "The address answers, but not like a Cairn Server.");
    }

    public Task SignOutAsync(Connection connection, CancellationToken cancel) => Open(connection.Server, connection.Token).SignOutAsync(cancel);
}
