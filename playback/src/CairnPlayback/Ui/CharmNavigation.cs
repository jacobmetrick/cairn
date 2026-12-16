using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;

namespace CairnPlayback;

/// <summary>
/// The tape charm in the top bar's row of controls that the arrows or a controller's stick move along (0.35.6, the
/// user's ask): the game's top-panel button (a controller's X, W on the keyboard) leads to the potions, and its row (the
/// portrait, HP, gold, the potions, the room, floor and boss icons) is a ring each of whose links <c>NTopBar.UpdateNavigation</c>
/// sets from <c>GetAllNavigableElements</c>; the relics' way up takes the nearest of the same list. With the charm in that
/// list, last, every redoing of the links by the game keeps it in.
/// </summary>
[HarmonyPatch(typeof(NTopBar), nameof(NTopBar.GetAllNavigableElements))]
internal static class CharmNavigation
{
    [HarmonyPostfix]
    private static void Postfix(NTopBar __instance, List<Control> __result)
    {
        if (ReplayOverlay.Charm is { } charm && charm.IsVisibleInTree() && __instance.IsAncestorOf(charm)) __result.Add(charm);
    }

    /// <summary>The links made again now: the charm was put in or taken out.</summary>
    public static void Relink()
    {
        try
        {
            if (NRun.Instance?.GlobalUi?.TopBar is { } bar && GodotObject.IsInstanceValid(bar) && bar.IsInsideTree() && !bar.IsQueuedForDeletion()) bar.UpdateNavigation();
        }
        catch (Exception ex) { ModEntry.LogError("overlay: the top bar's links: " + ex.Message); }
    }
}
