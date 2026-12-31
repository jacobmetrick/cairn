using Cairn.Mods;
using System.Reflection;
using CairnPlayback.Core;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace CairnPlayback;

/// <summary>
/// The way into a replay (0.22.0, <c>docs/RUN-HISTORY.md</c>): the game's compendium <b>Run History</b> lists the tapes
/// too. A run with a <c>.run</c> file and a tape shows once, as the game's entry with the tape attached; a tape without
/// one is drawn from the tape (<see cref="TapeRunHistory"/>, in memory: nothing is written into the game's history).
/// While a run with a tape is shown, the tape charm sits by its date and seed (a click replays from the start), and a
/// click on a floor's glyph opens a chooser by the glyph: the room's start, an event's fight, the fight's turns, its end.
/// Every patch is applied on its own and fails safe: a member the game lacks leaves Run History as the game's own.
/// </summary>
internal static class RunHistoryTapes
{
    public const string CharmName = "CairnHistoryCharm", ChooserName = "CairnGlyphChooser", ImportName = "CairnImport", ShowFileName = "CairnShowTapeFile", ImportBoxName = "CairnImportBox", LinkName = "CairnOpenLink";

    private static List<HistoryRun> _runs = new();
    private static List<TapeRow> _rows = new();
    private static bool _opening;
    private static bool _displaying;
    private static NRunHistory? _screen;
    private static RunHistory? _shown;
    private static HistoryRun? _run;
    private static TapeRow? _seat;
    /// <summary>
    /// The player number (1-based) the shown seat's tape is watched as when the player picked on the page has no tape of
    /// their own (docs/SEAT-CHOICE.md): another seat's tape, watched as that player. Null: the tape's own seat.
    /// </summary>
    private static int? _watch;
    private static Control? _charm;
    private static Button? _importButton;
    private static Button? _showFileButton;
    private static Label? _status;
    private static FileDialog? _dialog;
    private static PanelContainer? _chooser;
    private static NMapPointHistoryEntry? _chooserGlyph;
    private static int _chooserFloor;
    private static bool _frameConnected;
    private static readonly Dictionary<string, (RunHistory History, TapeHistory.Facts Facts)> Built = new();
    /// <summary>The name each tape-drawn page was loaded under (<see cref="LoadPrefix"/>), for <see cref="DisplayPrefix"/>.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<RunHistory, string> ShownNames = new();
    private static readonly Dictionary<string, IReadOnlyList<RoomGlyph>> RoomsCache = new();
    private static readonly Dictionary<string, IReadOnlyList<FightSpan>> FightsCache = new();

    private static readonly FieldInfo? RunNamesField = AccessTools.Field(typeof(NRunHistory), "_runNames");
    private static readonly MethodInfo? RefreshAndSelect = AccessTools.Method(typeof(NRunHistory), "RefreshAndSelectRun");
    private static readonly FieldInfo? DateLabelField = AccessTools.Field(typeof(NRunHistory), "_dateLabel");
    private static readonly FieldInfo? DeathQuoteField = AccessTools.Field(typeof(NRunHistory), "_deathQuoteLabel");
    private static readonly FieldInfo? SelectedIconField = AccessTools.Field(typeof(NRunHistory), "_selectedPlayerIcon");
    private static readonly FieldInfo? GlyphHistoryField =AccessTools.Field(typeof(NMapPointHistoryEntry), "_runHistory");

    public static IReadOnlyList<HistoryRun> Runs => _runs;
    public static HistoryRun? Run => _run;
    public static TapeRow? Seat => _seat;
    public static int? Watch => _watch;
    public static NRunHistory? Screen => _screen != null && GodotObject.IsInstanceValid(_screen) && _screen.IsVisibleInTree() ? _screen : null;
    public static bool ChooserOpen => _chooser != null && GodotObject.IsInstanceValid(_chooser) && _chooser.Visible;

    // ---- patches ------------------------------------------------------------------------------------------------------

    public static void Install(Harmony h)
    {
        void Patch(string what, MethodBase? target, string? prefix = null, string? postfix = null, string? finalizer = null)
        {
            try
            {
                if (target == null) { ModEntry.LogError($"Run History: the game has no {what}; that part of the tapes in Run History is off."); return; }
                HarmonyMethod? M(string? n) => n == null ? null : new HarmonyMethod(AccessTools.Method(typeof(RunHistoryTapes), n));
                h.Patch(target, M(prefix), M(postfix), null, M(finalizer));
            }
            catch (Exception ex) { ModEntry.LogError($"Run History: patching {what} failed, that part is off: {ex.Message}"); }
        }
        // The list and an entry's load first: without both, no tape shows and nothing else matters.
        Patch("SaveManager.GetAllRunHistoryNames", AccessTools.Method(typeof(SaveManager), nameof(SaveManager.GetAllRunHistoryNames)), postfix: nameof(NamesPostfix));
        Patch("SaveManager.LoadRunHistory", AccessTools.Method(typeof(SaveManager), nameof(SaveManager.LoadRunHistory)), prefix: nameof(LoadPrefix));
        Patch("NRunHistory.OnSubmenuOpened", AccessTools.Method(typeof(NRunHistory), nameof(NRunHistory.OnSubmenuOpened)), prefix: nameof(OpenedPrefix), finalizer: nameof(OpenedFinalizer));
        Patch("NRunHistory.CanBeShown", AccessTools.Method(typeof(NRunHistory), nameof(NRunHistory.CanBeShown)), postfix: nameof(CanBeShownPostfix));
        Patch("NRunHistory.DisplayRun", AccessTools.Method(typeof(NRunHistory), "DisplayRun"), prefix: nameof(DisplayPrefix), postfix: nameof(DisplayPostfix), finalizer: nameof(DisplayFinalizer));
        Patch("NRunHistory.SelectPlayer", AccessTools.Method(typeof(NRunHistory), "SelectPlayer"), postfix: nameof(SelectPlayerPostfix));
        Patch("NRunHistory.OnSubmenuHidden", AccessTools.Method(typeof(NRunHistory), "OnSubmenuHidden"), postfix: nameof(HiddenPostfix));
        Patch("NActHistoryEntry._Ready", AccessTools.Method(typeof(NActHistoryEntry), nameof(NActHistoryEntry._Ready)), postfix: nameof(ActReadyPostfix));
        Patch("NMapPointHistoryEntry._Ready", AccessTools.Method(typeof(NMapPointHistoryEntry), nameof(NMapPointHistoryEntry._Ready)), postfix: nameof(GlyphReadyPostfix));
    }

    private static void OpenedPrefix(NRunHistory __instance)
    {
        try
        {
            _screen = __instance;
            KeepPageLeft(__instance);
            CloseChooser();
            (BroughtIn, _shownElsewhere) = (null, null);
            Rescan();
            AddImportButton(__instance);
            _opening = true;
        }
        catch (Exception ex) { ModEntry.LogError("Run History: listing the tapes failed: " + ex); _runs = new(); }
    }

    private const string PageContent = "ScreenContents/Content";
    private static float? _pageLeft;
    private static float _pageWidth;

    /// <summary>
    /// The page grows to the right alone (0.40.6). An act with more floors than fit on the screen (the console's rooms, a mod's
    /// long act) makes the page wider; the game's page grows to both sides, and its <c>ResizeScreen</c> then shrinks it with
    /// the left edge where it was, so each visit to such a run moved every page further off the screen's left.
    /// </summary>
    private static void KeepPageLeft(NRunHistory screen)
    {
        if (screen.GetNodeOrNull<Control>(PageContent) is not { } content || content.GrowHorizontal == Control.GrowDirection.End) return;
        content.GrowHorizontal = Control.GrowDirection.End;
        _pageLeft = content.Position.X;
        _pageWidth = content.Size.X;
    }

    /// <summary>
    /// An act with more floors than fit beside its name goes on in further rows under the first (0.40.7; the user's look). The
    /// game draws one row, whose end was off the screen: the console's rooms, or a mod's long act. An act that fits is left
    /// as the game made it. The game finds the glyphs by its own list (<c>Entries</c>), so only their place changes.
    /// </summary>
    private static void ActReadyPostfix(NActHistoryEntry __instance)
    {
        try
        {
            var glyphs = __instance.Entries;
            float room = _pageWidth;
            for (Node? n = __instance.GetParent(); n is Control c; n = n.GetParent())
            {
                if (c is MarginContainer) room -= c.GetThemeConstant("margin_left") + c.GetThemeConstant("margin_right");
                if (c.Name == "Content") break;
            }
            if (_pageWidth <= 0 || glyphs.Count == 0 || __instance.GetCombinedMinimumSize().X <= room) return;
            float gap = __instance.GetThemeConstant("separation");
            var size = glyphs[0].GetCombinedMinimumSize();
            // What stands beside the glyphs: the act's name.
            float beside = __instance.GetCombinedMinimumSize().X - glyphs.Count * (size.X + gap);
            int fit = Math.Max(1, (int)((room - beside) / (size.X + gap)));
            foreach (var name in __instance.GetChildren().OfType<Control>().Where(c => c is not NMapPointHistoryEntry))
            {
                // Beside the first row, not the middle of them all.
                name.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
                name.CustomMinimumSize = new Vector2(name.CustomMinimumSize.X, Math.Max(name.CustomMinimumSize.Y, size.Y));
            }
            var rows = new VBoxContainer { Name = "CairnActRows", MouseFilter = Control.MouseFilterEnum.Ignore };
            HBoxContainer? row = null;
            for (int i = 0; i < glyphs.Count; i++)
            {
                if (i % fit == 0)
                {
                    row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
                    row.AddThemeConstantOverride("separation", (int)gap);
                    rows.AddChild(row);
                }
                __instance.RemoveChild(glyphs[i]);
                row!.AddChild(glyphs[i]);
            }
            __instance.AddChild(rows);
            // The keys: along the floors in order, and up and down between the rows (to a shorter row's last floor).
            for (int i = 0; i < glyphs.Count; i++)
            {
                if (i > 0) glyphs[i].FocusNeighborLeft = glyphs[i - 1].GetPath();
                if (i + 1 < glyphs.Count) glyphs[i].FocusNeighborRight = glyphs[i + 1].GetPath();
                if (i >= fit) glyphs[i].FocusNeighborTop = glyphs[i - fit].GetPath();
                if (i / fit < (glyphs.Count - 1) / fit) glyphs[i].FocusNeighborBottom = glyphs[Math.Min(i + fit, glyphs.Count - 1)].GetPath();
            }
            ModEntry.Log($"Run History: an act of {glyphs.Count} floors in {rows.GetChildCount()} rows of {fit} (room {room}, beside {beside}, glyph {size}, gap {gap})");
        }
        catch (Exception ex) { ModEntry.LogError("Run History: an act's rows: " + ex); }
    }

