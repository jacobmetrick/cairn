using Godot;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;

namespace CairnPlayback;

/// <summary>
/// With "Start with the overlay hidden" on (docs/SHORTCUTS.md): one plain line of text over the game that fades after a few seconds, when the
/// replay reaches the tape's end, stops on a problem, no longer matches the tape, or refuses a move of the player's own. No
/// icon, no buttons, nothing to click. The pause menu has the first three as long as they hold (<see cref="PauseMenuStop"/>).
/// </summary>
internal static class ReplayLine
{
    private const ulong ShownMs = 6000, FadeMs = 1000;
    private const float Width = 900;

    private static CanvasLayer? _layer;
    private static Label? _label;
    private static ReplaySession? _session;
    private static string? _state;
    private static int _refused;
    private static ulong _at;

    /// <summary>The line on the screen now, else empty (for the UI check).</summary>
    public static string Shown => _label is { } l && GodotObject.IsInstanceValid(l) && l.IsVisibleInTree() ? l.Text : "";

    /// <summary>What the player has to know as long as it holds: why the replay is stuck or stopped, that the tape is over, or
    /// that it went another way; else null.</summary>
    public static string? State(ReplaySession s, bool inMenu = false)
    {
        if (s.Busy != null) return null;
        var c = s.Controller;
        if (c?.Stuck is { } why) return Texts.Get(inMenu ? "line.stuck_menu" : "line.stuck", Short(why));
        if (s.Problem is { } problem) return Texts.Get("line.stopped", Short(problem.Shown));
        if (c is { EndSettled: true, RunOver: false }) return Texts.Get("overlay.end");
        return c is { Divergences.Count: > 0 } ? Texts.Get("line.divergence") : null;
    }

    private static string Short(string text)
    {
        text = Core.TapeText.Plain(text, 400);
        return text.Length <= 200 ? text : text[..199] + "…";
    }

    /// <summary>Each frame of a replay whose overlay is never shown.</summary>
    public static void Follow(ReplaySession s, float top)
    {
        if (_session != s) { Remove(); _session = s; _refused = s.RefusedCount; }
        string? state = State(s);
        if (s.RefusedCount != _refused)
        {
            _refused = s.RefusedCount;
            Show(s.Notice == ReplayController.StillFinishingNote ? s.Notice.Shown : Texts.Get(s.Seats > 0 ? "line.refused_coop" : "line.refused"), top);
        }
        // A Back or a load has no state of its own: the state after it is told again only when it is another one.
        else if (state != null && state != _state) Show(state, top);
        if (s.Busy == null) _state = state;
        if (_label == null || !GodotObject.IsInstanceValid(_label)) return;
        ulong age = Time.GetTicksMsec() - _at;
        if (age > ShownMs + FadeMs) { _layer!.QueueFree(); _layer = null; _label = null; return; }
        _label.Modulate = new Color(1, 1, 1, age <= ShownMs ? 1 : 1 - (age - ShownMs) / (float)FadeMs);
        _layer!.Visible = !LoadingScreen.FullShown && NCapstoneContainer.Instance is not { InUse: true };
    }

    /// <summary>The overlay was up and is dismissed: what it said until now is not said again.</summary>
    public static void Seen(ReplaySession s)
    {
        Remove();
        _session = s;
        _refused = s.RefusedCount;
        _state = State(s);
    }

    /// <summary>The replay is over, or its overlay is shown after all.</summary>
    public static void Remove()
    {
        if (_layer != null && GodotObject.IsInstanceValid(_layer)) _layer.QueueFree();
        _layer = null;
        _label = null;
        _session = null;
        _state = null;
    }

    private static void Show(string text, float top)
    {
        if (_label == null || !GodotObject.IsInstanceValid(_label))
        {
            _layer = new CanvasLayer { Layer = 118, Name = "CairnReplayLine" };
            _label = UiKit.Label(22, UiKit.Text, width: Width);
            _label.Theme = Cairn.Mods.TextsInGame.Theme();
            _label.HorizontalAlignment = HorizontalAlignment.Center;
            _label.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.9f));
            _label.AddThemeConstantOverride("outline_size", 10);
            _label.MouseFilter = Control.MouseFilterEnum.Ignore;
            _label.AnchorLeft = _label.AnchorRight = 0.5f;
            _label.OffsetLeft = -Width / 2;
            _label.OffsetRight = Width / 2;
            _label.OffsetTop = top;
            _layer.AddChild(_label);
            ((SceneTree)Engine.GetMainLoop()).Root.AddChild(_layer);
        }
        _label.Text = text;
        _at = Time.GetTicksMsec();
        ModEntry.Log("line: " + text);
    }
}
