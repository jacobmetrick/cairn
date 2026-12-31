using Godot;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Nodes.CommonUi;

namespace CairnHistory;

/// <summary>
/// Something that lies over a page for a moment: the sort choices, a note. While it is open, Escape and a controller's back close it and not the page, and so
/// does a press anywhere else. Heard from the window, as by mouse nothing has the focus. The page's back button hears nothing meanwhile.
/// </summary>
internal sealed class Popup
{
    private readonly Page _page;
    private readonly Control _content;
    private readonly Control _beside = new() { Visible = false };
    private readonly Callable _windowInput;

    /// <summary>Open, or closed, whichever way.</summary>
    public event Action<bool>? Turned;
    public bool IsOpen => _content.Visible;

    /// <param name="shade">How dark the page gets behind it.</param>
    public Popup(Page page, Control content, float shade = 0)
    {
        (_page, _content) = (page, content);
        content.Visible = false;
        _windowInput = Callable.From<InputEvent>(e => { if (e.IsActionReleased(MegaInput.cancel)) HistoryScreen.Safely("closing", Close); });
        _beside.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        if (shade > 0)
        {
            var dark = new ColorRect { Color = new Color(0, 0, 0, shade), MouseFilter = Control.MouseFilterEnum.Ignore };
            dark.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _beside.AddChild(dark);
        }
        _beside.GuiInput += e => { if (e is InputEventMouseButton { Pressed: true }) { _beside.AcceptEvent(); Close(); } };
        page.AddChild(_beside);
        page.AddChild(content);
        page.TreeExiting += () => HistoryScreen.Safely("leaving", () => Hear(false));
        page.VisibilityChanged += () => { if (!page.Visible) HistoryScreen.Safely("leaving", Close); };
    }

    public void Open()
    {
        if (IsOpen) return;
        _beside.Visible = _content.Visible = true;
        Hear(true);
        Turned?.Invoke(true);
    }

    public void Close()
    {
        if (!IsOpen) return;
        _beside.Visible = _content.Visible = false;
        Hear(false);
        Turned?.Invoke(false);
    }

    private void Hear(bool on)
    {
        if (_page.GetWindow() is { } window)
        {
            bool heard = window.IsConnected(Window.SignalName.WindowInput, _windowInput);
            if (on && !heard) window.Connect(Window.SignalName.WindowInput, _windowInput);
            if (!on && heard) window.Disconnect(Window.SignalName.WindowInput, _windowInput);
        }
        if (on) NHotkeyManager.Instance?.AddBlockingScreen(_content);
        else NHotkeyManager.Instance?.RemoveBlockingScreen(_content);
    }

    /// <summary>Gives a control the focus, unless the mouse is used: then nothing is to be marked.</summary>
    public static void Focus(Control control)
    {
        if (NControllerManager.Instance?.IsUsingDirectionalNavigation == true) control.GrabFocus();
    }
}
