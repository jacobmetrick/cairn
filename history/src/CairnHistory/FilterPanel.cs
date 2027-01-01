using Cairn.Runs;
using Godot;

namespace CairnHistory;

/// <summary>What can be filtered by, on the list's left. A value is chosen and taken back by the same button, and the list follows at once.</summary>
internal sealed class FilterPanel
{
    public const string NodeName = "CairnFilters", CloseName = "CairnFiltersClose", ResetName = "CairnFiltersReset", WordsName = "CairnSearchWords", WordsSayName = "CairnSearchSays", AnyName = "CairnPicksAny";

    private readonly RunFilter _filter;
    private readonly VBoxContainer _groups = Look.Column(14);
    /// <summary>All that is scrolled.</summary>
    private readonly VBoxContainer _all = Look.Column(14);
    private readonly Button _reset;
    private readonly Dictionary<(FilterKind Kind, string Value), Button> _buttons = [];
    private readonly Dictionary<FilterKind, (Button Title, Control Values)> _sections = [];
    private readonly Button _close;
    private string _made = "";
    private readonly LineEdit _words;
    private readonly Label _says = Look.Named(Look.Label("", 17, Look.Muted, wrap: true), WordsSayName);
    private readonly HFlowContainer _picks = Look.Flow(8);
    private readonly Button _any;

    public PanelContainer Root { get; } = Look.Panel(NodeName);
    public event Action? Closed, Changed;
    /// <summary>The picker is wanted, at one of its pages.</summary>
    public event Action<PickKind>? PickAsked;

    /// <summary>Where the focus goes when it comes to the panel.</summary>
    public Control First => _picks.GetChild<Control>(0);

    public FilterPanel(RunFilter filter)
    {
        _filter = filter;
        Root.CustomMinimumSize = new Vector2(540, 0);
        var box = Look.Column(16);
        Root.AddChild(box);
        var head = Look.Row(12);
        box.AddChild(head);
        var title = Look.Label(Texts.Get("filters.title"), 28, Look.Cream, bold: true);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        head.AddChild(title);
        head.AddChild(_reset = Look.Button(ResetName, Texts.Get("filters.reset"), () => { _filter.Clear(); _words!.Text = ""; Changed?.Invoke(); }, size: 20));
        _close = Look.Button(CloseName, "", () => Closed?.Invoke(), icon: Look.Cross);
        _close.AccessibilityName = _close.TooltipText = Texts.Get("screen.close");
        head.AddChild(_close);
        _words = Look.Field(WordsName, Texts.Get("words.hint"), 0);
        _words.TooltipText = Texts.Get("words.help");
        _words.TextChanged += text => { _filter.Type(text, DateTimeOffset.Now.Offset); Changed?.Invoke(); };
        box.AddChild(_words);
        _says.Visible = false;
        box.AddChild(_says);
        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        box.AddChild(scroll);
        _groups.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        var all = _all;
        all.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scroll.AddChild(all);
        var contents = Look.Column(6);
        contents.AddChild(Look.Label(Texts.Get("filters.contents"), 20, Look.Muted));
        contents.AddChild(_picks);
        foreach (var kind in Enum.GetValues<PickKind>()) _picks.AddChild(Look.Button("CairnPickerOpen" + kind, Texts.Get(PickerScreen.TitleOf(kind)) + "…", () => PickAsked?.Invoke(kind), size: 20));
        _picks.AddChild(_any = Look.Button(AnyName, "", () => { _filter.AnyPick = !_filter.AnyPick; Changed?.Invoke(); }, on: true, size: 20));
        all.AddChild(contents);
        all.AddChild(_groups);
    }

    /// <summary>Why the words change nothing, while they aren't understood.</summary>
    private void ShowWords()
    {
        if (_words.Text != _filter.Words && !_words.HasFocus()) _words.Text = _filter.Words;
        _says.Visible = _filter.WordsFault != null;
        if (_filter.WordsFault is { } fault) _says.Text = Texts.Get(FaultOf(fault.Fault), fault.Word);
    }

    private static string FaultOf(WordsFault fault) => fault switch
    {
        WordsFault.TooLong => "words.too_long",
        WordsFault.NoClosingQuote => "words.no_quote",
        WordsFault.NoKey => "words.no_key",
        WordsFault.NoValue => "words.no_value",
        WordsFault.UnknownKey => "words.unknown_key",
        WordsFault.OneValue => "words.one_value",
        WordsFault.YesOrNo => "words.yes_no",
        WordsFault.Result => "words.result",
        WordsFault.SamePlus => "words.same_plus",
        WordsFault.Number => "words.number",
        WordsFault.NoScore => "words.score",
        _ => "words.date",
    };

    /// <summary>The ways of the two buttons at the top (<see cref="Look.Ways"/>).</summary>
    public void Ways(Control above, Control list)
    {
        Look.Ways(_reset, null, above, _close, _words);
        Look.Ways(_close, _reset, above, list, _words);
        Look.Ways(_words, null, _close, list, First);
    }

    /// <summary>The ways from the one of the scrolled buttons that has the focus: along its line, and from the last one to the list.</summary>
    public void Steer(Control focused, Control list) { if (_all.IsAncestorOf(focused)) Look.Steer(focused, _all, null, _words, list, null); }

