using Cairn.Mods;

namespace CairnPlayback;

/// <summary>The game build this copy was compiled for (build.ps1 sets it from the game copy) and the one running.</summary>
internal static partial class GameBuild
{
    /// <summary>major.minor of the build this copy was compiled against, for example "0.114".</summary>
    public static string Target { get; } = GameGate.BuiltFor ?? "unknown";

    /// <summary>The running game's version (for example "v0.114.0"), or null.</summary>
    public static string? RunningVersion => GameGate.RunningVersion;

    /// <summary>The game is between rooms (map travel, a room loading).</summary>
    public static bool IsChangingRooms => MegaCrit.Sts2.Core.Runs.RunManager.Instance.IsChangingRooms;
}
