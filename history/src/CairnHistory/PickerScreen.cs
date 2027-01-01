using Godot;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Nodes.CommonUi;

namespace CairnHistory;

/// <summary>
/// Choosing runs by what is in them: cards, relics, potions, fights and badges, each on a page with what became of it. Only what the player's own runs hold is
/// there, so nothing is offered that finds nothing, and nothing is told that they haven't seen. Every press changes the search at once, and Back leads to the runs found.
/// </summary>
internal sealed class PickerScreen : Page
{
    public const string NodeName = "CairnPicker", FieldName = "CairnPickerSearch", FoundName = "CairnPickerFound", DoneName = "CairnPickerDone", WithoutName = "CairnPickerWithout", PlusName = "CairnPickerPlus", LevelName = "CairnPickerLevel", AnyName = "CairnPickerAny", ClearName = "CairnPickerClear";

    private readonly RunFilter _filter;
    private readonly Dictionary<PickKind, PickTiles> _tiles = [];
    private readonly Dictionary<PickKind, Button> _tabs = [];
    private readonly HFlowContainer _hows = Look.Flow(8), _groups = Look.Flow(8);
    private readonly Label _found = Look.Named(Look.Label("", 22, Look.Gold, bold: true), FoundName), _about = Look.Label("", 20, Look.Cream);
    private readonly LineEdit _field;
    private readonly Button _any, _clear, _done;
    private readonly VBoxContainer _body = Look.Column(0);

    private IReadOnlyList<LocalRun> _runs = [];
    private Func<int> _count = () => 0;
    private PickKind _kind;
    private readonly Dictionary<PickKind, PickHow> _how = [];
    private bool _without;
    /// <summary>How far it must be at least (<see cref="RunPick.Least"/>). Asked of cards and badges.</summary>
    private int _least;
    /// <summary>Only this one is shown. Null: all.</summary>
    private string? _group;

    /// <summary>The search is another one.</summary>
    public event Action? Changed;

    protected override Control? InitialFocusedControl => Tiles.Root;
    private PickTiles Tiles => _tiles[_kind];

    public PickerScreen(RunFilter filter) : base(NodeName)
    {
        _filter = filter;
        var page = Look.Column(12);
        page.SetAnchorsPreset(LayoutPreset.FullRect);
        (page.OffsetLeft, page.OffsetRight, page.OffsetTop, page.OffsetBottom) = (30, -30, 18, -8);
        AddChild(page);

        var head = Look.Row(10);
        page.AddChild(head);
        foreach (var kind in Enum.GetValues<PickKind>())
        {
            var tab = _tabs[kind] = Look.Button("CairnPickerTab" + kind, Texts.Get(TitleOf(kind)), () => HistoryScreen.Safely("picker", () => Turn(kind)), size: 24);
            head.AddChild(tab);
            Down(tab);
        }
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        _field = Look.Field(FieldName, Texts.Get("picker.search"), 320);
        _field.TextChanged += _ => HistoryScreen.Safely("picker", Fill);
        head.AddChild(_field);
        _done = Look.Button(DoneName, Texts.Get("picker.done"), () => _stack.Pop());
        head.AddChild(_done);
        Down(_done);

        var second = Look.Row(24);
        page.AddChild(second);
        _hows.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        second.AddChild(_hows);
        page.AddChild(_groups);

        _body.SizeFlagsVertical = SizeFlags.ExpandFill;
        page.AddChild(_body);
        foreach (var kind in Enum.GetValues<PickKind>())
        {
            var tiles = _tiles[kind] = new PickTiles(kind, its => _filter.Picks.Contains(PickOf(its)));
            tiles.Picked += its => HistoryScreen.Safely("picker", () => Choose(its));
            tiles.Pointed += its => _about.Text = its == null ? "" : Texts.Get(its.Runs == 1 ? "picker.about_one" : "picker.about", its.Names, its.Runs);
            tiles.LeftUp += Up;
            tiles.Root.Visible = false;
            _body.AddChild(tiles.Root);
        }

        // Right of the back button.
        var foot = Look.Row(16);
        foot.CustomMinimumSize = new Vector2(0, 44);
        page.AddChild(foot);
        foot.AddChild(new Control { CustomMinimumSize = new Vector2(150, 0) });
        (_about.SizeFlagsHorizontal, _about.ClipText, _about.TextOverrunBehavior) = (SizeFlags.ExpandFill, true, TextServer.OverrunBehavior.TrimEllipsis);
        foot.AddChild(_about);
        foot.AddChild(_found);
        foot.AddChild(_any = Look.Button(AnyName, "", () => { _filter.AnyPick = !_filter.AnyPick; Asked(); }, size: 20));
        foot.AddChild(_clear = Look.Button(ClearName, Texts.Get("picker.clear"), () => { foreach (var pick in _filter.Picks.ToList()) _filter.Toggle(pick); Asked(); }, size: 20));
        AddBack(up: 40);
    }

