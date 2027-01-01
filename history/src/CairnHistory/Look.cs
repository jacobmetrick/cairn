using Cairn.Mods;
using Godot;
using MegaCrit.Sts2.Core.ControllerInput;

namespace CairnHistory;

/// <summary>The colours and small parts the screen is built from: plain Godot controls, each reached and pressed by a controller or the keyboard too.</summary>
internal static class Look
{
    public static readonly Color Gold = ModsScreenPanel.Gold, Cream = ModsScreenPanel.Cream, Muted = new(0.62f, 0.68f, 0.74f);
    public static readonly Color Green = new(0.50f, 0.86f, 0.36f), Red = new(1f, 0.43f, 0.38f);
    private static readonly Color Back = new(0.055f, 0.075f, 0.11f, 0.94f), Edge = new(0.29f, 0.34f, 0.42f);

    public static StyleBoxFlat Box(Color back, Color edge, int sides, int ends, int border = 2)
    {
        var style = new StyleBoxFlat { BgColor = back, BorderColor = edge, ContentMarginLeft = sides, ContentMarginRight = sides, ContentMarginTop = ends, ContentMarginBottom = ends };
        style.SetBorderWidthAll(border);
        style.SetCornerRadiusAll(8);
        return style;
    }

    public static PanelContainer Panel(string name, int margin = 20)
    {
        var panel = new PanelContainer { Name = name, MouseFilter = Control.MouseFilterEnum.Stop };
        panel.AddThemeStyleboxOverride("panel", Box(Back, Edge, margin, margin));
        return panel;
    }

    public static T Named<T>(T node, string name) where T : Node { node.Name = name; return node; }

    public static Label Label(string text, int size, Color color, bool bold = false, bool wrap = false)
    {
        var label = TextsInGame.Label(text, bold ? ModsScreenPanel.Bold : ModsScreenPanel.Regular, size, color, wrap);
        label.MouseFilter = Control.MouseFilterEnum.Ignore;
        return label;
    }

    public static VBoxContainer Column(int gap)
    {
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", gap);
        return box;
    }

    public static HBoxContainer Row(int gap)
    {
        var box = new HBoxContainer();
        box.AddThemeConstantOverride("separation", gap);
        return box;
    }

    public static HFlowContainer Flow(int gap)
    {
        var box = new HFlowContainer();
        box.AddThemeConstantOverride("h_separation", gap);
        box.AddThemeConstantOverride("v_separation", gap);
        return box;
    }

    /// <param name="on">Looks chosen: a filter's value, the panel that is open.</param>
    public static Button Button(string name, string text, Action pressed, bool on = false, Texture2D? icon = null, int size = 22)
    {
        var button = new Button { Name = name, Text = text, AccessibilityName = text, FocusMode = Control.FocusModeEnum.All, Icon = icon, MouseDefaultCursorShape = Control.CursorShape.PointingHand };
        if (ModsScreenPanel.Regular is { } font) button.AddThemeFontOverride("font", font);
        button.AddThemeFontSizeOverride("font_size", size);
        button.AddThemeConstantOverride("h_separation", 10);
        button.FocusEntered += () => button.AddThemeColorOverride("font_color", Gold);
        button.FocusExited += () => button.AddThemeColorOverride("font_color", (bool)button.GetMeta("on") ? Gold : Cream);
        Choose(button, on);
        Wire(button, pressed);
        return button;
    }