    private static Exception? OpenedFinalizer(Exception? __exception)
    {
        _opening = false;
        return __exception;
    }

    private static void NamesPostfix(ref List<string> __result)
    {
        if (!_opening || _runs.Count == 0) return;
        try { __result = RunHistoryShelf.Merge(__result, _runs); }
        catch (Exception ex) { ModEntry.LogError("Run History: merging the tapes failed: " + ex.Message); }
    }

    private static void CanBeShownPostfix(ref bool __result)
    {
        if (__result) return;
        try { __result = PlaybackStorage.Sources().Any(s => { try { return s.Files().Any(); } catch (IOException) { return false; } }); }
        catch (Exception ex) { ModEntry.LogError("Run History: " + ex.Message); }
    }

    private static bool LoadPrefix(string fileName, ref ReadSaveResult<RunHistory> __result)
    {
        if (!RunHistoryShelf.IsTapeName(fileName)) return true;
        try
        {
            var built = Build(fileName).History;
            ShownNames.AddOrUpdate(built, fileName);
            __result = new ReadSaveResult<RunHistory>(built);
        }
        catch (Exception ex)
        {
            ModEntry.LogError($"Run History: drawing {fileName} from its tape failed: {ex}");
            __result = new ReadSaveResult<RunHistory>(ReadSaveStatus.Unrecoverable, ex.Message);
        }
        return false;
    }

    private static void DisplayPrefix(NRunHistory __instance, RunHistory history)
    {
        // The game's DisplayRun begins with _selectedPlayerIcon.Deselect(): an icon freed since threw there on every later
        // page ("Out of date run history", the page before left drawn). Playback 0.24.2 to 0.30.0 picked such an icon,
        // the page before's, queued for deletion, as it came back from a replay (IconOf). A freed or dying icon is let go.
        try
        {
            if (SelectedIconField?.GetValue(__instance) is NRunHistoryPlayerIcon old && !IsLiveIcon(old))
            {
                SelectedIconField.SetValue(__instance, null);
                ModEntry.Log("Run History: the selected player icon was freed; let go before the next page");
            }
        }
        catch (Exception ex) { ModEntry.LogError("Run History: the selected icon: " + ex.Message); }
        try
        {
            _displaying = true;
            CloseChooser();
            _shown = history;
            // A page drawn from a tape is found by the name it was loaded under: a branched tape (Take over) shares its
            // source's start time and seed.
            _run = (ShownNames.TryGetValue(history, out var shownName) ? RunHistoryShelf.Named(_runs, shownName) : null)
                ?? RunHistoryShelf.Find(_runs, history.StartTime, history.Seed);
            _seat = _run?.SeatFor(null);
            _watch = null;
        }
        catch (Exception ex) { ModEntry.LogError("Run History: " + ex.Message); _run = null; _seat = null; _watch = null; }
    }

    private static void DisplayPostfix(NRunHistory __instance)
    {
        try
        {
            ShowCharm(__instance);
            TapeQuote(__instance);
        }
        catch (Exception ex) { ModEntry.LogError("Run History: the charm: " + ex); }
    }

    private static Exception? DisplayFinalizer(Exception? __exception)
    {
        _displaying = false;
        return __exception;
    }

    /// <summary>The quote of a tape-only run that did not end (or whose end the tape lacks): the game's own quote for such
    /// a run is empty. Set after the page is drawn and after each player icon's pick, which loads the game's quote again
    /// (0.31.5: picking another player blanked it).</summary>
    private static void TapeQuote(NRunHistory screen)
    {
        if (_run is { HasRunFile: false } run && Built.TryGetValue(BuiltKey(run), out var b) && b.Facts.End is TapeHistory.End.InProgress or TapeHistory.End.Ended
            && DeathQuoteField?.GetValue(screen) is RichTextLabel quote)
            quote.Text = b.Facts.End == TapeHistory.End.InProgress
                ? "[center]" + Texts.Get("history.in_progress", b.History.MapPointHistory.Sum(a => a.Count)) + "[/center]"
                : "[center]" + Texts.Get("history.tape_ends") + "[/center]";
    }

    private static void SelectPlayerPostfix(NRunHistory __instance, NRunHistoryPlayerIcon playerIcon)
    {
        try
        {
            if (_run == null) return;
            TapeQuote(__instance);
            _seat = _run.SeatForPage(playerIcon.Player.Id, PagePlayers);
            _watch = WatchFor(playerIcon.Player.Id);
            CloseChooser();
            ShowSeatState();
        }
        catch (Exception ex) { ModEntry.LogError("Run History: " + ex.Message); }
    }

    /// <summary>
    /// The player number to watch the shown seat's tape as when <paramref name="playerId"/> (the icon picked) has no tape
    /// of their own: a co-op seat's tape drives every player's view (docs/SEAT-CHOICE.md). Null when the tape is that
    /// player's own, or the page does not list them.
    /// </summary>
    private static int? WatchFor(ulong playerId)
    {
        if (_seat is not { Coop: true, LocalNetId: not null } || (_run?.IsSeatFor(_seat, playerId, PagePlayers) ?? false)) return null;
        int slot = PlayerNumber(playerId);
        return slot > 0 ? slot : null;
    }

    private static IEnumerable<ulong> PagePlayers => _shown?.Players?.Select(p => p.Id) ?? Enumerable.Empty<ulong>();

    /// <summary>A tape's player as the shown page names them.</summary>
    private static ulong? PageId(TapeRow? seat) => seat == null ? null : (_run?.PageIdOf(seat.LocalNetId, PagePlayers, seat) ?? seat.LocalNetId);

    /// <summary>
    /// A player's name on a page drawn from a tape with stand-ins: uses the Recorder's local-only name cache when this
    /// computer recorded the run (for example an in-progress co-op run before <c>.run</c> exists), else "Player N" by slot
    /// (the game would otherwise ask the platform for the name of "2" and show the number). Null elsewhere.
    /// </summary>
    public static string? TapePageName(ulong id)
    {
        if (_shownElsewhere is { } other)
        {
            int at = other.Players.ToList().IndexOf(id);
            return other.Run.HasRunFile || at < 0 ? null : NameOnTape(other.Run, id, other.Players, at + 1);
        }
        // NSubmenuStack.Push calls OnSubmenuOpened (which synchronously runs DisplayRun on index 0) before setting
        // screen.Visible = true, so Screen (IsVisibleInTree) is still null during that first DisplayRun (0.46.1).
        if ((Screen == null && !_displaying) || _shown == null || _run is not { HasRunFile: false } run) return null;
        return NameOnTape(run, id, PagePlayers.ToList(), PlayerNumber(id));
    }

    /// <summary>Another mod's page shows this run and these players (<see cref="TapeDoor.Show"/>).</summary>
    private static (HistoryRun Run, IReadOnlyList<ulong> Players)? _shownElsewhere;
    internal static void ShownElsewhere(string? run, ulong[] players) => _shownElsewhere = RunHistoryShelf.Named(_runs, run!) is { } its ? (its, players) : null;

    private static string? NameOnTape(HistoryRun run, ulong id, IReadOnlyList<ulong> players, int n)
    {
        if (!run.Seats.Any(s => s.IdFree)) return null;
        if (PlayerNames.CachedForRun(run.Seed, run.StartTime, id) is { } cached) return cached;
        if (PlayerNames.Typed(run.Seats, players.ToList(), other => PlayerNames.CachedForRun(run.Seed, run.StartTime, other)).TryGetValue(id, out var typed)) return typed.Shown;
        return n > 0 ? Texts.Get("player.name", n) : null;
    }

    /// <summary>The other tapes of a co-op tape's run (each player's own), for the names their players typed.</summary>
    public static IEnumerable<TapeRow> SeatsOf(TapeRow tape) =>
        _runs.FirstOrDefault(r => !r.Branch && r.Seed == tape.Seed && r.Seats.Any(s => s.StartTime == tape.StartTime && s.LocalNetId == tape.LocalNetId))?.Seats
        ?? Enumerable.Empty<TapeRow>();

    /// <summary>The display names shown for the current Run History page's players (for the headless UI check).</summary>
    internal static IReadOnlyList<string> ShownPlayerNames() =>
        _shown?.Players == null ? Array.Empty<string>()
        : _shown.Players.Select(p => MegaCrit.Sts2.Core.Platform.PlatformUtil.GetPlayerNameRaw(_shown.PlatformType, p.Id)).ToList();

