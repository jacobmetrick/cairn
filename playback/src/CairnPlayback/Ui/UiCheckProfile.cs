using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Screens.ProfileScreen;
using MegaCrit.Sts2.Core.Saves;

namespace CairnPlayback;

/// <summary>What Cairn Sync's settings need: switching the game's profile, and a real click.</summary>
internal static partial class UiCheck
{
    /// <summary><c>click:NODE</c>: the mouse moved over the control, pressed and let go, through the game's input as a window's mouse is.</summary>
    private static async Task<string?> ClickAsync(string name)
    {
        if (Find<Control>(name) is not { } c) return $"no control {name}";
        bool forced = FocusKeeper.ForceFocus;
        FocusKeeper.ForceFocus = false;
        MegaCrit.Sts2.Core.Nodes.CommonUi.NControllerManager.Instance?.ForceMouseMode();
        Vector2 at = WindowPoint(c, c.Size * 0.5f);
        Mouse(new InputEventMouseMotion { Position = at, GlobalPosition = at });
        await Frames(3);
        foreach (bool down in new[] { true, false })
        {
            Mouse(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = at, GlobalPosition = at, ButtonMask = down ? MouseButtonMask.Left : 0 });
            await Frames(3);
        }
        FocusKeeper.ForceFocus = forced;
        return null;
    }

    /// <summary><c>profile:N</c>: the profile screen from the main menu, and what its button N does when it is let go.</summary>
    private static async Task<string?> SwitchProfileAsync(string arg)
    {
        if (!int.TryParse(arg, out int wanted)) return $"no profile {arg}";
        if (MainMenuHook.Menu is not { } before || !GodotObject.IsInstanceValid(before)) return "no main menu";
        var screen = before.SubmenuStack.PushSubmenuType<NProfileScreen>();
        await Frames(3);
        var id = AccessTools.Field(typeof(NProfileButton), "_profileId");
        var button = All(screen).OfType<NProfileButton>().FirstOrDefault(b => (int)id.GetValue(b)! == wanted);
        if (button == null) return $"no button for profile {arg}";
        AccessTools.Method(typeof(NProfileButton), "SwitchToThisProfile").Invoke(button, null);
        if (!await WaitAsync(() => MainMenuHook.Menu is { } now && now != before && GodotObject.IsInstanceValid(now) && now.IsInsideTree(), 30)) return "the main menu did not come back";
        await Frames(30);
        Write($"  profile {SaveManager.Instance.CurrentProfileId}");
        return SaveManager.Instance.CurrentProfileId == wanted ? null : $"profile {SaveManager.Instance.CurrentProfileId} is open, not {arg}";
    }
}
