using Godot;

namespace CairnPlayback;

/// <summary>
/// <c>hold:NAME[:picture][:fire]</c> (fire: let go over the key, and Step must move one decision): the left mouse button pressed and held over the overlay's button NAME, through the game's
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
        bool fire = parts.Skip(1).Contains("fire");
        int? before = ReplaySession.Current?.Controller?.CurrentDecision;
        if (Find<Button>(name) is not { } b) return $"no button {name}";

        // As a player with a mouse: the mouse is the input and the check does not hold the focus, so the overlay lets go of
        // the focus as it does in a window (a press that lost the focus at once ended the held look, 0.46.5).
        bool forced = FocusKeeper.ForceFocus;
        FocusKeeper.ForceFocus = false;
        MegaCrit.Sts2.Core.Nodes.CommonUi.NControllerManager.Instance?.ForceMouseMode();
        Vector2 at = WindowPoint(b, b.Size * 0.5f);
        Vector2 away = WindowPoint(b, new Vector2(b.Size.X * 0.5f, -b.Size.Y * 4f));
        Mouse(new InputEventMouseMotion { Position = at, GlobalPosition = at });
        await Frames(4);
        var rest = Look(b);
        Mouse(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = at, GlobalPosition = at, ButtonMask = MouseButtonMask.Left });
        await Frames(8);
        var held = Look(b);
        if (picture) await DoAsync(null!, "picture", "");
        if (!fire)
        {
            Mouse(new InputEventMouseMotion { Position = away, GlobalPosition = away, ButtonMask = MouseButtonMask.Left });
            await Frames(2);
        }
        var upAt = fire ? at : away;
        Mouse(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = upAt, GlobalPosition = upAt });
        await Frames(15);
        if (fire)
        {
            if (await SettledAsync() is { } notSettled) { FocusKeeper.ForceFocus = forced; return notSettled; }
            Mouse(new InputEventMouseMotion { Position = away, GlobalPosition = away });
            await Frames(15);
        }
        var after = Look(b);
        FocusKeeper.ForceFocus = forced;
        int? afterDecision = ReplaySession.Current?.Controller?.CurrentDecision;
        Write($"  hold {name}{(b.Disabled ? " (disabled)" : "")}: rest {rest}; held {held}; after {after}; decision {before} -> {afterDecision}");
        // Let go over the key (fire): Step must move exactly one decision; let go away from it, nothing may happen.
        if (fire && name == "CairnStep" && afterDecision != before + 1) return $"{name} let go over it moved the replay from decision {before} to {afterDecision}, not one";
        if (!fire && afterDecision != before) return $"{name} let go away from it still acted (decision {before} -> {afterDecision})";

        if (b.Disabled) return held.Same(rest) ? null : $"{name} is greyed out but looks pressed while held";
        if (held.Same(rest)) return $"{name} looks the same held as at rest ({held})";
        // Held is the skin's pushed-in look, a latched key's (Play while playing; the user's choice of 2026-12-17).
        var pushed = OverlaySkins.PushedLookOf(b);
        if (!held.Scale.IsEqualApprox(pushed.Scale) || !held.Tint.IsEqualApprox(pushed.Tint))
            return $"{name} held is not the skin's pushed-in look (scale {pushed.Scale.X:0.###}x{pushed.Scale.Y:0.###}, tint {pushed.Tint.R:0.##}) ({held})";
        if (held.Scale.X >= 1f && held.Scale.Y >= 1f) return $"{name} does not sink while held ({held})";
        if (!held.Sunk && held.Tint.R + held.Tint.G + held.Tint.B > 2.4f) return $"{name} held neither draws its pressed style nor is darker ({held})";
        if (held.FocusBox) return $"{name} draws its focus box over the held look ({held})";
        if (!fire && (!after.Tint.IsEqualApprox(rest.Tint) || !after.Scale.IsEqualApprox(rest.Scale))) return $"{name} keeps the held look after the release ({after})";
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
