using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Runs;

namespace CairnRecorder;

// Decision timing (format spec 5.13), ported from cairn-old-spgn's E12 hooks. Each only tells the session's clock
// what happened; nothing here changes the game. Overlay screens opening and closing are in Mods/ModChoices.cs
// (OverlayPatches), which already patches the overlay stack.

/// <summary>
/// The local player asked for an action: a card play, a potion, the end of the turn, a map move or a relic pick. On a
/// co-op client the action reaches the local queue only after the host's echo, so this is the input moment.
/// </summary>
[HarmonyPatch(typeof(ActionQueueSynchronizer), nameof(ActionQueueSynchronizer.RequestEnqueue))]
internal static class ActionRequestPatch
{
    private static void Prefix(GameAction action)
    {
        if (action != null) RecordingSession.Current?.OnActionRequested(action);
    }
}

/// <summary>An action paused for its owner's choice: when it is the local player's, the game now waits on them.</summary>
[HarmonyPatch(typeof(ActionQueueSet), nameof(ActionQueueSet.PauseActionForPlayerChoice))]
internal static class ChoiceOfferedPatch
{
    private static void Postfix(GameAction action)
    {
        if (action != null) RecordingSession.Current?.OnChoiceOffered(action.OwnerId);
    }
}

/// <summary>The game's pause flag (the pause menu). The game's own run timer leaves the same time out in single player.</summary>
[HarmonyPatch(typeof(RunManager), nameof(RunManager.IsPaused), MethodType.Setter)]
internal static class PausedPatch
{
    private static void Postfix(bool value) => RecordingSession.Current?.OnPausedChanged(value);
}

/// <summary>
/// The map opened for the next move. Opened from the top bar, it is the player looking at the map, not the game offering
/// the move, so it is not a ready moment.
/// </summary>
[HarmonyPatch(typeof(NMapScreen), nameof(NMapScreen.Open))]
internal static class MapOpenedPatch
{
    private static void Postfix(bool isOpenedFromTopBar)
    {
        if (!isOpenedFromTopBar) RecordingSession.Current?.MarkReady();
    }
}

/// <summary>
/// Tells the recording session when the game window gains or loses focus (spec 5.13: time with the window unfocused
/// is not counted as thinking). Listens to the root window's own focus signals, which Godot raises from the operating
/// system's focus events. A headless game has no window focus events, so nothing is reported there.
/// </summary>
internal static class FocusWatch
{
    private static Window? _root;
    private static Action<bool>? _listener;
    private static readonly Action FocusIn = () => _listener?.Invoke(true);
    private static readonly Action FocusOut = () => _listener?.Invoke(false);

    public static void Start(Action<bool> listener)
    {
        try
        {
            Stop(null);
            if (Engine.GetMainLoop() is not SceneTree tree || tree.Root is not { } root) return;
            _listener = listener;
            _root = root;
            root.FocusEntered += FocusIn;
            root.FocusExited += FocusOut;
        }
        catch (Exception ex)
        {
            ModEntry.LogError($"Could not watch the window focus (unfocused time is counted as play time): {ex.Message}");
        }
    }

    /// <summary>Stops reporting; with a listener given, only if it is still the one listening.</summary>
    public static void Stop(Action<bool>? listener)
    {
        if (listener != null && !ReferenceEquals(listener, _listener)) return;
        _listener = null;
        var root = _root;
        _root = null;
        if (root == null) return;
        try
        {
            if (GodotObject.IsInstanceValid(root))
            {
                root.FocusEntered -= FocusIn;
                root.FocusExited -= FocusOut;
            }
        }
        catch { /* the window is going away */ }
    }
}
