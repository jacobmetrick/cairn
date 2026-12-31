using System.Globalization;
using Cairn.Mods;
using Godot;
using MegaCrit.Sts2.Core.ControllerInput;

namespace CairnHistory;

/// <summary>
/// The list. Only the rows in view exist, so a thousand runs cost what twenty do. It takes the focus as a whole: up and down move a row, confirm opens
/// it, and a step past the first or last row leaves the list.
/// </summary>
internal sealed class RunTable
{
    private const float RowHeight = 58, HeadHeight = 46;

    private sealed record Row(Control Root, Panel Back, TextureRect Icon, Dictionary<ColumnKey, Label> Cells) { public int At = -1; }

    private readonly Control _head = new() { CustomMinimumSize = new Vector2(0, HeadHeight), ClipContents = true };
    private readonly ScrollContainer _scroll = new() { SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FocusMode = Control.FocusModeEnum.None };
    private readonly Control _content = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
    private readonly Label _empty = Look.Label("", 24, Look.Muted, wrap: true);
    private readonly List<Row> _rows = [];
    private IReadOnlyList<LocalRun> _runs = [];
    private IReadOnlyList<(ColumnKey Key, float X, float Width)> _columns = [];
    private RunSort _sort;
    private bool _ascending;
    private int _cursor, _hover = -1;
    private readonly string _rowName;
    private readonly float _under;

    private static readonly StyleBoxFlat Plain = Line(new Color(0, 0, 0, 0)), Hovered = Line(new Color(1, 1, 1, 0.05f)),
        Chosen = Look.Box(new Color(0.22f, 0.19f, 0.10f, 0.95f), Look.Gold, 0, 0), Focused = Look.Box(new Color(0.17f, 0.20f, 0.27f, 0.9f), new Color(Look.Gold, 0.75f), 0, 0);

    public PanelContainer Root { get; }
    public LocalRun? Open { get; private set; }

    /// <summary>A run was chosen by a click or the confirm button.</summary>
    public event Action<LocalRun>? Picked;
    public event Action<RunSort>? SortAsked;

    /// <param name="under">Room below the last run, when the list has to be scrolled: what stands over the list's foot then covers no run at its end.</param>
    public RunTable(string name, string rowName, float under = 0)
    {
        (Root, _rowName, _under) = (Look.Panel(name, 12), rowName, under);
        (Root.FocusMode, Root.SizeFlagsHorizontal, Root.SizeFlagsVertical) = (Control.FocusModeEnum.All, Control.SizeFlags.ExpandFill, Control.SizeFlags.ExpandFill);
        Root.AccessibilityName = Texts.Get("screen.title");
        Root.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        var box = Look.Column(0);
        Root.AddChild(box);
        box.AddChild(_head);
        box.AddChild(_scroll);
        _scroll.AddChild(_content);
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        _empty.OffsetTop = 80;
        _content.AddChild(_empty);
        _content.Resized += Arrange;
        _scroll.Resized += Arrange;
        _scroll.GetVScrollBar().ValueChanged += _ => Fill();
        _content.GuiInput += OnMouse;
        _content.MouseExited += () => Hover(-1);
        Root.GuiInput += OnKey;
        Root.FocusEntered += Paint;
        Root.FocusExited += Paint;
    }

    private static StyleBoxFlat Line(Color back)
    {
        var style = new StyleBoxFlat { BgColor = back, BorderColor = new Color(0.29f, 0.34f, 0.42f, 0.55f) };
        style.BorderWidthBottom = 1;
        return style;
    }

    /// <param name="empty">Shown when there are no runs.</param>
    public void Show(IReadOnlyList<LocalRun> runs, RunSort sort, bool ascending, string empty)
    {
        var at = _cursor < _runs.Count ? _runs[_cursor] : null;
        (_runs, _sort, _ascending) = (runs, sort, ascending);
        int still = at == null ? -1 : IndexOf(at);
        if (still < 0) _scroll.ScrollVertical = 0;
        _cursor = Math.Max(0, still);
        (_empty.Text, _empty.Visible) = (empty, runs.Count == 0);
        Heighten();
        foreach (var row in _rows) row.At = -1;
        Titles();
        Fill();
    }

    private void Heighten()
    {
        float all = Math.Max(1, _runs.Count) * RowHeight;
        _content.CustomMinimumSize = new Vector2(0, all > _scroll.Size.Y ? all + _under : all);
    }

    /// <summary>Puts the cursor on a run and brings it into view, in the next frame: a list that was just shown has no size before.</summary>
    public void Select(LocalRun run)
    {
        if (IndexOf(run) is not (>= 0 and var at)) return;
        _cursor = at;
        Root.GetTree().Connect(SceneTree.SignalName.ProcessFrame, Callable.From(() => { if (GodotObject.IsInstanceValid(Root)) { Reach(middle: true); Fill(); } }), (uint)GodotObject.ConnectFlags.OneShot);
        Paint();
    }

