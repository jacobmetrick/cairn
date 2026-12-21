using Godot;
using MegaCrit.Sts2.Core.ControllerInput;

namespace CairnPlayback;

/// <summary>The overlay's and the browser's button glyphs, CD-player style.</summary>
internal enum Glyph { Back, Play, Pause, Step, Skip, TakeOver, Details, Import, Copy, Close, Floors, Tape, Reel, Cassette, TapeFrame, PrevTurn, NextTurn, Opened, Closed }

/// <summary>
/// The pieces the overlay and the tape browser are built from: plain Godot controls (no script subclasses), every one
/// focusable and pressed by the game's confirm (<c>ui_select</c>, which the game's own buttons answer) or <c>ui_accept</c>
/// as well as by the mouse, so a controller or the keyboard alone reaches everything. Glyphs are drawn into textures here,
/// not taken from a font: the game's fonts need not have the media-control characters.
/// </summary>
internal static class UiKit
{
    public static readonly Color Panel = new(0.05f, 0.05f, 0.08f, 0.9f);
    public static readonly Color Gold = new(1f, 0.85f, 0.45f);
    public static readonly Color Text = new(0.88f, 0.88f, 0.92f);
    public static readonly Color Warn = new(1f, 0.55f, 0.5f);
    public static readonly Color Dim = new(0.6f, 0.6f, 0.66f);

    private static readonly Dictionary<Glyph, Texture2D> Textures = new();

    /// <summary>A visible gold frame on the focused control: the game's theme may draw none.</summary>
    public static StyleBoxFlat FocusStyle()
    {
        var style = new StyleBoxFlat { BgColor = new Color(1, 1, 1, 0.08f), DrawCenter = true, BorderColor = Gold };
        style.SetBorderWidthAll(2);
        style.SetCornerRadiusAll(6);
        return style;
    }

    public static StyleBoxFlat PanelStyle(float alpha = 0.9f, int margin = 10)
    {
        var style = new StyleBoxFlat { BgColor = new Color(Panel, alpha) };
        style.SetCornerRadiusAll(8);
        style.SetContentMarginAll(margin);
        return style;
    }

    /// <summary>The game's tooltip background (its <c>hover_tip.tscn</c>: a nine-patch of <c>hover_tip.png</c>), else null.</summary>
    public static Texture2D? TipTexture() =>
        ResourceLoader.Exists(TipTexturePath) ? ResourceLoader.Load<Texture2D>(TipTexturePath) : null;

    private const string TipTexturePath = "res://images/ui/hover_tip.png";
    /// <summary>The nine-patch of the game's tooltip: its region and margins (left, top, right, bottom).</summary>
    public static readonly Rect2 TipRegion = new(0, 0, 339, 107);
    public static readonly int[] TipMargins = { 55, 43, 91, 32 };

    /// <summary>
    /// The overlay's panel styled as the game's tooltips (0.18.9, the user's ask): their background, with room inside for
    /// the panel's rows; the flat panel when the game's texture is not there.
    /// </summary>
    public static StyleBox TipStyle()
    {
        if (TipTexture() is not { } tex) return PanelStyle();
        var style = new StyleBoxTexture { Texture = tex, RegionRect = TipRegion };
        style.TextureMarginLeft = TipMargins[0];
        style.TextureMarginTop = TipMargins[1];
        style.TextureMarginRight = TipMargins[2];
        style.TextureMarginBottom = TipMargins[3];
        style.ContentMarginLeft = 20;
        style.ContentMarginTop = 16;
        // The art's border is heavier on the right and at the bottom: the strip's scroll bar and the slider stay inside it
        // (0.18.11, the user's look: they overlapped the border).
        style.ContentMarginRight = 32;
        style.ContentMarginBottom = 28;
        return style;
    }

    /// <summary>The tooltip's shadow: the same nine-patch in black at a quarter, drawn behind <paramref name="owner"/> and
    /// kept on it by <see cref="FollowShadow"/>; null when the game's texture is not there.</summary>
    public static NinePatchRect? TipShadow()
    {
        if (TipTexture() is not { } tex) return null;
        return new NinePatchRect
        {
            Texture = tex, RegionRect = TipRegion,
            PatchMarginLeft = TipMargins[0], PatchMarginTop = TipMargins[1], PatchMarginRight = TipMargins[2], PatchMarginBottom = TipMargins[3],
            // A sibling placed before its owner, not a top-level child: a top-level item is drawn after the whole canvas,
            // over the game's tooltips (0.20.1, the user's look).
            Modulate = new Color(0, 0, 0, 0.25f),
            MouseFilter = Control.MouseFilterEnum.Ignore, Name = "CairnShadow",
        };
    }

