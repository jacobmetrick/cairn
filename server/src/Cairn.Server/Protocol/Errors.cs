using Cairn.V1;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Google.Rpc;
using Grpc.Core;
using RpcStatus = Google.Rpc.Status;

namespace Cairn.Server.Protocol;

/// <summary>
/// The errors of the API document, section 7. A client decides by the reason, so each has one, and the same body whether it comes from a
/// call or a plain HTTP address. Messages are for people and never hold names, IDs or tokens.
/// </summary>
public sealed class CairnError(string reason, int http, Code code, string message, IReadOnlyDictionary<string, string>? metadata = null) : Exception(message)
{
    public string Reason { get; } = reason;
    public int Http { get; } = http;

    public static CairnError BadRequest(string message) => new("BAD_REQUEST", 400, Code.InvalidArgument, message);
    public static CairnError ClientTooOld(string oldest) => new("CLIENT_TOO_OLD", 400, Code.FailedPrecondition, $"This version is too old for the server. It needs {oldest} or newer.", new Dictionary<string, string> { ["oldest"] = oldest });
    public static CairnError AfterTooHigh() => new("AFTER_TOO_HIGH", 400, Code.OutOfRange, "The server doesn't have that many changes. Sync from the start.");
    public static CairnError TooManyRequests() => new("TOO_MANY_REQUESTS", 429, Code.ResourceExhausted, "Too many requests. Wait a minute.");
    public static CairnError NoSignIn() => new("NO_SIGN_IN", 400, Code.FailedPrecondition, "This server has no sign-in provider yet. Its host can add one.");
    public static CairnError NotShareable(string message) => new("NOT_SHAREABLE", 400, Code.FailedPrecondition, message);
    public static CairnError TokenEnded() => new("TOKEN_ENDED", 401, Code.Unauthenticated, "Sign in first, or again.");
    public static CairnError RightMissing(Right right) => new("RIGHT_MISSING", 403, Code.PermissionDenied, "This token may not do that.", new Dictionary<string, string> { ["right"] = RightName(right) });
    public static CairnError NotFound(string message) => new("NOT_FOUND", 404, Code.NotFound, message);
    public static CairnError LengthMissing() => new("BAD_REQUEST", 411, Code.InvalidArgument, "Say how long the file is, with Content-Length.");
    public static CairnError WrongHash() => new("WRONG_HASH", 400, Code.InvalidArgument, "The bytes that arrived don't have the SHA-256 in the address.");
    public static CairnError FileTooBig(long limit) => new("FILE_TOO_BIG", 413, Code.ResourceExhausted, $"The file is larger than {limit} bytes.");
    public static CairnError StorageFull() => new("STORAGE_FULL", 507, Code.ResourceExhausted, "Your storage on this server is full.");
    public static CairnError CallTooBig(long limit) => new("CALL_TOO_BIG", 413, Code.ResourceExhausted, $"The call is larger than {limit} bytes.");
    public static CairnError TooSlow() => new("TOO_SLOW", 503, Code.Unavailable, "This search took too long. Ask for less at once.");
    public static CairnError Internal() => new("INTERNAL", 500, Code.Internal, "Something went wrong on the server. Its log says more.");

    /// <summary>The name in the API, such as RIGHT_PURGE.</summary>
    private static string RightName(Right right) => TokenInfo.Descriptor.File.EnumTypes.Single(e => e.Name == nameof(Right)).FindValueByNumber((int)right)?.Name ?? right.ToString();

    public RpcStatus ToStatus()
    {
        var info = new ErrorInfo { Reason = Reason, Domain = "cairn" };
        foreach (var (key, value) in metadata ?? new Dictionary<string, string>()) info.Metadata[key] = value;
        return new RpcStatus { Code = (int)code, Message = Message, Details = { Any.Pack(info) } };
    }

    public RpcException ToRpc() => ToStatus().ToRpcException();

    private static readonly JsonFormatter Json = new(JsonFormatter.Settings.Default.WithTypeRegistry(CairnServer.ErrorTypes));

    /// <summary>The answer of a plain HTTP address, in the form the JSON calls have.</summary>
    public async Task WriteAsync(HttpContext http)
    {
        http.Response.StatusCode = Http;
        http.Response.ContentType = "application/json";
        await http.Response.WriteAsync(Json.Format(ToStatus()), http.RequestAborted);
    }
}
