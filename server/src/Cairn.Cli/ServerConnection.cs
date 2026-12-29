using Google.Rpc;
using Grpc.Core;
using Grpc.Net.Client;
using Grpc.Net.Client.Web;

namespace Cairn.Cli;

/// <summary>A connection to one server, over gRPC-Web and HTTP/1.1: the server speaks nothing newer, and asking for HTTP/2 fails on a plain port.</summary>
public sealed class ServerConnection : IDisposable
{
    public GrpcChannel Channel { get; }

    private ServerConnection(GrpcChannel channel) => Channel = channel;

    public static ServerConnection Open(string address, bool allowHttp)
    {
        if (!address.Contains("://")) address = "https://" + address;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            throw new UsageException($"This is not a server address: {address}");
        if (uri.Scheme == Uri.UriSchemeHttp && !allowHttp) throw new UsageException("This server has no HTTPS. Add --allow-http if it is only for testing.");
        var client = new HttpClient(new NamedClient(new GrpcWebHandler(GrpcWebMode.GrpcWeb, new HttpClientHandler())));
        return new ServerConnection(GrpcChannel.ForAddress(uri, new GrpcChannelOptions
        {
            HttpClient = client,
            DisposeHttpClient = true,
            HttpVersion = System.Net.HttpVersion.Version11,
            HttpVersionPolicy = HttpVersionPolicy.RequestVersionExact,
        }));
    }

    /// <summary>An error as a sentence for people.</summary>
    public static string Explain(RpcException e)
    {
        var info = e.GetRpcStatus()?.GetDetail<ErrorInfo>();
        if (info != null) return $"{e.Status.Detail} ({info.Reason})";
        return e.StatusCode is StatusCode.Unavailable or StatusCode.Internal && e.Status.DebugException != null
            ? $"The server can't be reached: {e.Status.DebugException.GetBaseException().Message}"
            : $"The server answered: {e.StatusCode} {e.Status.Detail}";
    }

    public void Dispose() => Channel.Dispose();

    /// <summary>Tells the server which client this is, so that it can say when it is too old.</summary>
    private sealed class NamedClient(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        private static readonly string Name = $"cairn-cli/{typeof(NamedClient).Assembly.GetName().Version!.ToString(3)}";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            request.Headers.TryAddWithoutValidation("Cairn-Client", Name);
            return base.SendAsync(request, cancel);
        }
    }
}
