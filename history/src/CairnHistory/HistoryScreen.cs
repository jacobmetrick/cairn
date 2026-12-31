using Cairn.Mods;
using Cairn.Runs;
using Godot;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Platform;

namespace CairnHistory;

/// <summary>
/// All runs in one list. The filters open on its left, and the list makes room. A run opens on a page of its own (<see cref="DetailsScreen"/>).
/// </summary>
internal sealed class HistoryScreen : Page
{
    public const string NodeName = "CairnHistoryScreen", FilterButtonName = "CairnFilterButton", SortButtonName = "CairnSortButton", AddName = "CairnAddTape", ImportName = "CairnImportTape", LinkName = "CairnOpenLink", SaidName = "CairnSaid", CountName = "CairnRunCount", AboutName = "CairnRunAbout", ViewName = "CairnView", TitleName = "CairnHistoryTitle";

    /// <summary>What is asked and how it is sorted, the same in the main menu and in a run, and after a replay.</summary>
    private static readonly RunFilter _filter = new();
    private static RunSort _sort = RunSort.Date;
    private static bool _ascending;

    internal static readonly TapeRuns Tapes = new();
    private readonly RunTable _table = new();
    private readonly RunGrid _grid = new();
    private readonly Button _view;
    private readonly Label _about = Look.Named(Look.Label("", 18, Look.Cream), AboutName);
    private readonly FilterPanel _filters;
    private readonly DetailsScreen _details;
    private readonly PickerScreen _picker;
    private readonly HFlowContainer _chips = Look.Flow(10);
    private readonly Label _count = Look.Named(Look.Label("", 16, Look.Muted), CountName);
    private readonly Label _title = Look.Named(Look.Label(Texts.Get("mod.name"), 30, Look.Gold, bold: true), TitleName);
    private readonly Button _filterButton, _sortButton, _add;
    private readonly PanelContainer _adding = Look.Panel("CairnAddChoices", 14);
    private readonly Popup _addition;
    /// <summary>What came of bringing in a tape, until something else is done.</summary>
    private readonly Label _said = Look.Named(Look.Label("", 20, Look.Gold), SaidName);
    private readonly PanelContainer _sorts = Look.Panel("CairnSortChoices", 14);
    private string _language = "";
    /// <summary>The run whose page was open last, since the screen was opened.</summary>
    private LocalRun? _last;

    /// <summary>All runs, and those of them that the game has a file of.</summary>
    private IReadOnlyList<LocalRun> _runs = [], _files = [];
    /// <summary>What Cairn Sync tells of the open profile.</summary>
    internal static SyncRuns Synced { get; private set; } = SyncRuns.None;
    internal static bool HasTape(LocalRun run) => Tapes.Has(run) || Synced.Of(run) is { OnServer: true, Tapes.Count: > 0 };
    internal static bool AnyTape => Tapes.Any || Synced.All.Any(r => r.OnServer && r.Tapes.Count > 0);
    /// <summary>Cairn Sync has told of something new that isn't shown yet.</summary>
    private bool _syncDue;
    private bool _loading;
    private int _tapesHere;
    private long _lookedAt;
    private Action? _afterTapes;
    private readonly Action _told;
    /// <summary>A run to open once it is known: a replay of its tape ended, or the tape was just brought in.</summary>
    private string? _wanted;
    private bool _reading;
    private GameProfile? _profile;
    private static string? _asked;