    /// <summary>Scrolls to the cursor if it is out of view.</summary>
    private void Reach(bool middle = false)
    {
        float top = _cursor * RowHeight, view = _scroll.Size.Y;
        if (top >= _scroll.ScrollVertical && top + RowHeight <= _scroll.ScrollVertical + view) return;
        _scroll.ScrollVertical = (int)Math.Ceiling(middle ? top - (view - RowHeight) / 2 : top < _scroll.ScrollVertical ? top : top + RowHeight - view);
    }

    public void Mark(LocalRun? open)
    {
        Open = open;
        Paint();
    }

    private int IndexOf(LocalRun run)
    {
        for (int i = 0; i < _runs.Count; i++) if (_runs[i].File == run.File) return i;
        return -1;
    }

    private void Arrange()
    {
        if (_content.Size.X < 1) return;
        _columns = ListColumns.For(_content.Size.X);
        Heighten();
        Titles();
        foreach (var row in _rows) { row.Root.Size = new Vector2(_content.Size.X, RowHeight); Place(row); row.At = -1; }
        Fill();
    }

    private void Titles()
    {
        Look.Empty(_head);
        foreach (var (key, x, width) in _columns)
        {
            if (key == ColumnKey.Character) continue;
            string text = Texts.Get(TitleOf(key));
            RunSort? sort = key switch
            {
                ColumnKey.Date => RunSort.Date, ColumnKey.Time => RunSort.Time, ColumnKey.Floor => RunSort.Floor, ColumnKey.Ascension => RunSort.Ascension,
                ColumnKey.Cards => RunSort.Cards, ColumnKey.Relics => RunSort.Relics, ColumnKey.Badges => RunSort.Badges, _ => null,
            };
            bool sorted = sort == _sort;
            Control title;
            if (sort is { } by)
            {
                // The mouse's way. A controller has the button above the list for all of them.
                var button = Look.Plain("CairnColumn" + key, text, () => SortAsked?.Invoke(by), sorted ? Look.Gold : Look.Muted, 20);
                (button.FocusMode, button.Alignment, button.ClipText) = (Control.FocusModeEnum.None, HorizontalAlignment.Left, true);
                button.TooltipText = Texts.Get("sort.by_this");
                title = button;
            }
            else
            {
                var label = Look.Label(text, 20, Look.Muted);
                (label.VerticalAlignment, label.ClipText) = (VerticalAlignment.Center, true);
                title = label;
            }
            _head.AddChild(title);
            (title.Position, title.Size) = (new Vector2(x, 0), new Vector2(width - 8, HeadHeight - 6));
        }
    }

    private static string TitleOf(ColumnKey key) => key switch
    {
        ColumnKey.Date => "column.date",
        ColumnKey.Result => "column.result",
        ColumnKey.Ascension => "column.ascension",
        ColumnKey.Floor => "column.floor",
        ColumnKey.Mode => "column.mode",
        ColumnKey.Time => "column.time",
        ColumnKey.EndedBy => "column.ended_by",
        ColumnKey.Cards => "column.cards",
        ColumnKey.Relics => "column.relics",
        ColumnKey.Badges => "column.badges",
        _ => "column.version",
    };

    /// <summary>Puts the rows in view where the list is scrolled to.</summary>
    private void Fill()
    {
        if (_columns.Count == 0 || _scroll.Size.Y < 1) return;
        int first = Math.Max(0, (int)(_scroll.ScrollVertical / RowHeight)), most = (int)Math.Ceiling(_scroll.Size.Y / RowHeight) + 1;
        while (_rows.Count < most) _rows.Add(New());
        // A run keeps its row while it is in view: only what comes in has to be written.
        for (int i = 0; i < _rows.Count; i++)
        {
            int index = first + ((i - first) % _rows.Count + _rows.Count) % _rows.Count;
            var row = _rows[i];
            bool there = index < _runs.Count;
            if (row.Root.Visible != there) row.Root.Visible = there;
            if (!there) { row.At = -1; continue; }
            if (row.At == index) continue;
            row.At = index;
            row.Root.Position = new Vector2(0, index * RowHeight);
            Write(row, _runs[index]);
        }
        Paint();
    }

