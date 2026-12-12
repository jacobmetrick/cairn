using Godot;

namespace CairnPlayback;

/// <summary>
/// What a replay from the overlay shows while a seek loads (from the main menu or in a run): an opaque screen with a
/// turning reel, the line of what loads and the tape's name, up until the replay is ready at its first decision, so
/// neither the main menu sped up by fast mode nor the half-built run (the map's marker flicking to its X) is seen. It
/// lives on the scene tree's root under the overlay (layer 119 under 120), so it stays while a load replaces the
/// scene and Quit stays in reach. A Back that loads keeps the still of the screen (<see cref="ScreenCover"/>), with
/// the reel small in a corner (<see cref="ShowSmall"/>).
/// </summary>
internal static class LoadingScreen
{
    private static CanvasLayer? _layer;
    private static Label? _line;

    public static bool Shown => _layer != null && GodotObject.IsInstanceValid(_layer);

    /// <summary>The whole screen: <paramref name="line"/> under the reel, <paramref name="sub"/> under it.</summary>
    public static void Show(string line, string? sub = null) => Build(line, sub, small: false);

    /// <summary>The reel alone, small, bottom right, over everything (a Back's load under the screen's still).</summary>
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
        if (_layer != null && GodotObject.IsInstanceValid(_layer)) _layer.QueueFree();
        _layer = null;
        _line = null;
    }

    private static void Build(string? line, string? sub, bool small)
    {
        if (Shown) { if (line != null) SetLine(line); return; }
        var tree = (SceneTree)Engine.GetMainLoop();
        _layer = new CanvasLayer { Layer = small ? 129 : 119, Name = "CairnPlaybackLoading" };
        // The small reel for a Back's load (the whole screen draws a cassette instead).
        var reel = new TextureRect
        {
            Texture = UiKit.Texture(Glyph.Reel),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = small ? new Vector2(40, 40) : new Vector2(96, 96),
            Modulate = UiKit.Gold,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        if (small)
        {
            reel.SetAnchorsPreset(Control.LayoutPreset.BottomRight);
            reel.OffsetLeft = -64; reel.OffsetTop = -64; reel.OffsetRight = -24; reel.OffsetBottom = -24;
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
            // A video cassette: its body, and two reels turning in its window, the left one a little slower (it is
            // the fuller one).
            const float size = 256;
            var deck = new Control { CustomMinimumSize = new Vector2(size, size * 0.62f), MouseFilter = Control.MouseFilterEnum.Ignore };
            var body = new TextureRect
            {
                Texture = UiKit.Texture(Glyph.Cassette), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale, Modulate = UiKit.Gold,
                Position = new Vector2(0, -size * 0.19f), Size = new Vector2(size, size), MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            deck.AddChild(body);
            foreach (var (x, seconds) in new[] { (0.34f, 1.6), (0.66f, 1.1) })
            {
                float d = size * 0.24f;
                var r = new TextureRect
                {
                    Texture = UiKit.Texture(Glyph.Reel), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.Scale, Modulate = UiKit.Gold,
                    Position = new Vector2(size * x - d / 2, size * 0.31f - d / 2), Size = new Vector2(d, d),
                    PivotOffset = new Vector2(d / 2, d / 2), MouseFilter = Control.MouseFilterEnum.Ignore,
                };
                deck.AddChild(r);
                Turn(r, seconds);
            }
            var deckRow = new CenterContainer();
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
