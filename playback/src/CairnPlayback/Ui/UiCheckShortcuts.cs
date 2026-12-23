using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Nodes.CommonUi;

namespace CairnPlayback;

/// <summary>
/// <c>shortcut:INPUT[+INPUT…]:taken|passed[:hold][:typing]</c> (0.54.0, docs/SHORTCUTS.md): a shortcut pressed and let go through the
/// game's input. INPUT is a key (<c>Left</c>, <c>Space</c>; <c>ctrl-Left</c> with Ctrl held) or a controller's <c>r_stick_left</c>,
/// <c>l_stick_press</c> … as the game names them after <c>controller_</c>. <c>taken</c>: nothing of the game's saw the press or
/// the let-go, the input is the mouse or keys as before and the focus stayed; <c>passed</c>: the game saw both. <c>hold</c>: the key is held for
/// ten repeats, which must count once. <c>typing</c>: a text field has the focus meanwhile. Several inputs are pressed a frame apart
/// while the first one's step still runs. Then the replay is waited for, unless it plays.
/// </summary>
internal static partial class UiCheck
{
    /// <summary>The inputs the game's own handlers got since the last press, by the handler.</summary>
    private static readonly List<string> _gameSaw = new();
    private static bool _watchingInput;

    private static void WatchInput()
    {
        if (_watchingInput) return;
        _watchingInput = true;
        var harmony = new Harmony(ModEntry.HarmonyId + ".uicheck");
        var saw = new HarmonyMethod(AccessTools.Method(typeof(UiCheck), nameof(GameSaw)));
        harmony.Patch(AccessTools.Method(typeof(NControllerManager), nameof(NControllerManager._Input)), postfix: saw);
        harmony.Patch(AccessTools.Method(typeof(NInputManager), nameof(NInputManager._UnhandledKeyInput)), postfix: saw);
        harmony.Patch(AccessTools.Method(typeof(NInputManager), nameof(NInputManager._UnhandledInput)), postfix: saw);
        harmony.Patch(AccessTools.Method(typeof(NHotkeyManager), nameof(NHotkeyManager._UnhandledInput)), postfix: saw);
    }

    private static void GameSaw(Node __instance, InputEvent inputEvent, bool __runOriginal)
    {
        if (!__runOriginal) return;
        if (inputEvent is InputEventKey k) _gameSaw.Add($"{__instance.Name} {k.Keycode} {(k.Pressed ? "pressed" : "let go")}");
        else if (inputEvent is InputEventAction a) _gameSaw.Add($"{__instance.Name} {a.Action} {(a.Pressed ? "pressed" : "let go")}");
    }

    private static async Task<string?> ShortcutAsync(string arg)
    {
        var parts = arg.Split(':');
        bool taken = parts.Contains("taken"), hold = parts.Contains("hold"), typing = parts.Contains("typing");
        if (!taken && !parts.Contains("passed")) return "taken or passed?";
        WatchInput();
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        LineEdit? field = null;
        if (typing) { field = new LineEdit { Name = "CairnCheckField" }; root.AddChild(field); field.GrabFocus(); await Frames(2); }
        var type = NControllerManager.Instance?.InputType;
        var owner = root.GuiGetFocusOwner();
        int? decision = ReplaySession.Current?.Controller?.CurrentDecision;
        _gameSaw.Clear();
        foreach (string input in parts[0].Split('+'))
        {
            string name = input.StartsWith("ctrl-", StringComparison.Ordinal) ? input[5..] : input;
            Func<bool, bool, InputEvent> make;
            if (name.Contains('_')) make = (pressed, _) => new InputEventAction { Action = "controller_" + name, Pressed = pressed };
            else if (Enum.TryParse<Key>(name, out var key)) make = (pressed, echo) => new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed, Echo = echo, CtrlPressed = name != input };
            else return $"no key '{name}'";
            Input.ParseInputEvent(make(true, false));
            await Frames(1);
            for (int i = 0; hold && i < 10; i++) { Input.ParseInputEvent(make(true, true)); await Frames(2); }
            Input.ParseInputEvent(make(false, false));
            await Frames(1);
        }
        await Frames(2);
        string saw = string.Join(", ", _gameSaw);
        Write($"  the game saw: {(saw.Length == 0 ? "nothing" : saw)}; {type} > {NControllerManager.Instance?.InputType}");
        var ownerNow = root.GuiGetFocusOwner();
        if (field != null) { root.RemoveChild(field); field.QueueFree(); }
        if (taken && saw.Length > 0) return "the game saw a shortcut";
        if (taken && NControllerManager.Instance?.InputType != type) return "the input type changed";
        if (taken && ReplayOverlay.PanelShown && ownerNow != null && ownerNow != owner) // a Back drops it for a moment return $"the focus went from {owner?.Name} to {ownerNow?.Name}";
        if (!taken && !(saw.Contains("pressed") && saw.Contains("let go"))) return "the game did not see the press and the let-go";
        if (!taken && ReplaySession.Current?.Controller?.CurrentDecision != decision) return "the replay moved";
        return ReplaySession.Current is { TakenOver: false, Playing: false } ? await SettledAsync() : null;
    }

    /// <summary>What gets an input before the shortcuts do: Godot asks the last node of the tree first.</summary>
    private static string? InputOrder()
    {
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        var all = All(root).ToList();
        int mine = all.FindIndex(n => n is NControllerManager);
        var before = all.Skip(mine + 1).Where(n => n.IsProcessingInput() && n.CanProcess()).ToList();
        Write($"  input before the shortcuts: {(before.Count == 0 ? "nothing" : string.Join(", ", before.Select(n => n.GetType().Name).Distinct()))}; a raw arrow is ui_up: {InputMap.EventIsAction(new InputEventKey { Keycode = Key.Up, PhysicalKeycode = Key.Up, Pressed = true }, "ui_up")}, raw Space ui_accept: {InputMap.EventIsAction(new InputEventKey { Keycode = Key.Space, PhysicalKeycode = Key.Space, Pressed = true }, "ui_accept")}");
        return null;
    }

    /// <summary>A button of the game's pause menu pressed (<c>pausepress:NAME</c>), the menu opened first.</summary>
    private static async Task<string?> PausePressAsync(string name)
    {
        if (await OpenPauseMenuAsync() is not { } buttons) return "no pause menu";
        if (buttons.GetNodeOrNull<MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl>(name) is not { Visible: true } button) return $"no {name} in the pause menu";
        button.ForceClick();
        await WaitAsync(() => FindAny<MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu.NPauseMenu>() == null, 10);
        await Frames(5);
        return null;
    }
}
