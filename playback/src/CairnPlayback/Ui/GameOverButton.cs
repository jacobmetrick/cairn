using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen;

namespace CairnPlayback;

/// <summary>
/// The game-over screen's last button after a replay (0.31.3, the user's look at UI-MANUAL-TESTS N6): it leads back to
/// the run in Run History (<see cref="RunHistoryTapes.ReturnAfterReplay"/>), so it says so, with the game's own name for
/// that screen (the compendium's Run History button, <c>main_menu_ui</c> <c>RUN_HISTORY.title</c>). A taken-over run is the
/// player's own: its button stays the game's Main Menu and leads there (<see cref="MainMenuHook"/>).
/// </summary>
[HarmonyPatch(typeof(NReturnToMainMenuButton))]
internal static class GameOverButton
{
    /// <summary>The way out of the game-over screen goes back to Run History.</summary>
    internal static bool LeadsToRunHistory => ReplaySession.Current is { TakenOver: false } && RunHistoryTapes.WillReturn;

    [HarmonyPostfix, HarmonyPatch(nameof(NReturnToMainMenuButton._Ready))]
    private static void AfterReady(NReturnToMainMenuButton __instance) => Relabel(__instance);

    [HarmonyPostfix, HarmonyPatch(nameof(NReturnToMainMenuButton.SetLabelForUnlock))]
    private static void AfterUnlockLabel(NReturnToMainMenuButton __instance) => Relabel(__instance);

    private static void Relabel(NReturnToMainMenuButton button)
    {
        try
        {
            if (!LeadsToRunHistory || button.GetNodeOrNull<MegaLabel>("Label") is not { } label) return;
            label.SetTextAutoSize(new LocString("main_menu_ui", "RUN_HISTORY.title").GetFormattedText());
        }
        catch (Exception ex) { ModEntry.LogError("Game over: the Run History label was not set (the game's stays): " + ex.Message); }
    }

    /// <summary>For the UI check: the button's label as shown, or null when there is none.</summary>
    internal static string? Label()
    {
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        return Find(root)?.GetNodeOrNull<MegaLabel>("Label")?.Text;
        static NReturnToMainMenuButton? Find(Node n)
        {
            if (n is NReturnToMainMenuButton b) return b;
            foreach (var c in n.GetChildren()) if (Find(c) is { } f) return f;
            return null;
        }
    }
}
