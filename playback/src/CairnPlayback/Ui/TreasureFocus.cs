using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace CairnPlayback;

/// <summary>
/// A chest's relic screen leaves the overlay's focus alone during a replay (0.32.2, docs/TREASURE-HANDS.md section 5).
/// With a controller or the keyboard the game puts the focus on the local player's relic as the chest opens
/// (<c>NTreasureRoom.OpenChest</c>) and as each later round starts (<c>NTreasureRoomRelicCollection.AnimateRelicAwards</c>),
/// both through <c>NodeUtil.TryGrabFocus</c>. In a replay those are the run's moves, not the viewer's: while a replay
/// holds the run and the overlay has the focus, a grab for a control inside the chest's room is not made. Everywhere
/// else (another room, the pause menu, the overlay without the focus) the game's grab goes on as before.
/// </summary>
[HarmonyPatch]
internal static class TreasureFocus
{
    [HarmonyPatch(typeof(NodeUtil), nameof(NodeUtil.TryGrabFocus)), HarmonyPrefix]
    private static bool Prefix(Control control)
    {
        if (!TreasureHands.Watching || control == null || !GodotObject.IsInstanceValid(control) || !ReplayOverlay.HasFocus()) return true;
        for (Node? n = control; n != null; n = n.GetParent())
            if (n is NTreasureRoom)
            {
                ModEntry.Log($"The chest's focus grab for {control.Name} left out: the overlay has the focus.");
                return false;
            }
        return true;
    }
}
