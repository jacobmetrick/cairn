using Cairn.Mods;
using Cairn.Runs;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Potions;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace CairnHistory;

/// <summary>
/// One run on a page of its own: read through the game, and shown with the game's own seats, floors, badges, relics and cards, their tooltips included.
/// Back leads to the list.
/// </summary>
internal sealed class DetailsScreen : Page
{
    public const string NodeName = "CairnDetailsScreen", FloorName = "CairnFloorIcon", CloseName = "CairnDetailsClose", SeedName = "CairnSeed", OpenName = "CairnOpenInRunHistory", SeatsName = "CairnSeats", StarName = "CairnStar", NoteName = "CairnNote", NoteTextName = "CairnNoteText", NoteDoneName = "CairnNoteDone", NoteRemoveName = "CairnNoteRemove", PlayName = "CairnPlay", FileName = "CairnTapeFile", TapeSaysName = "CairnTapeSays", ChooserName = "CairnPlayFrom", FoundName = "CairnFound", FetchName = "CairnFetch", LinkName = "CairnLink", MakeLinkName = "CairnMakeLink", EndLinkName = "CairnEndLink", LinkDoneName = "CairnLinkDone", LinkSaysName = "CairnLinkSays",
        BadgesName = "CairnBadges", ModifiersName = "CairnModifiers";

    private readonly HBoxContainer _seats = Look.Named(Look.Row(4), SeatsName);
    private readonly VBoxContainer _lines = Look.Column(2);
    private readonly Sheet _sheet = new();
    private readonly Button _close, _open, _star, _note, _play, _file, _fetch, _link, _makeLink, _endLink;
    private readonly Label _linkSays = Look.Named(Look.Label("", 20, Look.Gold, wrap: true), LinkSaysName);
    private readonly Popup _linking;
    private readonly Label _tapeSays = Look.Named(Look.Label("", 18, Look.Muted), TapeSaysName);
    private readonly PanelContainer _chooser = Look.Panel(ChooserName, 14);
    private readonly Popup _choosing;
    private Control? _chosenAt;
    private readonly Marks _marks;
    private readonly TextEdit _text;
    private readonly Popup _writing;
    private LocalRun? _run;
    private RunHistory? _history;
    private NRunHistoryPlayerIcon? _seat;
    private TapedRun? _taped;
    /// <summary>The tape for the player whose seat is shown.</summary>
    private SeatTape? _tape;
    private IReadOnlyDictionary<int, TapeFloor>? _floors;
    private IReadOnlyList<(int Floor, string What)> _found = [];

    protected override Control? InitialFocusedControl => _close;

    /// <summary>The run's tape is only on the server, and the player wants it here.</summary>
    public event Action<LocalRun>? FetchAsked;

