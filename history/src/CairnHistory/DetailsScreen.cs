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
    public const string NodeName = "CairnDetailsScreen", CloseName = "CairnDetailsClose", SeedName = "CairnSeed", OpenName = "CairnOpenInRunHistory", SeatsName = "CairnSeats", StarName = "CairnStar", NoteName = "CairnNote", NoteTextName = "CairnNoteText", NoteDoneName = "CairnNoteDone", NoteRemoveName = "CairnNoteRemove",
        BadgesName = "CairnBadges", ModifiersName = "CairnModifiers";

    private readonly HBoxContainer _seats = Look.Named(Look.Row(4), SeatsName);
    private readonly VBoxContainer _lines = Look.Column(2);
    private readonly Sheet _sheet = new();
    private readonly Button _close, _open, _star, _note;
    private readonly Marks _marks;
    private readonly TextEdit _text;
    private readonly Popup _writing;
    private LocalRun? _run;
    private RunHistory? _history;
    private NRunHistoryPlayerIcon? _seat;

    protected override Control? InitialFocusedControl => _close;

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
        var foot = Look.Row(12);
        foot.CustomMinimumSize = new Vector2(0, 94);
        page.AddChild(foot);
        foot.AddChild(new Control { CustomMinimumSize = new Vector2(130, 0) });
        _star = Look.Button(StarName, "", () => Mark(m => m with { Star = !m.Star }), icon: Look.NoStar);
        _note = Look.Plain(NoteName, "", Write, Look.Cream, 20);
        (_note.Alignment, _note.ClipText, _note.TextOverrunBehavior, _note.SizeFlagsHorizontal) = (HorizontalAlignment.Left, true, TextServer.OverrunBehavior.TrimEllipsis, SizeFlags.ExpandFill);
        _note.Icon = Look.Page;
        foreach (var button in new[] { _star, _note }) { button.SizeFlagsVertical = SizeFlags.ShrinkEnd; foot.AddChild(button); }
        foot.AddChild(_open = Look.Button(OpenName, Texts.Get("details.open"), InRunHistory));
        _open.SizeFlagsVertical = SizeFlags.ShrinkEnd;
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
        _writing.Turned += open => { if (!open) HistoryScreen.Safely("note", () => { Mark(m => m with { Note = Cairn.Runs.Plain.Note(_text.Text, RunMark.LongestNote) }); if (Visible) Popup.Focus(_note); }); };

    }

    // ---- What the player says of it ----

    private void Mark(Func<RunMark, RunMark> change)
    {
        if (_run is not { } run) return;
        var before = _marks.Of(run);
        var after = change(before);
        if (after.Note.Length > RunMark.LongestNote) after = after with { Note = after.Note[..RunMark.LongestNote] };
        bool kept = after == before || _marks.Set(Marks.KeyOf(run), after with { Changed = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), Sent = false });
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
    public void Show(LocalRun run)
    {
        _run = run;
        ShowMark();
        (_history, _seat) = (null, null);
        Look.Empty(_seats);
        _sheet.Clear();

        bool newer = false;
        try
        {
            // Not through the game's own LoadRunHistory: it renames a file that it can't read, such as one of a newer game version, and the run is gone from its history.
            if (OpenProfile.Now(ModEntry.LogError) is { } profile && new GameRunFiles().Read(profile, run.File) is { } file)
            {
                string json = System.Text.Encoding.UTF8.GetString(file);
                newer = SaveMigrations.IsNewer<RunHistory>(json);
                _history = SaveMigrations.Read<RunHistory>(json, out _);
            }
        }
        catch (Exception ex) { ModEntry.LogError($"The game could not read a run: {ex.GetType().Name}"); }
        // The game's page would rename it.
        _open.Visible = !newer;
        // A damaged file, or one of a newer version that this one can't make sense of. What the list knows of the run is shown all the same.
        if (_history == null || _history.Players.Count == 0)
        {
            _open.Visible = false;
            Heading(run, GameNames.Character(run.Character).Name, null);
            _sheet.Row();
            _sheet.Add(null, [Look.Label(Texts.Get("details.not_readable"), 22, Look.Red)]);
            _sheet.Lay();
            return;
        }
        ulong me = 0;
        try { me = PlatformUtil.GetLocalPlayerId(_history.PlatformType); } catch (Exception) { } // Steam is off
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
                icon.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => HistoryScreen.Safely("seat", () => { if (icon != _seat) Sit(icon, icon.Player); })));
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
        var (result, color) = GameNames.Result(run.Summary.Outcome);
        var first = Look.Row(12);
        first.AddChild(Look.Label(name, 32, Look.Cream, bold: true));
        first.AddChild(Look.Label(result, 32, color, bold: true));
        _lines.AddChild(first);

        var summary = run.Summary;
        var facts = new List<string> { GameNames.Mode(run), GameNames.Players(run.Players), Texts.Get("details.ascension", summary.Ascension), Texts.Get("details.floors", summary.Floor), GameNames.Time(summary.RunTimeSeconds) };
        // As it was on the last floor.
        if (player != null && history!.MapPointHistory.LastOrDefault(a => a.Count > 0)?[^1].PlayerStats.FirstOrDefault(s => s.PlayerId == player.Id) is { } end)
        {
            facts.Add(Texts.Get("details.hp", end.CurrentHp, end.MaxHp));
            if (summary.Mode != "blitz") facts.Add(Texts.Get("details.gold", end.CurrentGold));
        }
        _lines.AddChild(Look.Label(string.Join("  ·  ", facts), 22, Look.Cream));

        var last = Look.Row(0);
        last.AddChild(Look.Label(string.Join("  ·  ", GameNames.Date(run.Start), GameNames.Clock(run.Start), summary.GameVersion) + "  ·  ", 20, Look.Muted));
        Button seed = null!;
        seed = Look.Plain(SeedName, Texts.Get("details.seed", summary.Seed), () => { DisplayServer.ClipboardSet(summary.Seed); seed.Text = Texts.Get("details.seed_copied", summary.Seed); }, Look.Muted, 20);
        seed.TooltipText = Texts.Get("details.copy_seed");
        last.AddChild(seed);
        // The game's own words, without their colours.
        if (player != null) Part("quote", () =>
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
            holder.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => HistoryScreen.Safely("relic", () => NGame.Instance!.GetInspectRelicScreen().Open(models, model))));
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
        int at = ((List<string>)AccessTools.Field(typeof(NRunHistory), "_runNames").GetValue(page)!).FindIndex(n => Path.GetFileName(n) == run.File);
        if (at > 0) _ = (Task)AccessTools.Method(typeof(NRunHistory), "RefreshAndSelectRun").Invoke(page, [at])!;
        else if (at < 0) ModEntry.LogError("Run History doesn't list the run.");
    });
}