    /// <summary>The baked hover-tip texts on each live player icon of the shown page (for the headless UI check: catches
    /// names baked during <c>OnSubmenuOpened</c> before the screen becomes visible).</summary>
    internal static IReadOnlyList<string?> ShownIconTipTexts()
    {
        // On an Ascension run the game's tip has the Ascension in the name's place.
        if (Screen is not { } screen || _shown is not { Ascension: 0, Players: { } players }) return Array.Empty<string?>();
        var field = AccessTools.Field(typeof(NRunHistoryPlayerIcon), "_hoverTips");
        var result = new List<string?>(players.Count);
        foreach (var p in players)
        {
            string? text = null;
            if (IconOf(screen, p.Id) is { } icon && field?.GetValue(icon) is System.Collections.IEnumerable tips)
                foreach (var t in tips)
                    if (t is MegaCrit.Sts2.Core.HoverTips.HoverTip ht && !string.IsNullOrEmpty(ht.Description))
                        text = text == null ? ht.Description : text + "\n" + ht.Description;
            result.Add(text);
        }
        return result;
    }

    /// <summary>The player's number on the shown page (1 for the first, the host's slot), or 0.</summary>
    private static int PlayerNumber(ulong? playerId)
    {
        if (playerId == null || _shown?.Players is not { } players) return 0;
        for (int i = 0; i < players.Count; i++) if (players[i].Id == playerId) return i + 1;
        return 0;
    }

    private static void HiddenPostfix()
    {
        CloseChooser();
        LinkBox.Close();
    }

    private static void GlyphReadyPostfix(NMapPointHistoryEntry __instance)
    {
        var glyph = __instance;
        glyph.Released += _ =>
        {
            try
            {
                if (_run == null || _seat == null || GlyphHistoryField?.GetValue(glyph) is not RunHistory h || !ReferenceEquals(h, _shown)) return;
                OpenChooser(glyph, glyph.FloorNum);
            }
            catch (Exception ex) { ModEntry.LogError("Run History: the chooser: " + ex); }
        };
    }

    // ---- the list -----------------------------------------------------------------------------------------------------

    /// <summary>The tapes from Playback's sources (headers and indexes only), matched with the game's history.</summary>
    internal static void Rescan()
    {
        _scans++;
        PlayerNames.RefreshCache();
        Take(TapeShelf.List(PlaybackStorage.Sources(), PlaybackStorage.Aside.Why, PlaybackStorage.PutAside));
    }

    private static int _scans;

    private static void Take(List<TapeRow> rows)
    {
        _rows = rows;
        var names = SaveManager.Instance.GetAllRunHistoryNames();
        _runs = RunHistoryShelf.Runs(names, _rows, SeedOfRunFile);
        ModEntry.Log($"Run History: {_rows.Count} tape(s), {_runs.Count} run(s), {_runs.Count(r => r.HasRunFile)} with a .run file.");
    }