    /// <summary>Makes the groups again only when the runs have other values than before, so that the focus stays.</summary>
    public void Show(IReadOnlyList<LocalRun> runs)
    {
        var values = Enum.GetValues<FilterKind>().Select(k => (Kind: k, Values: k == FilterKind.Tape && AllRuns.AnyTape ? [RunFilter.With, RunFilter.None] : k == FilterKind.Computer && AllRuns.Synced.Computers.Count > 1 ? AllRuns.Synced.Computers : RunFilter.Values(k, runs))).Where(g => g.Values.Count > 0).ToList();
        string made = string.Join(';', values.Select(g => g.Kind + ":" + string.Join(',', g.Values)));
        if (made != _made)
        {
            _made = made;
            Look.Empty(_groups);
            _buttons.Clear();
            _sections.Clear();
            foreach (var (kind, its) in values)
            {
                var group = Look.Column(6);
                var flow = Look.Flow(8);
                var title = Look.Plain($"CairnSection{kind}", Texts.Get(TitleOf(kind)), () => Fold(kind), Look.Muted, 20);
                title.Alignment = HorizontalAlignment.Left;
                group.AddChild(title);
                _sections[kind] = (title, flow);
                foreach (string value in kind == FilterKind.Modifier ? its.OrderBy(v => NameOf(kind, v), StringComparer.CurrentCulture) : its.AsEnumerable())
                {
                    var button = Look.Button($"CairnFilter{kind}{(kind == FilterKind.Computer ? AllRuns.Synced.Computers.ToList().IndexOf(value) + 1 : value.Replace('.', '_').Replace('|', '_').Replace('-', '_'))}", NameOf(kind, value), () => { _filter.Toggle(kind, value); Changed?.Invoke(); }, size: 20);
                    if ((kind == FilterKind.Character ? GameNames.Character(value).Icon : kind == FilterKind.Modifier ? GameNames.Modifier(value).Icon : null) is { } icon) { button.Icon = icon; button.AddThemeConstantOverride("icon_max_width", 30); }
                    flow.AddChild(_buttons[(kind, value)] = button);
                }
                group.AddChild(flow);
                _groups.AddChild(group);
            }
            // The back button stands over the panel's foot: scrolled to the end, it covers no filter.
            _groups.AddChild(new Control { CustomMinimumSize = new Vector2(0, 90) });
        }
        (_any.Visible, _any.Text) = (_filter.Picks.Count > 1, Texts.Get(_filter.AnyPick ? "picker.any" : "picker.all"));
        ShowWords();
        foreach (var ((kind, value), button) in _buttons) Look.Choose(button, _filter.Has(kind, value));
        foreach (var kind in _sections.Keys) Title(kind);
        _reset.Disabled = _filter.Count == 0 && _filter.Words.Length == 0;
        _reset.Modulate = new Color(1, 1, 1, _reset.Disabled ? 0.4f : 1);
    }

    /// <summary>Hides what is in a section, or shows it again. It stays so from launch to launch.</summary>
    private void Fold(FilterKind kind)
    {
        var open = HistoryConfig.Current.OpenFilters;
        if (!open.Remove(kind.ToString())) open.Add(kind.ToString());
        HistoryConfig.Save();
        Title(kind);
    }

    /// <summary>A closed section says how many of its values are chosen, as they can't be seen.</summary>
    private void Title(FilterKind kind)
    {
        var (title, values) = _sections[kind];
        bool open = HistoryConfig.Current.OpenFilters.Contains(kind.ToString());
        int chosen = _filter.Chosen.Count(c => c.Kind == kind);
        (values.Visible, title.Icon) = (open, open ? Look.Open : Look.Shut);
        title.Text = open || chosen == 0 ? Texts.Get(TitleOf(kind)) : Texts.Get("filters.closed_with", Texts.Get(TitleOf(kind)), chosen);
    }

    private static string TitleOf(FilterKind kind) => kind switch
    {
        FilterKind.Character => "filters.character",
        FilterKind.Result => "filters.result",
        FilterKind.Mode => "filters.mode",
        FilterKind.Ascension => "filters.ascension",
        FilterKind.Players => "filters.players",
        FilterKind.Modifier => "filters.modifiers",
        FilterKind.Length => "filters.length",
        FilterKind.Version => "filters.version",
        FilterKind.Marked => "filters.marked",
        FilterKind.Tape => "filters.tape",
        FilterKind.Computer => "filters.computer",
        _ => "filters.date",
    };

    /// <param name="alone">Not under its group's title: a 7 has to say that it is an ascension.</param>
    public static string NameOf(FilterKind kind, string value, bool alone = false) => kind switch
    {
        FilterKind.Character => GameNames.Character(value).Name,
        FilterKind.Result => Texts.Get("result." + value),
        FilterKind.Modifier => GameNames.Modifier(value).Name,
        FilterKind.Version or FilterKind.Computer => value,
        FilterKind.Tape => Texts.Get(value == RunFilter.With ? "tape.with" : "tape.without"),
        FilterKind.Marked => Texts.Get(value == RunFilter.Star ? "marked.star" : "marked.note"),
        FilterKind.Length => value.StartsWith("0-", StringComparison.Ordinal) ? Texts.Get("length.under", value[2..]) : value.EndsWith('-') ? Texts.Get("length.over", value[..^1]) : Texts.Get("length.between", value.Replace("-", "–")),
        FilterKind.Mode => GameNames.ModeValue(value),
        FilterKind.Ascension => alone ? "A" + value : value,
        FilterKind.Players => GameNames.Players(int.Parse(value, System.Globalization.CultureInfo.InvariantCulture)),
        _ => Texts.Get(value == "365" ? "date.year" : "date.days", value),
    };
}
