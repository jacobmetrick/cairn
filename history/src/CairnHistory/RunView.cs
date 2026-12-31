using Cairn.Mods;
using Godot;
using MegaCrit.Sts2.Core.ControllerInput;

namespace CairnHistory;

/// <summary>
/// The runs, one below the other (<see cref="RunTable"/>) or as faces side by side (<see cref="RunGrid"/>). Only what is in view exists, so a thousand runs
/// cost what twenty do. It takes the focus as a whole: the arrows move from run to run, confirm opens one, and a step past the first or last leaves it.
/// </summary>
internal abstract class RunView
{
    /// <summary>What shows a run. It is used again for another one when its own is scrolled out of view.</summary>
    protected abstract class Item
    {
        public int At = -1;
        public abstract Control Root { get; }
    }

    /// <summary>Room below the last run, when it has to be scrolled: the back button over its foot then covers no run at its end.</summary>
    private const float Under = 96;

    private readonly ScrollContainer _scroll = new() { SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FocusMode = Control.FocusModeEnum.None };
    private readonly Label _empty = Look.Label("", 24, Look.Muted, wrap: true);
    private readonly List<Item> _items = [];
    private int _cursor, _hover = -1;

    protected Control Content { get; } = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
    protected IReadOnlyList<LocalRun> Runs { get; private set; } = [];
    protected RunSort Sort { get; private set; }

    public PanelContainer Root { get; }
    public LocalRun? Open { get; private set; }
    /// <summary>The run the cursor is on.</summary>
    public LocalRun? Current => _cursor < Runs.Count ? Runs[_cursor] : null;

    /// <summary>A run was chosen by a click or the confirm button.</summary>
    public event Action<LocalRun>? Picked;
    /// <summary>A step up from the first line, from this place on the screen.</summary>
    public event Action<float>? LeftUp;
    /// <summary>The run below the mouse or the cursor. Null: none.</summary>
    public event Action<LocalRun?>? Pointed;

    protected abstract float LineHeight { get; }
    /// <summary>How many runs are side by side, in the width there is.</summary>
    protected virtual int PerLine => 1;
    protected virtual float Left(int column) => 0;
    protected virtual float Width => Content.Size.X;

    protected abstract Item New(int number);
    protected abstract void Write(Item item, LocalRun run);
    protected abstract void Paint(Item item, bool focused, bool hovered, bool open);
    /// <summary>The width is another one.</summary>
    protected virtual void Arranged(IEnumerable<Item> items) { }
    protected virtual void Shown() { }

    protected RunView(string name, Control? head = null)
    {
        Root = Look.Panel(name, 12);
        (Root.FocusMode, Root.SizeFlagsHorizontal, Root.SizeFlagsVertical) = (Control.FocusModeEnum.All, Control.SizeFlags.ExpandFill, Control.SizeFlags.ExpandFill);
        Root.AccessibilityName = Texts.Get("screen.title");
        Root.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        var box = Look.Column(0);
        Root.AddChild(box);
        if (head != null) box.AddChild(head);
        box.AddChild(_scroll);
        _scroll.AddChild(Content);
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        _empty.OffsetTop = 80;
        Content.AddChild(_empty);
        Content.Resized += Arrange;
        _scroll.Resized += Arrange;
        _scroll.GetVScrollBar().ValueChanged += _ => Fill();
        Content.GuiInput += OnMouse;
        Content.MouseExited += () => Hover(-1);
        Root.GuiInput += OnKey;
        Root.FocusEntered += PaintAll;
        Root.FocusExited += PaintAll;
    }

    /// <param name="empty">Shown when there are no runs.</param>
    public void Show(IReadOnlyList<LocalRun> runs, RunSort sort, string empty)
    {
        var at = Current;
        (Runs, Sort) = (runs, sort);
        int still = at == null ? -1 : IndexOf(at);
        if (still < 0) _scroll.ScrollVertical = 0;
        _cursor = Math.Max(0, still);
        (_empty.Text, _empty.Visible) = (empty, runs.Count == 0);
        Heighten();
        foreach (var item in _items) item.At = -1;
        Shown();
        Fill();
    }

    public void Mark(LocalRun? open)
    {
        Open = open;
        PaintAll();
    }

    /// <summary>Puts the cursor on a run and brings it into view, in the next frame: a list that was just shown has no size before.</summary>
    public void Select(LocalRun run)
    {
        if (IndexOf(run) is not (>= 0 and var at)) return;
        _cursor = at;
        Root.GetTree().Connect(SceneTree.SignalName.ProcessFrame, Callable.From(() => { if (GodotObject.IsInstanceValid(Root)) { Reach(middle: true); Fill(); } }), (uint)GodotObject.ConnectFlags.OneShot);
        PaintAll();
    }

    /// <summary>The focus comes from above, from this place on the screen: to the run below it, in the first line that is whole in view.</summary>
    public void Enter(float x)
    {
        if (PerLine > 1 && Runs.Count > 0)
        {
            float at = x - Content.GetGlobalRect().Position.X - Width / 2;
            int line = Math.Min((int)Math.Ceiling(_scroll.ScrollVertical / LineHeight), (Runs.Count - 1) / PerLine);
            _cursor = Math.Min(Runs.Count - 1, line * PerLine + Enumerable.Range(0, PerLine).MinBy(c => Math.Abs(Left(c) - at)));
        }
        Root.GrabFocus();
        PaintAll();
    }