    /// <summary>The stars and notes, and how many runs are shown.</summary>
    internal static readonly Marks Kept = new(() => HistoryStorage.Files.ReadText(Cairn.Mods.RunMarks.FileName), text => { try { HistoryStorage.Files.WriteText(Cairn.Mods.RunMarks.FileName, text); return true; } catch (Exception e) { ModEntry.LogError($"The notes could not be written: {e.GetType().Name}"); return false; } });
    private int _shown;
    private bool _changed;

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
        if (screen != null && screen._language != Texts.Language) { foreach (var old in new NSubmenu[] { screen._details, screen._picker, screen }) { stack.RemoveChild(old); old.QueueFree(); } screen = null; }
        if (screen == null)
        {
            stack.AddChild(screen = new HistoryScreen { Visible = false });
            screen._details.Visible = screen._picker.Visible = false;
            stack.AddChild(screen._details);
            stack.AddChild(screen._picker);
        }
        stack.Push(screen);
    }

    private readonly Callable _focusMoved;
    private readonly Popup _sorting;

    private HistoryScreen() : base(NodeName)
    {
        _focusMoved = Callable.From<Control>(FocusMoved);
        _language = Texts.Language;
        _filters = new FilterPanel(_filter);
        _details = new DetailsScreen(Kept);
        _picker = new PickerScreen(_filter);
        _picker.Changed += Refresh;
        _filters.PickAsked += kind => Safely("picker", () => { _stack.Push(_picker); _picker.Show(kind, _runs, () => _shown); });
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
        _add = Look.Button(AddName, "", ToggleAdding, icon: Look.Plus);
        _add.AccessibilityName = _add.TooltipText = Texts.Get("tape.add");
        bar.AddChild(_add);
        bar.AddChild(_view);
        bar.AddChild(_sortButton);
        // In the middle of the page, whatever is in the bar beside it.
        AddChild(_title);
        _title.SetAnchorsAndOffsetsPreset(LayoutPreset.CenterTop);
        _title.GrowHorizontal = GrowDirection.Both;
        _title.OffsetTop = 19;
        Resized += Fit;
        // Also when the game drops the screen while it is open.
        TreeExiting += () => Safely("leaving", Unhear);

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
        foot.AddChild(_said);
        foot.AddChild(_count);
        page.AddChild(foot);

        _sorts.AddThemeStyleboxOverride("panel", Look.Box(new Color(0.055f, 0.075f, 0.11f), Look.Gold, 14, 14));
        BuildSorts();
        _sorting = new Popup(this, _sorts);
        _adding.AddThemeStyleboxOverride("panel", Look.Box(new Color(0.055f, 0.075f, 0.11f), Look.Gold, 14, 14));
        var ways = Look.Column(8);
        _adding.AddChild(ways);
        foreach (var (id, says, ask) in new (string, string, Action<Node, Action<string?, string>>)[] { (ImportName, "tape.import", PlaybackDoor.Import), (LinkName, "tape.link", PlaybackDoor.OpenLink) })
        {
            var way = Look.Button(id, Texts.Get(says), () => Safely("a tape", () => { _addition!.Close(); ask(this, BroughtIn); }), size: 20);
            way.Alignment = HorizontalAlignment.Left;
            ways.AddChild(way);
        }
        _addition = new Popup(this, _adding);
        _addition.Turned += open => { if (!open && Visible) Popup.Focus(_add); };
        _filters.Root.Visible = false;

        // Over the list's foot.
        AddBack(up: 40);

        _filters.Closed += () => { ShowFilters(false); _filterButton.GrabFocus(); };
        _filters.Changed += Refresh;
        _table.Picked += Pick;
        _grid.Picked += Pick;
        _grid.LeftUp += x => Bar().Where(c => c.IsVisibleInTree()).MinBy(c => Math.Abs(c.GetGlobalRect().GetCenter().X - x))?.GrabFocus();
        foreach (var button in new[] { _filterButton, _add, _view, _sortButton }) Down(button);
        _grid.Pointed += run => _about.Text = run == null || !HistoryConfig.Current.Grid ? "" : About(run);
        _add.Visible = false;
        ShowView();
        _table.SortAsked += SortBy;
        _sorting.Turned += open => { if (!open && Visible) Popup.Focus(_sortButton); };
        Kept.Changed += Changed;
        TreeExiting += () => Kept.Changed -= Changed;
        _details.FetchAsked += Fetch;
        _told = () => Safely("Cairn Sync", () => { _syncDue = true; if (Visible) LoadSync(); });
        TreeExiting += () => { if (SyncWay.IsThere) SyncWay.Unlisten(_told); };
        if (SyncWay.IsThere) SyncWay.Listen(_told);
    }

    private void Changed() => _changed = true;

    public override void OnSubmenuOpened()
    {
        base.OnSubmenuOpened();
        Safely("open", () => { _last = null; View.Mark(null); ShowView(); Read(); });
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
            // A star or a note may be another now.
            if (_changed) { _changed = false; Refresh(); }
            if (_syncDue) LoadSync();
        });
    }

    protected override void OnSubmenuHidden()
    {
        base.OnSubmenuHidden();
        Safely("hidden", Unhear);
    }

    private void Unhear()
    {
        if (GetViewport() is { } view && view.IsConnected(Viewport.SignalName.GuiFocusChanged, _focusMoved)) view.Disconnect(Viewport.SignalName.GuiFocusChanged, _focusMoved);
    }

    /// <summary>The sort choices lie over the list, so they go when the focus does.</summary>
    private void FocusMoved(Control to)
    {
        if (_sorting.IsOpen && to != _sortButton && !_sorts.IsAncestorOf(to)) _sorting.Close();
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
        if (_profile?.Folder != profile?.Folder)
        {
            // Another profile's runs are asked something else. A new screen for the same one goes on with what was asked.
            if (profile?.Folder != _asked) _filter.Clear();
            (_profile, _asked, _runs, _files, Synced) = (profile, profile?.Folder, [], [], SyncRuns.None);
        }
        if (profile == null) { Refresh(); return; }
        if (!Known.TryGetValue(profile.Folder, out var known))
        {
            var files = new GameRunFiles();
            Known[profile.Folder] = known = new LocalRuns(name => files.Read(profile, name), Mine);
        }
        (_reading, _syncDue) = (true, false);
        var mine = Mine;
        Refresh();
        _count.Text = Texts.Get("runs.reading");
        var names = new GameRunFiles().Names(profile);
        long began = System.Environment.TickCount64;
        _ = Task.Run(() =>
        {
            IReadOnlyList<LocalRun>? runs = null;
            var synced = SyncRuns.None;
            try { runs = known.Update(names, (done, of) => Later(() => { if (_reading) _count.Text = Texts.Get("runs.reading_of", done, of); })); }
            catch (Exception ex) { ModEntry.LogError($"Reading the runs failed: {ex.GetType().Name}"); }
            if (runs != null)
                try { synced = SyncRuns.Load(profile.Folder, Keys(runs), mine); }
                catch (Exception ex) { ModEntry.LogError($"Cairn Sync's runs could not be read: {ex.GetType().Name}"); }
            long took = System.Environment.TickCount64 - began;
            Later(() =>
            {
                _reading = false;
                if (runs != null) { _files = runs; ModEntry.Log($"{runs.Count} runs in {took} ms, {known.Unreadable} files not readable.{(synced.Connected ? $" {synced.Only.Count} more of other computers." : "")}"); }
                _unreadable = known.Unreadable;
                Take(synced);
                Merge();
                // What can be shown is shown first: looking through many tapes takes a moment.
                Later(() => LookAtTapes());
                // What it finds comes a moment later (LoadSync).
                SyncRuns.Look();
            });
        });
    }

    private static HashSet<string> Keys(IReadOnlyList<LocalRun> runs) => runs.Select(Marks.KeyOf).ToHashSet(StringComparer.Ordinal);

    private static void Take(SyncRuns synced)
    {
        Synced = synced;
        Synced.TakeMarks(Kept);
    }

    /// <summary>All runs in one list: the game's, those that have only a tape, and those of other computers.</summary>
    private void Merge()
    {
        var taped = Tapes.Only.ToList();
        var there = Keys(taped);
        _runs = _files.Concat(taped).Concat(Synced.Only.Where(r => !there.Contains(r.Key)).Select(r => r.Value)).OrderByDescending(r => r.Start).ThenBy(r => r.File, StringComparer.Ordinal).ToList();
        Refresh();
    }

    /// <summary>Cairn Sync has something new. While many files arrive it says so every half a second, so the tapes, which take a moment, are looked at less often.</summary>
    /// <param name="now">The tapes too, whatever is shown.</param>
    private void LoadSync(bool now = false)
    {
        if (_reading || _profile is not { } profile) { _syncDue = true; return; }
        if (_loading) { _syncDue = true; if (now) GetTree().CreateTimer(0.2).Timeout += () => { if (IsInstanceValid(this)) LoadSync(true); }; return; }
        (_loading, _syncDue) = (true, false);
        var (files, mine) = (_files, Mine);
        _ = Task.Run(() =>
        {
            SyncRuns? synced = null;
            try { synced = SyncRuns.Load(profile.Folder, Keys(files), mine); }
            catch (Exception ex) { ModEntry.LogError($"Cairn Sync's runs could not be read: {ex.GetType().Name}"); }
            Later(() =>
            {
                _loading = false;
                if (synced != null && _profile == profile) Take(synced);
                bool tapes = now || TapesHere() != _tapesHere;
                if (tapes && (now || System.Environment.TickCount64 - _lookedAt > 5000)) LookAtTapes(now);
                else
                {
                    Merge();
                    if (tapes) GetTree().CreateTimer(5).Timeout += () => { if (IsInstanceValid(this) && Visible) Safely("Cairn Sync", () => LoadSync()); };
                }
                if (_syncDue && Visible) LoadSync();
            });
        });
    }

    private static int TapesHere() => Synced.All.Sum(r => r.Tapes.Count(t => t.Here));

    /// <summary>The tape of the run that is shown is only on the server.</summary>
    private void Fetch(LocalRun run) => Safely("fetching", () =>
    {
        if (Synced.Of(run) is not { } its) return;
        Synced.Fetch(its.Run, why => Safely("fetching", () =>
        {
            if (!IsInstanceValid(this)) return;
            if (why != null) { _details.Say(run, why); return; }
            _afterTapes = () =>
            {
                if (_runs.FirstOrDefault(r => Marks.KeyOf(r) == Marks.KeyOf(run)) is not { } found || !_details.IsShown(run)) return;
                _last = found;
                _details.Show(found, Tapes.Of(found), _filter.Floors(found));
            };
            LoadSync(now: true);
        }));
    });

    private void Later(Action action) => Callable.From(() => { if (GodotObject.IsInstanceValid(this)) Safely("runs", action); }).CallDeferred();

    /// <summary>The account's IDs, to know the player's own seat in a co-op run. Compared only.</summary>
    private static HashSet<ulong> Mine => _mine ??= AccountIds();
    private static HashSet<ulong>? _mine;
    private static HashSet<ulong> AccountIds()
    {
        var mine = new HashSet<ulong>();
        foreach (var platform in Enum.GetValues<PlatformType>())
            try { mine.Add(PlatformUtil.GetLocalPlayerId(platform)); }
            catch (Exception) { } // a platform that isn't there: Steam is off
        return mine;
    }

    private int _unreadable;

    // ---- The tapes ----

    /// <param name="hidden">Also while a run's page lies over the list.</param>
    private void LookAtTapes(bool hidden = false)
    {
        if (_profile == null || !Visible && !hidden) return;
        long began = System.Environment.TickCount64;
        (_lookedAt, _tapesHere) = (began, TapesHere());
        try { Tapes.Look(_profile, Synced.Only); }
        catch (Exception ex) { ModEntry.LogError($"The tapes could not be listed: {ex.GetType().Name}"); }
        ModEntry.Log($"Cairn Playback: {Tapes.Playback}. Tapes looked at in {System.Environment.TickCount64 - began} ms.");
        MakeRuns();
    }

    /// <summary>The runs that have only a tape, one in each frame.</summary>
    private void MakeRuns()
    {
        bool more = false;
        try { more = Tapes.MakeNext(); }
        catch (Exception ex) { ModEntry.LogError($"No run from a tape: {ex.GetType().Name}"); more = true; }
        if (more) { GetTree().Connect(SceneTree.SignalName.ProcessFrame, Callable.From(() => { if (IsInstanceValid(this) && IsInsideTree()) Safely("tapes", MakeRuns); }), (uint)ConnectFlags.OneShot); return; }
        _add.Visible = Tapes.Playback == PlaybackDoor.State.Ready;
        Merge();
        (var after, _afterTapes) = (_afterTapes, null);
        after?.Invoke();
        if (_wanted is not { } wanted) return;
        _wanted = null;
        if (_runs.FirstOrDefault(r => Tapes.Of(r)?.Tapes.Any(t => t.Tape == wanted) == true) is not { } run) { ModEntry.Log("The run of a tape isn't in the list."); return; }
        View.Select(run);
        Pick(run);
    }

    /// <summary>A replay ended that was started here: its run's page again, over the list as it was.</summary>
    internal static bool ReturnTo(string tape)
    {
        if (NGame.Instance?.MainMenu?.SubmenuStack is not { } stack) return false;
        OpenOn(stack);
        if (stack.GetNodeOrNull<HistoryScreen>(NodeName) is not { } screen) return false;
        screen._wanted = tape;
        return true;
    }

    private void BroughtIn(string? tape, string said) => Safely("a tape", () =>
    {
        _said.Text = said;
        if (tape == null) return;
        _wanted = tape;
        LookAtTapes();
    });

    private void ToggleAdding()
    {
        _addition.Open();
        _adding.ResetSize();
        var under = _add.GetGlobalRect();
        _adding.GlobalPosition = new Vector2(under.End.X - _adding.Size.X, under.End.Y + 8);
        Popup.Focus(_adding.GetChild(0).GetChild<Control>(0));
    }

    private void Refresh()
    {
        var now = DateTimeOffset.Now;
        var shown = RunFilter.Sorted(_runs.Where(_filter.Ask(now, Beside)), _sort, _ascending);
        _shown = shown.Count;
        View.Show(shown, _sort, _reading && _runs.Count == 0 ? "" : Texts.Get(_runs.Count == 0 ? "runs.none" : "runs.none_fit"));
        if (!_reading)
        {
            string count = shown.Count == _runs.Count ? Texts.Get("runs.count", _runs.Count) : Texts.Get("runs.count_of", shown.Count, _runs.Count);
            _count.Text = _unreadable == 0 ? count : Texts.Get("runs.with_unreadable", count, _unreadable);
        }
        _sortButton.Text = SortText(_sort, _ascending);
        _filterButton.Text = _filter.Count == 0 ? "" : _filter.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Look.Choose(_filterButton, _filters.Root.Visible || _filter.Count > 0);
        Look.Empty(_chips);
        foreach (var (kind, value) in _filter.Chosen) Chip($"{kind}{value}", FilterPanel.NameOf(kind, value, alone: true), () => _filter.Toggle(kind, value));
        foreach (var pick in _filter.Picks) Chip($"{pick.Kind}{pick.What}{pick.How}{(pick.Without ? "Not" : "")}", PickerScreen.NameOf(pick), () => _filter.Toggle(pick));
        if (_filter.Words.Length > 0 && _filter.WordsFault == null) Chip("Words", _filter.Words.Length > 40 ? _filter.Words[..39] + "…" : _filter.Words, () => _filter.Type("", TimeSpan.Zero));
        _filters.Show(_runs);
        Fit();
        Ways();
    }

    /// <summary>One thing that is asked, in the bar. A press takes it back.</summary>
    private void Chip(string id, string says, Action drop)
    {
        var chip = Look.Button("CairnChip" + id.Replace('.', '_').Replace('|', '_').Replace('-', '_'), says, () => { drop(); Refresh(); _filterButton.GrabFocus(); }, on: true, icon: Look.SmallCross, size: 20);
        chip.IconAlignment = HorizontalAlignment.Right;
        chip.TooltipText = Texts.Get("filters.remove");
        _chips.AddChild(chip);
        Down(chip);
    }

    /// <summary>What is known of a run beside its file.</summary>
    private static RunExtras Beside(LocalRun run)
    {
        var mark = Kept.Of(run);
        return new RunExtras(mark.Star, mark.Note, HasTape: HasTape(run), Computers: Synced.Of(run)?.Computers, Branch: Tapes.Of(run)?.Branch != null);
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
    private List<Control> Bar() => [_filterButton, .. _chips.GetChildren().OfType<Control>(), .. _add.Visible ? new Control[] { _add } : [], _view, _sortButton];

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
        Look.Choose(_filterButton, shown || _filter.Count > 0);
        Ways();
        // By mouse nothing has to be marked.
        if (shown && NControllerManager.Instance?.IsUsingDirectionalNavigation == true) _filters.First.GrabFocus();
    }

    private void ToggleFilters()
    {
        ShowFilters(!_filters.Root.Visible);
    }

    private void Pick(LocalRun run) => Safely("details", () =>
    {
        _last = run;
        View.Mark(run);
        _stack.Push(_details);
        _said.Text = "";
        _details.Show(run, Tapes.Of(run), _filter.Floors(run));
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
        var parts = new List<string> { GameNames.Character(run.Character).Name, GameNames.Result(run).Text, run.Players > 1 ? Texts.Get("mode.with_players", GameNames.Mode(run), run.Players) : GameNames.Mode(run), Texts.Get("details.ascension", run.Summary.Ascension), Texts.Get("details.floors", run.Summary.Floor), GameNames.Time(run.Summary.RunTimeSeconds), GameNames.Date(run.Start) };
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
                var button = Look.Button($"CairnSort{sort}{(up ? "Up" : "Down")}", SortText(sort, up), () => { SortBy(sort, up); _sorting.Close(); Popup.Focus(_sortButton); }, size: 20);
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
        var choices = _sorts.GetChild(0).GetChildren().OfType<Button>().ToList();
        for (int i = 0; i < choices.Count; i++)
        {
            Look.Choose(choices[i], choices[i].Name == $"CairnSort{_sort}{(_ascending ? "Up" : "Down")}");
            Look.Ways(choices[i], i % 2 == 1 ? choices[i - 1] : null, i > 1 ? choices[i - 2] : null, i % 2 == 0 ? choices[i + 1] : null, i + 2 < choices.Count ? choices[i + 2] : null);
        }
        _sorting.Open();
        _sorts.ResetSize();
        var under = _sortButton.GetGlobalRect();
        _sorts.GlobalPosition = new Vector2(under.End.X - _sorts.Size.X, under.End.Y + 8);
        (_sorts.FindChild($"CairnSort{_sort}{(_ascending ? "Up" : "Down")}", true, false) as Control)?.GrabFocus();
    }
}
