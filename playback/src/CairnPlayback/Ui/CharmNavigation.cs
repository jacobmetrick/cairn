using System.Reflection;
using Cairn.Mods;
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
[GameNeeds(nameof(GameHas.TopBarList))]
internal static class CharmInTopBarList
{
    [HarmonyPostfix]
    private static void Postfix(NTopBar __instance, List<Control> __result)
    {
        if (CharmNavigation.CharmIn(__instance) is { } charm) __result.Add(charm);
    }
}

/// <summary>The same where the game links the row control by control, open at both ends: the charm goes on its right end.</summary>
[HarmonyPatch(typeof(NTopBar), "UpdateNavigation")]
[GameLacks(nameof(GameHas.TopBarList))]
internal static class CharmAtTopBarEnd
{
    [HarmonyPostfix]
    private static void Postfix(NTopBar __instance)
    {
        if (CharmNavigation.CharmIn(__instance) is not { } charm) return;
        var last = __instance.GetNodeOrNull<Control>("%Modifiers") is { Visible: true } modifiers ? modifiers.GetChildren().OfType<Control>().LastOrDefault() : null;
        last ??= __instance.BossIcon.IsVisible() ? __instance.BossIcon : __instance.FloorIcon;
        last.FocusNeighborRight = charm.GetPath();
        charm.FocusNeighborLeft = last.GetPath();
        charm.FocusNeighborRight = charm.FocusNeighborTop = charm.GetPath();
        charm.FocusNeighborBottom = NRun.Instance?.GlobalUi.RelicInventory.RelicNodes.FirstOrDefault()?.GetPath() ?? charm.GetPath();
    }
}

internal static class CharmNavigation
{
    /// <summary>By name: not every game lets others call it.</summary>
    private static readonly MethodInfo? UpdateNavigation = AccessTools.Method(typeof(NTopBar), "UpdateNavigation");

    internal static Control? CharmIn(NTopBar bar) =>
        ReplayOverlay.Charm is { } charm && charm.IsVisibleInTree() && bar.IsAncestorOf(charm) ? charm : null;

    /// <summary>What leads right to the charm ends at itself: a game that links the row open at both ends does not do that link again.</summary>
    public static void Unlink(Control charm)
    {
        if (NRun.Instance?.GlobalUi?.TopBar is not { } bar || !GodotObject.IsInstanceValid(bar) || !bar.IsAncestorOf(charm)) return;
        var to = charm.GetPath();
        foreach (var n in bar.FindChildren("*", nameof(Control), true, false))
            if (n is Control c && c != charm && c.FocusNeighborRight == to) c.FocusNeighborRight = c.GetPath();
    }

    /// <summary>The links made again now: the charm was put in or taken out.</summary>
    public static void Relink()
    {
        try
        {
            if (NRun.Instance?.GlobalUi?.TopBar is { } bar && GodotObject.IsInstanceValid(bar) && bar.IsInsideTree() && !bar.IsQueuedForDeletion()) UpdateNavigation?.Invoke(bar, null);
        }
        catch (Exception ex) { ModEntry.LogError("overlay: the top bar's links: " + (ex.InnerException ?? ex).Message); }
    }
}
