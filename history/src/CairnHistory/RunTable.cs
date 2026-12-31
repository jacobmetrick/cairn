using System.Globalization;
using Godot;

namespace CairnHistory;

/// <summary>The runs as a table, a row for each. Which columns fit is <see cref="ListColumns"/>.</summary>
internal sealed class RunTable : RunView
{
    public const string NodeName = "CairnRunList";
    private const float RowHeight = 58, HeadHeight = 46;

    private sealed class Row(Control root, Panel back, TextureRect icon, Dictionary<ColumnKey, Label> cells, TextureRect star, TextureRect note, TextureRect tape) : Item
    {
        public override Control Root => root;
        public Panel Back => back;
        public TextureRect Icon => icon;
        public TextureRect Star => star;
        public TextureRect Note => note;
        public TextureRect Tape => tape;
        public Dictionary<ColumnKey, Label> Cells => cells;
    }

    private readonly Control _head;
    private IReadOnlyList<(ColumnKey Key, float X, float Width)> _columns = [];

    private static readonly StyleBoxFlat Plain = Line(new Color(0, 0, 0, 0)), Hovered = Line(new Color(1, 1, 1, 0.05f)),
        Chosen = Look.Box(new Color(0.22f, 0.19f, 0.10f, 0.95f), Look.Gold, 0, 0), Focused = Look.Box(new Color(0.17f, 0.20f, 0.27f, 0.9f), new Color(Look.Gold, 0.75f), 0, 0);

    /// <summary>A column's title was pressed.</summary>
    public event Action<RunSort>? SortAsked;

    protected override float LineHeight => RowHeight;

    public RunTable() : this(new Control { CustomMinimumSize = new Vector2(0, HeadHeight), ClipContents = true }) { }

    private RunTable(Control head) : base(NodeName, head) => _head = head;

    private static StyleBoxFlat Line(Color back)
    {
        var style = new StyleBoxFlat { BgColor = back, BorderColor = new Color(0.29f, 0.34f, 0.42f, 0.55f) };
        style.BorderWidthBottom = 1;
        return style;
    }

    protected override void Shown()
    {
        Rearrange();
        Titles();
    }

    protected override void Arranged(IEnumerable<Item> items)
    {
        var columns = ListColumns.For(Content.Size.X, HistoryScreen.Tapes.Any);
        if (!columns.SequenceEqual(_columns)) { _columns = columns; Titles(); }
        foreach (var row in items.Cast<Row>()) { row.Root.Size = new Vector2(Content.Size.X, RowHeight); Place(row); }
    }

    private void Titles()
    {
        Look.Empty(_head);
        foreach (var (key, x, width) in _columns)
        {
            if (key is ColumnKey.Character or ColumnKey.Tape) continue;
            string text = Texts.Get(TitleOf(key));
            RunSort? sort = key switch
            {
                ColumnKey.Date => RunSort.Date, ColumnKey.Time => RunSort.Time, ColumnKey.Floor => RunSort.Floor, ColumnKey.Ascension => RunSort.Ascension,
                ColumnKey.Cards => RunSort.Cards, ColumnKey.Relics => RunSort.Relics, ColumnKey.Badges => RunSort.Badges, _ => null,
            };
            bool sorted = sort == Sort;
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

    protected override Item New(int number)
    {
        // By its place while the list is at its top, for tests.
        var root = new Control { Name = "CairnRow" + number, MouseFilter = Control.MouseFilterEnum.Ignore };
        var back = new Panel { MouseFilter = Control.MouseFilterEnum.Ignore };
        back.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        root.AddChild(back);
        var icon = new TextureRect { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = Control.MouseFilterEnum.Ignore };
        root.AddChild(icon);
        var cells = new Dictionary<ColumnKey, Label>();
        foreach (var key in Enum.GetValues<ColumnKey>().Where(k => k is not (ColumnKey.Character or ColumnKey.Tape)))
        {
            var label = Look.Label("", 23, Look.Cream);
            (label.VerticalAlignment, label.ClipText, label.TextOverrunBehavior) = (VerticalAlignment.Center, true, TextServer.OverrunBehavior.TrimEllipsis);
            root.AddChild(label);
            cells[key] = label;
        }
        var (star, note) = (Look.Sign(Look.Star, Look.Gold), Look.Sign(Look.Page, Look.Cream));
        (star.Position, note.Position) = (new Vector2(0, 2), new Vector2(2, RowHeight - 26));
        root.AddChild(star);
        root.AddChild(note);
        var tape = Look.Sign(Look.Tape, Look.Muted);
        root.AddChild(tape);
        return new Row(root, back, icon, cells, star, note, tape);
    }

    private void Place(Row row)
    {
        foreach (var cell in row.Cells.Values) cell.Visible = false;
        foreach (var (key, x, width) in _columns)
        {
            if (key == ColumnKey.Tape) { row.Tape.Position = new Vector2(x + 6, (RowHeight - 24) / 2); continue; }
            Control cell = key == ColumnKey.Character ? row.Icon : row.Cells[key];
            cell.Visible = true;
            (cell.Position, cell.Size) = key == ColumnKey.Character ? (new Vector2(x + 8, 5), new Vector2(RowHeight - 10, RowHeight - 10)) : (new Vector2(x, 0), new Vector2(width - 8, RowHeight));
        }
    }

    protected override void Write(Item item, LocalRun run)
    {
        var row = (Row)item;
        var mark = HistoryScreen.Kept.Of(run);
        (row.Star.Visible, row.Note.Visible) = (mark.Star, mark.Note.Length > 0);
        row.Tape.Visible = HistoryScreen.Tapes.Has(run) && _columns.Any(c => c.Key == ColumnKey.Tape);
        row.Icon.Texture = GameNames.Character(run.Character).Icon;
        var (result, color) = GameNames.Result(run);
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

    protected override void Paint(Item item, bool focused, bool hovered, bool open) =>
        ((Row)item).Back.AddThemeStyleboxOverride("panel", focused ? Focused : open ? Chosen : hovered ? Hovered : Plain);
}
