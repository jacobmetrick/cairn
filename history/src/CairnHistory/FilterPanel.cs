using Godot;

namespace CairnHistory;

/// <summary>What can be filtered by, on the list's left. A value is chosen and taken back by the same button, and the list follows at once.</summary>
internal sealed class FilterPanel
{
    public const string NodeName = "CairnFilters", CloseName = "CairnFiltersClose", ResetName = "CairnFiltersReset";

    private readonly RunFilter _filter;
    private readonly VBoxContainer _groups = Look.Column(14);
    private readonly Button _reset;
    private readonly Dictionary<(FilterKind, string), Button> _buttons = [];
    private string _made = "";

    public PanelContainer Root { get; } = Look.Panel(NodeName);
    public event Action? Closed, Changed;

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
        var close = Look.Button(CloseName, "", () => Closed?.Invoke(), icon: Look.Cross);
        close.AccessibilityName = close.TooltipText = Texts.Get("screen.close");
        head.AddChild(close);
        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        box.AddChild(scroll);
        _groups.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scroll.AddChild(_groups);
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
            foreach (var (kind, its) in values)
            {
                var group = Look.Column(6);
                group.AddChild(Look.Label(Texts.Get(TitleOf(kind)), 20, Look.Muted));
                var flow = Look.Flow(8);
                foreach (string value in kind == FilterKind.Modifier ? its.OrderBy(v => NameOf(kind, v), StringComparer.CurrentCulture) : its.AsEnumerable())
                {
                    var button = Look.Button($"CairnFilter{kind}{value.Replace('.', '_')}", NameOf(kind, value), () => { _filter.Toggle(kind, value); Changed?.Invoke(); }, size: 20);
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
        _reset.Disabled = _filter.Chosen.Count == 0;
        _reset.Modulate = new Color(1, 1, 1, _reset.Disabled ? 0.4f : 1);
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
