using Cairn.Mods;
using HarmonyLib;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;

namespace CairnPlayback;

/// <summary>The player's own map vote, refused while a replay holds the run.</summary>
[HarmonyPatch(typeof(MapSelectionSynchronizer), nameof(MapSelectionSynchronizer.OnLocalPlayerVotedFor))]
[GameNeeds(nameof(GameHas.MapVoteCall))]
internal static class ReplayInputGuardMapVote
{
    [HarmonyPrefix]
    public static bool BeforeMapVote() => !ReplayInputGuard.Refuse("choose a room on the map", "guard.map", replayUsesThisPath: true);
}

/// <summary>The same where the map screen queues the vote itself: before it shows it (the replay never votes this way).</summary>
[HarmonyPatch(typeof(NMapScreen), nameof(NMapScreen.OnMapPointSelectedLocally))]
[GameLacks(nameof(GameHas.MapVoteCall))]
internal static class ReplayInputGuardMapPoint
{
    [HarmonyPrefix]
    public static bool BeforeMapVote() => !ReplayInputGuard.Refuse("choose a room on the map", "guard.map", replayUsesThisPath: true);
}