    public DetailsScreen(Marks marks) : base(NodeName)
    {
        _marks = marks;
        var page = Look.Column(14);
        page.SetAnchorsPreset(LayoutPreset.FullRect);
        (page.OffsetLeft, page.OffsetRight, page.OffsetTop, page.OffsetBottom) = (40, -40, 20, -16);
        AddChild(page);

        var head = Look.Row(18);
        page.AddChild(head);
        _lines.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _lines.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        head.AddChild(_seats);
        head.AddChild(_lines);
        _close = Look.Button(CloseName, "", () => _stack.Pop(), icon: Look.Cross);
        _close.AccessibilityName = _close.TooltipText = Texts.Get("screen.close");
        _close.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        head.AddChild(_close);

        page.AddChild(_sheet.Root);

        // As high as the back button, which so covers nothing of the run.
        var low = Look.Row(12);
        low.CustomMinimumSize = new Vector2(0, 94);
        page.AddChild(low);
        low.AddChild(new Control { CustomMinimumSize = new Vector2(130, 0) });
        var both = Look.Column(6);
        (both.Alignment, both.SizeFlagsHorizontal) = (BoxContainer.AlignmentMode.End, SizeFlags.ExpandFill);
        low.AddChild(both);
        // Why a tape can't be played, or who plays it.
        (_tapeSays.ClipText, _tapeSays.TextOverrunBehavior, _tapeSays.HorizontalAlignment) = (true, TextServer.OverrunBehavior.TrimEllipsis, HorizontalAlignment.Right);
        _tapeSays.MouseFilter = MouseFilterEnum.Stop;
        both.AddChild(_tapeSays);
        var foot = Look.Row(12);
        both.AddChild(foot);
        _star = Look.Button(StarName, "", () => Mark(m => m with { Star = !m.Star }), icon: Look.NoStar);
        _note = Look.Plain(NoteName, "", Write, Look.Cream, 20);
        (_note.Alignment, _note.ClipText, _note.TextOverrunBehavior, _note.SizeFlagsHorizontal) = (HorizontalAlignment.Left, true, TextServer.OverrunBehavior.TrimEllipsis, SizeFlags.ExpandFill);
        _note.Icon = Look.Page;
        foreach (var button in new[] { _star, _note }) { button.SizeFlagsVertical = SizeFlags.ShrinkEnd; foot.AddChild(button); }
        _play = Look.Button(PlayName, Texts.Get("tape.play"), () => Play(0, "Room", 0), on: true, icon: Look.Play);
        _play.TooltipText = Texts.Get("tape.play_tip");
        _file = Look.Button(FileName, Texts.Get("tape.file"), () => HistoryScreen.Safely("the file", () => { if (_tape is { } tape) _tapeSays.Text = PlaybackDoor.ShowFile(tape.Tape); }));
        _fetch = Look.Button(FetchName, Texts.Get("tape.fetch"), () => { if (_run is { } run) { _fetch!.Disabled = true; _tapeSays.Text = _tapeSays.TooltipText = Texts.Get("tape.fetching"); FetchAsked?.Invoke(run); } }, on: true);
        _link = Look.Button(LinkName, Texts.Get("link.make"), AskLink, icon: Look.Chain);
        foot.AddChild(_file);
        foot.AddChild(_link);
        foot.AddChild(_open = Look.Button(OpenName, Texts.Get("details.open"), InRunHistory));
        foot.AddChild(_play);
        foot.AddChild(_fetch);
        foreach (var button in new[] { _file, _link, _open, _play, _fetch }) button.SizeFlagsVertical = SizeFlags.ShrinkEnd;
        AddBack(up: 4);

        var paper = Look.Panel("CairnNotePanel", 18);
        paper.AddThemeStyleboxOverride("panel", Look.Box(new Color(0.055f, 0.075f, 0.11f), Look.Gold, 18, 18));
        paper.SetAnchorsAndOffsetsPreset(LayoutPreset.Center);
        (paper.GrowHorizontal, paper.GrowVertical, paper.CustomMinimumSize) = (GrowDirection.Both, GrowDirection.Both, new Vector2(900, 420));
        var sheet = Look.Column(12);
        paper.AddChild(sheet);
        sheet.AddChild(Look.Label(Texts.Get("note.title"), 26, Look.Gold, bold: true));
        _text = Look.Paper(NoteTextName, Texts.Get("note.hint"));
        _text.SizeFlagsVertical = SizeFlags.ExpandFill;
        sheet.AddChild(_text);
        sheet.AddChild(Look.Label(Texts.Get("note.private"), 17, Look.Muted, wrap: true));
        var ends = Look.Row(12);
        ends.Alignment = BoxContainer.AlignmentMode.End;
        sheet.AddChild(ends);
        ends.AddChild(Look.Button(NoteRemoveName, Texts.Get("note.remove"), () => { _text.Text = ""; _writing!.Close(); }));
        ends.AddChild(Look.Button(NoteDoneName, Texts.Get("note.done"), () => _writing!.Close()));
        _writing = new Popup(this, paper, shade: 0.5f);
        // However it is closed, what was written is kept.
        _writing.Turned += open => { if (!open) HistoryScreen.Safely("note", () => { Mark(m => m with { Note = Cairn.Runs.Plain.Note(_text.Text, RunMarks.LongestNote) }); if (Visible) Popup.Focus(_note); }); };

        var share = Look.Panel("CairnLinkPanel", 18);
        share.AddThemeStyleboxOverride("panel", Look.Box(new Color(0.055f, 0.075f, 0.11f), Look.Gold, 18, 18));
        share.SetAnchorsAndOffsetsPreset(LayoutPreset.Center);
        (share.GrowHorizontal, share.GrowVertical, share.CustomMinimumSize) = (GrowDirection.Both, GrowDirection.Both, new Vector2(820, 0));
        var about = Look.Column(14);
        share.AddChild(about);
        about.AddChild(Look.Label(Texts.Get("link.title"), 26, Look.Gold, bold: true));
        about.AddChild(Look.Label(Texts.Get("link.about"), 20, Look.Cream, wrap: true));
        about.AddChild(_linkSays);
        var choices = Look.Row(12);
        choices.Alignment = BoxContainer.AlignmentMode.End;
        about.AddChild(choices);
        choices.AddChild(_endLink = Look.Button(EndLinkName, Texts.Get("link.end"), () => Link(LinkWish.End)));
        choices.AddChild(Look.Button(LinkDoneName, Texts.Get("screen.close"), () => _linking!.Close()));
        choices.AddChild(_makeLink = Look.Button(MakeLinkName, Texts.Get("link.copy"), () => Link(LinkWish.Make), on: true));
        _linking = new Popup(this, share, shade: 0.5f);
        _linking.Turned += open => { if (!open && Visible) Popup.Focus(_link); };

        _chooser.AddThemeStyleboxOverride("panel", Look.Box(new Color(0.055f, 0.075f, 0.11f), Look.Gold, 14, 12));
        _choosing = new Popup(this, _chooser);
        _choosing.Turned += open => { if (!open && Visible && _chosenAt is { } at && IsInstanceValid(at)) Popup.Focus(at); };

    }

