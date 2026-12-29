namespace Cairn.Server.Protocol;

/// <summary>What must hold before any call runs, whichever way it comes in.</summary>
public sealed class CallRules(CairnOptions options)
{
    public const string ClientHeader = "Cairn-Client";

    /// <summary>Refuses a client older than the host allows. No header, or one that doesn't read, is let through: scripts have none.</summary>
    public void CheckClient(HttpContext http)
    {
        string[] parts = http.Request.Headers[ClientHeader].ToString().Split('/', 2);
        if (parts.Length != 2 || !options.MinClientVersions.TryGetValue(parts[0], out string? oldest)) return;
        if (Version.TryParse(parts[1], out var version) && version < Version.Parse(oldest)) throw CairnError.ClientTooOld(oldest);
    }
}
