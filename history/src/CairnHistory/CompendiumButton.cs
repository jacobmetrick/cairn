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
            // With no finished run there may still be tapes.
            if (SaveManager.Instance.GetRunHistoryCount() == 0 && PlaybackDoor.Look() != PlaybackDoor.State.Ready || __instance.GetParent() is not NSubmenuStack stack) return true;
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