    protected override void OnSubmenuHidden()
    {
        base.OnSubmenuHidden();
        Part("the players' names", () => { if (AllRuns.Tapes.Playback == PlaybackDoor.State.Ready) PlaybackDoor.Show(null, []); });
    }

    // ---- What the player says of it ----

    private void Mark(Func<RunMark, RunMark> change)
    {
        if (_run is not { } run) return;
        var before = _marks.Of(run);
        var after = change(before);
        if (after.Note.Length > RunMarks.LongestNote) after = after with { Note = after.Note[..RunMarks.LongestNote] };
        bool kept = after == before || _marks.Set(Marks.KeyOf(run), after);
        if (after != before && kept) SyncRuns.Look();
        ShowMark();
        if (!kept) _note.Text = Texts.Get("note.not_kept");
    }

    private void ShowMark()
    {
        if (_run is not { } run) return;
        var mark = _marks.Of(run);
        _star.Icon = mark.Star ? Look.Star : Look.NoStar;
        Look.Choose(_star, mark.Star);
        foreach (string look in new[] { "icon_normal_color", "icon_focus_color", "icon_hover_color", "icon_pressed_color" }) _star.AddThemeColorOverride(look, mark.Star ? Look.Gold : Colors.White);
        _star.AccessibilityName = _star.TooltipText = Texts.Get(mark.Star ? "marked.unstar" : "marked.star_it");
        _note.Text = mark.Note.Length > 0 ? mark.Note.ReplaceLineEndings("  ") : Texts.Get("note.add");
        _note.TooltipText = mark.Note;
    }

    private void Write()
    {
        if (_run is not { } run) return;
        _text.Text = _marks.Of(run).Note;
        _writing.Open();
        _text.GrabFocus();
        _text.SetCaretLine(_text.GetLineCount() - 1);
        _text.SetCaretColumn(_text.GetLine(_text.GetLineCount() - 1).Length);
    }

    // ---- The run ----

