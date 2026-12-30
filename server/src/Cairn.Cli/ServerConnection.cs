using Cairn.V1;
using Google.Rpc;
using Grpc.Core;
using Grpc.Net.Client;
using Grpc.Net.Client.Web;

namespace Cairn.Cli;

/// <summary>A connection to one server, over gRPC-Web and HTTP/1.1: the server speaks nothing newer, and asking for HTTP/2 fails on a plain port.</summary>
public sealed class ServerConnection : IDisposable
{
    public static readonly string Version = typeof(ServerConnection).Assembly.GetName().Version!.ToString(3);
    public static readonly string ClientName = "cairn-cli/" + Version;

    /// <summary>For the addresses that are plain HTTP.</summary>
    public HttpClient Http { get; }
    public string Token { get; }
    public GrpcChannel Channel { get; }
    public InfoService.InfoServiceClient Info { get; }
    public RunService.RunServiceClient Runs { get; }
    public SignInService.SignInServiceClient SignIn { get; }
    public AccountService.AccountServiceClient Account { get; }
    public AdminService.AdminServiceClient Admin { get; }
    public LinkService.LinkServiceClient Links { get; }
    public SearchService.SearchServiceClient Search { get; }

    private ServerConnection(Uri address, string token)
    {
        Token = token;
        Http = new HttpClient(NewHandler()) { BaseAddress = address, Timeout = TimeSpan.FromMinutes(5) };
        Channel = GrpcChannel.ForAddress(address, new GrpcChannelOptions
        {
            HttpClient = new HttpClient(new Headers(token, new GrpcWebHandler(GrpcWebMode.GrpcWeb, NewHandler()))),
            DisposeHttpClient = true,
            HttpVersion = System.Net.HttpVersion.Version11,
            HttpVersionPolicy = HttpVersionPolicy.RequestVersionExact,
            MaxReceiveMessageSize = 64 * 1024 * 1024,
        });
        Info = new InfoService.InfoServiceClient(Channel);
        Runs = new RunService.RunServiceClient(Channel);
        SignIn = new SignInService.SignInServiceClient(Channel);
        Account = new AccountService.AccountServiceClient(Channel);
        Admin = new AdminService.AdminServiceClient(Channel);
        Links = new LinkService.LinkServiceClient(Channel);
        Search = new SearchService.SearchServiceClient(Channel);
    }

    private static SocketsHttpHandler NewHandler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = System.Net.DecompressionMethods.None,
        ConnectTimeout = TimeSpan.FromSeconds(15),
    };

    public static ServerConnection Open(string address, bool allowHttp, string token = "")
    {
        address = Plain(address);
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            throw new UsageException($"This is not a server address: {address}");
        if (uri.Scheme == Uri.UriSchemeHttp && !allowHttp) throw new UsageException("This server has no HTTPS. Add --allow-http if it is only for testing.");
        return new ServerConnection(uri, token);
    }

    /// <summary>The address in the form tokens are kept under.</summary>
    public static string Plain(string address) => address.Length == 0 ? "" : (address.Contains("://") ? address : "https://" + address).TrimEnd('/').ToLowerInvariant();

    /// <summary>Such as <c>TOKEN_ENDED</c>, or null.</summary>
    public static string? ReasonOf(RpcException e) => e.GetRpcStatus()?.GetDetail<ErrorInfo>()?.Reason;

    /// <summary>An error as a sentence for people.</summary>
    public static string Explain(RpcException e)
    {
        var info = e.GetRpcStatus()?.GetDetail<ErrorInfo>();
        if (info != null) return $"{e.Status.Detail} ({info.Reason})";
        return e.StatusCode is StatusCode.Unavailable or StatusCode.Internal && e.Status.DebugException != null
            ? $"The server can't be reached: {e.Status.DebugException.GetBaseException().Message}"
            : $"The server answered: {e.StatusCode} {e.Status.Detail}";
    }

    public void Dispose()
    {
        Channel.Dispose();
        Http.Dispose();
    }

    /// <summary>The token, and which client this is, so that the server can say when it is too old.</summary>
    private sealed class Headers(string token, HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            request.Headers.TryAddWithoutValidation("Cairn-Client", ClientName);
            if (token.Length > 0) request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
            return base.SendAsync(request, cancel);
        }
    }
}