    /// <param name="count">How many runs fit all that is asked now.</param>
    public void Show(PickKind kind, IReadOnlyList<LocalRun> runs, Func<int> count)
    {
        (_runs, _count, _without, _least) = (runs, count, false, 0);
        _field.Text = "";
        Turn(kind);
    }

    protected override void OnSubmenuHidden()
    {
        base.OnSubmenuHidden();
        foreach (var tiles in _tiles.Values) tiles.Untip();
    }

    private void Turn(PickKind kind)
    {
        (_kind, _group) = (kind, null);
        _least = 0;
        foreach (var (its, tiles) in _tiles) { tiles.Root.Visible = its == kind; tiles.Untip(); }
        foreach (var (its, tab) in _tabs) Look.Choose(tab, its == kind);
        Options();
        Fill();
        Asked(again: false);
    }

    private PickHow How => _how.GetValueOrDefault(_kind, RunPick.HowsOf(_kind)[0]);
    private RunPick PickOf(PickChoice its) => new(its.Kind, its.What, How, _least, _without);

    private void Choose(PickChoice its)
    {
        _filter.Toggle(PickOf(its));
        Asked();
    }

    /// <summary>What became of it, and which of them are shown.</summary>
    private void Options()
    {
        Look.Empty(_hows);
        // Badges are always from the end: there is nothing to choose.
        if (RunPick.HowsOf(_kind) is { Count: > 1 } ways) foreach (var how in ways)
            Add(_hows, Look.Button("CairnPickerHow" + how, Texts.Get(NameOf(_kind, how)), () => { _how[_kind] = how; Options(); Fill(); Focus(_hows, "CairnPickerHow" + how); }, on: how == How, size: 20));
        if (_kind == PickKind.Card) Add(_hows, Look.Button(PlusName, Texts.Get("picker.plus"), () => { _least = 1 - _least; Options(); Fill(); Focus(_hows, PlusName); }, on: _least > 0, size: 20));
        // The same badge comes in bronze, silver and gold.
        if (_kind == PickKind.Badge) foreach (int level in new[] { 0, 1, 2 }) Add(_hows, Look.Button(LevelName + level, Texts.Get(LevelOf(level)), () => { _least = level; Options(); Fill(); Focus(_hows, LevelName + level); }, on: _least == level, size: 20));
        Add(_hows, Look.Button(WithoutName, Texts.Get("picker.without"), () => { _without = !_without; Options(); Tiles.Repaint(); Focus(_hows, WithoutName); }, on: _without, size: 20));

        Look.Empty(_groups);
        var groups = Choices().Select(c => c.Group).Distinct().OrderBy(PlaceOf).ThenBy(g => g, StringComparer.Ordinal).ToList();
        _groups.Visible = groups.Count > 1;
        if (!_groups.Visible) { _group = null; return; }
        foreach (string group in groups)
        {
            var button = Look.Button("CairnPickerGroup" + group.Replace('.', '_'), GroupName(group), () => { _group = _group == group ? null : group; Options(); Fill(); Focus(_groups, "CairnPickerGroup" + group.Replace('.', '_')); }, on: _group == group, size: 20);
            if (group.StartsWith("CHARACTER.", StringComparison.Ordinal) && GameNames.Character(group).Icon is { } icon) { button.Icon = icon; button.AddThemeConstantOverride("icon_max_width", 30); }
            Add(_groups, button);
        }

        void Add(Control to, Button button) { to.AddChild(button); Down(button); }
        void Focus(Control among, string name) => (among.FindChild(name, false, false) as Control)?.GrabFocus();
    }

    /// <summary>The game's characters in its order, and fights from the greatest to the least. Last, what is nobody's.</summary>
    private static int PlaceOf(string group) => Array.IndexOf(["boss", "elite", "monster", "event"], group) is >= 0 and var at ? at : group.Length == 0 ? 100 : RunFilter.PlaceOf(group);