    /// <summary>The same with the files read in the background. Reading some twenty tapes takes a third of a second, in which the game would stand still.</summary>
    /// <param name="done">On the game's thread. If it failed, what was known before is still there.</param>
    internal static void RescanLater(Action done)
    {
        int scan = ++_scans;
        PlayerNames.RefreshCache();
        var sources = PlaybackStorage.Sources();
        var aside = PlaybackStorage.Aside;
        var names = SaveManager.Instance.GetAllRunHistoryNames().ToHashSet(StringComparer.OrdinalIgnoreCase);
        _ = Task.Run(() =>
        {
            List<TapeRow>? rows = null;
            var failed = new List<(string Path, long Size, string Why)>();
            try
            {
                rows = TapeShelf.List(sources, aside.Why, (path, size, why) => failed.Add((path, size, why)));
                // Known when they are asked for.
                foreach (string file in rows.Select(r => r.StartTime + RunHistoryShelf.RunExtension).Distinct().Where(names.Contains)) SeedOfRunFile(file);
            }
            catch (Exception ex) { ModEntry.LogError($"Run History: listing the tapes failed: {ex.GetType().Name}"); }
            Callable.From(() =>
            {
                try
                {
                    foreach (var (path, size, why) in failed) PlaybackStorage.PutAside(path, size, why);
                    // Unless they were listed again meanwhile.
                    if (rows != null && scan == _scans) Take(rows);
                }
                catch (Exception ex) { ModEntry.LogError($"Run History: listing the tapes failed: {ex}"); }
                done();
            }).CallDeferred();
        });
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string?> RunFileSeeds = new();

    /// <summary>The seed of the game's <c>.run</c> of that name, read once. Not by the game's loader: it renames a file it can't read, such as one of a newer game version.</summary>
    private static string? SeedOfRunFile(string name)
    {
        if (RunFileSeeds.TryGetValue(name, out var seed)) return seed;
        try
        {
            seed = OpenProfile.Now(ModEntry.LogError) is { } profile && new GameRunFiles().Read(profile, name) is { } file
                && System.Text.Json.Nodes.JsonNode.Parse(file)?["seed"] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue(out string? text) ? text : null;
        }
        catch (Exception ex) { ModEntry.LogError($"Run History: reading {name}: {ex.GetType().Name}"); seed = null; }
        return RunFileSeeds[name] = seed;
    }

    /// <summary>A tape-only run drawn from its tape, cached by the tape's location and size.</summary>
    internal static (RunHistory History, TapeHistory.Facts Facts) Build(string name)
    {
        var run = _runs.FirstOrDefault(r => r.Name == name) ?? throw new InvalidDataException("no such tape");
        var seat = run.SeatFor(null)!;
        string key = BuiltKey(run);
        if (Built.TryGetValue(key, out var cached)) return cached;
        try { return Built[key] = TapeRunHistory.Build(TapeFiles.Open(seat.Path), RoomsOf(seat)); }
        catch (Exception ex) when (ex is not (IOException or OutOfMemoryException)) { PlaybackStorage.PutAside(seat.Path, seat.Size, "its run can't be drawn: " + ex.Message); throw; }
    }

    private static string BuiltKey(HistoryRun run) => run.SeatFor(null) is { } seat ? $"{run.Name}|{seat.Path}|{seat.Size}" : run.Name;

    internal static IReadOnlyList<RoomGlyph> RoomsOf(TapeRow row)
    {
        string key = row.Path + "|" + row.Size;
        if (RoomsCache.TryGetValue(key, out var cached)) return cached;
        IReadOnlyList<RoomGlyph> rooms;
        try { rooms = RoomStrip.Of(TapeFiles.Open(row.Path)); }
        catch (Exception ex) { PlaybackStorage.PutAside(row.Path, row.Size, "its floors can't be read: " + ex.Message); rooms = Array.Empty<RoomGlyph>(); }
        return RoomsCache[key] = rooms;
    }

    internal static IReadOnlyList<FightSpan> FightsOf(TapeRow row)
    {
        string key = row.Path + "|" + row.Size;
        if (FightsCache.TryGetValue(key, out var cached)) return cached;
        IReadOnlyList<FightSpan> fights;
        try { fights = FightTurns.Of(ReplaySession.ScriptOf(TapeFiles.Open(row.Path))); }
        catch (Exception ex) { PlaybackStorage.PutAside(row.Path, row.Size, "its turns can't be read: " + ex.Message); fights = Array.Empty<FightSpan>(); }
        return FightsCache[key] = fights;
    }

    /// <summary>Shows the run listed under <paramref name="name"/> (the arrows' own path), for Import and the UI check.</summary>
    public static bool ShowRun(string name)
    {
        if (Screen is not { } screen || RunNamesField?.GetValue(screen) is not List<string> names || RefreshAndSelect == null) return false;
        int i = names.IndexOf(name);
        if (i < 0) return false;
        RefreshAndSelect.Invoke(screen, new object[] { i });
        return true;
    }

    /// <summary>
    /// The shown page's icon of player <paramref name="id"/>. The game's DisplayRun queues the page before's icons for
    /// deletion and adds the new ones in the same frame, so until the frame ends both are in the tree, and in single
    /// player every page's one player has the same ID. Only a live icon whose player is on the shown page counts.
    /// </summary>
    private static NRunHistoryPlayerIcon? IconOf(NRunHistory screen, ulong id) =>
        All(screen).OfType<NRunHistoryPlayerIcon>().FirstOrDefault(p => IsLiveIcon(p) && p.Player?.Id == id && OnShownPage(p.Player));

    private static bool IsLiveIcon(NRunHistoryPlayerIcon icon) => GodotObject.IsInstanceValid(icon) && !icon.IsQueuedForDeletion();

    private static bool OnShownPage(RunHistoryPlayer? player) =>
        player != null && _shown?.Players is { } players && players.Any(p => ReferenceEquals(p, player));

    /// <summary>For the UI check (<c>entry:next|prev</c>): the next (older) or previous page, as the screen's arrows load it.</summary>
    public static string? StepEntry(int delta)
    {
        if (Screen is not { } screen || RefreshAndSelect == null) return "Run History is not open";
        int index = (int?)AccessTools.Field(typeof(NRunHistory), "_index")?.GetValue(screen) ?? -1;
        int count = (RunNamesField?.GetValue(screen) as List<string>)?.Count ?? 0;
        int to = index + delta;
        if (to < 0 || to >= count) return $"no entry {to + 1} of {count}";
        try { RefreshAndSelect.Invoke(screen, new object[] { to }); }
        catch (TargetInvocationException ex) { return "the page threw: " + (ex.InnerException ?? ex).Message; }
        return null;
    }

    /// <summary>
    /// For the UI check: null when the page is whole (its selected player icon live and of the shown page, so the deck,
    /// relics and quote are this run's, and no "Out of date run history"); else what is wrong.
    /// </summary>
    public static string? PageProblem()
    {
        if (Screen is not { } screen) return "Run History is not open";
        if (screen.GetNodeOrNull<Control>("%OutOfDateVisual") is { Visible: true }) return "the page shows \"Out of date run history\"";
        if (SelectedIconField?.GetValue(screen) is not NRunHistoryPlayerIcon icon) return "no player icon selected";
        if (!IsLiveIcon(icon)) return "the selected player icon is freed or queued for deletion (the page before's)";
        if (!OnShownPage(icon.Player)) return $"the selected player icon is another page's ({icon.Player?.Character})";
        if (_pageLeft is { } left && screen.GetNodeOrNull<Control>(PageContent) is { } content && Math.Abs(content.Position.X - left) > 1)
            return $"the page has moved sideways: its left edge is at {content.Position.X}, {left} when opened";
        return null;
    }

    /// <summary>For the UI check (<c>seat:N</c>): player N's icon on the shown page picked, as a click does. Null when done.</summary>
    public static async Task<string?> PickPlayer(int player)
    {
        if (Screen is not { } screen) return "Run History is not open";
        if (_shown?.Players is not { } players || player < 1 || player > players.Count) return $"the page has no player {player}";
        ulong id = players[player - 1].Id;
        if (IconOf(screen, id) is not { } icon) return $"no icon for player {player}";
        AccessTools.Method(typeof(NRunHistory), "SelectPlayer")?.Invoke(screen, new object[] { icon });
        var tree = (SceneTree)Engine.GetMainLoop();
        for (int i = 0; i < 3; i++) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        return null;
    }

    /// <summary>For the UI check (<c>unlisted:TEXT</c>): the source of a listed tape whose file name holds TEXT, or null when there is none.</summary>
    public static string? SourceOf(string text) => _runs.SelectMany(r => r.Seats).FirstOrDefault(s => s.FileName.Contains(text, StringComparison.OrdinalIgnoreCase))?.Source;

    /// <summary>The run whose tape's file name contains <paramref name="text"/> (any seat), shown.</summary>
    public static string? ShowTape(string text)
    {
        var run = _runs.FirstOrDefault(r => r.Seats.Any(s => s.FileName.Contains(text, StringComparison.OrdinalIgnoreCase)));
        if (run == null) return $"no tape matching '{text}' in Run History";
        if (!ShowRun(run.Name)) return $"Run History does not list {run.Name}";
        var seat = run.Seats.First(s => s.FileName.Contains(text, StringComparison.OrdinalIgnoreCase));
        if (_run == run) _seat = seat;
        return _run == run ? null : $"Run History shows another run than {run.Name}";
    }

    /// <summary>
    /// For the UI check (<c>historyvs:TEXT</c>): the run whose tape's file name holds TEXT and which has the game's
    /// <c>.run</c>, drawn both ways: the page the tape alone would give (<see cref="TapeRunHistory"/>, as for a run with
    /// no <c>.run</c>) and the game's own <c>.run</c> through its loader, each written as the game's JSON
    /// (<c>checks/history-SEED-tape.json</c>, <c>-run.json</c>) and compared field by field. Returns the differences, or
    /// null when they are the same.
    /// </summary>
    public static string? CompareWithRunFile(string text, Action<string> write)
    {
        var run = _runs.FirstOrDefault(r => r.Seats.Any(s => s.FileName.Contains(text, StringComparison.OrdinalIgnoreCase)));
        if (run == null) return $"no tape matching '{text}' in Run History";
        if (!run.HasRunFile) return $"{run.Name} has no .run to compare with";
        var seat = run.Seats.First(s => s.FileName.Contains(text, StringComparison.OrdinalIgnoreCase));
        var (history, facts) = TapeRunHistory.Build(TapeFiles.Open(seat.Path), RoomsOf(seat));
        var game = SaveManager.Instance.LoadRunHistory(run.Name);
        if (!game.Success || game.SaveData == null) return $"the game's {run.Name} does not load: {game.ErrorMessage}";
        string tapeJson = SaveManager.ToJson(history), runJson = SaveManager.ToJson(game.SaveData);
        string stem = $"checks/history-{run.Seed}";
        WorkDir.Write(stem + "-tape.json", tapeJson);
        WorkDir.Write(stem + "-run.json", runJson);
        var diffs = new List<string>();
        JsonDiff(System.Text.Json.Nodes.JsonNode.Parse(tapeJson), System.Text.Json.Nodes.JsonNode.Parse(runJson), "", diffs);
        string from = !facts.FromRunEnd ? "its last checkpoint" : facts.HistoryJson != null ? "its RunEnd's entry" : "its RunEnd's final save";
        write($"history vs .run: {seat.FileName} drawn from {from} #{facts.Checkpoint}"
              + $" ({facts.End}); {run.Name}; {diffs.Count} field(s) differ; both in {WorkDir.Where(stem)}-*.json");
        foreach (var d in diffs.Take(40)) write("  " + d);
        if (facts.FromRunEnd)
        {
            // For contrast, not checked: the page as 0.22.0 drew it, from the last checkpoint.
            var (old, oldFacts) = TapeRunHistory.Build(TapeFiles.Open(seat.Path), RoomsOf(seat), useRunEnd: false);
            var oldDiffs = new List<string>();
            JsonDiff(System.Text.Json.Nodes.JsonNode.Parse(SaveManager.ToJson(old)), System.Text.Json.Nodes.JsonNode.Parse(runJson), "", oldDiffs);
            write($"  (from the last checkpoint #{oldFacts.Checkpoint} instead, as before 0.23.0: {oldDiffs.Count} field(s) would differ)");
            foreach (var d in oldDiffs.Take(15)) write("    " + d);
        }
        return diffs.Count == 0 ? null : $"{diffs.Count} field(s) differ from the game's .run, first {diffs[0]}";
    }

    /// <summary>For the UI check (<c>migratevs:PATH</c>): <paramref name="ours"/> against the game's own load of the
    /// <c>.run</c> <paramref name="runName"/> in this profile's history, field by field; null when they are the same.</summary>
    public static string? CompareWithGame(RunHistory ours, string runName, string label, Action<string> write)
    {
        var game = SaveManager.Instance.LoadRunHistory(runName);
        if (!game.Success || game.SaveData == null) return $"the game's {runName} does not load: {game.ErrorMessage} ({game.Status})";
        var diffs = new List<string>();
        JsonDiff(System.Text.Json.Nodes.JsonNode.Parse(SaveManager.ToJson(ours)), System.Text.Json.Nodes.JsonNode.Parse(SaveManager.ToJson(game.SaveData)), "", diffs);
        write($"migration vs the game's load: {label}; the game's load {game.Status}; {diffs.Count} field(s) differ");
        foreach (var d in diffs.Take(40)) write("  " + d);
        return diffs.Count == 0 ? null : $"{diffs.Count} field(s) differ from the game's load, first {diffs[0]}";
    }

    private static void JsonDiff(System.Text.Json.Nodes.JsonNode? a, System.Text.Json.Nodes.JsonNode? b, string path, List<string> diffs)
    {
        static string Show(System.Text.Json.Nodes.JsonNode? n)
        {
            string s = n?.ToJsonString() ?? "(absent)";
            return s.Length > 80 ? s[..80] + "…" : s;
        }
        if (a is System.Text.Json.Nodes.JsonObject oa && b is System.Text.Json.Nodes.JsonObject ob)
        {
            foreach (var k in oa.Select(p => p.Key).Union(ob.Select(p => p.Key)))
                JsonDiff(oa[k], ob[k], path + "." + k, diffs);
            return;
        }
        if (a is System.Text.Json.Nodes.JsonArray xa && b is System.Text.Json.Nodes.JsonArray xb)
        {
            if (xa.Count != xb.Count) { diffs.Add($"{path}: {xa.Count} items, the .run {xb.Count}"); return; }
            for (int i = 0; i < xa.Count; i++) JsonDiff(xa[i], xb[i], $"{path}[{i}]", diffs);
            return;
        }
        if ((a?.ToJsonString() ?? "") != (b?.ToJsonString() ?? "")) diffs.Add($"{path}: tape {Show(a)}, .run {Show(b)}");
    }

    // ---- the charm and Import ---------------------------------------------------------------------------------------

    private static string CharmTip()
    {
        if (_seat == null) return "";
        var parts = new List<UiText> { Texts.Of(_run!.Seats.Count > 1 ? "history.recorded_seats" : "history.recorded", _seat.FileName, _run.Seats.Count) };
        if (_watch is int w) parts.Add(Texts.Of("history.no_own_tape", w, PlayerNumber(PageId(_seat))));
        if (_seat.BranchedAt is long taken)
            parts.Add(Texts.Of(_seat.BranchFloor > 0 ? "history.taken_over_floor" : "history.taken_over", TapeText.Plain(_seat.BranchOf, 80),
                $"{DateTimeOffset.FromUnixTimeSeconds(taken).LocalDateTime:yyyy-MM-dd HH:mm}", _seat.BranchFloor));
        parts.Add(InRun ? Texts.Of("history.in_run") : Refusal() is { } refused ? Texts.Of("history.refused_tip", refused) : Texts.Of("history.click"));
        return UiText.Sentences(parts).Shown;
    }

    /// <summary>
    /// The shown seat's mod build check (<see cref="ModBuildGate"/>, the user's rules of 2026-12-13): why its tape can't
    /// start in this game (another game version, other gameplay mods), else null. From the tape's header only, once per
    /// tape and size.
    /// </summary>
    private static UiText? Refusal() => _seat is { } seat ? RefusalOf(seat) : null;

    internal static UiText? RefusalOf(TapeRow seat) => InRun ? Texts.Of("history.in_run")
        : ModBuildGate.For(seat.Path + "|" + seat.Size, () => Cairn.Tape.TapeReader.ReadSummary(TapeFiles.Read(seat.Path)).Item1).Why;

    /// <summary>
    /// A run is up behind Run History (0.58.0, the user's ask): opened from the pause menu, through the Compendium. A replay would
    /// tear that run down under the player, or the replay already running. So nothing starts there; the pages can be looked at, and tapes brought in.
    /// </summary>
    private static bool InRun => MegaCrit.Sts2.Core.Runs.RunManager.Instance is { IsInProgress: true };

    /// <summary>The text the status line shows for a per-page message (refusal or Show tape file), cleared on page change.</summary>
    private static string? _pageStatus;

    /// <summary>
    /// The charm's tooltip and look for the shown seat, and the status line: a refused tape's charm is dimmed with the
    /// reason in its tooltip and the status line; a click on it, or on a floor, starts nothing (<see cref="StartAt"/>).
    /// </summary>
    private static void ShowSeatState()
    {
        bool inRun = InRun;
        var refused = inRun ? Texts.Of("history.in_run") : Refusal();
        if (_charm != null && GodotObject.IsInstanceValid(_charm))
        {
            _charm.TooltipText = CharmTip();
            _charm.Modulate = refused == null ? Colors.White : new Color(1, 1, 1, 0.35f);
            _charm.MouseDefaultCursorShape = refused == null ? Control.CursorShape.PointingHand : Control.CursorShape.Forbidden;
            _charm.AccessibilityName = refused == null ? Texts.Get("history.replay") : Texts.Get("history.replay_not", refused);
        }
        if (_showFileButton != null && GodotObject.IsInstanceValid(_showFileButton))
            _showFileButton.Visible = _seat != null;
        if (_status == null || !GodotObject.IsInstanceValid(_status)) return;
        if (refused != null && _seat != null)
        {
            string text = inRun ? refused.Shown : Texts.Get("history.refused", refused);
            if (_status.Text != text) ModEntry.Log(inRun ? "Run History: opened during a run, no replay starts here" : $"Run History: {_seat.FileName} refused by the mod build check: {refused.English}");
            _status.Text = _pageStatus = text;
        }
        else if (_pageStatus != null && _status.Text == _pageStatus) _status.Text = _pageStatus = null;
    }

    private static void ShowCharm(NRunHistory screen)
    {
        if (_charm == null || !GodotObject.IsInstanceValid(_charm))
        {
            _charm = TapeCharm.Create(64, "", () => StartAt(null, ReplaySession.Point.Room, null));
            _charm.Theme = Cairn.Mods.TextsInGame.Theme();
            _charm.Name = CharmName;
            _charm.TopLevel = false;
            screen.AddChild(_charm);
            ConnectFrame();
            // Where it goes, in the log (the screen's layout comes from the game's scene, which may change).
            if (DateLabelField?.GetValue(screen) is Control date)
            {
                var chain = new List<string>();
                for (Node? n = date; n != null && n != screen; n = n.GetParent())
                    chain.Add(n is Control c ? $"{n.Name}({n.GetType().Name} {c.GetGlobalRect()})" : n.Name.ToString());
                ModEntry.Log("Run History: the charm goes left of the summary line (else the date line, here): " + string.Join(" < ", chain));
            }
        }
        _charm.Visible = _seat != null;
        ShowSeatState();
        Place();
    }

    /// <summary>The left edge, in global coordinates, of the text drawn by <paramref name="date"/> and by its sibling lines
    /// that reach into the band from <paramref name="top"/> to <paramref name="bottom"/> (the charm is taller than the date
    /// line). The game's date label is right-aligned text in a box narrower than the text (v0.114: 140 px for "December
    /// 13, 2026, 6:42 AM"), drawn out past the box's left edge, so the box alone put the charm over the text (2026-12-13).
    /// </summary>
    private static float TextLeft(Control date, float top, float bottom)
    {
        float left = DrawnLeft(date);
        if (date.GetParent() is Control block)
            foreach (var line in block.GetChildren().OfType<Control>())
            {
                if (line == date || !line.IsVisibleInTree()) continue;
                var r = line.GetGlobalRect();
                if (r.End.Y > top && r.Position.Y < bottom) left = Math.Min(left, DrawnLeft(line));
            }
        return left;
    }

    /// <summary>Where a label's text starts on the screen: the box's left edge, or further left when its text is wider
    /// than the box and aligned right or centred.</summary>
    private static float DrawnLeft(Control c)
    {
        var r = c.GetGlobalRect();
        float width = 0;
        try
        {
            if (c is RichTextLabel rich) width = rich.GetContentWidth();
            else if (c is Label label && label.Text.Length > 0)
                width = label.GetThemeFont("font").GetStringSize(label.Text, fontSize: label.GetThemeFontSize("font_size")).X;
        }
        catch (Exception) { width = 0; }   // the box alone, as before
        float drawn = width * c.GetGlobalTransform().Scale.X;
        if (drawn <= r.Size.X) return r.Position.X;
        bool centred = c is Label { HorizontalAlignment: HorizontalAlignment.Center };
        return centred ? r.Position.X - (drawn - r.Size.X) / 2 : Math.Min(r.Position.X, r.End.X - drawn);
    }

    /// <summary>Where the run's summary line (victory, defeat by what, the tape's end) starts on the screen, and the middle
    /// of its lines' height. Its text is centred (a <c>[center]</c> tag or the label's alignment) or as the label aligns it,
    /// and may be narrower than its box.</summary>
    private static (float Left, float MiddleY) SummaryText(RichTextLabel quote)
    {
        var r = quote.GetGlobalRect();
        var scale = quote.GetGlobalTransform().Scale;
        float width = 0, height = 0;
        try { width = quote.GetContentWidth() * scale.X; height = quote.GetContentHeight() * scale.Y; }
        catch (Exception) { }
        if (width <= 0) width = r.Size.X;
        if (height <= 0 || height > r.Size.Y) height = r.Size.Y;
        var align = quote.Text.Contains("[center]") ? HorizontalAlignment.Center
            : quote.Text.Contains("[right]") ? HorizontalAlignment.Right : quote.HorizontalAlignment;
        float left = align switch
        {
            HorizontalAlignment.Center => r.Position.X + (r.Size.X - width) / 2,
            HorizontalAlignment.Right => r.End.X - width,
            _ => r.Position.X,
        };
        return (left, r.Position.Y + height / 2);
    }

    /// <summary>The charm by the run's date and seed lines (left of them), the chooser by its glyph; once a frame, as the
    /// screen's contents scroll and slide.</summary>
    private static void Place()
    {
        if (Screen is not { } screen) return;
        if (_charm != null && GodotObject.IsInstanceValid(_charm) && _charm.Visible)
        {
            // Under the character portraits, centred (the user, 2026-12-13, 0.24.3); else left of the run's summary line
            // (0.24.2), else by the date line.
            if (PortraitsRect(screen) is Rect2 icons)
                _charm.GlobalPosition = new Vector2(icons.Position.X + icons.Size.X / 2 - _charm.Size.X / 2, icons.End.Y + 4);
            else if (DeathQuoteField?.GetValue(screen) is RichTextLabel quote && quote.IsVisibleInTree() && quote.Text.Length > 0)
            {
                var (left, middle) = SummaryText(quote);
                _charm.GlobalPosition = new Vector2(left - _charm.Size.X - 12, middle - _charm.Size.Y / 2);
            }
            else if (DateLabelField?.GetValue(screen) is Control date && date.IsVisibleInTree())
            {
                var r = date.GetGlobalRect();
                float y = r.Position.Y + r.Size.Y / 2 - _charm.Size.Y / 2;
                _charm.GlobalPosition = new Vector2(TextLeft(date, y, y + _charm.Size.Y) - _charm.Size.X - 12, y);
            }
        }
        if (ChooserOpen)
        {
            if (_chooserGlyph == null || !GodotObject.IsInstanceValid(_chooserGlyph) || !_chooserGlyph.IsVisibleInTree()) { CloseChooser(); return; }
            var g = _chooserGlyph.GetGlobalRect();
            var size = _chooser!.Size;
            var view = screen.GetViewportRect().Size;
            float x = Mathf.Clamp(g.Position.X + g.Size.X / 2 - size.X / 2, 8, Math.Max(8, view.X - size.X - 8));
            float y = g.Position.Y - size.Y - 6;
            if (y < 8) y = g.End.Y + 6;
            _chooser.GlobalPosition = new Vector2(x, y);
        }
    }

    private static readonly FieldInfo? PlayerIconsField = AccessTools.Field(typeof(NRunHistory), "_playerIconContainer");

    /// <summary>The players' portraits on the page (one, or a co-op run's several), as one rectangle; null when the game
    /// shows none.</summary>
    private static Rect2? PortraitsRect(NRunHistory screen)
    {
        if (PlayerIconsField?.GetValue(screen) is not Control box || !box.IsVisibleInTree()) return null;
        Rect2? all = null;
        foreach (var icon in box.GetChildren().OfType<Control>().Where(c => c.IsVisibleInTree() && !c.IsQueuedForDeletion()))
        {
            var r = icon.GetGlobalRect();
            if (r.Size.X <= 0 || r.Size.Y <= 0) continue;
            all = all is Rect2 a ? a.Merge(r) : r;
        }
        return all;
    }

    private static void ConnectFrame()
    {
        if (_frameConnected) return;
        ((SceneTree)Engine.GetMainLoop()).ProcessFrame += OnFrame;
        _frameConnected = true;
    }

    private static void OnFrame()
    {
        if (_screen == null || !GodotObject.IsInstanceValid(_screen))
        {
            ((SceneTree)Engine.GetMainLoop()).ProcessFrame -= OnFrame;
            _frameConnected = false;
            _screen = null;
            return;
        }
        Place();
    }

    private static string? _importLanguage;

    private static void AddImportButton(NRunHistory screen)
    {
        // Once a screen: the list is filled again on each opening and after an import (0.37.2: the button's parent is its box,
        // not the screen, so another box came on top of the last each time; the user's look).
        // Made again when the language changed since: the player's "Keep this mod in English" (the screen outlives a visit to
        // the Mods screen).
        if (screen.GetNodeOrNull<VBoxContainer>(ImportBoxName) is { } existing && !existing.IsQueuedForDeletion())
        {
            if (_importLanguage == Texts.Language) return;
            screen.RemoveChild(existing);
            existing.QueueFree();
            if (_dialog != null && GodotObject.IsInstanceValid(_dialog)) _dialog.QueueFree();
            _dialog = null;
            _status = null;
            _pageStatus = null;
        }
        _importLanguage = Texts.Language;
        var box = new VBoxContainer
        {
            AnchorLeft = 0, AnchorTop = 1, AnchorRight = 0, AnchorBottom = 1,
            OffsetLeft = 24, OffsetTop = -96, OffsetRight = 520, OffsetBottom = -24,
            // The line over the buttons may take two lines: it grows up, and the buttons stay where they are.
            GrowVertical = Control.GrowDirection.Begin, Alignment = BoxContainer.AlignmentMode.End,
            Name = ImportBoxName, MouseFilter = Control.MouseFilterEnum.Ignore, Theme = Cairn.Mods.TextsInGame.Theme(),
        };
        _status = UiKit.Label(13, UiKit.Text, wrap: true, width: 496);
        _status.Name = "CairnImportStatus";
        box.AddChild(_status);
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 8);
        _importButton = UiKit.TextButton(Texts.Get("history.import"), Texts.Get("history.import_tip"), OpenImportDialog, Glyph.Import);
        _importButton.Name = ImportName;
        _importButton.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        row.AddChild(_importButton);
        var link = UiKit.TextButton(Texts.Get("history.link"), Texts.Get("history.link_tip"), () => { if (Screen is { } shown) LinkBox.Open(shown); });
        link.Name = LinkName;
        link.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        row.AddChild(link);
        string showTip = Texts.Get(Cairn.Mods.ModFiles.CanShowFolder ? "history.show_tip" : "history.copy_tip");
        _showFileButton = UiKit.TextButton(Texts.Get("history.show_file"), showTip, () => ShowTapeFile());
        _showFileButton.Name = ShowFileName;
        _showFileButton.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        _showFileButton.Visible = _seat != null;
        row.AddChild(_showFileButton);
        box.AddChild(row);
        screen.AddChild(box);
    }

