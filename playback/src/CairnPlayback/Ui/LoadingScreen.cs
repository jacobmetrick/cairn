using Godot;

namespace CairnPlayback;

/// <summary>
/// What a replay from the overlay shows while a seek loads (from the main menu or in a run): an opaque screen with a
/// turning tape, the line of what loads and the tape's name, up until the replay is ready at its first decision, so
/// neither the main menu sped up by fast mode nor the half-built run (the map's marker flicking to its X) is seen. It
/// lives on the scene tree's root under the overlay (layer 119 under 120), so it stays while a load replaces the
/// scene and Quit stays in reach. A Back that loads keeps the still of the screen (<see cref="ScreenCover"/>), with
/// the tape alone, smaller, in the middle (<see cref="ShowSmall"/>).
/// </summary>
internal static class LoadingScreen
{
    private static CanvasLayer? _layer;
    private static Label? _line;

    public static bool Shown => _layer != null && GodotObject.IsInstanceValid(_layer);

    /// <summary>The whole screen is up (not the small tape of a Back's load): the overlay hides under it (0.18.3).</summary>
    public static bool FullShown => Shown && !_small;

    private static bool _small;

    /// <summary>The whole screen: <paramref name="line"/> under the tape, <paramref name="sub"/> under it.</summary>
    public static void Show(string line, string? sub = null) => Build(line, sub, small: false);

    /// <summary>The tape alone, smaller, in the middle of the screen, over everything (a Back's load under the screen's still).</summary>
    public static void ShowSmall() => Build(null, null, small: true);

    /// <summary>
    /// The tape as the top bar's charm draws it, in white, <paramref name="width"/> wide: its outline and two reels turning
    /// together, the same way and speed, both from the same angle as the charm's press turns them (0.53.4, the user's ask;
    /// each from its own random angle since 0.18.9).
    /// </summary>
    private static Control Tape(float width)
    {
        var (deck, reels) = TapeArt.Build(width, Colors.White);
        foreach (var reel in reels) TapeArt.Spin(reel, 1.4);
        return deck;
    }

    public static void SetLine(string line)
    {
        if (_line != null && GodotObject.IsInstanceValid(_line)) _line.Text = line;
    }

    public static void Hide()
    {
        DrawingOff.End(_layer);
        SoundOff.End(_layer);
        if (_layer != null && GodotObject.IsInstanceValid(_layer)) _layer.QueueFree();
        _layer = null;
        _line = null;
    }

    private static void Build(string? line, string? sub, bool small)
    {
        if (Shown) { if (line != null) SetLine(line); return; }
        var tree = (SceneTree)Engine.GetMainLoop();
        _layer = new CanvasLayer { Layer = small ? 129 : 119, Name = "CairnPlaybackLoading" };
        _small = small;
        // "Start with the overlay hidden" (0.54.0): the cover and its text only, the tape is what a streamer would have to explain.
        bool tapeless = ReplayOverlay.NeverShown;
        if (small && tapeless) { }
        else if (small)
        {
            // A Back's load: the same tape, smaller, in the middle of the screen over its still (0.18.11, the user's look; a
            // lone reel before, in the bottom right corner until 0.18.9).
            var middle = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            middle.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            var tape = Tape(140);
            var holder = new CenterContainer { CustomMinimumSize = tape.CustomMinimumSize, MouseFilter = Control.MouseFilterEnum.Ignore };
            holder.AddChild(tape);
            middle.AddChild(holder);
            _layer.AddChild(middle);
        }
        else
        {
            var back = new ColorRect { Color = new Color(0.035f, 0.04f, 0.055f), MouseFilter = Control.MouseFilterEnum.Stop };
            back.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _layer.AddChild(back);
            var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            var box = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, Theme = Cairn.Mods.TextsInGame.Theme() };
            box.AddThemeConstantOverride("separation", 18);
            if (!tapeless)
            {
                var deck = Tape(240);
                var deckRow = new CenterContainer { CustomMinimumSize = deck.CustomMinimumSize };
                deckRow.AddChild(deck);
                box.AddChild(deckRow);
            }
            _line = UiKit.Label(26, UiKit.Text, wrap: false);
            _line.HorizontalAlignment = HorizontalAlignment.Center;
            _line.Text = line ?? "";
            box.AddChild(_line);
            if (sub != null)
            {
                var s = UiKit.Label(16, UiKit.Dim, wrap: false);
                s.HorizontalAlignment = HorizontalAlignment.Center;
                s.Text = sub;
                box.AddChild(s);
            }
            center.AddChild(box);
            _layer.AddChild(center);
        }
        tree.Root.AddChild(_layer);
        // The whole screen is opaque: the game under it is not drawn while it is up (0.17.0). The small tape is not a
        // cover (a Back's still is, under it), but keeps drawing over one.
        if (small) DrawingOff.Keep(_layer);
        else { DrawingOff.Begin(_layer, "the loading screen"); SoundOff.Begin(_layer); }
        // Never left up: taken off after 90 s at most whatever happens on the way.
        var mine = _layer;
        tree.CreateTimer(90, processAlways: true, processInPhysics: false, ignoreTimeScale: true).Timeout += () =>
        {
            if (_layer != mine) return;
            Hide();
        };
    }
}
