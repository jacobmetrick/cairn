using Godot;

namespace CairnPlayback;

/// <summary>
/// The video tape Playback draws in two places (0.13.4): the top bar's charm and the loading screen. A rectangle and two
/// reels, nothing else, the reels as their own controls so they can turn. Plain controls over glyph textures
/// (<see cref="UiKit.Texture"/>): <see cref="Glyph.TapeFrame"/> stretched to the tape's shape and two <see cref="Glyph.Reel"/>.
/// </summary>
internal static class TapeArt
{
    /// <summary>Width to height of the tape.</summary>
    public const float Aspect = 1.6f;

    /// <summary>A tape <paramref name="width"/> wide in <paramref name="color"/>; its two reels, left and right.</summary>
    public static (Control Root, Control[] Reels) Build(float width, Color color)
    {
        float height = width / Aspect;
        var root = new Control
        {
            CustomMinimumSize = new Vector2(width, height), Size = new Vector2(width, height),
            MouseFilter = Control.MouseFilterEnum.Ignore, PivotOffset = new Vector2(width / 2, height / 2),
        };
        root.AddChild(new TextureRect
        {
            Texture = UiKit.Texture(Glyph.TapeFrame), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale, Size = new Vector2(width, height), Modulate = color,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });
        float d = height * 0.62f;
        var reels = new Control[2];
        for (int i = 0; i < 2; i++)
        {
            float x = i == 0 ? 0.3f : 0.7f;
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
    public static Tween Spin(Control reel, double seconds, int turns = 0)
    {
        var tween = reel.CreateTween().SetIgnoreTimeScale(true);
        if (turns == 0) tween.SetLoops();
        else tween.SetLoops(turns);
        tween.TweenProperty(reel, "rotation", Mathf.Tau, seconds).From(0f);
        return tween;
    }
}

/// <summary>
/// The tape charm in the game's top bar, left of the map (0.13.4), drawn and moving as the game's own top-bar buttons
/// (<c>NTopBarButton</c>): a white icon with a soft shadow, growing and tilting on hover or focus and settling back after,
/// greyed for a moment as it is clicked while its reels turn, with no lasting highlight. A plain control that takes the
/// mouse press itself (<c>gui_input</c>), and the game's confirm or <c>ui_accept</c> when focused: a <c>Button</c> here
/// took the focus and never reported a click in a window (2026-12-12, the user's look at 0.13.3).
/// </summary>
internal static class TapeCharm
{
    public const string NodeName = "CairnCharm";

    public static Control Create(float size, string tooltip, Action onClick)
    {
        var charm = new Control
        {
            Name = NodeName, CustomMinimumSize = new Vector2(size, size), FocusMode = Control.FocusModeEnum.All,
            MouseFilter = Control.MouseFilterEnum.Stop, TooltipText = tooltip, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
        };
        charm.AccessibilityName = "Replay";
        float w = size * 0.8f, h = w / TapeArt.Aspect;
        var at = new Vector2((size - w) / 2, (size - h) / 2);
        var (shadow, _) = TapeArt.Build(w, new Color(0, 0, 0, 0.55f));
        shadow.Position = at + new Vector2(2, 3);
        var (art, reels) = TapeArt.Build(w, Colors.White);
        art.Position = at;
        charm.AddChild(shadow);
        charm.AddChild(art);

        Tween? pose = null;
        void Hover(bool on)
        {
            pose?.Kill();
            pose = charm.CreateTween().SetParallel().SetIgnoreTimeScale(true);
            float angle = on ? -Mathf.Pi / 15 : 0, scale = on ? 1.1f : 1f;
            foreach (var c in new[] { art, shadow })
            {
                pose.TweenProperty(c, "rotation", angle, on ? 0.5 : 1.0).SetTrans(on ? Tween.TransitionType.Back : Tween.TransitionType.Elastic).SetEase(Tween.EaseType.Out);
                pose.TweenProperty(c, "scale", new Vector2(scale, scale), on ? 0.5 : 1.0).SetTrans(Tween.TransitionType.Expo).SetEase(Tween.EaseType.Out);
            }
        }
        void Click()
        {
            onClick();
            charm.Modulate = new Color(0.55f, 0.55f, 0.55f);
            charm.CreateTween().SetIgnoreTimeScale(true).TweenProperty(charm, "modulate", Colors.White, 0.35);
            TapeArt.Spin(reels[0], 0.45, 1);
            TapeArt.Spin(reels[1], 0.3, 1);
        }
        charm.MouseEntered += () => Hover(true);
        charm.MouseExited += () => { if (!charm.HasFocus()) Hover(false); };
        charm.FocusEntered += () => Hover(true);
        charm.FocusExited += () => Hover(false);
        charm.GuiInput += e =>
        {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
            {
                Click();
                charm.AcceptEvent();
                // A click leaves no focus behind (the game's own buttons keep no highlight).
                if (charm.HasFocus()) { charm.ReleaseFocus(); Hover(true); }
            }
            else if (UiKit.IsConfirm(e))
            {
                Click();
                charm.AcceptEvent();
            }
        };
        return charm;
    }
}
