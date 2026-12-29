using Cairn.Server.Accounts;
using Cairn.V1;
using Grpc.Core;

namespace Cairn.Server.Protocol;

/// <summary>What must hold before any call runs, whichever way it comes in: JSON, gRPC-Web, or an address for files.</summary>
public sealed class CallRules(CairnOptions options, Tokens tokens)
{
    public const string ClientHeader = "Cairn-Client";

    /// <summary>Checks the client and the token against what the called method says it needs. A method that says nothing isn't written
    /// yet; if only the attribute was forgotten, it stays shut as well.</summary>
    public async Task CheckAsync(HttpContext http)
    {
        var needs = http.GetEndpoint()?.Metadata;
        // Asking what the server is must work for an old client too: the answer says which version it needs.
        if (needs?.GetMetadata<NeedsNothingAttribute>() is null) CheckClient(http);
        else return;

        var right = needs?.GetMetadata<NeedsRightAttribute>();
        if (right == null && needs?.GetMetadata<NeedsTokenAttribute>() == null) throw new RpcException(new Status(StatusCode.Unimplemented, "This server can't do that yet."));
        if (await FindCallerAsync(http) is not { } caller) throw CairnError.TokenEnded();
        if (right != null && !caller.May(right.Right)) throw CairnError.RightMissing(right.Right);
    }

    /// <summary>Whose token this request has, looked up once. Null: none, or it has ended.</summary>
    public async Task<Caller?> FindCallerAsync(HttpContext http)
    {
        if (http.Features.Get<Caller>() is { } known) return known;
        var caller = Bearer(http) is { } token ? await tokens.FindAsync(token, http.RequestAborted) : null;
        if (caller != null) Caller.Set(http, caller);
        return caller;
    }

    private static string? Bearer(HttpContext http)
    {
        const string scheme = "Bearer ";
        string header = http.Request.Headers.Authorization.ToString();
        return header.StartsWith(scheme, StringComparison.OrdinalIgnoreCase) ? header[scheme.Length..].Trim() : null;
    }

    /// <summary>Refuses a client older than the host allows. No header, or one that doesn't read, is let through: scripts have none.</summary>
    public void CheckClient(HttpContext http)
    {
        string[] parts = http.Request.Headers[ClientHeader].ToString().Split('/', 2);
        if (parts.Length != 2 || !options.MinClientVersions.TryGetValue(parts[0], out string? oldest)) return;
        if (Version.TryParse(parts[1], out var version) && version < Version.Parse(oldest)) throw CairnError.ClientTooOld(oldest);
    }
}