    /// <summary>The screen must be in the tree: the game's nodes are filled as they enter it.</summary>
    /// <param name="taped">Its tapes. Null: none, or none that Cairn Playback could play.</param>
    /// <param name="found">Where on the way it has what was searched for.</param>
    public void Show(LocalRun run, TapedRun? taped, IReadOnlyList<(int Floor, string What)> found)
    {
        (_run, _taped, _found, _tape, _floors) = (run, taped, found, null, null);
        ShowMark();
        (_history, _seat) = (null, null);
        Look.Empty(_seats);
        _sheet.Clear();

        bool newer = false;
        try
        {
            // Not through the game's own LoadRunHistory: it renames a file that it can't read, such as one of a newer game version, and the run is gone from its history.
            if ((TapeRuns.FileOf(run) ?? AllRuns.Synced.FileOf(run) ?? (run.Synced == null && OpenProfile.Now(ModEntry.LogError) is { } profile && new GameRunFiles().Read(profile, run.File) is { } file ? System.Text.Encoding.UTF8.GetString(file) : null)) is { } json)
            {
                newer = SaveMigrations.IsNewer<RunHistory>(json);
                _history = SaveMigrations.Read<RunHistory>(json, out _);
            }
        }
        catch (Exception ex) { ModEntry.LogError($"The game could not read a run: {ex.GetType().Name}"); }
        // The game's page would rename its own file. One of another computer is listed there by Cairn Sync, which reads it as this page does.
        _open.Visible = !newer || run.Synced != null;
        // A damaged file, or one of a newer version that this one can't make sense of. What the list knows of the run is shown all the same.
        if (_history == null || _history.Players.Count == 0)
        {
            _open.Visible = false;
            ShowTape(null);
            Heading(run, GameNames.Character(run.Character).Name, null);
            _sheet.Row();
            _sheet.Add(null, [Look.Label(Texts.Get("details.not_readable"), 22, Look.Red)]);
            _sheet.Lay();
            return;
        }
        ulong me = 0;
        // In a tape the players have other numbers than their account's.
        if (TapeRuns.FileOf(run) != null) me = taped?.Tapes.Select(t => t.Player).FirstOrDefault(p => p != null) ?? 0;
        else try { me = PlatformUtil.GetLocalPlayerId(_history.PlatformType); } catch (Exception) { } // Steam is off
        Part("the players' names", () => { if (AllRuns.Tapes.Playback == PlaybackDoor.State.Ready) PlaybackDoor.Show(taped?.Run, _history.Players.Select(p => p.Id).ToArray()); });
        NRunHistoryPlayerIcon? mine = null;
        foreach (var player in _history.Players)
            Part("a seat", () =>
            {
                var icon = PreloadManager.Cache.GetScene(NRunHistoryPlayerIcon.scenePath).Instantiate<NRunHistoryPlayerIcon>();
                icon.Name = "CairnSeat" + (_seats.GetChildCount() + 1);
                // As high as on the game's page. The head fills the height it gets, and a taller row would stretch it.
                (icon.CustomMinimumSize, icon.SizeFlagsVertical) = (new Vector2(64, 83), SizeFlags.ShrinkCenter);
                _seats.AddChild(icon);
                icon.LoadRun(player, _history);
                icon.Connect(NClickableControl.SignalName.Released, Callable.From<NClickableControl>(_ => HistoryScreen.Safely("seat", () => { if (icon != _seat) Sit(icon, icon.Player); })));
                if (mine == null || player.Id == me) mine = icon;
            });
        Sit(mine, mine?.Player ?? _history.Players[0]);
    }

    /// <summary>Shows the run as one of its players had it. The others' heads are grey, as on the game's page.</summary>
    private void Sit(NRunHistoryPlayerIcon? icon, RunHistoryPlayer player)
    {
        if (_run is not { } run || _history is not { } history) return;
        if (_seat != null && IsInstanceValid(_seat)) _seat.Deselect();
        (_seat = icon)?.Select();
        // Without an ascension the game shows no flame for Blitz, though it does for Dread.
        if (run.Summary.Mode == "blitz" && icon?.GetNodeOrNull<Control>("%AscensionIconBlitz") is { } flame) flame.Visible = true;
        _sheet.Clear();
        Part("heading", () => Heading(run, GameNames.Character(player.Character.ToString()).Name, history, player));
        // Each part on its own: one that the game can't show takes only itself away.
        _sheet.Row();
        Part("badges", () => Badges(player));
        Part("modifiers", () => Modifiers(history));
        _sheet.Row();
        Part("floors", () => Floors(history, player));
        _sheet.Row();
        Part("what was found", Found);
        Part("the tape", () => ShowTape(player));
        _sheet.Row();
        Part("relics", () => Relics(player));
        Part("potions", () => Potions(player));
        _sheet.Row();
        Part("cards", () => Cards(player));
        _sheet.Lay();
    }

    private static void Part(string what, Action add)
    {
        try { add(); }
        catch (Exception ex) { ModEntry.LogError($"Details, {what}: {ex}"); }
    }

