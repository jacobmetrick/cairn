using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;

namespace CairnPlayback;

/// <summary>The main menu is ready: a replay that ended is closed, and the UI check starts from here (the unattended
/// check too, <see cref="CheckRun"/>). The way into a replay is the compendium's Run History (<see cref="RunHistoryTapes"/>).</summary>
[HarmonyPatch(typeof(NMainMenu), nameof(NMainMenu._Ready))]
internal static class MainMenuHook
{
    public static NMainMenu? Menu { get; private set; }

    [HarmonyPostfix]
    public static void Postfix(NMainMenu __instance)
    {
        Menu = __instance;
        bool replayed = ReplaySession.Current != null;
        // A taken-over run is the player's own: its end leads to the main menu, as any run's (0.31.3).
        bool takenOver = ReplaySession.Current?.TakenOver == true;
        if (takenOver) RunHistoryTapes.ForgetReturn();
        ReplaySession.OnMainMenu();
        if (replayed && !takenOver) RunHistoryTapes.ReturnAfterReplay(__instance);
        UiCheck.OnMainMenu(__instance);
    }
}
