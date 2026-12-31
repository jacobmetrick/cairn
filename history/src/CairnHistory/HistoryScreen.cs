using Cairn.Mods;
using Godot;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Platform;

namespace CairnHistory;

/// <summary>
/// All runs in one list. The filters open on its left and a run's details on its right, one of them at a time, and the list makes room.
/// One of the game's submenus, so its back button, its controller focus and the screens on top work as everywhere.
/// </summary>
internal sealed class HistoryScreen : NSubmenu
{
    public const string NodeName = "CairnHistoryScreen", FilterButtonName = "CairnFilterButton", SortButtonName = "CairnSortButton", CountName = "CairnRunCount";

    private readonly RunFilter _filter = new();
    private readonly RunTable _table = new();
    private readonly FilterPanel _filters;
    private readonly DetailsPanel _details;
    private readonly HFlowContainer _chips = Look.Flow(10);
    private readonly Label _count = Look.Named(Look.Label("", 20, Look.Muted), CountName);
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
        if (screen != null && screen._language != Texts.Language) { stack.RemoveChild(screen); screen.QueueFree(); screen = null; }
        if (screen == null) stack.AddChild(screen = new HistoryScreen { Visible = false });
        stack.Push(screen);
    }

    private HistoryScreen()
    {
        Name = NodeName;
        _language = Texts.Language;
        Theme = TextsInGame.Theme();
        SetAnchorsPreset(LayoutPreset.FullRect);
        var shade = new ColorRect { Color = new Color(0.02f, 0.03f, 0.05f, 0.72f), MouseFilter = MouseFilterEnum.Ignore };
        shade.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(shade);

        _filters = new FilterPanel(_filter);
        _details = new DetailsPanel();
        _filterButton = Look.Button(FilterButtonName, "", ToggleFilters, icon: Look.Funnel);
        _filterButton.AccessibilityName = _filterButton.TooltipText = Texts.Get("filters.title");
        _sortButton = Look.Button(SortButtonName, "", ToggleSorts);

        var page = Look.Column(16);
        page.SetAnchorsPreset(LayoutPreset.FullRect);
        (page.OffsetLeft, page.OffsetRight, page.OffsetTop, page.OffsetBottom) = (60, -60, 36, -36);
        AddChild(page);
        var title = Look.Label(Texts.Get("screen.title"), 46, Look.Gold, bold: true);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        page.AddChild(title);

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
        body.AddChild(_details.Root);

        // Beside the game's back button, which stands over the page's lower left corner.
        var foot = new MarginContainer { CustomMinimumSize = new Vector2(0, 84) };
        foot.AddThemeConstantOverride("margin_left", 190);
        _count.VerticalAlignment = VerticalAlignment.Center;
        foot.AddChild(_count);
        page.AddChild(foot);

        _sorts.AddThemeStyleboxOverride("panel", Look.Box(new Color(0.055f, 0.075f, 0.11f), Look.Gold, 14, 14));
        BuildSorts();
        AddChild(_sorts);
        _sorts.Visible = _filters.Root.Visible = _details.Root.Visible = false;

        // Lower than on the game's screens, where it would stand over the list.
        var back = Look.Named(PreloadManager.Cache.GetScene(SceneHelper.GetScenePath("ui/back_button")).Instantiate<NBackButton>(), "BackButton");
        float down = -14 - back.OffsetBottom;
        (back.OffsetTop, back.OffsetBottom) = (back.OffsetTop + down, back.OffsetBottom + down);
        AddChild(back);

        _filters.Closed += () => { Show(_filters.Root, false); _filterButton.GrabFocus(); };
        _filters.Changed += Refresh;
        _details.Closed += () => { Show(_details.Root, false); _table.Mark(null); _table.Root.GrabFocus(); };
        _table.Picked += Pick;
        _table.SortAsked += by => SortBy(by, by == _sort && !_ascending);
    }

    public override void _Ready() => ConnectSignals();

    public override void OnSubmenuOpened()
    {
        base.OnSubmenuOpened();
        Safely("open", () => { _sorts.Visible = false; Read(); });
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
        if (_profile?.Folder != profile?.Folder) { (_profile, _runs) = (profile, []); _filter.Clear(); CloseDetails(); }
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
        _table.Show(shown, _sort, _ascending, _reading && _runs.Count == 0 ? "" : Texts.Get(_runs.Count == 0 ? "runs.none" : "runs.none_fit"));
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

    private void Show(Control panel, bool shown)
    {
        panel.Visible = shown;
        if (shown && panel != _filters.Root) _filters.Root.Visible = false;
        if (shown && panel != _details.Root) CloseDetails();
        Look.Choose(_filterButton, _filters.Root.Visible || _filter.Chosen.Count > 0);
    }

    private void CloseDetails()
    {
        _details.Root.Visible = false;
        _table.Mark(null);
    }

    private void ToggleFilters()
    {
        _sorts.Visible = false;
        Show(_filters.Root, !_filters.Root.Visible);
    }

    private void Pick(LocalRun run) => Safely("details", () =>
    {
        _sorts.Visible = false;
        if (_details.Root.Visible && _table.Open?.File == run.File) { CloseDetails(); return; }
        Show(_details.Root, true);
        _table.Mark(run);
        _details.Show(run, _stack);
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
