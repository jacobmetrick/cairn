using Cairn.Mods;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Saves;

namespace CairnHistory;

/// <summary>
/// The way in: the compendium's own Run History button opens Cairn History instead. The game's page is still there for one run, from the run's details,
/// and opens as ever when there is no finished run to list or this screen can't be opened.
/// </summary>
[HarmonyPatch(typeof(NCompendiumSubmenu), "OpenRunHistory")]
internal static class CompendiumButton
{
    /// <returns>False: the game's page isn't opened.</returns>
    private static bool Prefix(NCompendiumSubmenu __instance)
    {
        try
        {
            if (SaveManager.Instance.GetRunHistoryCount() == 0 && !CompendiumWithoutRuns.HasOthers() || __instance.GetParent() is not NSubmenuStack stack) return true;
            HistoryScreen.OpenOn(stack);
            return false;
        }
        catch (Exception ex)
        {
            ModEntry.LogError($"The screen could not be opened, so the game's own opens: {ex}");
            return true;
        }
    }
}

/// <summary>The game hides the button until a run of the profile is finished on this computer. There may be runs of other computers before that, or tapes.</summary>
[HarmonyPatch(typeof(NCompendiumSubmenu), nameof(NCompendiumSubmenu.OnSubmenuOpened))]
internal static class CompendiumWithoutRuns
{
    private static void Postfix(NCompendiumSubmenu __instance)
    {
        try { if (__instance.GetNodeOrNull<Control>("%RunHistoryButton") is { Visible: false } button && HasOthers()) button.Visible = true; }
        catch (Exception ex) { ModEntry.LogError($"The compendium's button stays hidden: {ex.GetType().Name}"); }
    }

    internal static bool HasOthers() =>
        // Read already, most often.
        AllRuns.List.Count > 0 && AllRuns.Profile?.Folder == OpenProfile.Now(ModEntry.LogError)?.Folder
        || OpenProfile.Now(ModEntry.LogError) is { } profile && SyncWay.IsThere && SyncWay.Runs(profile.Folder) is { } runs && SyncedRun.Read(runs).Count > 0
        || PlaybackDoor.Look() == PlaybackDoor.State.Ready && PlaybackDoor.Runs().Count > 0;
}
