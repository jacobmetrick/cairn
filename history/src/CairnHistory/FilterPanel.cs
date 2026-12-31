using Godot;

namespace CairnHistory;

/// <summary>What can be filtered by, on the list's left. A value is chosen and taken back by the same button, and the list follows at once.</summary>
internal sealed class FilterPanel
{
    public const string NodeName = "CairnFilters", CloseName = "CairnFiltersClose", ResetName = "CairnFiltersReset";

    private readonly RunFilter _filter;
    private readonly VBoxContainer _groups = Look.Column(14);
    private readonly Button _reset;
    private readonly Dictionary<(FilterKind Kind, string Value), Button> _buttons = [];
    private readonly Dictionary<FilterKind, (Button Title, Control Values)> _sections = [];
    private readonly Button _close;
    private string _made = "";

    public PanelContainer Root { get; } = Look.Panel(NodeName);
    public event Action? Closed, Changed;

    /// <summary>Where the focus goes when it comes to the panel.</summary>
    public Control First => _sections.Count > 0 ? _sections.Values.First().Title : _close;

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
        head.AddChild(_reset = Look.Button(ResetName, Texts.Get("filters.reset"), () => { _filter.Clear(); Changed?.Invoke(); }, size: 20));
        _close = Look.Button(CloseName, "", () => Closed?.Invoke(), icon: Look.Cross);
        _close.AccessibilityName = _close.TooltipText = Texts.Get("screen.close");
        head.AddChild(_close);
        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        box.AddChild(scroll);
        _groups.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scroll.AddChild(_groups);
    }

    /// <summary>The ways of the two buttons at the top (<see cref="Look.Ways"/>).</summary>
    public void Ways(Control above, Control list)
    {
        Look.Ways(_reset, null, above, _close, First);
        Look.Ways(_close, _reset, above, list, First);
    }

    /// <summary>Makes the groups again only when the runs have other values than before, so that the focus stays.</summary>
    public void Show(IReadOnlyList<LocalRun> runs)
    {
        var values = Enum.GetValues<FilterKind>().Select(k => (Kind: k, Values: RunFilter.Values(k, runs))).Where(g => g.Values.Count > 0).ToList();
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
                    var button = Look.Button($"CairnFilter{kind}{value.Replace('.', '_').Replace('|', '_')}", NameOf(kind, value), () => { _filter.Toggle(kind, value); Changed?.Invoke(); }, size: 20);
                    if ((kind == FilterKind.Character ? GameNames.Character(value).Icon : kind == FilterKind.Modifier ? GameNames.Modifier(value).Icon : null) is { } icon) { button.Icon = icon; button.AddThemeConstantOverride("icon_max_width", 30); }
                    flow.AddChild(_buttons[(kind, value)] = button);
                }
                group.AddChild(flow);
                _groups.AddChild(group);
            }
            // The back button stands over the panel's foot: scrolled to the end, it covers no filter.
            _groups.AddChild(new Control { CustomMinimumSize = new Vector2(0, 90) });
        }
        foreach (var ((kind, value), button) in _buttons) Look.Choose(button, _filter.Has(kind, value));
        foreach (var kind in _sections.Keys) Title(kind);
        _reset.Disabled = _filter.Chosen.Count == 0;
        _reset.Modulate = new Color(1, 1, 1, _reset.Disabled ? 0.4f : 1);
    }

    /// <summary>Hides what is in a section, or shows it again. It stays so from launch to launch.</summary>
    private void Fold(FilterKind kind)
    {
        var closed = HistoryConfig.Current.ClosedFilters;
        if (!closed.Remove(kind.ToString())) closed.Add(kind.ToString());
        HistoryConfig.Save();
        Title(kind);
    }

    /// <summary>A closed section says how many of its values are chosen, as they can't be seen.</summary>
    private void Title(FilterKind kind)
    {
        var (title, values) = _sections[kind];
        bool open = !HistoryConfig.Current.ClosedFilters.Contains(kind.ToString());
        int chosen = _filter.Chosen.Count(c => c.Kind == kind);
        (values.Visible, title.Icon) = (open, open ? Look.Open : Look.Shut);
        // To its first value, and not the one below the middle of this wide button. From a closed one Godot finds the next title.
        title.FocusNeighborBottom = open && values.IsInsideTree() ? values.GetChild<Control>(0).GetPath() : new NodePath();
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
        _ => "filters.date",
    };

    /// <param name="alone">Not under its group's title: a 7 has to say that it is an ascension.</param>
    public static string NameOf(FilterKind kind, string value, bool alone = false) => kind switch
    {
        FilterKind.Character => GameNames.Character(value).Name,
        FilterKind.Result => Texts.Get("result." + value),
        FilterKind.Modifier => GameNames.Modifier(value).Name,
        FilterKind.Mode => GameNames.ModeValue(value),
        FilterKind.Ascension => alone ? "A" + value : value,
        FilterKind.Players => GameNames.Players(int.Parse(value, System.Globalization.CultureInfo.InvariantCulture)),
        _ => Texts.Get(value == "365" ? "date.year" : "date.days", value),
    };
}
