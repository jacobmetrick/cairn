using Godot;
using MegaCrit.Sts2.Core.ControllerInput;

namespace CairnPlayback;

/// <summary>
/// The video tape Playback draws in two places (0.13.4): the top bar's charm and the loading screen. A rounded frame and two
/// reels, nothing else (0.53.3: the author's own drawing), the reels as their own controls so they can turn. Plain controls over glyph textures
/// (<see cref="UiKit.Texture"/>): <see cref="Glyph.TapeFrame"/> stretched to the tape's shape and two <see cref="Glyph.Reel"/>.
/// </summary>
internal static class TapeArt
{
    /// <summary>Width to height of the tape.</summary>
    public const float Aspect = 1.6f;

    /// <summary>A tape <paramref name="width"/> wide in <paramref name="color"/>, its body filled with <paramref name="fill"/> when
    /// one is given; its two reels, left and right.</summary>
    public static (Control Root, Control[] Reels) Build(float width, Color color, Color? fill = null)
    {
        float height = width / Aspect;
        var root = new Control
        {
            CustomMinimumSize = new Vector2(width, height), Size = new Vector2(width, height),
            MouseFilter = Control.MouseFilterEnum.Ignore, PivotOffset = new Vector2(width / 2, height / 2),
        };
        if (fill is { } body)
            root.AddChild(new ColorRect { Color = body, Size = new Vector2(width, height), MouseFilter = Control.MouseFilterEnum.Ignore });
        root.AddChild(new TextureRect
        {
            Texture = UiKit.Texture(Glyph.TapeFrame), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale, Size = new Vector2(width, height), Modulate = color,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });
        // The author's drawing (0.53.3): on a 154 x 94 tape, hubs 56 across (their square 58) centred 43 in from each side.
        float d = height * (58f / 94);
        var reels = new Control[2];
        for (int i = 0; i < 2; i++)
        {
            float x = i == 0 ? 43f / 154 : 1 - 43f / 154;
            var reel = new TextureRect
            {
                Texture = UiKit.Texture(Glyph.Reel), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale, Modulate = color,
                Position = new Vector2(width * x - d / 2, height / 2 - d / 2), Size = new Vector2(d, d),
                PivotOffset = new Vector2(d / 2, d / 2), MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            root.AddChild(reel);
            reels[i] = reel;
        }
        return (root, reels);
    }

    /// <summary>Turns a reel about its centre, a turn every <paramref name="seconds"/>, for good or <paramref name="turns"/>
    /// times; at normal speed whatever the game's time scale (a load holding the main thread holds it still).</summary>
    public static Tween Spin(Control reel, double seconds, int turns = 0, float from = 0f)
    {
        var tween = reel.CreateTween().SetIgnoreTimeScale(true);
        if (turns == 0) tween.SetLoops();
        else tween.SetLoops(turns);
        tween.TweenProperty(reel, "rotation", from + Mathf.Tau, seconds).From(from);
        return tween;
    }
}

/// <summary>
/// The tape charm in the game's top bar, left of the map (0.13.4), drawn and moving as the game's own top-bar buttons
/// (<c>NTopBarButton</c>): a white tape with a dark body and outline (0.21.2), growing and tilting on hover or focus and settling back after,
/// with no lasting highlight. Pressed (0.13.5), it does what the game's buttons do while held: turns a further 24° and
/// darkens to 40% over a quarter second (<c>AnimPressDown</c>), its reels turning once, and comes back as it is let go.
/// A plain control that takes the mouse press itself (<c>gui_input</c>), and the game's confirm or <c>ui_accept</c> when
/// focused, acting as that is let go (0.35.6: the focus then goes elsewhere, and the game acts on the confirm's release,
/// opening a chest for one, so the charm must be the one that gets it): a <c>Button</c> here took the focus and never reported a click in a window (2026-12-12, the user's look at
/// 0.13.3). The release is read from the mouse button's state each frame as well, as a release may not come through.
/// </summary>
internal static class TapeCharm
{
    public const string NodeName = "CairnCharm";

    /// <summary>The game's <c>NTopBarButton</c>: the press turns the icon by 2π/15 and darkens it to 0.4 in 0.25 s.</summary>
    private const float PressTurn = Mathf.Tau / 15, PressDark = 0.4f;
    private const double PressSeconds = 0.25;

    /// <summary>The outline, as the game's top-bar icons draw theirs (no shadow: theirs have none, 0.21.2), and the tape's
    /// body, bluish black, so the charm reads as one object rather than an outline (0.21.2, the user's look).</summary>
    private static readonly Color OutlineColor = new(0.05f, 0.05f, 0.08f, 1f), BodyColor = new(0.07f, 0.09f, 0.15f, 1f);
    private const float OutlineWidth = 2.5f;

    /// <summary>The <paramref name="i"/>th of eight offsets an outline's width away, round the tape.</summary>
    private static Vector2 Around(int i) => new Vector2(Mathf.Cos(i * Mathf.Tau / 8), Mathf.Sin(i * Mathf.Tau / 8)) * OutlineWidth;

