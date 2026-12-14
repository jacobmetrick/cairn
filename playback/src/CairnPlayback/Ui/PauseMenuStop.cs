using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu;

namespace CairnPlayback;

/// <summary>
/// The game's pause menu during a replay (0.18.9, the user's ask): while the replay holds the run (the input guard
/// refuses the player's moves), Give Up and Save and Quit are hidden and a Stop button, a copy of the menu's Settings
/// button (its style), ends the replay as the overlay's Quit does. When the replay lets go (stuck, the tape's end) the
/// game's own buttons come back. The game's buttons are found by their names in the menu's <c>%ButtonContainer</c>.
/// </summary>
internal static class PauseMenuStop
{
    public const string NodeName = "CairnStop";
    public const string QuitName = "CairnQuitRun";

    /// <summary>Each frame of a replay: puts Stop in an open pause menu, or takes it out, as the guard holds or not.</summary>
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
            // Taken over (docs/TAKE-OVER.md): the player's run, which does not save: Give Up is the game's own, and Quit
            // stands in for Save and Quit.
            bool taken = ReplaySession.Current is { TakenOver: true };
            string? want = ReplayInputGuard.Guarding != null ? NodeName : taken ? QuitName : null;
            var mine = buttons.GetNodeOrNull<Control>(NodeName) ?? buttons.GetNodeOrNull<Control>(QuitName);
            if (mine != null && mine.Name.ToString() != want)
            {
                buttons.RemoveChild(mine);
                mine.QueueFree();
                mine = null;
                if (giveUp != null) giveUp.Visible = true;
                if (saveAndQuit != null) saveAndQuit.Visible = true;
                LinkFocus(buttons);
                if (want == null) ModEntry.Log("pause menu: the game's own buttons back");
            }
            if (want != null && mine == null)
            {
                if (buttons.GetNodeOrNull<Control>("Settings") is not NButton settings || settings.Duplicate() is not NButton stopButton) return;
                bool quit = want == QuitName;
                stopButton.Name = want;
                buttons.AddChild(stopButton);
                buttons.MoveChild(stopButton, (saveAndQuit ?? giveUp ?? settings).GetIndex() + 1);
                string text = quit ? "Quit" : "Stop";
                if (stopButton.GetNodeOrNull<Label>("Label") is { } label)
                {
                    if (label is MegaLabel mega) mega.SetTextAutoSize(text); else label.Text = text;
                }
                stopButton.TooltipText = quit
                    ? "Leave the run and go back to the main menu: a taken-over run is not saved (its tape keeps it)"
                    : "End the replay and go back to the main menu (nothing is saved)";
                stopButton.Released += _ => stop();
                if (giveUp != null) giveUp.Visible = quit;
                if (saveAndQuit != null) saveAndQuit.Visible = false;
                LinkFocus(buttons);
                ModEntry.Log(quit ? "pause menu: Quit in place of Save and Quit (a taken-over run does not save)" : "pause menu: Stop in place of Give Up and Save and Quit");
            }
        }
        catch (Exception ex) { ModEntry.LogError("pause menu: " + ex.Message); }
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