    /// <summary>
    /// Copies the path of the folder holding the shown seat's tape and, on v0.115 and later, opens the mod's storage folder
    /// (<c>ModStorage.ShowFolder</c>, which opens only the top one; the rules let a mod open no other: 0.59.1), and names the file (plus <c>.tail</c> when in progress) on the status line (reports-and-sharing.md 4.3).
    /// </summary>
    public static string? ShowTapeFile(bool openInOs = true)
    {
        if (_seat is not { } seat) return null;
        string msg = ShowFile(seat, openInOs);
        if (_status != null && GodotObject.IsInstanceValid(_status)) _status.Text = _pageStatus = msg;
        return msg;
    }

    internal static string ShowFile(TapeRow seat, bool openInOs)
    {
        var (modId, folderPath, subPath) = PlaybackStorage.LocationOf(seat);
        string file = TapeText.Plain(seat.FileName, 120);
        string shownFile = seat.InProgress ? Texts.Get("history.file_tail", file, Cairn.Tape.TapeFormat.TailSuffix) : file;
        bool headless = DisplayServer.GetName() == "headless";
        bool opened = openInOs && !headless && Cairn.Mods.ModFiles.TryShowFolder(modId);
        string msg;
        if (openInOs && !headless) DisplayServer.ClipboardSet(folderPath);
        if (opened || (Cairn.Mods.ModFiles.CanShowFolder && (!openInOs || headless))) msg = Texts.Get("history.file_at", subPath, shownFile);
        else msg = Texts.Get("history.file_copied", subPath, shownFile);
        ModEntry.Log($"Run History: Show tape file ({subPath}/{file}, inProgress={seat.InProgress}, opened={opened}).");
        return msg;
    }

