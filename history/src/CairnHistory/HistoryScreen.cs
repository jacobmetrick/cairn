using Cairn.Mods;
using Godot;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Platform;

namespace CairnHistory;

/// <summary>
/// All runs in one list. The filters open on its left, and the list makes room. A run opens on a page of its own (<see cref="DetailsScreen"/>).
/// </summary>
internal sealed class HistoryScreen : Page
{
    public const string NodeName = "CairnHistoryScreen", FilterButtonName = "CairnFilterButton", SortButtonName = "CairnSortButton", CountName = "CairnRunCount", AboutName = "CairnRunAbout", ViewName = "CairnView", TitleName = "CairnHistoryTitle";

    private readonly RunFilter _filter = new();
    private readonly RunTable _table = new();
    private readonly RunGrid _grid = new();
    private readonly Button _view;
    private readonly Label _about = Look.Named(Look.Label("", 18, Look.Cream), AboutName);
    private readonly FilterPanel _filters;
    private readonly DetailsScreen _details;
    private readonly HFlowContainer _chips = Look.Flow(10);
    private readonly Label _count = Look.Named(Look.Label("", 16, Look.Muted), CountName);
    private readonly Label _title = Look.Named(Look.Label(Texts.Get("mod.name"), 30, Look.Gold, bold: true), TitleName);
    private readonly Button _filterButton, _sortButton;
    private readonly PanelContainer _sorts = Look.Panel("CairnSortChoices", 14);
    private RunSort _sort = RunSort.Date;
    private bool _ascending;
    private string _language = "";
    /// <summary>The run whose page was open last, since the screen was opened.</summary>
    private LocalRun? _last;

    private IReadOnlyList<LocalRun> _runs = [];
    private bool _reading;
    private GameProfile? _profile;

    /// <summary>What was read in this launch, for each of the game's profiles.</summary>
    private static readonly Dictionary<string, LocalRuns> Known = new(StringComparer.Ordinal);

    protected override Control? InitialFocusedControl => View.Root;

    /// <summary>The list or the grid, whichever is shown.</summary>
    private RunView View => HistoryConfig.Current.Grid ? _grid : _table;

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

    private readonly Callable _focusMoved, _windowInput;
    /// <summary>All of the page around the sort choices, while they are open.</summary>
    private readonly Control _beside = new() { Visible = false };

    private HistoryScreen() : base(NodeName)
    {
        _focusMoved = Callable.From<Control>(FocusMoved);
        _windowInput = Callable.From<InputEvent>(e => { if (e.IsActionReleased(MegaInput.cancel)) Safely("sorting", CloseSorts); });
        _language = Texts.Language;
        _filters = new FilterPanel(_filter);
        _details = new DetailsScreen();
        _filterButton = Look.Button(FilterButtonName, "", ToggleFilters, icon: Look.Funnel);
        _filterButton.AccessibilityName = _filterButton.TooltipText = Texts.Get("filters.title");
        _sortButton = Look.Button(SortButtonName, "", ToggleSorts);

        _view = Look.Button(ViewName, "", () => ShowAs(!HistoryConfig.Current.Grid), icon: Look.Lines);

        var page = Look.Column(10);
        page.SetAnchorsPreset(LayoutPreset.FullRect);
        (page.OffsetLeft, page.OffsetRight, page.OffsetTop, page.OffsetBottom) = (30, -30, 18, -8);
        AddChild(page);

        var bar = Look.Row(14);
        page.AddChild(bar);
        bar.AddChild(_filterButton);
        (_chips.SizeFlagsHorizontal, _chips.SizeFlagsVertical) = (SizeFlags.ExpandFill, SizeFlags.ShrinkCenter);
        bar.AddChild(_chips);
        bar.AddChild(_view);
        bar.AddChild(_sortButton);
        // In the middle of the page, whatever is in the bar beside it.
        AddChild(_title);
        _title.SetAnchorsAndOffsetsPreset(LayoutPreset.CenterTop);
        _title.GrowHorizontal = GrowDirection.Both;
        _title.OffsetTop = 19;
        Resized += Fit;
        // Also when the game drops the screen while it is open.
        TreeExiting += () => Safely("leaving", () => { Unhear(); SortsShown(false); });

        var body = Look.Row(18);
        body.SizeFlagsVertical = SizeFlags.ExpandFill;
        page.AddChild(body);
        body.AddChild(_filters.Root);
        body.AddChild(_table.Root);
        body.AddChild(_grid.Root);

        _count.HorizontalAlignment = HorizontalAlignment.Right;
        // What a face doesn't say, of the one below the mouse or the cursor.
        var foot = Look.Row(20);
        (_about.SizeFlagsHorizontal, _about.ClipText, _about.TextOverrunBehavior) = (SizeFlags.ExpandFill, true, TextServer.OverrunBehavior.TrimEllipsis);
        foot.AddChild(_about);
        foot.AddChild(_count);
        page.AddChild(foot);

        _sorts.AddThemeStyleboxOverride("panel", Look.Box(new Color(0.055f, 0.075f, 0.11f), Look.Gold, 14, 14));
        BuildSorts();
        _sorts.VisibilityChanged += () => Safely("sorting", () => SortsShown(_sorts.IsVisibleInTree()));
        _beside.SetAnchorsPreset(LayoutPreset.FullRect);
        _beside.GuiInput += e => { if (e is InputEventMouseButton { Pressed: true }) { _beside.AcceptEvent(); CloseSorts(); } };
        AddChild(_beside);
        AddChild(_sorts);
        _sorts.Visible = _filters.Root.Visible = false;

        // Over the list's foot.
        AddBack(up: 40);

        _filters.Closed += () => { ShowFilters(false); _filterButton.GrabFocus(); };
        _filters.Changed += Refresh;
        _table.Picked += Pick;
        _grid.Picked += Pick;
        _grid.LeftUp += x => Bar().Where(c => c.IsVisibleInTree()).MinBy(c => Math.Abs(c.GetGlobalRect().GetCenter().X - x))?.GrabFocus();
        foreach (var button in new[] { _filterButton, _view, _sortButton }) Down(button);
        _grid.Pointed += run => _about.Text = run == null || !HistoryConfig.Current.Grid ? "" : About(run);
        ShowView();
        _table.SortAsked += SortBy;
    }

