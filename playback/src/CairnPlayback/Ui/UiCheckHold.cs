using Godot;

namespace CairnPlayback;

/// <summary>
/// <c>hold:NAME[:picture]</c>: the left mouse button pressed and held over the overlay's button NAME, through the game's
/// input (<see cref="Input.ParseInputEvent"/>, as a window's mouse), so the button's look while held is what a player
/// sees: its draw mode, the style box Godot draws for it, its tint, its scale and whether a focus box is drawn over it.
/// Then the mouse leaves the button and is let go there, so the button does not fire. A usable button must look held
/// (drawn darker, smaller, no focus box over it) and as before again after; a greyed-out one must not change at all.
/// With <c>picture</c> (and <c>-Windowed</c>) a picture of the window is taken while held.
/// </summary>
internal static partial class UiCheck
{
    private static async Task<string?> HoldAsync(string arg)
    {
        var parts = arg.Split(':');
        string name = parts[0];
        bool picture = parts.Skip(1).Contains("picture");
        if (Find<Button>(name) is not { } b) return $"no button {name}";

        Vector2 at = WindowPoint(b, b.Size * 0.5f);
        Vector2 away = WindowPoint(b, new Vector2(b.Size.X * 0.5f, -b.Size.Y * 4f));
        Mouse(new InputEventMouseMotion { Position = at, GlobalPosition = at });
        await Frames(4);
        var rest = Look(b);
        Mouse(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = at, GlobalPosition = at, ButtonMask = MouseButtonMask.Left });
        await Frames(8);
        var held = Look(b);
        if (picture) await DoAsync(null!, "picture", "");
        Mouse(new InputEventMouseMotion { Position = away, GlobalPosition = away, ButtonMask = MouseButtonMask.Left });
        await Frames(2);
        Mouse(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = away, GlobalPosition = away });
        await Frames(15);
        var after = Look(b);
        Write($"  hold {name}{(b.Disabled ? " (disabled)" : "")}: rest {rest}; held {held}; after {after}");

        if (b.Disabled) return held.Same(rest) ? null : $"{name} is greyed out but looks pressed while held";
        if (held.Same(rest)) return $"{name} looks the same held as at rest ({held})";
        if (held.Tint.R + held.Tint.G + held.Tint.B > 1.8f) return $"{name} is not drawn clearly darker while held (at most 60% brightness) ({held})";
        if (MathF.Min(held.Scale.X, held.Scale.Y) > 0.95f || held.Scale.X >= 1f) return $"{name} does not shrink while held ({held})";
        if (held.FocusBox) return $"{name} draws its focus box over the held look ({held})";
        if (after.Tint != Colors.White || after.Scale.X < rest.Scale.X - 0.001f) return $"{name} keeps the held look after the release ({after})";
        return null;
    }

    private readonly record struct ButtonLook(BaseButton.DrawMode Mode, string Box, StyleBox? Style, bool Sunk, Vector2 Scale, Color Tint, bool FocusBox)
    {
        public bool Same(ButtonLook o) => Style == o.Style && Scale.IsEqualApprox(o.Scale) && Tint.IsEqualApprox(o.Tint) && FocusBox == o.FocusBox;
        public override string ToString() =>
            $"{Mode} '{Box}'{(Sunk ? " (pressed style)" : "")} tint {Tint.R:0.##}/{Tint.G:0.##}/{Tint.B:0.##} scale {Scale.X:0.###}x{Scale.Y:0.###}{(FocusBox ? " focus box" : "")}";
    }

    /// <summary>What a Button draws now: the style box of its draw mode (as Godot's Button picks it), its own tint, its
    /// scale, and the focus box Godot draws over it when it has the focus.</summary>
    private static ButtonLook Look(Button b)
    {
        var mode = b.GetDrawMode();
        string box = mode switch
        {
            BaseButton.DrawMode.Hover => "hover",
            BaseButton.DrawMode.Pressed => "pressed",
            BaseButton.DrawMode.HoverPressed => b.HasThemeStylebox("hover_pressed") ? "hover_pressed" : "pressed",
            BaseButton.DrawMode.Disabled => "disabled",
            _ => "normal",
        };
        var style = b.GetThemeStylebox(box);
        var pressed = b.GetThemeStylebox("pressed");
        bool focusBox = b.HasFocus() && b.GetThemeStylebox("focus") is { } f && f is not StyleBoxEmpty;
        return new ButtonLook(mode, box, style, style != null && style == pressed, b.Scale, b.SelfModulate, focusBox);
    }

    private static Vector2 WindowPoint(Control c, Vector2 local) =>
        c.GetViewport().GetFinalTransform() * (c.GetGlobalTransformWithCanvas() * local);

    private static void Mouse(InputEvent e) => Input.ParseInputEvent(e);
}