    /// <summary>For the UI check: what is wrong with the import area, else null: more than one, or not all on the screen.</summary>
    public static string? ImportAreaWrong()
    {
        if (Screen is not { } screen) return "Run History is not open";
        var boxes = screen.GetChildren().OfType<VBoxContainer>().Where(b => b.GetNodeOrNull<Label>("CairnImportStatus") != null && !b.IsQueuedForDeletion()).ToList();
        if (boxes.Count != 1) return $"{boxes.Count} import areas";
        return boxes[0].GetViewport().GetVisibleRect().Encloses(boxes[0].GetGlobalRect()) ? null : $"the import area is off the screen: {boxes[0].GetGlobalRect()}";
    }

    private static void OpenImportDialog() { BroughtIn = null; if (Screen is { } screen) OpenImportDialog(screen); }

    internal static void OpenImportDialog(Node screen)
    {
        // One for each page that asks.
        if (_dialog != null && GodotObject.IsInstanceValid(_dialog) && _dialog.GetParent() != screen) { _dialog.QueueFree(); _dialog = null; }
        if (_dialog == null || !GodotObject.IsInstanceValid(_dialog))
        {
            _dialog = new FileDialog
            {
                FileMode = FileDialog.FileModeEnum.OpenFile,
                Access = FileDialog.AccessEnum.Filesystem,
                Filters = new[] { "*" + TapeShelf.Extension + " ; " + Texts.Get("history.import_filter") },
                UseNativeDialog = false,
                Title = Texts.Get("history.import_title"),
                Theme = Cairn.Mods.TextsInGame.Theme(),
                Name = "CairnImportDialog",
            };
            // The player's own choice: the only file outside the mod's storage an import reads.
            _dialog.FileSelected += path => { Cairn.Mods.OutsideFiles.Current.Pick(path); Import(path); };
            BoxInput.Follow(_dialog, godots: true);
            screen.AddChild(_dialog);
        }
        _dialog.PopupCentered(new Vector2I(900, 600));
    }

    /// <summary>Another mod's page asked for a tape to be brought in: told its location, or null, and what is to be said of it.</summary>
    internal static Action<string?, string>? BroughtIn { get; set; }

    /// <summary>Copies <paramref name="path"/> into Playback's storage, lists Run History again and shows its run.</summary>
    public static string? Import(string path)
    {
        try
        {
            string copy = PlaybackStorage.Import(path);
            ShowKept(copy, Texts.Of("history.imported", Path.GetFileName(copy)));
            return null;
        }
        catch (Exception ex)
        {
            if (ex is not (IOException or UnauthorizedAccessException or InvalidDataException)) ModEntry.LogError("Run History: import: " + ex);
            var why = UiText.Of(ex, m => TapeText.Plain(m));
            ModEntry.Log($"Run History: {TapeText.Plain(Path.GetFileName(path), 80)} not imported: {why.English}{(ex.Data[TapeVet.FlagsKey] is string flags ? $" ({flags})" : "")}");
            string said = Texts.Get("history.not_imported", TapeText.Plain(Path.GetFileName(path), 80), why);
            if (BroughtIn is { } told) { BroughtIn = null; told(null, said); }
            else if (_status != null && GodotObject.IsInstanceValid(_status)) _status.Text = said;
            return why.Shown;
        }
    }

    /// <summary>A tape just kept (Import, or a link): Run History listed again, its run shown, and <paramref name="said"/> on the status line.</summary>
    internal static void ShowKept(string copy, UiText said)
    {
        if (BroughtIn is { } told) { BroughtIn = null; told(copy, said.Shown); return; }
        string file = Path.GetFileName(copy);
        if (Screen is { } screen)
        {
            screen.OnSubmenuOpened(); // the game's own refill, with the tapes merged in again
            var run = _runs.FirstOrDefault(r => r.Seats.Any(s => s.Path.Equals(copy, StringComparison.OrdinalIgnoreCase)))
                ?? _runs.FirstOrDefault(r => r.Seats.Any(s => s.FileName.Equals(file, StringComparison.OrdinalIgnoreCase)));
            if (run != null) ShowRun(run.Name);
        }
        if (_status != null && GodotObject.IsInstanceValid(_status)) _status.Text = said.Shown;
    }

    // ---- the chooser ----------------------------------------------------------------------------------------------

