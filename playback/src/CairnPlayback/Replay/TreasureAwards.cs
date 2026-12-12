using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic;

namespace CairnPlayback;

/// <summary>
/// Tracks the treasure room's award animation (<c>NTreasureRoomRelicCollection.AnimateRelicAwards</c>). The relics of a
/// pick round are obtained at its end, and only then does the collection drop the awarded relics' holders and number
/// the rest for the next round (a Blitz chest has two rounds). A player cannot pick again before then, but a replay
/// can: a second round awarded while the first one's animation runs looks its relics up in the first round's
/// holders, hits one already taken away, and throws before it obtains anything (UKZK8EKNGQ67 floor 6 after a Back's
/// load: no Mango, HP 64 for 78 at #484). Treasure picks wait for <see cref="InProgress"/> to clear.
/// </summary>
[HarmonyPatch(typeof(NTreasureRoomRelicCollection), "AnimateRelicAwards")]
internal static class TreasureAwards
{
    private static readonly List<(NTreasureRoomRelicCollection Collection, Task Animation)> Running = new();

    /// <summary>True while an award animation of a collection still in the scene has not finished.</summary>
    public static bool InProgress
    {
        get
        {
            Running.RemoveAll(r => r.Animation.IsCompleted || !GodotObject.IsInstanceValid(r.Collection) || !r.Collection.IsInsideTree());
            return Running.Count > 0;
        }
    }

    private static void Postfix(NTreasureRoomRelicCollection __instance, Task __result)
    {
        if (__result is { IsCompleted: false }) Running.Add((__instance, __result));
    }
}