    private void Heading(LocalRun run, string name, RunHistory? history, RunHistoryPlayer? player = null)
    {
        Look.Empty(_lines);
        var (result, color) = GameNames.Result(run);
        var first = Look.Row(12);
        first.AddChild(Look.Label(name, 32, Look.Cream, bold: true));
        first.AddChild(Look.Label(result, 32, color, bold: true));
        _lines.AddChild(first);

        var summary = run.Summary;
        var facts = new List<string> { GameNames.Mode(run), GameNames.Players(run.Players), Texts.Get("details.ascension", summary.Ascension), Texts.Get(summary.Floor == 1 ? "details.floors_one" : "details.floors", summary.Floor), GameNames.Time(summary.RunTimeSeconds) };
        // As it was on the last floor.
        if (player != null && history!.MapPointHistory.LastOrDefault(a => a.Count > 0)?[^1].PlayerStats.FirstOrDefault(s => s.PlayerId == player.Id) is { } end)
        {
            facts.Add(Texts.Get("details.hp", end.CurrentHp, end.MaxHp));
            if (summary.Mode != "blitz") facts.Add(Texts.Get("details.gold", end.CurrentGold));
        }
        _lines.AddChild(Look.Label(string.Join("  ·  ", facts), 22, Look.Cream));

        var last = Look.Row(0);
        last.AddChild(Look.Label(string.Join("  ·  ", GameNames.Date(run.Start), GameNames.Clock(run.Start), summary.GameVersion) + "  ·  " + (AllRuns.Synced is { Computers.Count: > 1 } synced && synced.Of(run)?.Computers is { Count: > 0 } computers ? string.Join(", ", computers) + "  ·  " : ""), 20, Look.Muted));
        Button seed = null!;
        seed = Look.Plain(SeedName, Texts.Get("details.seed", summary.Seed), () => { DisplayServer.ClipboardSet(summary.Seed); seed.Text = Texts.Get("details.seed_copied", summary.Seed); }, Look.Muted, 20);
        seed.TooltipText = Texts.Get("details.copy_seed");
        last.AddChild(seed);
        // The game's own words, without their colours.
        // An unfinished one has none: the game's stand-in for it is meant for its makers.
        if (player != null && !run.Unfinished) Part("quote", () =>
        {
            // With our name for a character that isn't in the game now, not its stand-in's.
            string words = NRunHistory.GetDeathQuote(history!, player.Character, NRunHistory.GetGameOverType(history!)).StripBbCode().Replace(SaveUtil.CharacterOrDeprecated(player.Character).Title.GetFormattedText(), name);
            var quote = Look.Label("  ·  " + words, 20, Look.Muted);
            (quote.ClipText, quote.TextOverrunBehavior, quote.SizeFlagsHorizontal) = (true, TextServer.OverrunBehavior.TrimEllipsis, SizeFlags.ExpandFill);
            last.AddChild(quote);
        });
        _lines.AddChild(last);
    }

    private void Badges(RunHistoryPlayer player)
    {
        var badges = player.Badges.ToList();
        var shown = badges.Select(b => (Control?)NBadge.Create(b.Id, b.Rarity)).OfType<Control>().ToList();
        _sheet.Add(Texts.Get("details.badges", badges.Count), shown, 10, name: BadgesName);
        foreach (var badge in shown) badge.Modulate = Colors.White;
    }

    /// <summary>The game's own page doesn't show them.</summary>
    private void Modifiers(RunHistory history)
    {
        var shown = new List<Control>();
        foreach (var its in history.Modifiers)
        {
            var modifier = ModifierModel.FromSerializable(its);
            // One of a mod that is off, or that the game no longer has: its stand-in has no words.
            bool known = modifier.Id == its.Id;
            var row = Look.Row(10);
            row.MouseFilter = MouseFilterEnum.Stop;
            if (known) Part("a modifier's words", () => row.TooltipText = modifier.Description.GetFormattedText().StripBbCode());
            if (known && GameNames.PictureOf(modifier) is { } icon) row.AddChild(new TextureRect { Texture = icon, CustomMinimumSize = new Vector2(44, 44), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = MouseFilterEnum.Ignore });
            string? title = null;
            if (known) Part("a modifier's name", () => title = modifier.Title.GetFormattedText().StripBbCode());
            var name = Look.Label(title ?? GameNames.Modifier(its.Id?.ToString() ?? "").Name, 22, Look.Cream);
            name.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            row.CustomMinimumSize = new Vector2(0, 44);
            row.AddChild(name);
            shown.Add(row);
        }
        _sheet.Add(Texts.Get("details.modifiers", shown.Count), shown, 24, name: ModifiersName);
    }

    private void Floors(RunHistory history, RunHistoryPlayer player)
    {
        if (history.MapPointHistory.Count == 0) return;
        var floors = PreloadManager.Cache.GetScene(SceneHelper.GetScenePath("screens/run_history_screen/map_point_history")).Instantiate<NMapPointHistory>();
        _sheet.Add(Texts.Get("details.floors_title"), [floors], whole: true);
        floors.LoadHistory(history);
        floors.SetPlayer(player);
        foreach (var glyph in Glyphs(floors))
        {
            glyph.Name = FloorName + glyph.FloorNum;
            // It isn't one of the game's NButtons, and a handler that expects one is never called.
            glyph.Connect(NClickableControl.SignalName.Released, Callable.From<NClickableControl>(_ => HistoryScreen.Safely("a floor", () => Choose(glyph, glyph.FloorNum))));
            if (_found.All(f => f.Floor != glyph.FloorNum)) continue;
            // What was searched for was here.
            var ring = new Panel { MouseFilter = MouseFilterEnum.Ignore, ShowBehindParent = true };
            ring.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            ring.AddThemeStyleboxOverride("panel", Look.Box(new Color(Look.Gold, 0.16f), Look.Gold, 0, 0, 2));
            glyph.AddChild(ring);
        }
    }