    /// <summary>A floor's glyph clicked: its points by the glyph (one point: at once).</summary>
    public static void OpenChooser(NMapPointHistoryEntry? glyph, int floor)
    {
        CloseChooser();
        if (_seat == null || Screen is not { } screen) return;
        var rooms = RoomsOf(_seat);
        var room = rooms.FirstOrDefault(r => r.Floor == floor);
        var points = room == null ? new List<ReplaySession.Point>() : ReplaySession.PointsOf(room).ToList();
        var fight = room is { Seekable: true, FightStart: long s } ? FightsOf(_seat).FirstOrDefault(f => f.Start == s) is { Turns.Count: > 0 } fs ? fs : null : null;
        // A tape the mod build check refuses, or a run up: the chooser shows why, its buttons disabled (the user, 2026-12-13).
        bool inRun = InRun;
        var refused = inRun ? Texts.Of("history.in_run") : Refusal();
        if (points.Count == 1 && fight == null && refused == null) { StartAt(floor, ReplaySession.Point.Room, null); return; }
        // Turn 1 is the fight's start (0.20.3): with the turns, a combat room's start and an event's Fight are left out.
        if (fight != null) points = points.Where(p => p != ReplaySession.Point.Fight && (room!.FightInRoom || p != ReplaySession.Point.Room)).ToList();

        _chooser = new PanelContainer { Name = ChooserName, MouseFilter = Control.MouseFilterEnum.Stop, TopLevel = true, ZIndex = 10, Theme = Cairn.Mods.TextsInGame.Theme() };
        _chooser.AddThemeStyleboxOverride("panel", UiKit.TipStyle());
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        var label = UiKit.Label(15, UiKit.Gold, wrap: refused != null, width: refused != null ? 420 : 0);
        label.Text = inRun ? refused!.Shown : refused != null ? Texts.Get("point.refused", floor, refused) : Texts.Get(room == null || !room.Seekable ? "point.not_on_tape" : "point.floor", floor);
        label.Name = "CairnChooserLabel";
        row.AddChild(label);
        var buttons = new List<Button>();
        void AddTurns()
        {
            if (fight == null) return;
            for (int k = 1; k <= fight.Turns.Count; k++)
            {
                int turn = k;
                var tick = UiKit.TextButton(k.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Texts.Get(k == 1 ? "point.replay_turn1" : "point.replay_turn", k),
                    () => StartAt(floor, room!.FightInRoom ? ReplaySession.Point.Fight : ReplaySession.Point.Room, turn));
                tick.CustomMinimumSize = new Vector2(34, 40);
                tick.Name = $"CairnPointTurn{k}";
                tick.AccessibilityName = Texts.Get("point.turn", k);
                row.AddChild(tick);
                buttons.Add(tick);
            }
        }
        foreach (var point in points)
        {
            var p = point;
            if (p == ReplaySession.Point.Rewards) AddTurns();
            var b = UiKit.TextButton(ReplaySession.Describe(p, room!), Texts.Get(p switch
            {
                ReplaySession.Point.Fight => "point.replay_fight",
                ReplaySession.Point.Rewards => "point.replay_end",
                _ => "point.replay_room",
            }), () => StartAt(floor, p, null));
            b.Name = $"CairnPoint{p}";
            row.AddChild(b);
            buttons.Add(b);
        }
        if (!points.Contains(ReplaySession.Point.Rewards)) AddTurns();
        if (refused != null) foreach (var b in buttons) { b.Disabled = true; b.FocusMode = Control.FocusModeEnum.None; }
        var close = UiKit.GlyphButton(Glyph.Close, Texts.Get("point.close"), Texts.Get("point.close_tip"), CloseChooser);
        row.AddChild(close);
        buttons.Add(close);
        _chooser.AddChild(row);
        screen.AddChild(_chooser);
        _chooserGlyph = glyph;
        _chooserFloor = floor;
        ConnectFrame();
        bool keys = glyph != null && glyph.HasFocus();
        Callable.From(() =>
        {
            Place();
            for (int i = 0; i < buttons.Count; i++)
            {
                var b = buttons[i];
                if (!GodotObject.IsInstanceValid(b) || !b.IsInsideTree()) return;
                b.FocusNeighborLeft = b.GetPathTo(buttons[Math.Max(0, i - 1)]);
                b.FocusNeighborRight = b.GetPathTo(buttons[Math.Min(buttons.Count - 1, i + 1)]);
                if (glyph != null && GodotObject.IsInstanceValid(glyph)) b.FocusNeighborBottom = b.FocusNeighborTop = b.GetPathTo(glyph);
            }
            // With the keys or a controller the focus goes into the chooser; with the mouse it stays where it was.
            if (keys && buttons.Count > 0) buttons[0].GrabFocus();
        }).CallDeferred();
    }

    public static void CloseChooser()
    {
        bool hadFocus = ChooserOpen && UiKit.Contains(_chooser!, _chooser!.GetViewport()?.GuiGetFocusOwner());
        if (_chooser != null && GodotObject.IsInstanceValid(_chooser)) _chooser.QueueFree();
        _chooser = null;
        if (hadFocus && _chooserGlyph != null && GodotObject.IsInstanceValid(_chooserGlyph)) _chooserGlyph.GrabFocus();
        _chooserGlyph = null;
    }

    /// <summary>Starts the shown seat's tape at <paramref name="floor"/> (null: its first room).</summary>
    public static void StartAt(int? floor, ReplaySession.Point point, int? turn)
    {
        if (_seat is not { } seat) return;
        if (InRun)
        {
            ModEntry.Log("Run History: not started, a run is up");
            ShowSeatState();
            return;
        }
        if (Refusal() is { } refused)
        {
            // The charm is dimmed and the chooser's buttons disabled; a click (or the UI check) still lands here.
            ModEntry.Log($"Run History: not started, refused by the mod build check: {refused.English}");
            ShowSeatState();
            return;
        }
        CloseChooser();
        _returnToOther = null;
        if (Start(seat, floor, point, turn, _watch) is { } why && _status != null && GodotObject.IsInstanceValid(_status)) _status.Text = why;
    }

    /// <summary>Starts a tape, for the page and for the other mods' way in (<see cref="TapeDoor"/>). Null: it runs. Else why not.</summary>
    internal static string? Start(TapeRow seat, int? floor, ReplaySession.Point point, int? turn, int? watch)
    {
        try
        {
            var rooms = RoomsOf(seat);
            // The first room's start is the tape's start (as the browser's default).
            if (floor is int f && point == ReplaySession.Point.Room && (turn ?? 1) <= 1 && rooms.FirstOrDefault(r => r.Seekable)?.Floor == f) floor = null;
            ReplaySession.Start(seat.Path, floor, floor == null ? ReplaySession.Point.Room : point, floor == null ? null : turn, watch);
            _returnTo = seat.Path;
            _returnWatch = watch;
            return null;
        }
        catch (Exception ex)
        {
            ModEntry.LogError(ex.ToString());
            return Texts.Get("history.cannot", UiText.Of(ex, m => TapeText.Plain(m)));
        }
    }

    /// <summary>The replay was asked for by another mod: its end leads back there. It says whether it could show the run.</summary>
    private static Func<string, bool>? _returnToOther;
    internal static void ReturnTo(Func<string, bool>? other) => _returnToOther = other;

    private static string? _returnTo;
    private static int? _returnWatch;

    /// <summary>A replay started here goes back to its run in Run History when it ends.</summary>
    public static bool WillReturn => _returnTo != null;

    /// <summary>The replay's end leads to the main menu instead (a taken-over run, <see cref="MainMenuHook"/>).</summary>
    public static void ForgetReturn() => _returnTo = null;

    /// <summary>The overlay switched the watched seat (<see cref="ReplaySession.WatchAsAsync"/>): the way back picks that player.</summary>
    public static void Watched(int? player)
    {
        if (_returnTo != null) _returnWatch = player;
    }

    /// <summary>The line over Import, for the UI check.</summary>
    internal static string? Status => _status != null && GodotObject.IsInstanceValid(_status) ? _status.Text : null;

    private static UiText? _failed;

    /// <summary>A replay could not be loaded: the line over Import says why, now or when Run History is open again.</summary>
    internal static UiText? Failed
    {
        get => _failed;
        set { _failed = value; ShowFailed(); }
    }

    private static void ShowFailed()
    {
        if (_failed == null || Screen == null || _status == null || !GodotObject.IsInstanceValid(_status)) return;
        _status.Text = _failed.Shown;
        _failed = null;
    }

    /// <summary>True while <see cref="ReturnAfterReplay"/> opens Run History again.</summary>
    public static bool Returning { get; private set; }

    /// <summary>
    /// A replay started here has ended at the main menu: open the compendium's Run History again on the run it came
    /// from, with its seat's player picked (the user, 2026-12-13: leaving a replay went to the main menu). Under it lies
    /// the compendium, as on the player's own way in. Any step that does not fit leaves the main menu.
    /// </summary>
    public static async void ReturnAfterReplay(MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NMainMenu menu)
    {
        string? path = _returnTo;
        var other = _returnToOther;
        _returnTo = null;
        _returnToOther = null;
        if (path == null) return;
        Returning = true;
        try
        {
            var tree = (SceneTree)Engine.GetMainLoop();
            for (int i = 0; i < 3; i++) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            if (!GodotObject.IsInstanceValid(menu) || !menu.IsInsideTree()) return;
            menu.SubmenuStack.PushSubmenuType<MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NCompendiumSubmenu>();
            for (int i = 0; i < 3; i++) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            if (other != null)
                try { if (other(path)) { ModEntry.Log("Run History: back where the replay was asked for"); return; } }
                catch (Exception ex) { ModEntry.LogError("Run History: the way back to where the replay was asked for: " + ex.GetType().Name); }
            // The page itself and not the compendium's button: another mod may have put its own page behind that one.
            if (!NRunHistory.CanBeShown()) { ModEntry.Log("Run History: no way back to the replayed run (the game has nothing to show there)"); return; }
            menu.SubmenuStack.PushSubmenuType<NRunHistory>();
            for (int i = 0; i < 600 && Screen == null; i++) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            for (int i = 0; i < 3; i++) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            var run = _runs.FirstOrDefault(r => r.Seats.Any(s => s.Path == path));
            if (Screen is not { } screen || run == null || !ShowRun(run.Name))
            {
                ModEntry.Log("Run History: the replayed run is not listed now");
                return;
            }
            var seat = run.Seats.First(s => s.Path == path);
            // The player watched last (docs/SEAT-CHOICE.md: another seat than the tape's, perhaps switched to in the
            // replay), else the tape's own seat.
            int? watched = _returnWatch;
            _returnWatch = null;
            ulong? pick = watched is int w && _shown?.Players is { } shownPlayers && w >= 1 && w <= shownPlayers.Count ? shownPlayers[w - 1].Id : PageId(seat);
            if (pick is ulong id && IconOf(screen, id) is { } icon)
                AccessTools.Method(typeof(NRunHistory), "SelectPlayer")?.Invoke(screen, new object[] { icon });
            _seat = seat;
            _watch = pick is ulong p && !run.IsSeatFor(seat, p, PagePlayers) ? WatchFor(p) : null;
            ShowSeatState();
            ModEntry.Log($"Run History: back on the replayed run {run.Name}");
            ShowFailed();
        }
        catch (Exception ex) { ModEntry.LogError("Run History: the way back to the replayed run: " + ex.Message); }
        finally { Returning = false; }
    }

