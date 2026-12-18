using System.Reflection;
using Cairn.Mods;
using HarmonyLib;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic;

namespace CairnPlayback;

/// <summary>The rounds of relic picks a chest can have (a Blitz chest has two).</summary>
[GameNeeds(nameof(GameHas.TreasureRounds))]
internal static class TreasureRounds
{
    private static readonly FieldInfo? CurrentRound = typeof(TreasureRoomRelicSynchronizer).GetField("_currentRound", BindingFlags.Instance | BindingFlags.NonPublic);

    public static int Current(TreasureRoomRelicSynchronizer treasure) => CurrentRound?.GetValue(treasure) as int? ?? 0;
}

/// <summary>The hands as a new round starts: away, as <see cref="TreasureHands"/> keeps them in a replay.</summary>
[HarmonyPatch(typeof(NHandImageCollection), "AfterNewRelicPickingRoundStarted")]
[GameNeeds(nameof(GameHas.TreasureRounds))]
internal static class TreasureHandsNewRound
{
    private static void Postfix(NHandImageCollection __instance)
    {
        if (TreasureHands.Watching) TreasureHands.SendAway(__instance);
    }
}