    /// <summary>The shadow over its owner's rect, a little down and right, as the tooltips' is.</summary>
    public static void FollowShadow(NinePatchRect? shadow, Control owner)
    {
        if (shadow == null || !GodotObject.IsInstanceValid(shadow)) return;
        if (shadow.Visible != owner.Visible) shadow.Visible = owner.Visible;
        var at = owner.GlobalPosition + new Vector2(6, 8);
        if (shadow.GlobalPosition != at) shadow.GlobalPosition = at;
        if (shadow.Size != owner.Size) shadow.Size = owner.Size;
    }

    public static Label Label(int size, Color color, bool wrap = true, float width = 0)
    {
        var label = new Label { AutowrapMode = wrap ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off };
        if (width > 0) label.CustomMinimumSize = new Vector2(width, 0);
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }

    /// <summary>A button's name and what it does, as its tooltip.</summary>
    public static string Tip(string nameKey, string tipKey) => Texts.Get("button.tip", Texts.Get(nameKey), Texts.Get(tipKey));

    /// <summary>A glyph button: icon only, its name as tooltip and accessible name.</summary>
    public static Button GlyphButton(Glyph glyph, string name, string tooltip, Action onPressed)
    {
        var button = new Button
        {
            Icon = Texture(glyph),
            TooltipText = Texts.Get("button.tip", name, tooltip),
            CustomMinimumSize = new Vector2(48, 40),
            IconAlignment = HorizontalAlignment.Center,
            ExpandIcon = false,
            Name = "Cairn" + glyph,
        };
        button.AccessibilityName = name;
        Wire(button, onPressed);
        return button;
    }

    /// <summary>A text button (the browser's), with an optional glyph before the text.</summary>
    public static Button TextButton(string text, string tooltip, Action onPressed, Glyph? glyph = null)
    {
        var button = new Button { Text = text, TooltipText = tooltip, CustomMinimumSize = new Vector2(80, 40) };
        if (glyph is { } g) button.Icon = Texture(g);
        button.AddThemeFontSizeOverride("font_size", 16);
        button.AccessibilityName = text.TrimEnd('…');
        Wire(button, onPressed);
        return button;
    }

    /// <summary>Focusable, pressed by the mouse (Pressed) and by the game's confirm or ui_accept while focused.</summary>
    public static void Wire(BaseButton button, Action onPressed)
    {
        button.FocusMode = Control.FocusModeEnum.All;
        button.AddThemeStyleboxOverride("focus", FocusStyle());
        // On the release, as the game's own buttons (0.18.9, the user's look; 0.18.6 and 0.18.7 acted on the press). In a
        // run the game's input handlers can take a left button's release before the GUI sees it, so the overlay's buttons
        // lit on hover and never fired: after a press on the button, the mouse button's own state is watched, and a
        // release over the button that the button did not report fires it once.
        bool fired = false;
        button.Pressed += () => { fired = true; onPressed(); };
        button.GuiInput += e =>
        {
            if (button.Disabled) return;
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
            {
                fired = false;
                WatchRelease(button, () => fired, onPressed);
                return;
            }
            if (e is InputEventMouse) return;
            if (!IsConfirm(e)) return;
            button.AcceptEvent();
            onPressed();
        };
    }

    /// <summary>
    /// After a left press on <paramref name="button"/>: once the mouse button is up (read from its state, as the event may
    /// never come) and a frame has passed for the GUI to report it, the button fires if it did not, the mouse still over it.
    /// Its pressed look is reset the way Godot resets it (disabled and enabled again).
    /// </summary>
    private static void WatchRelease(BaseButton button, Func<bool> fired, Action onPressed)
    {
        var tree = button.GetTree();
        if (tree == null) return;
        bool released = false;
        void Tick()
        {
            if (!GodotObject.IsInstanceValid(button) || !button.IsInsideTree()) { tree.ProcessFrame -= Tick; return; }
            if (!released) { released = !Input.IsMouseButtonPressed(MouseButton.Left); return; }
            tree.ProcessFrame -= Tick;
            if (fired() || button.Disabled || !button.IsVisibleInTree()) return;
            if (!button.GetGlobalRect().HasPoint(button.GetGlobalMousePosition())) return;
            button.Disabled = true;
            button.Disabled = false;
            onPressed();
        }
        tree.ProcessFrame += Tick;
    }

    /// <summary>The game's confirm (<c>ui_select</c>, a controller's face button or the keyboard's) or Godot's ui_accept.</summary>
    public static bool IsConfirm(InputEvent e) =>
        e.IsActionPressed(MegaInput.select, allowEcho: false) || e.IsActionPressed("ui_accept", allowEcho: false);