    /// <summary>The screen as text (for the headless UI check).</summary>
    public static string Describe()
    {
        if (Screen is not { } screen) return "history: closed";
        int index = (int?)AccessTools.Field(typeof(NRunHistory), "_index")?.GetValue(screen) ?? -1;
        int count = (RunNamesField?.GetValue(screen) as List<string>)?.Count ?? 0;
        var focus = screen.GetViewport()?.GuiGetFocusOwner();
        string tape = _run == null ? "no tape" : $"tape {_seat?.FileName} ({(_run.HasRunFile ? "with its .run" : "tape only")}, {_run.Seats.Count} seat(s)"
            + (_seat?.Coop == true ? $", player {PlayerNumber(PageId(_seat))}'s{(_watch is int w ? $" watched as player {w}" : "")}" : "") + ")";
        string chooser = ChooserOpen
            ? $"chooser floor {_chooserFloor}: {string.Join(" ", UiCheckNames(_chooser!))}"
            : "no chooser";
        return $"history: entry {index + 1}/{count}, {_runs.Count} tape run(s); {tape}; charm {(_charm != null && GodotObject.IsInstanceValid(_charm) && _charm.IsVisibleInTree() ? $"shown at {_charm.GetGlobalRect()}{DateText(screen)}" : "hidden")}; "
            + $"{chooser}; floors {_shown?.MapPointHistory.Sum(a => a.Count) ?? 0}; focus {(focus == null ? "none" : focus.Name)}"
            + (_seat != null && InRun ? "; a run is up" : _seat != null && Refusal() is { } refused ? $"; refused \"{refused.English}\"" : "")
            + (_status?.Text is { Length: > 0 } st && GodotObject.IsInstanceValid(_status) ? $"; status \"{st}\"" : "") + LinkBox.Describe();
    }

    /// <summary>For the UI check: the summary line's box and where its text is drawn (the charm's place), else the date
    /// line's.</summary>
    private static string DateText(NRunHistory screen) =>
        PortraitsRect(screen) is Rect2 icons
            ? $", portraits {icons}, their middle x {icons.Position.X + icons.Size.X / 2:0}"
        : DeathQuoteField?.GetValue(screen) is RichTextLabel quote && quote.IsVisibleInTree() && quote.Text.Length > 0
            ? $", summary box {quote.GetGlobalRect()}, its text from x {SummaryText(quote).Left:0}"
        : DateLabelField?.GetValue(screen) is Control date && date.IsVisibleInTree()
            ? $", date box {date.GetGlobalRect()}, its text from x {DrawnLeft(date):0}, the block's lines beside the charm from x "
              + $"{TextLeft(date, _charm!.GlobalPosition.Y, _charm.GlobalPosition.Y + _charm.Size.Y):0}"
            : "";

    private static IEnumerable<string> UiCheckNames(Node n) =>
        n.GetChildren().SelectMany(c => c is Button b ? new[] { b.Name.ToString().Replace("CairnPoint", "") + (b.Disabled ? "(disabled)" : "") } : UiCheckNames(c));

    /// <summary>The glyph of <paramref name="floor"/> on the screen, for the UI check.</summary>
    public static NMapPointHistoryEntry? GlyphOf(int floor) =>
        Screen is { } s ? All(s).OfType<NMapPointHistoryEntry>().FirstOrDefault(g => g.FloorNum == floor && g.IsVisibleInTree()) : null;

    private static IEnumerable<Node> All(Node n)
    {
        yield return n;
        foreach (var c in n.GetChildren()) foreach (var d in All(c)) yield return d;
    }
}

/// <summary>
/// A tape-only run as the game's <c>RunHistory</c>, the same field-by-field copy the game's
/// <c>RunHistoryUtilities.CreateRunHistoryEntry</c> makes from a run's final save, from the tape's last checkpoint save
/// (<see cref="TapeHistory"/>): built in memory, never saved.
/// </summary>
internal static class TapeRunHistory
{
    public static (RunHistory History, TapeHistory.Facts Facts) Build(PlaybackTape tape, IReadOnlyList<RoomGlyph> rooms, bool useRunEnd = true)
    {
        var facts = TapeHistory.Of(tape, rooms, useRunEnd);
        // 0.24.0: the game's own entry (RunEnd key 11, Cairn Recorder 1.13.0) is the page, read as the game reads a .run:
        // through its RunHistory migrations, whatever version wrote it.
        bool standIns = Cairn.Tape.PlayerNumbers.Promised(tape.Tape.Header);
        if (facts.HistoryJson != null)
        {
            if (SaveCheck.HistoryProblem(facts.HistoryJson) is { } badEntry) throw new InvalidDataException(badEntry);
            var entry = SaveMigrations.Read<RunHistory>(facts.HistoryJson, out string? howEntry);
            if (howEntry != null) ModEntry.Log($"Run History: {TapeText.Plain(tape.Seed)}'s entry {howEntry}.");
            // Stand-in IDs (1, 2, 3...) are not platform account IDs: asking Steam for them throws when Steam is
            // offline and never matches the local Steam ID.
            if (standIns) AccessTools.Property(typeof(RunHistory), nameof(RunHistory.PlatformType))?.SetValue(entry, MegaCrit.Sts2.Core.Platform.PlatformType.None);
            return (WithoutMarkup(entry), facts);
        }
        if (SaveCheck.Problem(facts.SaveJson) is { } bad) throw new InvalidDataException(bad);
        var run = SaveMigrations.Read<SerializableRun>(facts.SaveJson, out string? how);
        if (how != null) ModEntry.Log($"Run History: {TapeText.Plain(tape.Seed)}'s save {how}.");
        bool victory = facts.End == TapeHistory.End.Victory, abandoned = facts.End == TapeHistory.End.Abandoned;
        ModelId killedByEncounter = ModelId.none, killedByEvent = ModelId.none;
        // As the game: the last room killed the run when it was not won, an abandoned run too.
        if (facts.End is TapeHistory.End.Defeat or TapeHistory.End.Abandoned
            && run.MapPointHistory.LastOrDefault()?.LastOrDefault()?.Rooms.LastOrDefault() is { } last)
        {
            if (last.RoomType.IsCombatRoom()) killedByEncounter = last.ModelId ?? ModelId.none;
            else if (last.RoomType == RoomType.Event) killedByEvent = last.ModelId ?? ModelId.none;
        }
        bool ended = facts.End is TapeHistory.End.Victory or TapeHistory.End.Defeat;
        var players = run.Players.Select(p => new RunHistoryPlayer
        {
            Id = p.NetId,
            Character = p.CharacterId ?? ModelId.none,
            Deck = p.Deck,
            Relics = p.Relics,
            Potions = p.Potions,
            Badges = ended ? Badges(run, p.NetId, victory) : new List<SerializableBadge>(),
            MaxPotionSlotCount = p.MaxPotionSlotCount,
        }).ToList();
        var history = new RunHistory
        {
            BuildId = string.IsNullOrEmpty(tape.GameVersion) ? "?" : tape.GameVersion,
            PlatformType = standIns ? MegaCrit.Sts2.Core.Platform.PlatformType.None : (facts.Platform is int platform ? (MegaCrit.Sts2.Core.Platform.PlatformType)platform : run.PlatformType),
            Players = players,
            GameMode = run.GameMode,
            Win = victory,
            KilledByEncounter = killedByEncounter,
            KilledByEvent = killedByEvent,
            WasAbandoned = abandoned,
            Seed = run.SerializableRng.Seed ?? "",
            StartTime = run.StartTime,
            RunTime = run.WinTime > 0 ? run.WinTime : run.RunTime,
            MapPointHistory = run.MapPointHistory,
            Ascension = run.Ascension,
            Acts = run.Acts.Select(a => a.Id!).ToList(),
            Modifiers = run.Modifiers,
        };
        Cairn.Mods.CustomRun.Set(history, Cairn.Mods.CustomRun.Is(run));
        // The RunEnd's (the game's own); else the game's rule without the streak, which only the recording's progress knew:
        // -1 outside Dread or in a custom run, 0 in Dread.
        Cairn.Mods.RunHistoryEntry.SetDreadStreak(history, facts.DreadStreak ?? (Cairn.Mods.CustomRun.IsDread(run) ? 0 : -1));
        // The game stamps its schema version on the entry as it writes the .run; the page never shows it.
        try { history.SchemaVersion = SaveManager.Instance.GetLatestSchemaVersion<RunHistory>(); }
        catch (Exception ex) { ModEntry.LogError("Run History: schema version: " + ex.Message); }
        return (WithoutMarkup(history), facts);
    }

    /// <summary>The entry with no text of the tape's that the page's labels would read as markup (<see cref="TapeText.WithoutMarkup"/>).</summary>
    private static RunHistory WithoutMarkup(RunHistory history)
    {
        if (TapeText.WithoutMarkup(SaveManager.ToJson(history)) is not { } plain) return history;
        var read = SaveManager.FromJson<RunHistory>(plain);
        return read is { Success: true, SaveData: { } clean } ? clean : throw new InvalidDataException("its texts could not be made plain");
    }

    private static List<SerializableBadge> Badges(SerializableRun run, ulong netId, bool won)
    {
        try { return ScoreUtility.GetBadges(run, netId, won).Select(b => b.ToSerializable()).ToList(); }
        catch (Exception ex)
        {
            ModEntry.LogError("Run History: badges: " + ex.Message);
            return new List<SerializableBadge>();
        }
    }
}
