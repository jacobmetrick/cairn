using Godot;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Nodes.CommonUi;

namespace CairnPlayback;

/// <summary>
/// A controller and the mouse in a box of ours that is a window of its own: Open from link and Import (0.57.1). While such a box is up every
/// input goes to it and nothing in the game's window hears one. The game turns a controller's buttons into its actions there (A into select), so
/// the box got only the raw buttons, which press nothing; and it sees there that the mouse is used again, so the cursor, hidden
/// while a controller or the keys are the input, stayed hidden. Found by the user (2026-12-24): a box nothing but Escape would close.
/// </summary>
internal static class BoxInput
{
    /// <param name="godots">The box's buttons are Godot's own, which take <c>ui_accept</c> and not the game's select.</param>
    public static void Follow(Window box, bool godots)
    {
        box.WindowInput += e =>
        {
            try { Pass(box, e, godots); }
            catch (Exception ex) { ModEntry.LogError("a box's input: " + ex.Message); }
        };
    }

    private static void Pass(Window box, InputEvent e, bool godots)
    {
        if (e is InputEventMouse)
        {
            bool used = e is InputEventMouseButton || e is InputEventMouseMotion m && m.Relative.LengthSquared() > 4;
            if (used && NControllerManager.Instance is { InputType: not InputType.MouseAndKeyboard } manager) manager.ForceMouseMode();
            return;
        }
        // The game's own turning of a button into an action, the player's bindings and Steam Input included; the action comes back here.
        if (e is not InputEventKey) NInputManager.Instance?._UnhandledInput(e);
        if (e is not InputEventAction action) return;
        if (!godots || action.Action != MegaInput.select) return;
        bool pressed = action.Pressed;
        Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(box) && box.Visible) box.PushInput(new InputEventAction { Action = "ui_accept", Pressed = pressed });
        }).CallDeferred();
    }
}