    /// <summary>A control and all it contains: is the focus owner inside it.</summary>
    public static bool Contains(Control root, Control? c)
    {
        for (Node? n = c; n != null; n = n.GetParent()) if (n == root) return true;
        return false;
    }

    // ---------------------------------------------------------------- glyphs

    public static Texture2D Texture(Glyph glyph)
    {
        if (Textures.TryGetValue(glyph, out var t)) return t;
        t = ImageTexture.CreateFromImage(Draw(glyph, glyph switch { Glyph.Reel => 96, Glyph.Cassette or Glyph.TapeFrame => 256, _ => 28 }));
        Textures[glyph] = t;
        return t;
    }

    /// <summary>White shapes on transparent, 4x4 supersampled.</summary>
    private static Image Draw(Glyph glyph, int size)
    {
        var shapes = Shapes(glyph);
        var image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        const int ss = 4;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int hit = 0;
                for (int sy = 0; sy < ss; sy++)
                    for (int sx = 0; sx < ss; sx++)
                    {
                        float px = (x + (sx + 0.5f) / ss) / size, py = (y + (sy + 0.5f) / ss) / size;
                        if (shapes.Any(s => s(px, py))) hit++;
                    }
                image.SetPixel(x, y, new Color(1, 1, 1, hit / (float)(ss * ss)));
            }
        return image;
    }

    private delegate bool Shape(float x, float y);

    private static Shape Rect(float x0, float y0, float x1, float y1) => (x, y) => x >= x0 && x <= x1 && y >= y0 && y <= y1;

    private static Shape Tri(float ax, float ay, float bx, float by, float cx, float cy) => (x, y) =>
    {
        float d1 = (x - bx) * (ay - by) - (ax - bx) * (y - by);
        float d2 = (x - cx) * (by - cy) - (bx - cx) * (y - cy);
        float d3 = (x - ax) * (cy - ay) - (cx - ax) * (y - ay);
        bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
        return !(neg && pos);
    };

    private static Shape Ring(float cx, float cy, float r0, float r1) => (x, y) =>
    {
        float d = MathF.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
        return d >= r0 && d <= r1;
    };

    /// <summary><paramref name="count"/> teeth evenly round (<paramref name="cx"/>, <paramref name="cy"/>), the first pointing
    /// up, each from radius <paramref name="r0"/> out to <paramref name="r1"/>, <paramref name="halfWidth"/> either side of its line.</summary>
    private static Shape HubTeeth(float cx, float cy, float r0, float r1, float halfWidth, int count) => (x, y) =>
    {
        float dx = x - cx, dy = y - cy;
        for (int k = 0; k < count; k++)
        {
            float a = k * MathF.Tau / count - MathF.PI / 2, c = MathF.Cos(a), s = MathF.Sin(a);
            float along = dx * c + dy * s, across = -dx * s + dy * c;
            if (along >= r0 && along <= r1 && MathF.Abs(across) <= halfWidth) return true;
        }
        return false;
    };

    /// <summary>Inside the box (<paramref name="x0"/>, <paramref name="y0"/>)-(<paramref name="x1"/>, <paramref name="y1"/>) with
    /// corners rounded to an ellipse of radii <paramref name="rx"/> and <paramref name="ry"/>.</summary>
    private static bool InRoundedBox(float x, float y, float x0, float y0, float x1, float y1, float rx, float ry)
    {
        if (x < x0 || x > x1 || y < y0 || y > y1) return false;
        if (rx <= 0 || ry <= 0) return true;
        float nx = (x - Math.Clamp(x, x0 + rx, x1 - rx)) / rx, ny = (y - Math.Clamp(y, y0 + ry, y1 - ry)) / ry;
        return nx * nx + ny * ny <= 1;
    }

    /// <summary>A frame round the whole square, <paramref name="tx"/> thick at the sides and <paramref name="ty"/> at top and
    /// bottom, its outer corners rounded to radii <paramref name="rx"/> and <paramref name="ry"/> (the inner ones less by the
    /// thickness), so it is even once the square is stretched.</summary>
    private static Shape RoundedFrame(float tx, float ty, float rx, float ry) => (x, y) =>
        InRoundedBox(x, y, 0, 0, 1, 1, rx, ry) && !InRoundedBox(x, y, tx, ty, 1 - tx, 1 - ty, rx - tx, ry - ty);

    private static Shape[] Shapes(Glyph glyph) => glyph switch
    {
        // |◀  previous decision
        Glyph.Back => new[] { Rect(0.2f, 0.22f, 0.3f, 0.78f), Tri(0.8f, 0.22f, 0.8f, 0.78f, 0.32f, 0.5f) },
        // |◀◀  the start of this turn, or the turn before
        Glyph.PrevTurn => new[] { Rect(0.1f, 0.24f, 0.18f, 0.76f), Tri(0.54f, 0.24f, 0.54f, 0.76f, 0.2f, 0.5f), Tri(0.88f, 0.24f, 0.88f, 0.76f, 0.54f, 0.5f) },
        // ▶▶|  the start of the next turn
        Glyph.NextTurn => new[] { Tri(0.12f, 0.24f, 0.12f, 0.76f, 0.46f, 0.5f), Tri(0.46f, 0.24f, 0.46f, 0.76f, 0.8f, 0.5f), Rect(0.82f, 0.24f, 0.9f, 0.76f) },
        // ▶
        Glyph.Play => new[] { Tri(0.28f, 0.18f, 0.28f, 0.82f, 0.82f, 0.5f) },
        // ‖
        Glyph.Pause => new[] { Rect(0.26f, 0.2f, 0.42f, 0.8f), Rect(0.58f, 0.2f, 0.74f, 0.8f) },
        // ▶|  next decision
        Glyph.Step => new[] { Tri(0.2f, 0.22f, 0.2f, 0.78f, 0.68f, 0.5f), Rect(0.7f, 0.22f, 0.8f, 0.78f) },
        // ▶▶  past a stuck step
        Glyph.Skip => new[] { Tri(0.12f, 0.24f, 0.12f, 0.76f, 0.5f, 0.5f), Tri(0.5f, 0.24f, 0.5f, 0.76f, 0.88f, 0.5f) },
        // a branch off the line: play on from here yourself (Take over)
        Glyph.TakeOver => new[] { Rect(0.22f, 0.16f, 0.34f, 0.84f), (Shape)((x, y) => MathF.Abs((x - 0.28f) + (y - 0.62f)) < 0.085f && x > 0.28f && x < 0.66f), Tri(0.52f, 0.2f, 0.84f, 0.2f, 0.8f, 0.5f) },
        // ≡  details
        Glyph.Details => new[] { Rect(0.2f, 0.26f, 0.8f, 0.34f), Rect(0.2f, 0.46f, 0.8f, 0.54f), Rect(0.2f, 0.66f, 0.8f, 0.74f) },
        // ⏏-like: arrow down into a tray (import)
        Glyph.Import => new[] { Rect(0.44f, 0.14f, 0.56f, 0.5f), Tri(0.26f, 0.46f, 0.74f, 0.46f, 0.5f, 0.7f), Rect(0.18f, 0.78f, 0.82f, 0.86f) },
        // two sheets (copy)
        Glyph.Copy => new[] { Rect(0.2f, 0.16f, 0.62f, 0.22f), Rect(0.2f, 0.16f, 0.26f, 0.7f), Rect(0.38f, 0.34f, 0.8f, 0.4f), Rect(0.38f, 0.34f, 0.44f, 0.86f), Rect(0.74f, 0.34f, 0.8f, 0.86f), Rect(0.38f, 0.8f, 0.8f, 0.86f) },
        // ✕
        Glyph.Close => new[] { (Shape)((x, y) => MathF.Abs(x - y) < 0.07f && x > 0.22f && x < 0.78f), (x, y) => MathF.Abs(x + y - 1) < 0.07f && x > 0.22f && x < 0.78f },
        // □□□  the floor strip (show or hide)
        Glyph.Floors => new[] { Rect(0.1f, 0.38f, 0.3f, 0.62f), Rect(0.4f, 0.38f, 0.6f, 0.62f), Rect(0.7f, 0.38f, 0.9f, 0.62f) },
        // a triangle down: a section shown; up: a section collapsed (the floor strip's header, 0.20.1)
        Glyph.Opened => new[] { Tri(0.22f, 0.34f, 0.78f, 0.34f, 0.5f, 0.7f) },
        Glyph.Closed => new[] { Tri(0.22f, 0.66f, 0.78f, 0.66f, 0.5f, 0.3f) },
        // a video tape: its case and two reels (the top bar's charm)
        Glyph.Tape => new[] { Rect(0.06f, 0.22f, 0.94f, 0.29f), Rect(0.06f, 0.71f, 0.94f, 0.78f), Rect(0.06f, 0.22f, 0.13f, 0.78f), Rect(0.87f, 0.22f, 0.94f, 0.78f),
            Ring(0.34f, 0.5f, 0.06f, 0.13f), Ring(0.66f, 0.5f, 0.06f, 0.13f), Rect(0.34f, 0.6f, 0.66f, 0.64f) },
        // a video cassette's body for the loading screen: its case, the label, the window the reels show through and
        // the tape's run between them (the two reels are Reel glyphs turned over it)
        Glyph.Cassette => new[] { Rect(0.02f, 0.2f, 0.98f, 0.225f), Rect(0.02f, 0.775f, 0.98f, 0.8f), Rect(0.02f, 0.2f, 0.045f, 0.8f), Rect(0.955f, 0.2f, 0.98f, 0.8f),
            Rect(0.12f, 0.27f, 0.88f, 0.285f), Rect(0.12f, 0.27f, 0.135f, 0.36f), Rect(0.865f, 0.27f, 0.88f, 0.36f),
            Rect(0.2f, 0.37f, 0.8f, 0.385f), Rect(0.2f, 0.615f, 0.8f, 0.63f), Rect(0.2f, 0.37f, 0.215f, 0.63f), Rect(0.785f, 0.37f, 0.8f, 0.63f),
            Rect(0.34f, 0.585f, 0.66f, 0.6f), Rect(0.3f, 0.7f, 0.7f, 0.715f) },
        // the tape's outline alone, drawn square and stretched to TapeArt.Aspect (1.6), so its sides are thinner here. 0.53.3:
        // the author's own drawing (a 154 x 94 frame, 6 thick, its corners rounded 7.2), in place of 0.21.3's thin square one
        Glyph.TapeFrame => new[] { RoundedFrame(6f / 154, 6f / 94, 7.2f / 154, 7.2f / 94) },
        // a cassette's hub, turned while loading: a ring with three teeth pointing in. 0.53.3: the author's own drawing (on a
        // 58 square: a ring from radius 22 to 28, teeth 7.9 wide from 6.6 to 22.4), in place of 0.21.2's six thin teeth
        Glyph.Reel => new[] { Ring(0.5f, 0.5f, 22f / 58, 28f / 58), HubTeeth(0.5f, 0.5f, 6.6f / 58, 22.4f / 58, 3.95f / 58, 3) },
        _ => Array.Empty<Shape>(),
    };
}

