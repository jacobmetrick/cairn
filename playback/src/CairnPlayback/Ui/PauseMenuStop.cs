using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu;

namespace CairnPlayback;

/// <summary>
/// The game's pause menu during a replay (0.18.9, the user's ask). During a replay, Give Up and Save and Quit are hidden
/// and a Stop button, a copy of the menu's Settings button (its style), ends the replay as <see cref="ReplaySession.Quit"/>
/// does. Since 0.31.0 this is the one way out of a replay (the overlay has no Stop/Quit button), so Stop stays at a stuck
/// step and at the tape's end too (before, the game's own buttons came back there). After Take over
/// (docs/TAKE-OVER.md) the run is the player's and does not save: the game's own Give Up only, Save and Quit hidden and
/// no button of ours (0.31.0, the user's ask; a Quit stood in for Save and Quit before). The game's buttons are found by
/// their names in the menu's <c>%ButtonContainer</c>.
/// </summary>
internal static class PauseMenuStop
{
    public const string NodeName = "CairnStop";
    /// <summary>With "Start with the overlay hidden" on (0.54.0, docs/SHORTCUTS.md): the button that shows it, and under the
    /// buttons why the replay stopped (<see cref="ReplayLine.State"/>).</summary>
    public const string ShowName = "CairnShowOverlay", ReasonName = "CairnStopReason";

    /// <summary>Each frame of a replay: puts Stop in an open pause menu, or takes it out, as the replay holds the run or
    /// not; hides Save and Quit while a replay or a taken-over run is under way.</summary>
    public static void Follow(Action stop)
    {
        try
        {
            var cap = NCapstoneContainer.Instance;
            if (cap == null || !GodotObject.IsInstanceValid(cap) || !cap.InUse) return;
            var menu = Find<NPauseMenu>(cap);
            if (menu == null || menu.GetNodeOrNull<Control>("%ButtonContainer") is not { } buttons) return;
            var giveUp = buttons.GetNodeOrNull<Control>("GiveUp");
            var saveAndQuit = buttons.GetNodeOrNull<Control>("SaveAndQuit");
            var s = ReplaySession.Current;
            bool live = s is { Ended: false };
            bool taken = s is { TakenOver: true };
            bool wantStop = live && !taken;
            var mine = buttons.GetNodeOrNull<Control>(NodeName);
            if (mine != null && !wantStop)
            {
                buttons.RemoveChild(mine);
                mine.QueueFree();
                mine = null;
                if (giveUp != null) giveUp.Visible = true;
                if (saveAndQuit != null) saveAndQuit.Visible = true;
                LinkFocus(buttons);
                ModEntry.Log("pause menu: the game's own buttons back");
            }
            if (wantStop && mine == null)
            {
                if (!AddButton(buttons, NodeName, saveAndQuit ?? giveUp, "pause.stop", "pause.stop_tip", stop)) return;
                if (giveUp != null) giveUp.Visible = false;
                if (saveAndQuit != null) saveAndQuit.Visible = false;
                LinkFocus(buttons);
                ModEntry.Log("pause menu: Stop in place of Give Up and Save and Quit");
            }
            FollowNeverShown(buttons, wantStop && ReplayOverlay.NeverShown ? s : null);
            // Taken over: Give Up only (the game's own: the run ends abandoned and the Recorder closes the branch).
            if (taken && live && saveAndQuit is { Visible: true })
            {
                saveAndQuit.Visible = false;
                if (giveUp != null) giveUp.Visible = true;
                LinkFocus(buttons);
                ModEntry.Log("pause menu: Give Up only (a taken-over run does not save)");
            }
        }
        catch (Exception ex) { ModEntry.LogError("pause menu: " + ex.Message); }
    }

    /// <summary>A copy of the menu's Settings button (its style) after <paramref name="after"/>. False when the menu has none.</summary>
    private static bool AddButton(Control buttons, string name, Control? after, string text, string tip, Action pressed)
    {
        if (buttons.GetNodeOrNull<Control>("Settings") is not NButton settings || settings.Duplicate() is not NButton button) return false;
        button.Name = name;
        buttons.AddChild(button);
        buttons.MoveChild(button, (after ?? settings).GetIndex() + 1);
        if (button.GetNodeOrNull<Label>("Label") is { } label)
        {
            if (label is MegaLabel mega) mega.SetTextAutoSize(Texts.Get(text)); else label.Text = Texts.Get(text);
        }
        button.TooltipText = Texts.Get(tip, ReplayOverlay.ToggleKey);
        if (Cairn.Mods.TextsInGame.Theme() is { } theme) button.Theme = theme;
        button.Released += _ => pressed();
        return true;
    }

    /// <summary>Show overlay over Stop, and the reason under the buttons; both gone when <paramref name="s"/> is null.</summary>
    private static void FollowNeverShown(Control buttons, ReplaySession? s)
    {
        var show = buttons.GetNodeOrNull<Control>(ShowName);
        var reason = buttons.GetNodeOrNull<Label>(ReasonName);
        if (s == null)
        {
            if (show == null && reason == null) return;
            foreach (var mine in new[] { show, reason })
                if (mine != null) { buttons.RemoveChild(mine); mine.QueueFree(); }
            LinkFocus(buttons);
            return;
        }
        if (show == null && buttons.GetNodeOrNull<Control>(NodeName) is { } stop)
        {
            // Over Stop, after the button before it.
            if (!AddButton(buttons, ShowName, buttons.GetChild(stop.GetIndex() - 1) as Control, "pause.show_overlay", "pause.show_overlay_tip", () =>
                {
                    ReplayOverlay.Reveal();
                    buttons.GetNodeOrNull<NClickableControl>("Resume")?.ForceClick(); // the menu would cover it
                })) return;
            LinkFocus(buttons);
            ModEntry.Log("pause menu: Show overlay");
        }
        string text = ReplayLine.State(s, inMenu: true) ?? "";
        if (reason == null)
        {
            if (text.Length == 0) return;
            reason = UiKit.Label(20, UiKit.Text, width: 420);
            reason.Name = ReasonName;
            reason.HorizontalAlignment = HorizontalAlignment.Center;
            reason.MouseFilter = Control.MouseFilterEnum.Ignore;
            if (Cairn.Mods.TextsInGame.Theme() is { } theme) reason.Theme = theme;
            buttons.AddChild(reason);
        }
        if (reason.Text != text) reason.Text = text;
        reason.Visible = text.Length > 0;
    }

    /// <summary>Up and down through the visible buttons, round at the ends, as the menu links its own.</summary>
    private static void LinkFocus(Control buttons)
    {
        var shown = buttons.GetChildren().OfType<Control>().Where(c => c.Visible && c.FocusMode != Control.FocusModeEnum.None).ToList();
        for (int i = 0; i < shown.Count; i++)
        {
            var b = shown[i];
            b.FocusNeighborTop = b.GetPathTo(shown[(i - 1 + shown.Count) % shown.Count]);
            b.FocusNeighborBottom = b.GetPathTo(shown[(i + 1) % shown.Count]);
        }
    }

    private static T? Find<T>(Node n) where T : Node
    {
        if (n is T t) return t;
        foreach (var child in n.GetChildren())
            if (Find<T>(child) is { } found) return found;
        return null;
    }
}
