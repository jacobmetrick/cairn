using Cairn.Mods;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Platform;

namespace CairnHistory;

/// <summary>
/// All runs in one list. The filters open on its left, and the list makes room. A run opens on a page of its own (<see cref="DetailsScreen"/>).
/// </summary>
internal sealed class HistoryScreen : Page
{
    public const string NodeName = "CairnHistoryScreen", FilterButtonName = "CairnFilterButton", SortButtonName = "CairnSortButton", CountName = "CairnRunCount";

    private readonly RunFilter _filter = new();
    private readonly RunTable _table = new("CairnRunList", "CairnRow", under: 96);
    private readonly FilterPanel _filters;
    private readonly DetailsScreen _details;
    private readonly HFlowContainer _chips = Look.Flow(10);
    private readonly Label _count = Look.Named(Look.Label("", 16, Look.Muted), CountName);
    private readonly Button _filterButton, _sortButton;
    private readonly PanelContainer _sorts = Look.Panel("CairnSortChoices", 14);
    private RunSort _sort = RunSort.Date;
    private bool _ascending;
    private string _language = "";

    private IReadOnlyList<LocalRun> _runs = [];
    private bool _reading;
    private GameProfile? _profile;

    /// <summary>What was read in this launch, for each of the game's profiles.</summary>
    private static readonly Dictionary<string, LocalRuns> Known = new(StringComparer.Ordinal);

    protected override Control? InitialFocusedControl => _table.Root;

    /// <summary>Opens the screen on top of whichever of the game's screens asked. Each stack of screens gets its own: the main menu's and a run's.</summary>
    public static void OpenOn(NSubmenuStack stack)
    {
        var screen = stack.GetNodeOrNull<HistoryScreen>(NodeName);
        // Its fixed texts are of the language it was made in.
        if (screen != null && screen._language != Texts.Language) { foreach (var old in new NSubmenu[] { screen._details, screen }) { stack.RemoveChild(old); old.QueueFree(); } screen = null; }
        if (screen == null)
        {
            stack.AddChild(screen = new HistoryScreen { Visible = false });
            screen._details.Visible = false;
            stack.AddChild(screen._details);
        }
        stack.Push(screen);
    }

    private HistoryScreen() : base(NodeName)
    {
        _language = Texts.Language;
        _filters = new FilterPanel(_filter);
        _details = new DetailsScreen();
        _filterButton = Look.Button(FilterButtonName, "", ToggleFilters, icon: Look.Funnel);
        _filterButton.AccessibilityName = _filterButton.TooltipText = Texts.Get("filters.title");
        _sortButton = Look.Button(SortButtonName, "", ToggleSorts);

        var page = Look.Column(10);
        page.SetAnchorsPreset(LayoutPreset.FullRect);
        (page.OffsetLeft, page.OffsetRight, page.OffsetTop, page.OffsetBottom) = (30, -30, 18, -8);
        AddChild(page);

        var bar = Look.Row(14);
        page.AddChild(bar);
        bar.AddChild(_filterButton);
        (_chips.SizeFlagsHorizontal, _chips.SizeFlagsVertical) = (SizeFlags.ExpandFill, SizeFlags.ShrinkCenter);
        bar.AddChild(_chips);
        bar.AddChild(_sortButton);

        var body = Look.Row(18);
        body.SizeFlagsVertical = SizeFlags.ExpandFill;
        page.AddChild(body);
        body.AddChild(_filters.Root);
        body.AddChild(_table.Root);

        _count.HorizontalAlignment = HorizontalAlignment.Right;
        page.AddChild(_count);

        _sorts.AddThemeStyleboxOverride("panel", Look.Box(new Color(0.055f, 0.075f, 0.11f), Look.Gold, 14, 14));
        BuildSorts();
        AddChild(_sorts);
        _sorts.Visible = _filters.Root.Visible = false;

        // Over the list's foot.
        AddBack(up: 40);

        _filters.Closed += () => { ShowFilters(false); _filterButton.GrabFocus(); };
        _filters.Changed += Refresh;
        _table.Picked += Pick;
        _details.List.Picked += run => Safely("details", () => _details.Show(run));
        _table.SortAsked += SortBy;
        _details.List.SortAsked += SortBy;
    }

    public override void OnSubmenuOpened()
    {
        base.OnSubmenuOpened();
        Safely("open", () => { _sorts.Visible = false; Read(); });
    }

    /// <summary>Back from a run, the list is at the one that was looked at last.</summary>
    protected override void OnSubmenuShown()
    {
        base.OnSubmenuShown();
        if (_details.Run is { } run) Safely("back", () => _table.Select(run));
    }

    internal static void Safely(string what, Action action)
    {
        try { action(); }
        catch (Exception ex) { ModEntry.LogError($"The screen ({what}): {ex}"); }
    }

    // ---- The runs ----

    /// <summary>Reads what isn't known yet, in the background. The screen can be used, and closed, meanwhile.</summary>
    private void Read()
    {
        if (_reading) return;
        var profile = OpenProfile.Now(ModEntry.LogError);
        if (_profile?.Folder != profile?.Folder) { (_profile, _runs) = (profile, []); _filter.Clear(); }
        if (profile == null) { Refresh(); return; }
        if (!Known.TryGetValue(profile.Folder, out var known))
        {
            var files = new GameRunFiles();
            Known[profile.Folder] = known = new LocalRuns(name => files.Read(profile, name), Mine());
        }
        _reading = true;
        Refresh();
        _count.Text = Texts.Get("runs.reading");
        var names = new GameRunFiles().Names(profile);
        long began = System.Environment.TickCount64;
        _ = Task.Run(() =>
        {
            IReadOnlyList<LocalRun>? runs = null;
            try { runs = known.Update(names, (done, of) => Later(() => { if (_reading) _count.Text = Texts.Get("runs.reading_of", done, of); })); }
            catch (Exception ex) { ModEntry.LogError($"Reading the runs failed: {ex.GetType().Name}"); }
            long took = System.Environment.TickCount64 - began;
            Later(() =>
            {
                _reading = false;
                if (runs != null) { _runs = runs; ModEntry.Log($"{runs.Count} runs in {took} ms, {known.Unreadable} files not readable."); }
                Refresh(known.Unreadable);
            });
        });
    }