/// <summary>
/// A controller's or the keyboard's focus in one panel (the overlay during a replay): given to it when asked, and given
/// back when the focus was dropped (<see cref="GameFocus"/> says when), each time to its last focused control, or the
/// nearest one when that cannot take it. While the mouse is the input, nothing is taken.
/// </summary>
internal sealed class FocusKeeper
{
    private readonly Control _root;
    private readonly Func<Control?, Control?> _nearest;
    private Control? _last;

    /// <param name="nearest">The control to focus for the one that had the focus last (null: none had, or it is freed):
    /// itself while it can be used, else the nearest that can.</param>
    public FocusKeeper(Control root, Func<Control?, Control?> nearest)
    {
        _root = root;
        _nearest = nearest;
    }

    /// <summary>The panel's control that had the focus last, or null.</summary>
    public Control? Last => GodotObject.IsInstanceValid(_last) ? _last : null;

    /// <summary>The control with the focus, the panel's or not.</summary>
    public Control? Owner => GodotObject.IsInstanceValid(_root) ? _root.GetViewport()?.GuiGetFocusOwner() : null;

    /// <summary>Whether the panel has the focus; its control is kept for <see cref="Restore"/>.</summary>
    public bool Note()
    {
        if (!GodotObject.IsInstanceValid(_root) || _root.GetViewport()?.GuiGetFocusOwner() is not { } owner || !UiKit.Contains(_root, owner)) return false;
        _last = owner;
        return true;
    }

    /// <summary>The focus back to the panel's last focused control (the nearest to it when that is gone), once the panel is seen.</summary>
    public void Restore()
    {
        if (!GodotObject.IsInstanceValid(_root) || !_root.IsVisibleInTree()) return;
        Grab();
    }

    /// <summary>Focus now (the panel opened, or shown again by its key): where it was last (0.34.6; the default control before).</summary>
    public void Grab()
    {
        var target = _nearest(Last);
        target?.GrabFocus();
        _last = target;
    }

    /// <summary>A controller or keyboard-only play: the game's own input type, else (headless, no manager) always.</summary>
    public static bool WantsFocus()
    {
        try
        {
            var type = MegaCrit.Sts2.Core.Nodes.CommonUi.NControllerManager.Instance?.InputType;
            return type == null || type != InputType.MouseAndKeyboard || ForceFocus;
        }
        catch { return true; }
    }

    /// <summary>The headless UI check holds focus whatever the input type.</summary>
    public static bool ForceFocus { get; set; }
}
