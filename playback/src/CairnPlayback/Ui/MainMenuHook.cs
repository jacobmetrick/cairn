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
        ReplaySession.OnMainMenu();
        UiCheck.OnMainMenu(__instance);
    }
}