    private Row New()
    {
        // By its place while the list is at its top, for tests.
        var root = new Control { Name = _rowName + (_rows.Count + 1), Size = new Vector2(_content.Size.X, RowHeight), MouseFilter = Control.MouseFilterEnum.Ignore };
        var back = new Panel { MouseFilter = Control.MouseFilterEnum.Ignore };
        back.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        root.AddChild(back);
        var icon = new TextureRect { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = Control.MouseFilterEnum.Ignore };
        root.AddChild(icon);
        var cells = new Dictionary<ColumnKey, Label>();
        foreach (var key in Enum.GetValues<ColumnKey>().Where(k => k != ColumnKey.Character))
        {
            var label = Look.Label("", 23, Look.Cream);
            (label.VerticalAlignment, label.ClipText, label.TextOverrunBehavior) = (VerticalAlignment.Center, true, TextServer.OverrunBehavior.TrimEllipsis);
            root.AddChild(label);
            cells[key] = label;
        }
        _content.AddChild(root);
        var row = new Row(root, back, icon, cells);
        Place(row);
        return row;
    }

    private void Place(Row row)
    {
        foreach (var cell in row.Cells.Values) cell.Visible = false;
        foreach (var (key, x, width) in _columns)
        {
            Control cell = key == ColumnKey.Character ? row.Icon : row.Cells[key];
            cell.Visible = true;
            (cell.Position, cell.Size) = key == ColumnKey.Character ? (new Vector2(x + 8, 5), new Vector2(RowHeight - 10, RowHeight - 10)) : (new Vector2(x, 0), new Vector2(width - 8, RowHeight));
        }
    }

    private static void Write(Row row, LocalRun run)
    {
        row.Icon.Texture = GameNames.Character(run.Character).Icon;
        var (result, color) = GameNames.Result(run.Summary.Outcome);
        foreach (var (key, cell) in row.Cells)
        {
            string text = key switch
            {
                ColumnKey.Date => GameNames.Date(run.Start),
                ColumnKey.Result => result,
                ColumnKey.Ascension => "A" + Number(run.Summary.Ascension),
                ColumnKey.Floor => Number(run.Summary.Floor),
                ColumnKey.Mode => run.Players > 1 ? Texts.Get("mode.with_players", GameNames.Mode(run), run.Players) : GameNames.Mode(run),
                ColumnKey.Time => GameNames.Time(run.Summary.RunTimeSeconds),
                ColumnKey.EndedBy => run.EndedBy is { } by ? GameNames.End(by) : "",
                ColumnKey.Cards => Number(run.Cards),
                ColumnKey.Relics => Number(run.Relics),
                ColumnKey.Badges => run.Badges == 0 ? "" : Number(run.Badges),
                ColumnKey.Version => run.Summary.GameVersion,
                _ => "",
            };
            if (cell.Text != text) cell.Text = text;
        }
        row.Cells[ColumnKey.Result].AddThemeColorOverride("font_color", color);
        row.Cells[ColumnKey.EndedBy].AddThemeColorOverride("font_color", Look.Muted);
        row.Cells[ColumnKey.Version].AddThemeColorOverride("font_color", Look.Muted);
    }

    private static string Number(int? number) => number?.ToString(CultureInfo.InvariantCulture) ?? "";

    private void Paint()
    {
        bool focus = Root.HasFocus();
        foreach (var row in _rows.Where(r => r.At >= 0 && r.At < _runs.Count))
            row.Back.AddThemeStyleboxOverride("panel", focus && row.At == _cursor ? Focused : _runs[row.At].File == Open?.File ? Chosen : row.At == _hover ? Hovered : Plain);
    }

    private void Hover(int at)
    {
        if (at == _hover) return;
        _hover = at;
        Paint();
    }

    private void OnMouse(InputEvent e)
    {
        if (e is not InputEventMouse mouse) return;
        int at = (int)(mouse.Position.Y / RowHeight);
        if (at < 0 || at >= _runs.Count) at = -1;
        Hover(at);
        if (at < 0 || e is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false }) return;
        _content.AcceptEvent();
        _cursor = at;
        Picked?.Invoke(_runs[at]);
    }

    private void OnKey(InputEvent e)
    {
        if (_runs.Count == 0 || e is InputEventMouse) return;
        if (Look.IsConfirm(e)) { Root.AcceptEvent(); Picked?.Invoke(_runs[_cursor]); return; }
        int page = Math.Max(1, (int)(_scroll.Size.Y / RowHeight) - 1);
        int to = e.IsActionPressed(MegaInput.down, allowEcho: true) ? _cursor + 1 : e.IsActionPressed(MegaInput.up, allowEcho: true) ? _cursor - 1
            : e.IsActionPressed("ui_page_down", allowEcho: true) ? Math.Min(_runs.Count - 1, _cursor + page) : e.IsActionPressed("ui_page_up", allowEcho: true) ? Math.Max(0, _cursor - page)
            : e.IsActionPressed("ui_home") ? 0 : e.IsActionPressed("ui_end") ? _runs.Count - 1 : _cursor;
        // Past an end, the step is Godot's: it leaves the list for what is above it.
        if (to == _cursor || to < 0 || to >= _runs.Count) return;
        Root.AcceptEvent();
        _cursor = to;
        Reach();
        Fill();
    }
}
