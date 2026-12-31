using Cairn.Mods;
using Godot;
using MegaCrit.Sts2.Core.ControllerInput;

namespace CairnHistory;

/// <summary>
/// Many things in lines that scroll, one below the other or side by side: runs (<see cref="RunView"/>) and what they can be chosen by (<see cref="PickTiles"/>).
/// Only what is in view exists, so a thousand cost what twenty do. It takes the focus as a whole: the arrows move from one to the next, confirm chooses, and
/// a step past the first or last leaves it.
/// </summary>
internal abstract class TileView<T> where T : class
{
    /// <summary>What shows one. It is used again for another when its own is scrolled out of view.</summary>
    protected abstract class Item
    {
        public int At = -1;
        public abstract Control Root { get; }
    }

    /// <summary>Room below the last one, when it has to be scrolled: the back button over its foot then covers none at its end.</summary>
    private const float Under = 96;

    private readonly ScrollContainer _scroll = new() { SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FocusMode = Control.FocusModeEnum.None };
    private readonly Label _empty = Look.Label("", 24, Look.Muted, wrap: true);
    private readonly List<Item> _items = [];
    private int _cursor, _hover = -1;
    /// <summary>The direction that is held, since when it was last looked at, and how far that goes.</summary>
    private StringName? _held;
    private ulong _heldAt;
    private Holding _holding = new(1);
    private readonly Callable _frame;

    protected Control Content { get; } = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
    protected IReadOnlyList<T> All { get; private set; } = [];

    public PanelContainer Root { get; }
    /// <summary>The one the cursor is on.</summary>
    public T? Current => _cursor < All.Count ? All[_cursor] : null;

    /// <summary>One was chosen by a click or the confirm button.</summary>
    public event Action<T>? Picked;
    /// <summary>A step up from the first line, from this place on the screen.</summary>
    public event Action<float>? LeftUp;
    /// <summary>The one below the mouse or the cursor. Null: none.</summary>
    public event Action<T?>? Pointed;

    protected abstract float LineHeight { get; }
    /// <summary>How many are side by side, in the width there is.</summary>
    protected virtual int PerLine => 1;
    protected virtual float Left(int column) => 0;
    protected virtual float Width => Content.Size.X;

    protected abstract Item New(int number);
    protected abstract void Write(Item item, T its);
    /// <param name="marked">See <see cref="IsMarked"/>.</param>
    protected abstract void Paint(Item item, bool focused, bool hovered, bool marked);
    protected abstract bool Same(T one, T other);
    protected virtual bool IsMarked(T its) => false;
    /// <summary>The width is another one.</summary>
    protected virtual void Arranged(IEnumerable<Item> items) { }
    protected virtual void Shown() { }

    protected TileView(string name, string says, Control? head = null)
    {
        _frame = Callable.From(() => HistoryScreen.Safely("a held key", Hold));
        Root = Look.Panel(name, 12);
        (Root.FocusMode, Root.SizeFlagsHorizontal, Root.SizeFlagsVertical) = (Control.FocusModeEnum.All, Control.SizeFlags.ExpandFill, Control.SizeFlags.ExpandFill);
        Root.AccessibilityName = says;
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
        Root.FocusEntered += Repaint;
        Root.FocusExited += Repaint;
        Root.TreeExiting += () => Let(null);
    }

    /// <param name="empty">Shown when there are none.</param>
    public void Show(IReadOnlyList<T> all, string empty)
    {
        var at = Current;
        All = all;
        int still = at == null ? -1 : IndexOf(at);
        if (still < 0) _scroll.ScrollVertical = 0;
        _cursor = Math.Max(0, still);
        (_empty.Text, _empty.Visible) = (empty, all.Count == 0);
        Heighten();
        foreach (var item in _items) item.At = -1;
        Shown();
        Fill();
    }

    /// <summary>Puts the cursor on one and brings it into view, in the next frame: a list that was just shown has no size before.</summary>
    public void Select(T its)
    {
        if (IndexOf(its) is not (>= 0 and var at)) return;
        _cursor = at;
        Root.GetTree().Connect(SceneTree.SignalName.ProcessFrame, Callable.From(() => { if (GodotObject.IsInstanceValid(Root)) { Reach(middle: true); Fill(); } }), (uint)GodotObject.ConnectFlags.OneShot);
        Repaint();
    }

    /// <summary>The focus comes from above, from this place on the screen: to the one below it, in the first line that is whole in view.</summary>
    public void Enter(float x)
    {
        if (PerLine > 1 && All.Count > 0)
        {
            float at = x - Content.GetGlobalRect().Position.X - Width / 2;
            int line = Math.Min((int)Math.Ceiling(_scroll.ScrollVertical / LineHeight), (All.Count - 1) / PerLine);
            _cursor = Math.Min(All.Count - 1, line * PerLine + Enumerable.Range(0, PerLine).MinBy(c => Math.Abs(Left(c) - at)));
        }
        Root.GrabFocus();
        Repaint();
    }

    private void Heighten()
    {
        float all = (Math.Max(1, All.Count) + PerLine - 1) / PerLine * LineHeight;
        Content.CustomMinimumSize = new Vector2(0, all > _scroll.Size.Y ? all + Under : all);
    }