    private void Heighten()
    {
        float all = (Math.Max(1, Runs.Count) + PerLine - 1) / PerLine * LineHeight;
        Content.CustomMinimumSize = new Vector2(0, all > _scroll.Size.Y ? all + Under : all);
    }

    /// <summary>Scrolls to the cursor if it is out of view.</summary>
    private void Reach(bool middle = false)
    {
        float top = _cursor / PerLine * LineHeight, view = _scroll.Size.Y;
        if (top >= _scroll.ScrollVertical && top + LineHeight <= _scroll.ScrollVertical + view) return;
        _scroll.ScrollVertical = (int)Math.Ceiling(middle ? top - (view - LineHeight) / 2 : top < _scroll.ScrollVertical ? top : top + LineHeight - view);
    }

    private int IndexOf(LocalRun run)
    {
        for (int i = 0; i < Runs.Count; i++) if (Runs[i].File == run.File) return i;
        return -1;
    }

    private void Arrange()
    {
        if (Content.Size.X < 1) return;
        Arranged(_items);
        Heighten();
        foreach (var item in _items) item.At = -1;
        Fill();
    }

    /// <summary>Puts what is in view where it is scrolled to.</summary>
    private void Fill()
    {
        if (Content.Size.X < 1 || _scroll.Size.Y < 1) return;
        int per = PerLine, first = Math.Max(0, (int)(_scroll.ScrollVertical / LineHeight)) * per, most = ((int)Math.Ceiling(_scroll.Size.Y / LineHeight) + 1) * per;
        while (_items.Count < most)
        {
            var item = New(_items.Count + 1);
            Content.AddChild(item.Root);
            _items.Add(item);
            Arranged([item]);
        }
        // A run keeps its item while it is in view: only what comes in has to be written.
        for (int i = 0; i < _items.Count; i++)
        {
            int index = first + ((i - first) % _items.Count + _items.Count) % _items.Count;
            var item = _items[i];
            bool there = index < Runs.Count && index < first + most;
            if (item.Root.Visible != there) item.Root.Visible = there;
            if (!there) { item.At = -1; continue; }
            if (item.At == index) continue;
            item.At = index;
            item.Root.Position = new Vector2(Left(index % per), index / per * LineHeight);
            Write(item, Runs[index]);
        }
        PaintAll();
    }

    private void PaintAll()
    {
        bool focus = Root.HasFocus();
        foreach (var item in _items.Where(i => i.At >= 0 && i.At < Runs.Count)) Paint(item, focus && item.At == _cursor, item.At == _hover, Runs[item.At].File == Open?.File);
        int at = _hover >= 0 ? _hover : focus ? _cursor : -1;
        Pointed?.Invoke(at >= 0 && at < Runs.Count ? Runs[at] : null);
    }

    private void Hover(int at)
    {
        if (at == _hover) return;
        _hover = at;
        PaintAll();
    }

    private int At(Vector2 point)
    {
        int column = 0;
        while (column < PerLine && point.X >= Left(column) + Width) column++;
        if (column >= PerLine || point.X < Left(column)) return -1;
        int at = (int)(point.Y / LineHeight) * PerLine + column;
        return at >= 0 && at < Runs.Count ? at : -1;
    }

    private void OnMouse(InputEvent e)
    {
        if (e is not InputEventMouse mouse) return;
        int at = At(mouse.Position);
        Hover(at);
        if (at < 0 || e is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false }) return;
        Content.AcceptEvent();
        _cursor = at;
        Picked?.Invoke(Runs[at]);
    }

    private void OnKey(InputEvent e)
    {
        if (Runs.Count == 0 || e is InputEventMouse) return;
        if (Look.IsConfirm(e)) { Root.AcceptEvent(); Picked?.Invoke(Runs[_cursor]); return; }
        int last = Runs.Count - 1, per = PerLine, page = Math.Max(1, (int)(_scroll.Size.Y / LineHeight) - 1) * per;
        bool Is(StringName action) => e.IsActionPressed(action, allowEcho: true);
        int to = Is(MegaInput.down) ? (_cursor / per < last / per ? Math.Min(last, _cursor + per) : last + 1) : Is(MegaInput.up) ? _cursor - per
            // Side by side, right goes on in the next line. Left leaves from the first column, as the filters are there.
            : per > 1 && Is(MegaInput.right) ? _cursor + 1 : per > 1 && Is(MegaInput.left) && _cursor % per > 0 ? _cursor - 1
            : Is("ui_page_down") ? Math.Min(last, _cursor + page) : Is("ui_page_up") ? Math.Max(0, _cursor - page)
            : e.IsActionPressed("ui_home") ? 0 : e.IsActionPressed("ui_end") ? last : _cursor;
        if (to < 0 && per > 1 && Is(MegaInput.up)) { Root.AcceptEvent(); LeftUp?.Invoke(Content.GetGlobalRect().Position.X + Left(_cursor % per) + Width / 2); return; }
        // Past an end, the step is Godot's: it leaves for what is beside or above.
        if (to == _cursor || to < 0 || to > last) return;
        Root.AcceptEvent();
        _cursor = to;
        Reach();
        Fill();
    }
}