    private static IEnumerable<NMapPointHistoryEntry> Glyphs(Node of) => of.GetChildren().SelectMany(c => c is NMapPointHistoryEntry glyph ? [glyph] : Glyphs(c));

    /// <summary>What was searched for, floor by floor. A press leads to where it can be played from.</summary>
    private void Found()
    {
        const int Most = 14;
        if (_found.Count == 0) return;
        var shown = _found.GroupBy(f => f.Floor).Take(Most).Select(f => (Control)Look.Button("CairnFound" + f.Key, Texts.Get("found.at", f.Key, string.Join(", ", f.Select(w => GameNames.Of(w.What)).Distinct().Take(3))), () => { }, size: 18)).ToList();
        foreach (var (button, floor) in shown.Cast<Button>().Zip(_found.Select(f => f.Floor).Distinct())) button.Pressed += () => HistoryScreen.Safely("a floor", () => Choose(button, floor));
        _sheet.Add(Texts.Get("found.title"), shown, 8, name: FoundName);
    }

    // ---- The tape ----

    private void ShowTape(RunHistoryPlayer? player)
    {
        (_tape, _floors) = (null, null);
        if (player != null && _taped != null && _history != null)
        {
            var (ids, id) = (_history.Players.Select(p => p.Id).ToArray(), player.Id);
            // The game's file of another computer has the accounts' numbers, and a tape 1, 2, 3… Playback knows how they go together only for files that the game has here.
            if (_run?.Synced != null && ids.Length > 1 && !_taped.Tapes.Any(t => t.Player is ulong its && ids.Contains(its)))
            {
                var numbers = Cairn.Tape.PlayerNumbers.Assign(ids);
                (ids, id) = (ids.Select(i => numbers.GetValueOrDefault(i, i)).ToArray(), numbers.GetValueOrDefault(id, id));
            }
            _tape = PlaybackDoor.Seat(_taped.Run, ids, id);
        }
        var there = _run is { } shown && AllRuns.Synced.Of(shown) is { OnServer: true } synced ? synced : null;
        // Playing needs Playback, and so does the point of fetching.
        (_fetch.Visible, _fetch.Disabled) = (_tape == null && there?.Tapes.Any(t => !t.Here) == true && AllRuns.Tapes.Playback == PlaybackDoor.State.Ready, false);
        _shared = _tape != null ? there?.Tapes.FirstOrDefault(t => t.Name == _tape.Tape[(_tape.Tape.LastIndexOf('/') + 1)..]) : there?.Tapes.FirstOrDefault();
        _link.Visible = _shared?.Shareable == true;
        (_play.Visible, _file.Visible) = (_tape != null, _tape != null);
        _play.Disabled = _tape?.Why != null;
        _play.Modulate = new Color(1, 1, 1, _play.Disabled ? 0.45f : 1);
        // Without Playback nothing here plays, but a tape is worth telling of.
        _tapeSays.Text = _tapeSays.TooltipText = _tape != null ? _tape.Why ?? Texts.Get(_tape.Watch > 0 ? "tape.watch" : "tape.floors")
            : _run != null && AllRuns.HasTape(_run) ? Texts.Get(AllRuns.Tapes.Playback switch { PlaybackDoor.State.Ready => _fetch.Visible ? "tape.on_server" : "tape.not_ready", PlaybackDoor.State.Missing => "tape.needs_playback", PlaybackDoor.State.Old => "tape.old_playback", _ => "tape.playback_off" }) : "";
    }

    /// <summary>The tape a link would lead to.</summary>
    private SyncedTape? _shared;

    /// <summary>What came of fetching, if this run is still shown.</summary>
    public void Say(LocalRun run, string what)
    {
        if (!IsShown(run)) return;
        (_tapeSays.Text, _tapeSays.TooltipText, _fetch.Disabled) = (what, what, false);
    }

    public bool IsShown(LocalRun run) => Visible && _run is { } shown && Marks.KeyOf(shown) == Marks.KeyOf(run);

    private void AskLink()
    {
        _endLink.Visible = false;
        _linking.Open();
        Popup.Focus(_makeLink);
        // One that was made earlier can be ended without making it again.
        Link(LinkWish.See);
    }

    private enum LinkWish { See, Make, End }

