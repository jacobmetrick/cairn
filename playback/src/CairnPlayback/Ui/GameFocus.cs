using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;

namespace CairnPlayback;

/// <summary>
/// The overlay keeps a controller's or the keyboard's focus while the replay drives the game (docs/FOCUS.md; 0.32.2 did
/// this for the treasure room alone). With directional input the game puts the focus on its own controls as a screen
/// opens, a turn starts, a card leaves the hand and so on, always through <c>NodeUtil.TryGrabFocus</c>. In a replay
/// those are the run's moves, not the viewer's: while the overlay holds the focus such a grab is not made. Some of the
/// game's screens drop the focus instead (<c>GuiReleaseFocus</c>), and the panel drops it itself when it changes places
/// in the tree (a Back's cover); the overlay then takes it back on the next frame (<see cref="Frame"/>).
/// <para>
/// Only while a replay session holds the run: not at the tape's end, after Take over or after Stop, and not while the
/// overlay does not hold the focus. The viewer's own way to the game stays: a game key of theirs (the map, the potions,
/// the deck), and anything in the game's capstone screens (the pause menu) or its popups, takes the focus as always, and
/// the overlay no longer holds it; its key gives it back.
/// </para>
/// </summary>
[HarmonyPatch]
internal static class GameFocus
{
    /// <summary>How long after a game key of the player's a grab is theirs: the game acts on the key in a deferred call,
    /// and a screen it opens asks for the focus in another.</summary>
    private const ulong PlayerKeyFrames = 10;

    private static ulong? _playerKeyAt;

    /// <summary>The overlay had the focus and nothing of the player's took it: kept over a moment without any focus.</summary>
    private static bool _held;

    private static bool Guarding => TreasureHands.Watching && ReplaySession.Current?.Controller?.AtEnd != true;

    private static bool Directional => NControllerManager.Instance is { } m && GodotObject.IsInstanceValid(m) && m.IsUsingDirectionalNavigation;

    [HarmonyPatch(typeof(NodeUtil), nameof(NodeUtil.TryGrabFocus)), HarmonyPrefix]
    private static bool Prefix(Control control)
    {
        if (!Directional || !Guarding || control == null || !GodotObject.IsInstanceValid(control)) return true;
        if (!_held && !ReplayOverlay.HasFocus()) return true;
        if (PlayersOwn(control)) { _held = false; return true; }
        ModEntry.Log($"The game's focus grab for {control.Name} ({control.GetType().Name}) left out: the overlay has the focus.");
        return false;
    }

    private static bool PlayersOwn(Control control)
    {
        if (_playerKeyAt is { } at && Engine.GetProcessFrames() - at <= PlayerKeyFrames) return true;
        for (Node? n = control; n != null; n = n.GetParent())
            if (n is NCapstoneContainer or NModalContainer) return true;
        return false;
    }

    /// <summary>A game key of the player's was just pressed or let go, and the game acts on it.</summary>
    internal static void PlayerKey() => _playerKeyAt = Engine.GetProcessFrames();

    /// <summary>The overlay lets go of the focus on purpose (hidden, the mouse is the input, under the pause menu).</summary>
    internal static void LetGo() => _held = false;

    /// <summary>Once a frame, the panel in its place: notes whether the overlay holds the focus, and takes it back when it
    /// was dropped. A focus the player moved to another control stays there.</summary>
    internal static void Frame(FocusKeeper keeper, bool canHold)
    {
        if (!Directional || !canHold) { _held = false; return; }
        if (keeper.Note()) { _held = true; return; }
        if (!_held) return;
        if (keeper.AnyFocus) { _held = false; return; }
        if (Guarding) keeper.Restore();
    }
}

/// <summary>
/// The player's own game keys (<see cref="GameFocus.PlayerKey"/>): the game's hotkey manager runs a key's action. Not the
/// confirm: pressing the overlay's focused button with it also reaches the game as the key is let go, where the chest,
/// the merchant and others are bound to it.
/// </summary>
[HarmonyPatch]
internal static class GameFocusPlayerKeys
{
    private static bool _confirm;

    [HarmonyPatch(typeof(NHotkeyManager), nameof(NHotkeyManager._UnhandledInput)), HarmonyPrefix]
    private static void BeforeInput(InputEvent inputEvent) =>
        _confirm = inputEvent.IsAction(MegaInput.select) || inputEvent.IsAction("ui_accept");

    [HarmonyPatch(typeof(NHotkeyManager), "Dispatch"), HarmonyPrefix]
    private static void BeforeDispatch(Action? action)
    {
        if (action != null && !_confirm) GameFocus.PlayerKey();
    }
}
