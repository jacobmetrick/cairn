using System.Reflection;

namespace CairnPlayback;

/// <summary>The game build this copy was compiled for (build.ps1 sets it from the game copy) and the one running.</summary>
internal static partial class GameBuild
{
    /// <summary>major.minor of the build this copy was compiled against, for example "0.114".</summary>
    public static string Target { get; } =
        typeof(GameBuild).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "Sts2GameTarget")?.Value ?? "unknown";

    /// <summary>The running game's version (for example "v0.114.0"), or null.</summary>
    public static string? RunningVersion
    {
        get
        {
            try { return MegaCrit.Sts2.Core.Debug.ReleaseInfoManager.Instance?.ReleaseInfo?.Version; }
            catch { return null; }
        }
    }

    /// <summary>True when <paramref name="running"/> is the compiled major.minor: another build's methods may differ.</summary>
    public static bool Matches(string? running)
    {
        if (string.IsNullOrEmpty(running)) return false;
        string v = running.TrimStart('v', 'V');
        return v == Target || v.StartsWith(Target + ".", StringComparison.Ordinal);
    }

    /// <summary>The game is between rooms (map travel, a room loading).</summary>
    public static bool IsChangingRooms => MegaCrit.Sts2.Core.Runs.RunManager.Instance.IsChangingRooms;
}