    public override void OnSubmenuOpened()
    {
        base.OnSubmenuOpened();
        Safely("open", () => { _sorts.Visible = false; _last = null; View.Mark(null); ShowView(); Read(); });
    }

    /// <summary>Back from a run, the list is at it.</summary>
    protected override void OnSubmenuShown()
    {
        base.OnSubmenuShown();
        Safely("shown", () =>
        {
            Unhear();
            GetViewport().Connect(Viewport.SignalName.GuiFocusChanged, _focusMoved);
            if (_last is { } run) View.Select(run);
        });
    }

    protected override void OnSubmenuHidden()
    {
        base.OnSubmenuHidden();
        Safely("hidden", () => { _sorts.Visible = false; Unhear(); });
    }

    private void Unhear()
    {
        if (GetViewport() is { } view && view.IsConnected(Viewport.SignalName.GuiFocusChanged, _focusMoved)) view.Disconnect(Viewport.SignalName.GuiFocusChanged, _focusMoved);
    }

    /// <summary>The sort choices lie over the list, so they go when the focus does.</summary>
    private void FocusMoved(Control to)
    {
        if (_sorts.Visible && to != _sortButton && !_sorts.IsAncestorOf(to)) _sorts.Visible = false;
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
        View.Show(shown, _sort, _reading && _runs.Count == 0 ? "" : Texts.Get(_runs.Count == 0 ? "runs.none" : "runs.none_fit"));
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
            Down(chip);
        }
        _filters.Show(_runs);
        Fit();
        Ways();
    }

    /// <summary>The title goes when the chosen filters need its place.</summary>
    private void Fit()
    {
        float used = 30 + _filterButton.GetCombinedMinimumSize().X + 14 + _chips.GetChildren().OfType<Control>().Sum(c => c.GetCombinedMinimumSize().X + 10);
        _title.Visible = used + 14 < (Size.X - _title.GetCombinedMinimumSize().X) / 2;
    }

    /// <summary>
    /// The arrow keys' and a controller's ways: along the bar, down to what is below it, and from any place in the list left to the filters and right to
    /// the sorting, so that nobody has to go up through all runs.
    /// </summary>
    private void Ways()
    {
        if (!IsInsideTree()) return;
        bool open = _filters.Root.Visible;
        var bar = Bar();
        for (int i = 0; i < bar.Count; i++) Look.Ways(bar[i], i > 0 ? bar[i - 1] : null, null, i < bar.Count - 1 ? bar[i + 1] : null, i == 0 && open ? _filters.First : View.Root);
        _filters.Ways(_filterButton, View.Root);
        Look.Ways(View.Root, open ? _filters.First : _filterButton, _filterButton, _sortButton, null);
    }

    /// <summary>What is in the bar at the top, from left to right.</summary>
    private List<Control> Bar() => [_filterButton, .. _chips.GetChildren().OfType<Control>(), _view, _sortButton];

    /// <summary>Down from the bar into the grid leads to the run below the button, not to the last one.</summary>
    private void Down(Button button) => button.GuiInput += e =>
    {
        if (!e.IsActionPressed(MegaInput.down, allowEcho: true) || button == _filterButton && _filters.Root.Visible) return;
        button.AcceptEvent();
        View.Enter(button.GetGlobalRect().GetCenter().X);
    };

    // ---- The panels ----

    private void ShowFilters(bool shown)
    {
        _filters.Root.Visible = shown;
        Look.Choose(_filterButton, shown || _filter.Chosen.Count > 0);
        Ways();
        // By mouse nothing has to be marked.
        if (shown && NControllerManager.Instance?.IsUsingDirectionalNavigation == true) _filters.First.GrabFocus();
    }

    private void ToggleFilters()
    {
        _sorts.Visible = false;
        ShowFilters(!_filters.Root.Visible);
    }

    private void Pick(LocalRun run) => Safely("details", () =>
    {
        _last = run;
        View.Mark(run);
        _stack.Push(_details);
        _details.Show(run);
    });

    // ---- List or grid ----

    /// <summary>It stays so from launch to launch. The other view goes on at the same run.</summary>
    private void ShowAs(bool grid) => Safely("view", () =>
    {
        if (HistoryConfig.Current.Grid == grid) return;
        var at = View.Current;
        HistoryConfig.Current.Grid = grid;
        HistoryConfig.Save();
        ShowView();
        Refresh();
        View.Mark(_last);
        if (at != null) View.Select(at);
    });

    private void ShowView()
    {
        bool grid = HistoryConfig.Current.Grid;
        (_table.Root.Visible, _grid.Root.Visible) = (!grid, grid);
        _about.Text = "";
        // It shows what is, and says what a press does.
        _view.Icon = grid ? Look.Tiles : Look.Lines;
        _view.AccessibilityName = _view.TooltipText = Texts.Get(grid ? "view.list" : "view.grid");
    }

    private static string About(LocalRun run)
    {
        var parts = new List<string> { GameNames.Character(run.Character).Name, GameNames.Result(run.Summary.Outcome).Text, run.Players > 1 ? Texts.Get("mode.with_players", GameNames.Mode(run), run.Players) : GameNames.Mode(run), Texts.Get("details.ascension", run.Summary.Ascension), Texts.Get("details.floors", run.Summary.Floor), GameNames.Time(run.Summary.RunTimeSeconds), GameNames.Date(run.Start) };
        if (run.EndedBy is { } by) parts.Insert(2, GameNames.End(by));
        return string.Join("  ·  ", parts);
    }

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
                var button = Look.Button($"CairnSort{sort}{(up ? "Up" : "Down")}", SortText(sort, up), () => { SortBy(sort, up); CloseSorts(); }, size: 20);
                (button.Alignment, button.SizeFlagsHorizontal) = (HorizontalAlignment.Left, SizeFlags.ExpandFill);
                grid.AddChild(button);
            }
    }

    private void CloseSorts()
    {
        _sorts.Visible = false;
        if (NControllerManager.Instance?.IsUsingDirectionalNavigation == true) _sortButton.GrabFocus();
    }

    /// <summary>
    /// While the sort choices are open, Escape and a controller's back close them and not the screen, and so does a press anywhere else. From the window, as by
    /// mouse nothing has the focus. The back button hears nothing meanwhile.
    /// </summary>
    private void SortsShown(bool shown)
    {
        _beside.Visible = shown;
        if (GetWindow() is { } window)
        {
            bool heard = window.IsConnected(Window.SignalName.WindowInput, _windowInput);
            if (shown && !heard) window.Connect(Window.SignalName.WindowInput, _windowInput);
            if (!shown && heard) window.Disconnect(Window.SignalName.WindowInput, _windowInput);
        }
        if (shown) NHotkeyManager.Instance?.AddBlockingScreen(_sorts);
        else NHotkeyManager.Instance?.RemoveBlockingScreen(_sorts);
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
        var choices = _sorts.GetChild(0).GetChildren().OfType<Button>().ToList();
        for (int i = 0; i < choices.Count; i++)
        {
            Look.Choose(choices[i], choices[i].Name == $"CairnSort{_sort}{(_ascending ? "Up" : "Down")}");
            Look.Ways(choices[i], i % 2 == 1 ? choices[i - 1] : null, i > 1 ? choices[i - 2] : null, i % 2 == 0 ? choices[i + 1] : null, i + 2 < choices.Count ? choices[i + 2] : null);
        }
        _sorts.Visible = true;
        _sorts.ResetSize();
        var under = _sortButton.GetGlobalRect();
        _sorts.GlobalPosition = new Vector2(under.End.X - _sorts.Size.X, under.End.Y + 8);
        (_sorts.FindChild($"CairnSort{_sort}{(_ascending ? "Up" : "Down")}", true, false) as Control)?.GrabFocus();
    }
}