    private string GroupName(string group) => group switch
    {
        "" => Texts.Get("picker.other_cards"),
        "boss" => Texts.Get("picker.bosses"),
        "elite" => Texts.Get("picker.elites"),
        "monster" => Texts.Get("picker.monsters"),
        "event" => Texts.Get("picker.events"),
        _ => GameNames.Character(group).Name,
    };

    private IEnumerable<PickChoice> Choices() => RunPick.Count(_runs, _kind, How, _least).Select(c => GameNames.Choice(_kind, c.Key, c.Value, _least));

    private void Fill()
    {
        string typed = _field.Text.Trim();
        var shown = Choices().Where(c => (_group == null || c.Group == _group) && (typed.Length == 0 || c.Names.Contains(typed, StringComparison.CurrentCultureIgnoreCase)))
            .OrderBy(c => PlaceOf(c.Group)).ThenBy(c => c.Group, StringComparer.Ordinal).ThenBy(c => c.Order).ThenBy(c => c.Name, StringComparer.CurrentCulture).ToList();
        Tiles.Show(shown, Texts.Get("picker.none"));
    }

    /// <summary>Something was chosen: the runs found, and what is chosen, are others.</summary>
    private void Asked(bool again = true)
    {
        if (again) Changed?.Invoke();
        Tiles.Repaint();
        _found.Text = Texts.Get("runs.count_of", _count(), _runs.Count);
        int picks = _filter.Picks.Count;
        (_any.Visible, _clear.Visible) = (picks > 1, picks > 0);
        _any.Text = Texts.Get(_filter.AnyPick ? "picker.any" : "picker.all");
        foreach (var (kind, tab) in _tabs)
        {
            int its = _filter.Picks.Count(p => p.Kind == kind);
            tab.Text = its == 0 ? Texts.Get(TitleOf(kind)) : $"{Texts.Get(TitleOf(kind))} ({its})";
        }
    }

    /// <summary>Up from the first line, to the nearest button above it.</summary>
    private void Up(float x)
    {
        var line = _groups.Visible ? _groups : _hows;
        line.GetChildren().OfType<Control>().MinBy(c => Math.Abs(c.GetGlobalRect().GetCenter().X - x) - c.GetGlobalRect().End.Y)?.GrabFocus();
    }

    /// <summary>Down from the last line of buttons, into the tiles. Between the lines Godot finds the way.</summary>
    private void Down(Button button) => button.GuiInput += e =>
    {
        if (!e.IsActionPressed(MegaInput.down, allowEcho: true)) return;
        var last = _groups.Visible ? _groups : _hows;
        float foot = last.GetChildren().OfType<Control>().Select(c => c.GetGlobalRect().Position.Y).DefaultIfEmpty(0).Max();
        if (button.GetParent() != last || button.GetGlobalRect().Position.Y < foot - 1) return;
        button.AcceptEvent();
        Tiles.Enter(button.GetGlobalRect().GetCenter().X);
    };

    public static string TitleOf(PickKind kind) => kind switch
    {
        PickKind.Card => "picker.cards",
        PickKind.Relic => "picker.relics",
        PickKind.Potion => "picker.potions",
        PickKind.Fight => "picker.fights",
        _ => "picker.badges",
    };

    private static string LevelOf(int least) => least switch { 1 => "badge.silver", 2 => "badge.gold", _ => "badge.any" };

    public static string NameOf(PickKind kind, PickHow how) => how switch
    {
        PickHow.Taken => "how.taken",
        PickHow.Skipped => "how.skipped",
        PickHow.Ever => "how.ever",
        PickHow.Bought => "how.bought",
        PickHow.Removed => "how.removed",
        PickHow.Upgraded => "how.upgraded",
        PickHow.Used => "how.used",
        PickHow.Met => "how.met",
        PickHow.EndedBy => "how.ended_by",
        _ => kind == PickKind.Card ? "how.in_deck" : "how.at_end",
    };

    /// <summary>As a chosen one is written: "Bash+, skipped".</summary>
    public static string NameOf(RunPick pick)
    {
        string name = GameNames.Choice(pick.Kind, pick.What, 0, pick.Least).Name + (pick.Kind == PickKind.Card && pick.Least > 0 ? "+" : "");
        if (pick.Kind == PickKind.Badge && pick.Least > 0) name = Texts.Get("picker.how", name, Texts.Get(LevelOf(pick.Least)));
        // The usual one goes without saying.
        if (pick.How != RunPick.HowsOf(pick.Kind)[0]) name = Texts.Get("picker.how", name, Texts.Get(NameOf(pick.Kind, pick.How)));
        return pick.Without ? Texts.Get("picker.not", name) : name;
    }
}
