using Godot;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Nodes.CommonUi;

namespace CairnPlayback;

/// <summary>
/// <c>boxpad</c> (0.57.1): Open from link and Import with a controller's own buttons, through the game's input as a real one's (not the
/// actions the game makes of them, which <c>nav:</c> pushes: those worked while no controller did), then the mouse moved in the box.
/// </summary>
internal static partial class UiCheck
{
    private static async Task<string?> BoxPadAsync()
    {
        const string link = "https://example.com/tape.cairn";
        if (RunHistoryTapes.Screen is not { } screen) return "Run History is not open";
        async Task Pad(JoyButton b)
        {
            Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = b, Pressed = true });
            await Frames(4);
            Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = b, Pressed = false });
            await Frames(4);
        }
        async Task<Window?> Open(string button, string box)
        {
            Find<Button>(button)!.GrabFocus();
            await Pad(JoyButton.A);
            await Frames(3);
            return screen.GetChildren().OfType<Window>().FirstOrDefault(w => w.Visible && (w is FileDialog) == (box != LinkBox.BoxName));
        }
        string Focus(Window w) => w.GuiGetFocusOwner()?.Name ?? "none";
        try
        {
            await DoAsync(null!, "padmode", "");
            LinkBox.ClipboardForCheck = link;
            if (await Open(RunHistoryTapes.LinkName, LinkBox.BoxName) is not { } box) return "A did not open the link box";
            if (Focus(box) != LinkBox.PasteName) return $"the box opened with the focus on {Focus(box)}";
            await Pad(JoyButton.A);
            if (Find<LineEdit>(LinkBox.FieldName)!.Text != link) return "A on Paste put nothing in the field";
            if (Focus(box) != LinkBox.DownloadName) return $"after Paste the focus is on {Focus(box)}";
            await Pad(JoyButton.DpadRight);
            if (Focus(box) != LinkBox.CancelName) return $"right from Download went to {Focus(box)}";
            await Pad(JoyButton.A);
            if (LinkBox.IsOpen) return "A on Cancel left the box open";
            if (await Open(RunHistoryTapes.LinkName, LinkBox.BoxName) is null) return "A did not open the link box again";
            await Pad(JoyButton.B);
            if (LinkBox.IsOpen) return "B left the box open";
            if (!screen.IsVisibleInTree()) return "B closed Run History with the box";
            foreach (var (button, name) in new[] { (RunHistoryTapes.LinkName, LinkBox.BoxName), (RunHistoryTapes.ImportName, "CairnImportDialog") })
            {
                await DoAsync(null!, "padmode", "");
                if (await Open(button, name) is not { } w) return $"A did not open {name}";
                foreach (var at in new[] { (Vector2)w.Position + (Vector2)w.Size / 2, new Vector2(5, 5) }) // over the box, and beside it
                {
                    await DoAsync(null!, "padmode", "");
                    Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at, Relative = new Vector2(20, 0), Velocity = new Vector2(400, 0) });
                    await Frames(4);
                    if (NControllerManager.Instance!.InputType != InputType.MouseAndKeyboard) return $"{name}: the mouse at {at} is not taken for the input";
                }
                if (Input.MouseMode == Input.MouseModeEnum.Hidden) return $"{name}: the cursor stayed hidden";
                await Pad(JoyButton.B);
                if (w.Visible) return $"B left {name} open";
                if (!screen.IsVisibleInTree()) return $"B closed Run History with {name}";
            }
            // Godot's own buttons in Import.
            await DoAsync(null!, "padmode", "");
            if (await Open(RunHistoryTapes.ImportName, "CairnImportDialog") is not FileDialog files) return "A did not open Import again";
            files.GetCancelButton().GrabFocus();
            await Pad(JoyButton.A);
            if (files.Visible) return "A on Import's Cancel left it open";
            return screen.IsVisibleInTree() ? null : "Run History went with Import";
        }
        finally
        {
            LinkBox.ClipboardForCheck = null;
            LinkBox.Close();
            NControllerManager.Instance?.ForceMouseMode();
        }
    }
}