    /// <summary>Asks for the link there is, makes one and copies it, or ends all there are.</summary>
    private void Link(LinkWish wish) => HistoryScreen.Safely("a link", () =>
    {
        if (_run is not { } run || _shared is not { } tape || AllRuns.Synced is not { } synced || synced.Of(run) is not { } its) return;
        (_linkSays.Text, _linkSays.Visible, _makeLink.Disabled, _endLink.Disabled) = (Texts.Get("link.asking"), true, true, true);
        void Answer(string? url, string? why) => HistoryScreen.Safely("a link", () =>
        {
            if (!IsInstanceValid(this) || !IsShown(run) || !_linking.IsOpen) return;
            (_makeLink.Disabled, _endLink.Disabled) = (false, false);
            if (url != null && wish == LinkWish.Make) DisplayServer.ClipboardSet(url);
            _linkSays.Text = why ?? (url != null ? Texts.Get(wish == LinkWish.Make ? "link.copied" : "link.there", url) : wish == LinkWish.End ? Texts.Get("link.ended") : "");
            _linkSays.Visible = _linkSays.Text.Length > 0;
            _endLink.Visible = url != null || wish == LinkWish.End && why != null;
            // Revoked: its button is gone.
            if (wish == LinkWish.End && why == null) Popup.Focus(_makeLink);
        });
        if (wish == LinkWish.End) synced.EndLinks(its.Run, tape.Name, why => Answer(null, why));
        else if (wish == LinkWish.Make) synced.Link(its.Run, tape.Name, Answer);
        else synced.LinkOf(its.Run, tape.Name, Answer);
    });

    private void Play(int floor, string point, int turn) => HistoryScreen.Safely("playing", () =>
    {
        if (_tape is not { Why: null } tape) return;
        _choosing.Close();
        if (PlaybackDoor.Play(tape.Tape, floor, point, turn, tape.Watch, HistoryScreen.ReturnTo) is { } why) _tapeSays.Text = _tapeSays.TooltipText = why;
    });

    /// <summary>A floor was pressed: from where on it the tape can be played. One place only: at once.</summary>
    private void Choose(Control at, int floor)
    {
        if (_tape is not { } tape) return;
        var its = (_floors ??= PlaybackDoor.Floors(tape.Tape)).GetValueOrDefault(floor);
        if (its is { Turns: 0, Points.Count: 1 } && tape.Why == null) { Play(floor, its.Points[0].Point, 0); return; }
        Look.Empty(_chooser);
        var box = Look.Column(10);
        _chooser.AddChild(box);
        box.AddChild(Look.Label(Texts.Get(its == null ? "play.not_on_tape" : "play.from", floor), 22, Look.Gold, bold: true));
        if (tape.Why != null)
        {
            var why = Look.Label(tape.Why, 18, Look.Red, wrap: true);
            why.CustomMinimumSize = new Vector2(460, 0);
            box.AddChild(why);
        }
        else if (its != null)
        {
            var points = Look.Row(8);
            box.AddChild(points);
            // The rewards come after the fight's turns.
            foreach (var (point, name) in its.Points.Where(p => p.Point != "Rewards")) points.AddChild(Look.Button("CairnPoint" + point, name, () => Play(floor, point, 0), size: 20));
            if (its.Turns > 0)
            {
                var turns = Look.Flow(6);
                turns.CustomMinimumSize = new Vector2(Math.Min(its.Turns, 10) * 52 + 90, 0);
                turns.AddChild(Look.Label(Texts.Get("play.turn"), 20, Look.Cream));
                for (int i = 1; i <= its.Turns; i++) { int turn = i; turns.AddChild(Look.Button("CairnPointTurn" + i, i.ToString(System.Globalization.CultureInfo.InvariantCulture), () => Play(floor, its.TurnsFrom, turn), size: 20)); }
                box.AddChild(turns);
            }
            foreach (var (point, name) in its.Points.Where(p => p.Point == "Rewards")) (its.Turns > 0 ? (Node)box : points).AddChild(Look.Button("CairnPoint" + point, name, () => Play(floor, point, 0), size: 20));
        }
        // The game shows a floor's tip while the pointer is on it, just where this opens.
        NHoverTipSet.Remove(at);
        _chosenAt = at;
        _choosing.Open();
        _chooser.ResetSize();
        var under = at.GetGlobalRect();
        _chooser.GlobalPosition = new Vector2(Math.Clamp(under.GetCenter().X - _chooser.Size.X / 2, 12, Math.Max(12, Size.X - _chooser.Size.X - 12)), Math.Min(under.End.Y + 12, Size.Y - _chooser.Size.Y - 12));
        if (First(box) is { } first) Popup.Focus(first);

        static Button? First(Node of) => of.GetChildren().Select(c => c as Button ?? First(c)).FirstOrDefault(b => b != null);
    }