    public static Control Create(float size, string tooltip, Action onClick)
    {
        var charm = new Control
        {
            Name = NodeName, CustomMinimumSize = new Vector2(size, size), FocusMode = Control.FocusModeEnum.All,
            MouseFilter = Control.MouseFilterEnum.Stop, TooltipText = tooltip, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
        };
        charm.AccessibilityName = Texts.Get("history.replay");
        float w = size * 0.8f, h = w / TapeArt.Aspect;
        var at = new Vector2((size - w) / 2, (size - h) / 2);
        // Drawn as the game's top-bar icons are (0.20.4, the user's look): a dark outline about as thick as the tape's strokes
        // (copies shifted a little every way), and the white tape on top with its body filled (0.21.2).
        // Every layer tilts and grows with the hover, and every layer's reels turn with a click, so the outline follows.
        var layers = new List<Control>();
        var allReels = new List<Control>();
        void Layer(Node parent, Color color, Vector2 offset)
        {
            var (layer, layerReels) = TapeArt.Build(w, color);
            layer.Position = at + offset;
            parent.AddChild(layer);
            layers.Add(layer);
            allReels.AddRange(layerReels);
        }
        for (int i = 0; i < 8; i++)
            Layer(charm, OutlineColor, Around(i));
        var (art, artReels) = TapeArt.Build(w, Colors.White, BodyColor);
        art.Position = at;
        charm.AddChild(art);
        layers.Add(art);
        allReels.AddRange(artReels);

        Tween? pose = null;
        bool held = false, heldByKey = false;
        Tween Pose() { pose?.Kill(); return pose = charm.CreateTween().SetParallel().SetIgnoreTimeScale(true); }
        void Hover(bool on)
        {
            var t = Pose();
            float angle = on ? -Mathf.Pi / 15 : 0, scale = on ? 1.1f : 1f;
            foreach (var c in layers)
            {
                t.TweenProperty(c, "rotation", angle, on ? 0.5 : 1.0).SetTrans(on ? Tween.TransitionType.Back : Tween.TransitionType.Elastic).SetEase(Tween.EaseType.Out);
                t.TweenProperty(c, "scale", new Vector2(scale, scale), on ? 0.5 : 1.0).SetTrans(Tween.TransitionType.Expo).SetEase(Tween.EaseType.Out);
            }
            t.TweenProperty(art, "modulate", Colors.White, PressSeconds);
        }
        void Release()
        {
            if (!held) return;
            held = false;
            Hover(charm.HasFocus() || charm.GetGlobalRect().HasPoint(charm.GetGlobalMousePosition()));
        }
        void WatchRelease()
        {
            if (!held || !GodotObject.IsInstanceValid(charm) || !charm.IsInsideTree()) return;
            if (!Input.IsMouseButtonPressed(MouseButton.Left)) { Release(); return; }
            charm.GetTree().ProcessFrame += WatchReleaseOnce;
        }
        void WatchReleaseOnce()
        {
            if (GodotObject.IsInstanceValid(charm) && charm.IsInsideTree()) charm.GetTree().ProcessFrame -= WatchReleaseOnce;
            WatchRelease();
        }
        void Press(bool byMouse)
        {
            if (byMouse) onClick();
            held = true;
            heldByKey = !byMouse;
            var t = Pose();
            foreach (var c in layers)
                t.TweenProperty(c, "rotation", art.Rotation + PressTurn, PressSeconds).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
            t.TweenProperty(art, "modulate", new Color(PressDark, PressDark, PressDark), PressSeconds).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
            foreach (var reel in allReels) TapeArt.Spin(reel, 0.4, 1);
            if (byMouse) charm.GetTree().ProcessFrame += WatchReleaseOnce;
        }
        charm.MouseEntered += () => { if (!held) Hover(true); };
        charm.MouseExited += () => { if (!held && !charm.HasFocus()) Hover(false); };
        charm.FocusEntered += () => { if (!held) Hover(true); };
        charm.FocusExited += () =>
        {
            if (heldByKey) held = heldByKey = false; // the focus left under a held confirm: no press
            if (!held) Hover(false);
        };
        charm.GuiInput += e =>
        {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } mb)
            {
                charm.AcceptEvent();
                if (mb.Pressed)
                {
                    // A click leaves no focus behind (the game's own buttons keep no highlight).
                    if (charm.HasFocus()) charm.ReleaseFocus();
                    Press(byMouse: true);
                }
                else Release();
            }
            else if (UiKit.IsConfirm(e))
            {
                charm.AcceptEvent();
                Press(byMouse: false);
            }
            else if (heldByKey && (e.IsActionReleased(MegaInput.select) || e.IsActionReleased("ui_accept")))
            {
                charm.AcceptEvent();
                heldByKey = false;
                Release();
                onClick();
            }
        };
        return charm;
    }
}
