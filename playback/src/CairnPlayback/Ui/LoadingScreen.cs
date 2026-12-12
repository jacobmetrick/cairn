using Godot;

namespace CairnPlayback;

/// <summary>
/// What a replay from the overlay shows while a seek loads (from the main menu or in a run): an opaque screen with a
/// turning reel, the line of what loads and the tape's name, up until the replay is ready at its first decision, so
/// neither the main menu sped up by fast mode nor the half-built run (the map's marker flicking to its X) is seen. It
/// lives on the scene tree's root under the overlay (layer 119 under 120), so it stays while a load replaces the
/// scene and Quit stays in reach. A Back that loads keeps the still of the screen (<see cref="ScreenCover"/>), with
/// the reel alone in the middle (<see cref="ShowSmall"/>).
/// </summary>
internal static class LoadingScreen
{
    private static CanvasLayer? _layer;
    private static Label? _line;

    public static bool Shown => _layer != null && GodotObject.IsInstanceValid(_layer);

    /// <summary>The whole screen is up (not the small reel of a Back's load): the overlay hides under it (0.18.3).</summary>
    public static bool FullShown => Shown && !_small;

    private static bool _small;

    /// <summary>The whole screen: <paramref name="line"/> under the reel, <paramref name="sub"/> under it.</summary>
    public static void Show(string line, string? sub = null) => Build(line, sub, small: false);

    /// <summary>The reel alone, in the middle of the screen, over everything (a Back's load under the screen's still).</summary>
    public static void ShowSmall() => Build(null, null, small: true);

    /// <summary>Turns a reel about its centre, a turn every <paramref name="seconds"/>; a load that blocks the main thread
    /// holds it still for that while.</summary>
    private static void Turn(Control reel, double seconds)
    {
        var tween = reel.CreateTween().SetLoops().SetIgnoreTimeScale(true);
        tween.TweenProperty(reel, "rotation", Mathf.Tau, seconds).From(0f);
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
        // The small reel for a Back's load (the whole screen draws a cassette instead).
        var reel = new TextureRect
        {
            Texture = UiKit.Texture(Glyph.Reel),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = small ? new Vector2(80, 80) : new Vector2(96, 96),
            Modulate = Colors.White,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        if (small)
        {
            // In the middle of the screen and bigger (0.18.9, the user's look; it was 40 px in the bottom right corner).
            reel.SetAnchorsPreset(Control.LayoutPreset.Center);
            reel.OffsetLeft = -40; reel.OffsetTop = -40; reel.OffsetRight = 40; reel.OffsetBottom = 40;
            _layer.AddChild(reel);
        }
        else
        {
            var back = new ColorRect { Color = new Color(0.035f, 0.04f, 0.055f), MouseFilter = Control.MouseFilterEnum.Stop };
            back.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _layer.AddChild(back);
            var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            var box = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
            box.AddThemeConstantOverride("separation", 18);
            // The tape as the top bar's charm draws it, in white: its outline and two reels turning together, the same way
            // and speed, each from its own random angle (0.18.9; .NET's own random numbers, not the game's).
            var (deck, reels) = TapeArt.Build(240, Colors.White);
            TapeArt.Spin(reels[0], 1.4, from: (float)(Random.Shared.NextDouble() * Mathf.Tau));
            TapeArt.Spin(reels[1], 1.4, from: (float)(Random.Shared.NextDouble() * Mathf.Tau));
            var deckRow = new CenterContainer { CustomMinimumSize = deck.CustomMinimumSize };
            deckRow.AddChild(deck);
            box.AddChild(deckRow);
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
        // The whole screen is opaque: the game under it is not drawn while it is up (0.17.0). The small reel is not a
        // cover (a Back's still is, under it), but keeps drawing over one.
        if (small) DrawingOff.Keep(_layer);
        else { DrawingOff.Begin(_layer, "the loading screen"); SoundOff.Begin(_layer); }
        if (small)
        {
            reel.Resized += () => reel.PivotOffset = reel.Size / 2;
            reel.PivotOffset = reel.CustomMinimumSize / 2;
            Turn(reel, 1.1);
        }
        // Never left up: taken off after 90 s at most whatever happens on the way.
        var mine = _layer;
        tree.CreateTimer(90, processAlways: true, processInPhysics: false, ignoreTimeScale: true).Timeout += () =>
        {
            if (_layer != mine) return;
            Hide();
        };
    }
}
