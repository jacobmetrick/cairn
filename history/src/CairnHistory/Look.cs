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

    /// <param name="solid">Nothing below it shines through.</param>
    public static PanelContainer Panel(string name, int margin = 20, bool solid = false)
    {
        var panel = new PanelContainer { Name = name, MouseFilter = Control.MouseFilterEnum.Stop };
        panel.AddThemeStyleboxOverride("panel", Box(solid ? new Color(Back, 1) : Back, Edge, margin, margin));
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
        foreach (string look in new[] { "hover", "pressed", "focus", "hover_pressed" }) button.AddThemeStyleboxOverride(look, Box(new Color(0.17f, 0.20f, 0.27f, 0.98f), Gold, 14, 6));
        foreach (string look in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color" }) button.AddThemeColorOverride(look, on || look == "font_hover_color" ? Gold : Cream);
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

    /// <summary>Takes the children away now, not at the end of the frame, so that new ones can have their names.</summary>
    public static void Empty(Node of)
    {
        foreach (var child in of.GetChildren()) { of.RemoveChild(child); child.QueueFree(); }
    }

    // ---- Drawn here, as the game's fonts need not have such characters ----

    private static Texture2D? _funnel, _lines, _cross, _smallCross;

    public static Texture2D Funnel => _funnel ??= Draw(30, (x, y) => y is > 0.12f and < 0.88f && Math.Abs(x - 0.5f) < (y < 0.52f ? 0.42f - (y - 0.12f) * 0.85f : 0.08f) && (y < 0.76f || y - 0.76f < 0.58f - x));
    public static Texture2D Lines => _lines ??= Draw(30, (x, y) => x is > 0.1f and < 0.9f && (Math.Abs(y - 0.24f) < 0.055f || Math.Abs(y - 0.5f) < 0.055f || Math.Abs(y - 0.76f) < 0.055f) && Math.Abs(x - 0.25f) > 0.05f);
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
