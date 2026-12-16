using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Debug;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.Potions;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;

namespace CairnPlayback;

/// <summary>
/// While the overlay is shown it has a controller's or the keyboard's focus, until its key (F8) dismisses it
/// (docs/FOCUS.md; the user's rule of 2026-12-14). With directional input the game puts the focus on its own controls as a
/// screen opens, a turn starts, a card leaves the hand and so on, always through <c>NodeUtil.TryGrabFocus</c>. In a replay
/// those are the run's moves, not the viewer's: such a grab is not made, and a focus that got away (dropped by a deck
/// screen's preview or the overlay's own move in the tree, or the first arrow key after the mouse) comes back on the next
/// frame (<see cref="Frame"/>).
/// <para>
/// The viewer's own way to the game borrows the focus: the potions, relics and the map by the game's key, the deck, the
/// pause menu, a popup or an inspected card. The overlay takes it back when that closes or the viewer leaves it.
/// </para>
/// <para>
/// Only while a replay session holds the run: not while Take over is armed or done, at the tape's end, or after Stop.
/// </para>
/// </summary>
[HarmonyPatch]
internal static class GameFocus
{
    /// <summary>Who of the game's has the focus on loan: no one; the top bar (potions, relics, the players); the map the
    /// viewer opened; a screen over the run (deck, pause menu, popup, inspected card).</summary>
    private enum Loan { None, Bar, Map, Screen }

    /// <summary>How long after a game key of the player's a grab is theirs: the game acts on the key in a deferred call,
    /// and a screen it opens asks for the focus in another.</summary>
    private const ulong PlayerKeyFrames = 10;

    /// <summary>Frames the borrower must be without the focus before it is over: a screen changing can drop it for one.</summary>
    private const int AwayFrames = 2;

    private static ulong? _playerKeyAt;
    private static bool _shown;
    private static Loan _loan;
    private static bool _popup;
    private static int _away;

    private static bool Guarding => TreasureHands.Watching && ReplaySession.Current is { TakeOverPending: false } s && s.Controller?.AtEnd != true;

    private static bool Directional => NControllerManager.Instance is { } m && GodotObject.IsInstanceValid(m) && m.IsUsingDirectionalNavigation;

    private static bool PlayerKeyNow => _playerKeyAt is { } at && Engine.GetProcessFrames() - at <= PlayerKeyFrames;

    [HarmonyPatch(typeof(NodeUtil), nameof(NodeUtil.TryGrabFocus)), HarmonyPrefix]
    private static bool Prefix(Control control)
    {
        if (!_shown || !Directional || !Guarding || control == null || !GodotObject.IsInstanceValid(control)) return true;
        if (ScreenOpen()) { _loan = Loan.Screen; return true; }
        if (Targeting()) return true;
        var place = PlaceOf(control);
        if (place != Loan.None && (PlayerKeyNow || _loan == place)) { _loan = place; _away = 0; return true; }
        // The viewer's key leads back from the potions or the map to the game's screen: back to the overlay.
        if (PlayerKeyNow) _loan = Loan.None;
        ModEntry.Log($"The game's focus grab for {control.Name} ({control.GetType().Name}) left out: the overlay keeps the focus.");
        return false;
    }

    /// <summary>A screen over the run is open, with the focus its own: the capstone screens (deck, pause menu, settings), a
    /// popup, the feedback screen, an inspected card or relic, the console.</summary>
    private static bool ScreenOpen()
    {
        static bool Up(CanvasItem? c) => c != null && GodotObject.IsInstanceValid(c) && c.IsInsideTree() && c.IsVisibleInTree();
        if (NCapstoneContainer.Instance is { } cap && GodotObject.IsInstanceValid(cap) && cap.InUse) return true;
        if (NModalContainer.Instance is { } modal && GodotObject.IsInstanceValid(modal) && modal.OpenModal != null) return true;
        return NGame.Instance is { } g && (Up(g.FeedbackScreen) || Up(g.InspectCardScreen) || Up(g.InspectRelicScreen)) || NDevConsole.IsConsoleVisible;
    }

    /// <summary>The viewer picks a target (a potion's, after Use): the game moves the focus among the targets. Not the
    /// replay's own targeting (a co-op Mend; 0.40.5): nothing there is the viewer's to pick.</summary>
    private static bool Targeting() =>
        NRun.Instance?.GlobalUi?.TargetManager is { } t && GodotObject.IsInstanceValid(t) && t.IsInSelection && !PlayerTarget.IsReplays;

    private static Loan PlaceOf(Control control)
    {
        if (control.Name == "ActiveScreenProxy") return Loan.None; // the top bar's way down to the screen
        for (Node? n = control; n != null; n = n.GetParent())
        {
            if (n is NTopBar or NRelicInventory or NMultiplayerPlayerStateContainer) return Loan.Bar;
            if (n is NMapScreen map) return map.IsOpen ? Loan.Map : Loan.None;
        }
        return Loan.None;
    }

    /// <summary>A game key of the player's was just pressed or let go, and the game acts on it.</summary>
    internal static void PlayerKey() => _playerKeyAt = Engine.GetProcessFrames();

    /// <summary>The overlay is dismissed or gone: the focus is the game's.</summary>
    internal static void LetGo() { _shown = false; _loan = Loan.None; }

    /// <summary>Once a frame, the panel in its place: keeps the focus on a shown panel, or with its borrower until that is
    /// done.</summary>
    internal static void Frame(FocusKeeper keeper, bool shown)
    {
        _shown = shown;
        bool own = keeper.Note();
        if (!shown || own || !Directional || !Guarding) { _loan = Loan.None; _popup = false; _away = 0; return; }
        if (ScreenOpen()) { _loan = Loan.Screen; _away = 0; return; }
        var owner = keeper.Owner;
        if (owner is LineEdit or TextEdit) return; // typing somewhere (a mod's field): never taken
        if (_loan is Loan.Bar or Loan.Map && Borrowing(owner)) { _away = 0; return; }
        if (_loan != Loan.None && ++_away < AwayFrames) return;
        _loan = Loan.None;
        _popup = false;
        keeper.Restore();
    }

    /// <summary>The borrower still has the focus. The potion popup's end ends the loan, though the game then goes back to the
    /// potion.</summary>
    private static bool Borrowing(Control? owner)
    {
        if (Targeting()) return true;
        if (owner == null || PlaceOf(owner) != _loan) return false;
        bool popup = false;
        for (Node? n = owner; n != null && !popup; n = n.GetParent()) popup = n is NPotionPopup;
        if (_popup && !popup) _away = AwayFrames; // over now, no frames of grace
        bool closed = _popup && !popup;
        _popup = popup;
        return !closed;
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