    private void Later(Action action) => Callable.From(() => { if (GodotObject.IsInstanceValid(this)) Safely("runs", action); }).CallDeferred();

    /// <summary>The account's IDs, to know the player's own seat in a co-op run. Compared only.</summary>
    private static HashSet<ulong> Mine()
    {
        var mine = new HashSet<ulong>();
        foreach (var platform in Enum.GetValues<PlatformType>())
            try { mine.Add(PlatformUtil.GetLocalPlayerId(platform)); }
            catch (Exception) { } // a platform that isn't there: Steam is off
        return mine;
    }

    private int _unreadable;

    private void Refresh(int unreadable)
    {
        _unreadable = unreadable;
        Refresh();
    }

    private void Refresh()
    {
        var now = DateTimeOffset.Now;
        var shown = RunFilter.Sorted(_runs.Where(r => _filter.Fits(r, now)), _sort, _ascending);
        foreach (var list in new[] { _table, _details.List }) list.Show(shown, _sort, _ascending, _reading && _runs.Count == 0 ? "" : Texts.Get(_runs.Count == 0 ? "runs.none" : "runs.none_fit"));
        if (!_reading)
        {
            string count = shown.Count == _runs.Count ? Texts.Get("runs.count", _runs.Count) : Texts.Get("runs.count_of", shown.Count, _runs.Count);
            _count.Text = _unreadable == 0 ? count : Texts.Get("runs.with_unreadable", count, _unreadable);
        }
        _sortButton.Text = SortText(_sort, _ascending);
        _filterButton.Text = _filter.Chosen.Count == 0 ? "" : _filter.Chosen.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Look.Choose(_filterButton, _filters.Root.Visible || _filter.Chosen.Count > 0);
        Look.Empty(_chips);
        foreach (var (kind, value) in _filter.Chosen)
        {
            var chip = Look.Button($"CairnChip{kind}{value.Replace('.', '_')}", FilterPanel.NameOf(kind, value, alone: true), () => { _filter.Toggle(kind, value); Refresh(); _filterButton.GrabFocus(); }, on: true, icon: Look.SmallCross, size: 20);
            chip.IconAlignment = HorizontalAlignment.Right;
            chip.TooltipText = Texts.Get("filters.remove");
            _chips.AddChild(chip);
        }
        _filters.Show(_runs);
    }

    // ---- The panels ----

    private void ShowFilters(bool shown)
    {
        _filters.Root.Visible = shown;
        Look.Choose(_filterButton, shown || _filter.Chosen.Count > 0);
    }

    private void ToggleFilters()
    {
        _sorts.Visible = false;
        ShowFilters(!_filters.Root.Visible);
    }

    private void Pick(LocalRun run) => Safely("details", () =>
    {
        _sorts.Visible = false;
        _stack.Push(_details);
        _details.Show(run);
    });

    // ---- Sorting ----

    private static string SortText(RunSort sort, bool ascending) => Texts.Get(sort switch
    {
        RunSort.Time => ascending ? "sort.time.up" : "sort.time.down",
        RunSort.Floor => ascending ? "sort.floor.up" : "sort.floor.down",
        RunSort.Ascension => ascending ? "sort.ascension.up" : "sort.ascension.down",
        RunSort.Cards => ascending ? "sort.cards.up" : "sort.cards.down",
        RunSort.Relics => ascending ? "sort.relics.up" : "sort.relics.down",
        RunSort.Badges => ascending ? "sort.badges.up" : "sort.badges.down",
        _ => ascending ? "sort.date.up" : "sort.date.down",
    });

    private void BuildSorts()
    {
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 8);
        grid.AddThemeConstantOverride("v_separation", 8);
        _sorts.AddChild(grid);
        foreach (var sort in Enum.GetValues<RunSort>())
            foreach (bool up in new[] { false, true })
            {
                var button = Look.Button($"CairnSort{sort}{(up ? "Up" : "Down")}", SortText(sort, up), () => { SortBy(sort, up); _sorts.Visible = false; _sortButton.GrabFocus(); }, size: 20);
                (button.Alignment, button.SizeFlagsHorizontal) = (HorizontalAlignment.Left, SizeFlags.ExpandFill);
                grid.AddChild(button);
            }
    }

    /// <summary>A column's title: once for the most first, again for the least.</summary>
    private void SortBy(RunSort sort) => SortBy(sort, sort == _sort && !_ascending);

    private void SortBy(RunSort sort, bool ascending)
    {
        (_sort, _ascending) = (sort, ascending);
        Refresh();
    }

    private void ToggleSorts()
    {
        if (_sorts.Visible) { _sorts.Visible = false; return; }
        foreach (var button in _sorts.GetChild(0).GetChildren().OfType<Button>()) Look.Choose(button, button.Name == $"CairnSort{_sort}{(_ascending ? "Up" : "Down")}");
        _sorts.Visible = true;
        _sorts.ResetSize();
        var under = _sortButton.GetGlobalRect();
        _sorts.GlobalPosition = new Vector2(under.End.X - _sorts.Size.X, under.End.Y + 8);
        (_sorts.FindChild($"CairnSort{_sort}{(_ascending ? "Up" : "Down")}", true, false) as Control)?.GrabFocus();
    }
}
