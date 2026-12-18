using Cairn.Mods;

namespace CairnPlayback;

/// <summary>The game versions this build is for and the one running.</summary>
internal static partial class GameBuild
{
    /// <summary>The game versions this build is for, for example "v0.114 and v0.115".</summary>
    public static string Target { get; } = GameGate.Names(GameGate.BuiltFor);

    /// <summary>The running game's version (for example "v0.114.0"), or null.</summary>
    public static string? RunningVersion => GameGate.RunningVersion;

    /// <summary>The game is between rooms (map travel, a room loading).</summary>
    public static bool IsChangingRooms => MegaCrit.Sts2.Core.Runs.RunManager.Instance.IsChangingRooms;
}
