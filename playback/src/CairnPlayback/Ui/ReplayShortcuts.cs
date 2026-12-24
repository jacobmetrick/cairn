using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;

namespace CairnPlayback;

/// <summary>
/// Shortcut mode (0.54.0, docs/SHORTCUTS.md): the arrow keys and Space, or a controller's right stick and left stick press, make the
/// overlay's Back, Step, turn and Play presses (<see cref="ReplayOverlay.Press"/>), with the overlay shown, hidden or never
/// shown. Off by default.
/// <para>
/// They are taken where the game first looks at an input to tell the mouse from the keys (<c>NControllerManager._Input</c>): with
/// the game's keyboard mode on, an arrow key would turn the mouse off right there. What is taken is marked handled, so nothing
/// after it sees it: no focus moves, the map does not scroll, Space does not peek. The let-go of a taken key is taken too, and
/// a key held down counts once.
/// </para>
/// <para>
/// The keys work only while the mouse is the input: in keyboard-only mode they are the game's (and the overlay's focus). The right
/// stick has no use in a run and the left stick's press only peeks, so those work whatever the input is. Not with a menu open or
/// a text field in use, and not once the run is the player's (Take over) or the replay is over: then all go to the game.
/// </para>
/// </summary>
[HarmonyPatch(typeof(NControllerManager), nameof(NControllerManager._Input))]
internal static class ReplayShortcuts
{
    private static readonly (Key Key, ReplayCommand Does)[] Keys =
    {
        (Key.Left, ReplayCommand.Back), (Key.Right, ReplayCommand.Step),
        (Key.Down, ReplayCommand.PreviousTurn), (Key.Up, ReplayCommand.NextTurn),
        (Key.Space, ReplayCommand.Play),
    };

    private static readonly (StringName Input, ReplayCommand Does)[] Pad =
    {
        (Controller.rStickLeft, ReplayCommand.Back), (Controller.rStickRight, ReplayCommand.Step),
        (Controller.rStickDown, ReplayCommand.PreviousTurn), (Controller.rStickUp, ReplayCommand.NextTurn),
        (Controller.lStickPress, ReplayCommand.Play),
    };

    /// <summary>What was taken as it was pressed and is not let go yet: its let-go is taken too, whatever happened since.</summary>
    private static readonly HashSet<string> Held = new(StringComparer.Ordinal);

    [HarmonyPrefix]
    private static bool Prefix(NControllerManager __instance, InputEvent inputEvent)
    {
        try
        {
            if (Held.Count == 0 && !Live) return true;
            if (!Take(inputEvent)) return true;
            __instance.GetViewport()?.SetInputAsHandled();
            return false;
        }
        catch (Exception ex) { ModEntry.LogError("shortcut: " + ex.Message); return true; }
    }

    /// <summary>The mode is on and a replay holds the run.</summary>
    private static bool Live => PlaybackConfig.Current.ShortcutMode && ReplaySession.Current is { Ended: false, TakenOver: false };

    private static bool Take(InputEvent e)
    {
        if (e is InputEventKey key)
        {
            foreach (var (k, does) in Keys)
                if (key.Keycode == k) return Take(k.ToString(), does, key.Pressed, key.Echo, keyboard: true, modified: key.CtrlPressed || key.AltPressed || key.ShiftPressed || key.MetaPressed);
            return false;
        }
        if (e is not (InputEventAction or InputEventJoypadButton)) return false; // the mouse, a stick's raw way
        foreach (var (input, does) in Pad)
        {
            bool pressed = e.IsActionPressed(input);
            if (pressed || e.IsActionReleased(input)) return Take(input.ToString(), does, pressed, echo: false, keyboard: false, modified: false);
        }
        return false;
    }

    private static bool Take(string name, ReplayCommand does, bool pressed, bool echo, bool keyboard, bool modified)
    {
        if (!pressed) return Held.Remove(name);
        if (echo && Held.Contains(name)) return true;
        // The game's now. A let-go that never came (the window left with the key down) must not take this press's.
        if (modified || !Live || !Free(keyboard)) { if (!echo) Held.Remove(name); return false; }
        if (echo) return true; // pressed before it was ours (in a menu that closed): neither the game's now nor a press
        Held.Add(name);
        bool done = ReplayOverlay.Press(does);
        ModEntry.Log($"shortcut: {name}, {does}{(done ? "" : " (not possible now)")}");
        return true;
    }

    /// <summary>Nothing else wants the key: the game's window in front, no menu or popup open, no text field in use, and for a
    /// key the mouse as the input.</summary>
    private static bool Free(bool keyboard)
    {
        if (DisplayServer.GetName() != "headless" && !NGame.IsGameFocusedWindow()) return false;
        if (keyboard && NControllerManager.Instance?.InputType != InputType.MouseAndKeyboard) return false;
        if (GameFocus.ScreenOpen()) return false;
        return ((SceneTree)Engine.GetMainLoop()).Root.GuiGetFocusOwner() is not (LineEdit or TextEdit);
    }
}