    /// <summary>Scrolls to the cursor if it is out of view.</summary>
    private void Reach(bool middle = false)
    {
        // The back button stands over the foot, except where the lines are few.
        float top = _cursor / PerLine * LineHeight, view = _scroll.Size.Y - (Content.CustomMinimumSize.Y > _scroll.Size.Y && _scroll.Size.Y > Under + LineHeight * 2 ? Under : 0);
        if (top >= _scroll.ScrollVertical && top + LineHeight <= _scroll.ScrollVertical + view) return;
        _scroll.ScrollVertical = (int)Math.Ceiling(middle ? top - (view - LineHeight) / 2 : top < _scroll.ScrollVertical ? top : top + LineHeight - view);
    }

    private int IndexOf(T its)
    {
        for (int i = 0; i < All.Count; i++) if (Same(All[i], its)) return i;
        return -1;
    }

    /// <summary>Something else than the width changed how they are laid out.</summary>
    protected void Rearrange() { if (Content.Size.X >= 1) Arranged(_items); }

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
        // Each keeps its item while it is in view: only what comes in has to be written.
        for (int i = 0; i < _items.Count; i++)
        {
            int index = first + ((i - first) % _items.Count + _items.Count) % _items.Count;
            var item = _items[i];
            bool there = index < All.Count && index < first + most;
            if (item.Root.Visible != there) item.Root.Visible = there;
            if (!there) { item.At = -1; continue; }
            if (item.At == index) continue;
            item.At = index;
            item.Root.Position = new Vector2(Left(index % per), index / per * LineHeight);
            Write(item, All[index]);
        }
        Repaint();
    }

    public void Repaint()
    {
        bool focus = Root.HasFocus();
        foreach (var item in _items.Where(i => i.At >= 0 && i.At < All.Count)) Paint(item, focus && item.At == _cursor, item.At == _hover, IsMarked(All[item.At]));
        int at = _hover >= 0 ? _hover : focus ? _cursor : -1;
        Pointed?.Invoke(at >= 0 && at < All.Count ? All[at] : null);
    }

    private void Hover(int at)
    {
        if (at == _hover) return;
        _hover = at;
        Repaint();
    }

    private int At(Vector2 point)
    {
        int column = 0;
        while (column < PerLine && point.X >= Left(column) + Width) column++;
        if (column >= PerLine || point.X < Left(column)) return -1;
        int at = (int)(point.Y / LineHeight) * PerLine + column;
        return at >= 0 && at < All.Count ? at : -1;
    }

    private void OnMouse(InputEvent e)
    {
        if (e is not InputEventMouse mouse) return;
        int at = At(mouse.Position);
        Hover(at);
        if (at < 0 || e is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false }) return;
        Content.AcceptEvent();
        _cursor = at;
        Picked?.Invoke(All[at]);
    }

    private void OnKey(InputEvent e)
    {
        if (All.Count == 0 || e is InputEventMouse) return;
        if (Look.IsConfirm(e)) { Root.AcceptEvent(); Picked?.Invoke(All[_cursor]); return; }
        int last = All.Count - 1, per = PerLine, page = Math.Max(1, (int)(_scroll.Size.Y / LineHeight) - 1) * per;
        var way = new[] { MegaInput.down, MegaInput.up, MegaInput.right, MegaInput.left }.FirstOrDefault(a => e.IsActionPressed(a, allowEcho: true));
        // A held key comes again and again, a controller's button doesn't: both go on by Hold.
        if (way != null && e.IsEcho()) { Root.AcceptEvent(); return; }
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
        Go(to);
        Let(way);
    }

    private void Go(int to)
    {
        _cursor = to;
        Reach();
        Fill();
    }

    /// <summary>A direction is held from now on. Null: none.</summary>
    private void Let(StringName? held)
    {
        (_held, _heldAt, _holding) = (held, Time.GetTicksMsec(), new Holding(Math.Min(1, 80 / LineHeight)));
        if (Root.GetTree() is not { } tree) return;
        bool heard = tree.IsConnected(SceneTree.SignalName.ProcessFrame, _frame);
        if (held != null && !heard) tree.Connect(SceneTree.SignalName.ProcessFrame, _frame);
        if (held == null && heard) tree.Disconnect(SceneTree.SignalName.ProcessFrame, _frame);
    }

    /// <summary>Goes on while the direction is held, as far as the last one: out of the view leads only a new press.</summary>
    private void Hold()
    {
        if (_held is not { } way || !Root.HasFocus() || !Root.IsVisibleInTree() || All.Count == 0 || !Input.IsActionPressed(way) || !Root.GetWindow().HasFocus() && DisplayServer.GetName() != "headless") { Let(null); return; }
        ulong now = Time.GetTicksMsec();
        // After a frame that took long it doesn't leap.
        int steps = _holding.After(Math.Min(0.05f, (now - _heldAt) / 1000f)), per = PerLine, last = All.Count - 1;
        _heldAt = now;
        if (steps == 0) return;
        int to = way == MegaInput.down ? Math.Min(_cursor + Math.Min(steps, last / per - _cursor / per) * per, last)
            : way == MegaInput.up ? _cursor - Math.Min(steps, _cursor / per) * per
            : way == MegaInput.right ? Math.Min(last, _cursor + steps) : Math.Max(_cursor - _cursor % per, _cursor - steps);
        if (to != _cursor) Go(to);
    }
}
