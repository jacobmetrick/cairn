using Cairn.Server.Accounts;
using Cairn.V1;

namespace Cairn.Server.Protocol;

/// <summary>What must hold before any call runs, whichever way it comes in: JSON, gRPC-Web, or an address for files.</summary>
public sealed class CallRules(CairnOptions options, Tokens tokens)
{
    public const string ClientHeader = "Cairn-Client";

    /// <summary>Checks the client and the token against what the called method says it needs. A method that says nothing is refused, so a
    /// forgotten attribute can't open one.</summary>
    public async Task CheckAsync(HttpContext http)
    {
        var needs = http.GetEndpoint()?.Metadata;
        // Asking what the server is must work for an old client too: the answer says which version it needs.
        if (needs?.GetMetadata<NeedsNothingAttribute>() is null) CheckClient(http);
        else return;

        var right = needs?.GetMetadata<NeedsRightAttribute>();
        if (right == null && needs?.GetMetadata<NeedsTokenAttribute>() == null) throw new InvalidOperationException("This call doesn't say what it needs.");
        var caller = Bearer(http) is { } token ? await tokens.FindAsync(token, http.RequestAborted) : null;
        if (caller == null) throw CairnError.TokenEnded();
        if (right != null && !caller.May(right.Right)) throw CairnError.RightMissing(right.Right);
        Caller.Set(http, caller);
    }

    private static string? Bearer(HttpContext http)
    {
        const string scheme = "Bearer ";
        string header = http.Request.Headers.Authorization.ToString();
        return header.StartsWith(scheme, StringComparison.OrdinalIgnoreCase) ? header[scheme.Length..].Trim() : null;
    }

    /// <summary>Refuses a client older than the host allows. No header, or one that doesn't read, is let through: scripts have none.</summary>
    private void CheckClient(HttpContext http)
    {
        string[] parts = http.Request.Headers[ClientHeader].ToString().Split('/', 2);
        if (parts.Length != 2 || !options.MinClientVersions.TryGetValue(parts[0], out string? oldest)) return;
        if (Version.TryParse(parts[1], out var version) && version < Version.Parse(oldest)) throw CairnError.ClientTooOld(oldest);
    }
}