    public static void Choose(Button button, bool on)
    {
        button.SetMeta("on", on);
        button.AddThemeStyleboxOverride("normal", Box(on ? new Color(0.22f, 0.19f, 0.10f, 0.95f) : new Color(0.08f, 0.10f, 0.14f, 0.95f), on ? Gold : Edge, 14, 6));
        foreach (string look in new[] { "hover", "pressed", "hover_pressed" }) button.AddThemeStyleboxOverride(look, Box(new Color(0.17f, 0.20f, 0.27f, 0.98f), Gold, 14, 6));
        // Not to be mistaken for one that is chosen.
        button.AddThemeStyleboxOverride("focus", Box(new Color(0.27f, 0.32f, 0.43f), Cream, 14, 6, 3));
        foreach (string look in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color" }) button.AddThemeColorOverride(look, on || look == "font_hover_color" ? Gold : Cream);
    }

    /// <summary>A small sign on something else, with a dark edge so that it is seen on any ground.</summary>
    /// <param name="ground">The dark edge, where the picture itself, made larger, is none: one that is hollow.</param>
    public static TextureRect Sign(Texture2D picture, Color color, Texture2D? ground = null)
    {
        // ExpandMode before Position and Size: Godot keeps the least size it finds at the first of them, which is the picture's own without it.
        var sign = new TextureRect { Texture = picture, Modulate = color, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, Size = new Vector2(24, 24), StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        var dark = new TextureRect { Texture = ground ?? picture, SelfModulate = new Color(0, 0, 0, 0.85f), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, Position = new Vector2(-3, -3), Size = new Vector2(30, 30), StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = Control.MouseFilterEnum.Ignore, ShowBehindParent = true };
        sign.AddChild(dark);
        return sign;
    }

    /// <summary>A line to type in.</summary>
    public static LineEdit Field(string name, string says, float width)
    {
        var field = new LineEdit { Name = name, PlaceholderText = says, AccessibilityName = says, CustomMinimumSize = new Vector2(width, 0), ClearButtonEnabled = true, MaxLength = 1000 };
        if (ModsScreenPanel.Regular is { } font) field.AddThemeFontOverride("font", font);
        field.AddThemeFontSizeOverride("font_size", 20);
        field.AddThemeColorOverride("font_color", Cream);
        field.AddThemeColorOverride("font_placeholder_color", new Color(Muted, 0.7f));
        field.AddThemeStyleboxOverride("normal", Box(new Color(0.03f, 0.04f, 0.06f, 0.95f), Edge, 12, 6));
        field.AddThemeStyleboxOverride("focus", Box(new Color(0, 0, 0, 0), Cream, 12, 6, 3));
        // The arrows only pass over it. The game's confirm starts the typing, and Enter ends it.
        field.GuiInput += e => { if (!field.IsEditing() && IsConfirm(e)) { field.AcceptEvent(); field.Edit(); } };
        return field;
    }

    /// <summary>To write several lines on.</summary>
    public static TextEdit Paper(string name, string says)
    {
        var paper = new TextEdit { Name = name, PlaceholderText = says, AccessibilityName = says, WrapMode = TextEdit.LineWrappingMode.Boundary };
        if (ModsScreenPanel.Regular is { } font) paper.AddThemeFontOverride("font", font);
        paper.AddThemeFontSizeOverride("font_size", 22);
        paper.AddThemeColorOverride("font_color", Cream);
        paper.AddThemeStyleboxOverride("normal", Box(new Color(0.03f, 0.04f, 0.06f, 0.95f), Edge, 12, 10));
        paper.AddThemeStyleboxOverride("focus", Box(new Color(0, 0, 0, 0), Cream, 12, 10));
        return paper;
    }

    /// <summary>Text that can be pressed, without a frame until it is pointed at: a column's title, the seed.</summary>
    public static Button Plain(string name, string text, Action pressed, Color color, int size)
    {
        var button = Button(name, text, pressed, size: size);
        button.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
        foreach (string look in new[] { "hover", "pressed", "focus", "hover_pressed" }) button.AddThemeStyleboxOverride(look, Box(new Color(1, 1, 1, 0.07f), new Color(Gold, 0.6f), 0, 0, 1));
        button.AddThemeColorOverride("font_color", color);
        button.FocusExited += () => button.AddThemeColorOverride("font_color", color);
        return button;
    }

    /// <summary>The game's confirm (a controller, the keyboard) beside the mouse and Godot's own ui_accept.</summary>
    private static void Wire(BaseButton button, Action pressed)
    {
        button.Pressed += pressed;
        button.GuiInput += e =>
        {
            if (!IsConfirm(e) || e.IsActionPressed("ui_accept")) return;
            button.AcceptEvent();
            pressed();
        };
    }

    public static bool IsConfirm(InputEvent e) => e is not InputEventMouse && (e.IsActionPressed(MegaInput.select, allowEcho: false) || e.IsActionPressed("ui_accept", allowEcho: false));

    /// <summary>Where the arrow keys and a controller go from a control. Null: they stay. Without it Godot takes whatever is nearest, such as the list below what lies over it. Both must be in the tree.</summary>
    public static void Ways(Control from, Control? left, Control? up, Control? right, Control? down)
    {
        (from.FocusNeighborLeft, from.FocusNeighborTop) = ((left ?? from).GetPath(), (up ?? from).GetPath());
        (from.FocusNeighborRight, from.FocusNeighborBottom) = ((right ?? from).GetPath(), (down ?? from).GetPath());
    }

    /// <summary>The ways from the control that has the focus to those around it in the same part of the page (<see cref="Steps"/>), and out of it where there is none on that side. For parts whose controls come, go and wrap: asked in each frame.</summary>
    public static void Steer(Control focused, Control part, Control? left, Control? up, Control? right, Control? down)
    {
        var others = Pressable(part).Where(c => c != focused).ToList();
        var places = others.Select(PlaceOf).ToList();
        var from = PlaceOf(focused);
        Control? To(Way way, Control? without) => Steps.Next(from, places, way) is { } next ? others[next] : without;
        Ways(focused, To(Way.Left, left), To(Way.Up, up), To(Way.Right, right), To(Way.Down, down));

        static Place PlaceOf(Control c) { var r = c.GetGlobalRect(); return new Place(r.Position.X, r.Position.Y, r.End.X, r.End.Y); }
    }

    /// <summary>All that can have the focus now, from the top.</summary>
    public static IEnumerable<Control> Pressable(Node of) => of.GetChildren().OfType<Control>().Where(c => c.Visible).SelectMany(c => c.FocusMode == Control.FocusModeEnum.All ? Pressable(c).Prepend(c) : Pressable(c));

    /// <summary>Takes the children away now, not at the end of the frame, so that new ones can have their names.</summary>
    public static void Empty(Node of)
    {
        foreach (var child in of.GetChildren()) { of.RemoveChild(child); child.QueueFree(); }
    }

    // ---- Drawn here, as the game's fonts need not have such characters ----

    private static Texture2D? _funnel, _open, _shut, _lines, _tiles, _person, _cross, _smallCross;

    public static Texture2D Funnel => _funnel ??= Draw(30, (x, y) => y is > 0.12f and < 0.88f && Math.Abs(x - 0.5f) < (y < 0.52f ? 0.42f - (y - 0.12f) * 0.85f : 0.08f) && (y < 0.76f || y - 0.76f < 0.58f - x));
    private static Texture2D? _star, _noStar, _page;
    public static Texture2D Star => _star ??= Draw(26, (x, y) => InStar(x, y, 0.47f));
    public static Texture2D NoStar => _noStar ??= Draw(26, (x, y) => InStar(x, y, 0.47f) && !InStar(x, y, 0.31f));
    /// <summary>There is a note.</summary>
    public static Texture2D Page => _page ??= Draw(24, (x, y) => x is > 0.16f and < 0.84f && y is > 0.06f and < 0.94f && !(x is > 0.27f and < 0.73f && (Math.Abs(y - 0.28f) < 0.045f || Math.Abs(y - 0.5f) < 0.045f || Math.Abs(y - 0.72f) < 0.045f)));

    private static bool InStar(float x, float y, float size)
    {
        // Five lines, and inside of at least four.
        int inside = 0;
        for (int i = 0; i < 5; i++)
        {
            float turn = MathF.Tau * i / 5 + MathF.PI / 2;
            if ((x - 0.5f) * MathF.Cos(turn) + (y - 0.53f) * MathF.Sin(turn) < size * 0.382f) inside++;
        }
        return inside >= 4 && (x - 0.5f) * (x - 0.5f) + (y - 0.53f) * (y - 0.53f) < size * size;
    }

    private static Texture2D? _tape, _tapeGround, _play, _plus;
    /// <summary>
    /// There is a tape: a frame and two dots. The author's own drawing, a simpler one than Playback's full tape (TapeArt) for small sizes. On 154 x 94: the frame's line 11 thick,
    /// its corners rounded 12.5 outside and 1.5 inside; the dots' radius 16, their centres 29.36 to the left and right of the middle. For the Recorder's icon too, when it gets one.
    /// </summary>
    public static Texture2D Tape => _tape ??= Draw(48, (x, y) => InTape((x - 0.5f) * 168, (y - 0.5f) * 168)); // 22 wide on a sign of 24; twice as fine, for large screens
    /// <summary>The dark ground of <see cref="Tape"/>, 1.5 wider on each side: without it, what lies below shows through the frame.</summary>
    public static Texture2D TapeGround => _tapeGround ??= Draw(60, (x, y) => InBox((x - 0.5f) * 210, (y - 0.5f) * 210, 175, 115, 23));
    private static bool InTape(float x, float y) => InBox(x, y, 154, 94, 12.5f) && !InBox(x, y, 132, 72, 1.5f) || (Math.Abs(x) - 29.36f) * (Math.Abs(x) - 29.36f) + y * y < 16 * 16;
    /// <summary>In a box with round corners, from its middle.</summary>
    private static bool InBox(float x, float y, float width, float height, float round)
    {
        float a = Math.Max(Math.Abs(x) - width / 2 + round, 0), b = Math.Max(Math.Abs(y) - height / 2 + round, 0);
        return a * a + b * b < round * round;
    }
    public static Texture2D Play => _play ??= Draw(24, (x, y) => x is > 0.18f and < 0.9f && Math.Abs(y - 0.5f) < (0.9f - x) * 0.62f);
    public static Texture2D Chain => _chain ??= Draw(26, (x, y) => InRing(x + 0.17f, y - 0.17f) || InRing(x - 0.17f, y + 0.17f) || Math.Abs(x + y - 1) < 0.1f && Math.Abs(x - y) < 0.34f);
    private static Texture2D? _chain;
    /// <summary>A link of a chain, from its middle, lying from the lower left to the upper right.</summary>
    private static bool InRing(float x, float y)
    {
        float along = Math.Max(Math.Abs(x - y) / 1.414f - 0.09f, 0), across = (x + y - 1) / 1.414f, far = MathF.Sqrt(along * along + across * across);
        return far is > 0.1f and < 0.2f;
    }
    public static Texture2D Plus => _plus ??= Draw(28, (x, y) => Math.Abs(x - 0.5f) < 0.07f && y is > 0.12f and < 0.88f || Math.Abs(y - 0.5f) < 0.07f && x is > 0.12f and < 0.88f);

    /// <summary>For the runs as a list, and as a grid.</summary>
    public static Texture2D Lines => _lines ??= Draw(28, (x, y) => x is > 0.1f and < 0.9f && (Math.Abs(y - 0.22f) < 0.06f || Math.Abs(y - 0.5f) < 0.06f || Math.Abs(y - 0.78f) < 0.06f));
    public static Texture2D Tiles => _tiles ??= Draw(28, (x, y) => Math.Abs(x * 3 % 1 - 0.5f) < 0.33f && Math.Abs(y * 3 % 1 - 0.5f) < 0.33f);
    /// <summary>Head and shoulders, for co-op.</summary>
    public static Texture2D Person => _person ??= Draw(20, (x, y) => (x - 0.5f) * (x - 0.5f) + (y - 0.3f) * (y - 0.3f) < 0.042f || y is > 0.55f and < 0.92f && (x - 0.5f) * (x - 0.5f) / 0.14f + (y - 0.92f) * (y - 0.92f) / 0.137f < 1);
    /// <summary>Of a section that shows what is in it, and of one that hides it.</summary>
    public static Texture2D Open => _open ??= Draw(18, (x, y) => y is > 0.28f and < 0.78f && Math.Abs(x - 0.5f) < (0.78f - y) * 0.85f);
    public static Texture2D Shut => _shut ??= Draw(18, (x, y) => x is > 0.28f and < 0.78f && Math.Abs(y - 0.5f) < (0.78f - x) * 0.85f);
    public static Texture2D Cross => _cross ??= Draw(26, X);
    public static Texture2D SmallCross => _smallCross ??= Draw(16, X);

    private static bool X(float x, float y) => x is > 0.14f and < 0.86f && y is > 0.14f and < 0.86f && (Math.Abs(x - y) < 0.09f || Math.Abs(x + y - 1) < 0.09f);

    private static Texture2D Draw(int size, Func<float, float, bool> inside)
    {
        const int fine = 4;
        var image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int hits = 0;
                for (int i = 0; i < fine * fine; i++) if (inside((x + (i % fine + 0.5f) / fine) / size, (y + (i / fine + 0.5f) / fine) / size)) hits++;
                image.SetPixel(x, y, new Color(Cream, hits / (float)(fine * fine)));
            }
        return ImageTexture.CreateFromImage(image);
    }
}