    private static Player PlayerOf(RunHistoryPlayer player) => Player.CreateForNewRun(SaveUtil.CharacterOrDeprecated(player.Character), SaveManager.Instance.GenerateUnlockStateFromProgress(), player.Id);

    private void Relics(RunHistoryPlayer player)
    {
        var owner = PlayerOf(player);
        var models = new List<RelicModel>();
        var shown = new List<Control>();
        foreach (var relic in player.Relics)
        {
            var model = SaveUtil.RelicOrDeprecated(relic.Id ?? ModelId.none).ToMutable();
            try { model = RelicModel.FromSerializable(relic); } catch (Exception) { } // one the game no longer has: its stand-in
            model.Owner = owner;
            if (NRelicBasicHolder.Create(model) is not { } holder) continue;
            holder.MouseDefaultCursorShape = CursorShape.Help;
            holder.Connect(NClickableControl.SignalName.Released, Callable.From<NClickableControl>(_ => HistoryScreen.Safely("relic", () => NGame.Instance!.GetInspectRelicScreen().Open(models, model))));
            models.Add(model);
            shown.Add(holder);
        }
        _sheet.Add(Texts.Get("details.relics", shown.Count), shown, 4);
    }

    private void Potions(RunHistoryPlayer player)
    {
        var owner = PlayerOf(player);
        var shown = new List<Control>();
        var potions = new List<(NPotionHolder, NPotion)>();
        foreach (var potion in player.Potions)
            Part("a potion", () =>
            {
                if (NPotion.Create(PotionModel.FromSerializable(potion)) is not { } its) return;
                its.Model.Owner = owner;
                var holder = NPotionHolder.Create(isUsable: false);
                potions.Add((holder, its));
                shown.Add(holder);
            });
        _sheet.Add(Texts.Get("details.potions", shown.Count), shown, 4);
        // A holder takes its potion once it is in the tree.
        foreach (var (holder, its) in potions) { holder.AddPotion(its); its.Position = Vector2.Zero; }
    }

    private void Cards(RunHistoryPlayer player)
    {
        var cards = player.Deck.ToList();
        var owner = PlayerOf(player);
        var models = new List<CardModel>();
        var shown = new List<Control>();
        var unknown = new List<(NDeckHistoryEntry, string)>();
        foreach (var same in cards.GroupBy(c => c))
        {
            var model = CardModel.FromSerializable(same.Key);
            model.Owner = owner;
            int at = models.Count;
            var entry = NDeckHistoryEntry.Create(model, same.Count(), same.Where(c => c.FloorAddedToDeck.HasValue).Select(c => c.FloorAddedToDeck!.Value));
            entry.Connect(NDeckHistoryEntry.SignalName.Clicked, Callable.From<NDeckHistoryEntry>(_ => HistoryScreen.Safely("card", () => NGame.Instance!.GetInspectCardScreen().Open(models, at))));
            models.Add(model);
            shown.Add(entry);
            if (same.Key.Id is { } id && model.Id != id) unknown.Add((entry, (same.Count() > 1 ? $"{same.Count()}x " : "") + GameNames.Entry(id.ToString())));
        }
        _sheet.Add(Texts.Get("details.cards", cards.Count), shown);
        // A card of a mod that is off: named after its ID, as the stand-ins are all called the same. They write their names as they enter the tree.
        foreach (var (entry, name) in unknown) Part("a card's name", () => entry.GetNode<MegaLabel>("%Label").SetTextAutoSize(name));
    }

    /// <summary>The game's own page of the run, on top of this one: its Back leads here again.</summary>
    private void InRunHistory() => HistoryScreen.Safely("Run History", () =>
    {
        if (_run is not { } run) return;
        var page = _stack.PushSubmenuType<NRunHistory>();
        // The page opens at the newest run and has no call for another one.
        int at = ((List<string>)AccessTools.Field(typeof(NRunHistory), "_runNames").GetValue(page)!).FindIndex(n => n == run.File || Path.GetFileName(n) == run.File || run.Synced is { } its && n.StartsWith("cairnsync:", StringComparison.Ordinal) && n.EndsWith("_" + its, StringComparison.Ordinal));
        if (at > 0) _ = (Task)AccessTools.Method(typeof(NRunHistory), "RefreshAndSelectRun").Invoke(page, [at])!;
        else if (at < 0) ModEntry.LogError("Run History doesn't list the run.");
    });
}
