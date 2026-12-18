using Cairn.Mods;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Nodes.CommonUi;

namespace CairnPlayback;

/// <summary>
/// The player's own game keys (<see cref="GameFocus.PlayerKey"/>): the game's hotkey manager runs a key's action. Not the
/// confirm: pressing the overlay's focused button with it also reaches the game as the key is let go, where the chest,
/// the merchant and others are bound to it.
/// </summary>
[HarmonyPatch]
[GameNeeds(nameof(GameHas.HotkeyDispatch))]
internal static class GameFocusPlayerKeys
{
    private static bool _confirm;

    internal static bool IsConfirm(InputEvent e) => e.IsAction(MegaInput.select) || e.IsAction("ui_accept");

    [HarmonyPatch(typeof(NHotkeyManager), nameof(NHotkeyManager._UnhandledInput)), HarmonyPrefix]
    private static void BeforeInput(InputEvent inputEvent) => _confirm = IsConfirm(inputEvent);

    [HarmonyPatch(typeof(NHotkeyManager), "Dispatch"), HarmonyPrefix]
    private static void BeforeDispatch(Action? action)
    {
        if (action != null && !_confirm) GameFocus.PlayerKey();
    }
}

/// <summary>The same where the manager runs the actions inside its input handler: it marks the input handled only when it ran one.</summary>
[HarmonyPatch(typeof(NHotkeyManager), nameof(NHotkeyManager._UnhandledInput))]
[GameLacks(nameof(GameHas.HotkeyDispatch))]
internal static class GameFocusHandledKeys
{
    private static void Postfix(NHotkeyManager __instance, InputEvent inputEvent)
    {
        if (__instance.GetViewport()?.IsInputHandled() == true && !GameFocusPlayerKeys.IsConfirm(inputEvent)) GameFocus.PlayerKey();
    }
}
