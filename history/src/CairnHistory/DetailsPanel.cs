using System.Globalization;
using Cairn.Runs;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace CairnHistory;

/// <summary>One run, on the list's right: read through the game, and shown with the game's own floors, badges, relics and cards, their tooltips included.</summary>
internal sealed class DetailsPanel
{
    public const string NodeName = "CairnDetailsPanel", CloseName = "CairnDetailsClose", SeedName = "CairnSeed", OpenName = "CairnOpenInRunHistory", BadgesName = "CairnBadges", ModifiersName = "CairnModifiers";

    private readonly VBoxContainer _content = Look.Column(18);
    private readonly ScrollContainer _scroll = new() { SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
    private readonly HBoxContainer _title = Look.Row(14);

    public PanelContainer Root { get; } = Look.Panel(NodeName);
    public event Action? Closed;

    public DetailsPanel()
    {
        Root.CustomMinimumSize = new Vector2(960, 0);
        var box = Look.Column(12);
        Root.AddChild(box);
        var head = Look.Row(12);
        box.AddChild(head);
        _title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        head.AddChild(_title);
        var close = Look.Button(CloseName, "", () => Closed?.Invoke(), icon: Look.Cross);
        close.AccessibilityName = close.TooltipText = Texts.Get("screen.close");
        close.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
        head.AddChild(close);
        box.AddChild(_scroll);
        _content.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _scroll.AddChild(_content);
    }

    public void Show(LocalRun run, NSubmenuStack stack)
    {
        Look.Empty(_title);
        Look.Empty(_content);
        _scroll.ScrollVertical = 0;
        Heading(run);
        RunHistory? history = null;
        try { history = SaveManager.Instance.LoadRunHistory(run.File) is { Success: true, SaveData: { } read } ? read : null; }
        catch (Exception ex) { ModEntry.LogError($"The game could not read a run: {ex.GetType().Name}"); }
        // A run of a newer game version, or a damaged one. What the list knows of it is shown all the same.
        if (history == null || history.Players.Count == 0) { _content.AddChild(Look.Label(Texts.Get("details.not_readable"), 22, Look.Red, wrap: true)); return; }
        ulong me = 0;
        try { me = PlatformUtil.GetLocalPlayerId(history.PlatformType); } catch (Exception) { } // Steam is off
        var player = history.Players.FirstOrDefault(p => p.Id == me) ?? history.Players[0];
        // Each part on its own: one that the game can't show takes only itself away.
        Part("quote", () => Quote(history, player));
        Part("badges", () => Badges(player));
        Part("modifiers", () => Modifiers(history));
        Part("floors", () => Floors(history, player));
        Part("relics", () => Relics(player));
        Part("cards", () => Cards(player));
        var buttons = Look.Flow(12);
        buttons.AddChild(Look.Button(OpenName, Texts.Get("details.open"), () => InRunHistory(run, stack)));
        _content.AddChild(buttons);
    }

    private static void Part(string what, Action add)
    {
        try { add(); }
        catch (Exception ex) { ModEntry.LogError($"Details, {what}: {ex}"); }
    }

    private void Heading(LocalRun run)
    {
        var (name, icon) = GameNames.Character(run.Character);
        _title.AddChild(new TextureRect { Texture = icon, CustomMinimumSize = new Vector2(64, 64), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = Control.MouseFilterEnum.Ignore });
        var lines = Look.Column(2);
        lines.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _title.AddChild(lines);
        var (result, color) = GameNames.Result(run.Summary.Outcome);
        var first = Look.Row(12);
        first.AddChild(Look.Label(name, 32, Look.Cream, bold: true));
        first.AddChild(Look.Label(result, 32, color, bold: true));
        lines.AddChild(first);
        var summary = run.Summary;
        lines.AddChild(Look.Label(string.Join("  ·  ", GameNames.Mode(run), GameNames.Players(run.Players), Texts.Get("details.ascension", summary.Ascension), Texts.Get("details.floors", summary.Floor), GameNames.Time(summary.RunTimeSeconds)), 22, Look.Cream, wrap: true));
        var last = Look.Flow(0);
        last.AddChild(Look.Label(string.Join("  ·  ", GameNames.Date(run.Start), GameNames.Clock(run.Start), summary.GameVersion) + "  ·  ", 20, Look.Muted));
        Button seed = null!;
        seed = Look.Plain(SeedName, Texts.Get("details.seed", summary.Seed), () => { DisplayServer.ClipboardSet(summary.Seed); seed.Text = Texts.Get("details.seed_copied", summary.Seed); }, Look.Muted, 20);
        seed.TooltipText = Texts.Get("details.copy_seed");
        last.AddChild(seed);
        lines.AddChild(last);
    }

    /// <summary>The game's own words, without their colours.</summary>
    private void Quote(RunHistory history, RunHistoryPlayer player)
    {
        _content.AddChild(Look.Label(NRunHistory.GetDeathQuote(history, player.Character, NRunHistory.GetGameOverType(history)).StripBbCode(), 22, Look.Muted, wrap: true));
    }

    private Control Section(string title, Control its)
    {
        var box = Look.Column(8);
        box.AddChild(Look.Label(title, 24, Look.Gold, bold: true));
        its.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        box.AddChild(its);
        _content.AddChild(box);
        return its;
    }

    private void Badges(RunHistoryPlayer player)
    {
        var badges = player.Badges.ToList();
        if (badges.Count == 0) return;
        var row = Look.Named(Look.Flow(10), BadgesName);
        Section(Texts.Get("details.badges", badges.Count), row);
        foreach (var badge in badges)
            if (NBadge.Create(badge.Id, badge.Rarity) is { } its) { row.AddChild(its); its.Modulate = Colors.White; }
    }

    /// <summary>The game's own page doesn't show them.</summary>
    private void Modifiers(RunHistory history)
    {
        var modifiers = history.Modifiers.Select(ModifierModel.FromSerializable).ToList();
        if (modifiers.Count == 0) return;
        var list = Look.Named(Look.Column(8), ModifiersName);
        Section(Texts.Get("details.modifiers", modifiers.Count), list);
        foreach (var modifier in modifiers)
        {
            var row = Look.Row(12);
            row.AddChild(new TextureRect { Texture = modifier.Icon, CustomMinimumSize = new Vector2(44, 44), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, SizeFlagsVertical = Control.SizeFlags.ShrinkBegin });
            var text = Look.Column(0);
            text.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            text.AddChild(Look.Label(modifier.Title.GetFormattedText(), 22, Look.Cream, bold: true));
            text.AddChild(Look.Label(modifier.Description.GetFormattedText().StripBbCode(), 19, Look.Muted, wrap: true));
            row.AddChild(text);
            list.AddChild(row);
        }
    }

    private void Floors(RunHistory history, RunHistoryPlayer player)
    {
        if (history.MapPointHistory.Count == 0) return;
        var floors = PreloadManager.Cache.GetScene(SceneHelper.GetScenePath("screens/run_history_screen/map_point_history")).Instantiate<NMapPointHistory>();
        Section(Texts.Get("details.floors_title"), Fitted(floors));
        floors.LoadHistory(history);
        floors.SetPlayer(player);
    }

    /// <summary>Drawn smaller if it is wider than the panel: the game lays the floors out for a whole page.</summary>
    private static Control Fitted(Control wide)
    {
        var frame = new Control();
        frame.AddChild(wide);
        void Fit()
        {
            var full = wide.GetCombinedMinimumSize();
            if (full.X < 1 || frame.Size.X < 1) return;
            float scale = Math.Min(1, frame.Size.X / full.X);
            (wide.Position, wide.Size, wide.Scale) = (Vector2.Zero, full, new Vector2(scale, scale));
            frame.CustomMinimumSize = new Vector2(0, full.Y * scale);
        }
        frame.Resized += Fit;
        wide.MinimumSizeChanged += Fit;
        return frame;
    }

    private Player Owner(RunHistoryPlayer player) => Player.CreateForNewRun(SaveUtil.CharacterOrDeprecated(player.Character), SaveManager.Instance.GenerateUnlockStateFromProgress(), player.Id);

    private void Relics(RunHistoryPlayer player)
    {
        var relics = player.Relics.ToList();
        if (relics.Count == 0) return;
        var row = Look.Flow(4);
        Section(Texts.Get("details.relics", relics.Count), row);
        var owner = Owner(player);
        foreach (var relic in relics)
        {
            var model = SaveUtil.RelicOrDeprecated(relic.Id ?? ModelId.none).ToMutable();
            try { model = RelicModel.FromSerializable(relic); } catch (Exception) { } // one the game no longer has: its stand-in
            model.Owner = owner;
            if (NRelicBasicHolder.Create(model) is { } holder) { holder.MouseDefaultCursorShape = Control.CursorShape.Help; row.AddChild(holder); }
        }
    }

    private void Cards(RunHistoryPlayer player)
    {
        var cards = player.Deck.ToList();
        if (cards.Count == 0) return;
        var row = Look.Flow(6);
        Section(Texts.Get("details.cards", cards.Count), row);
        var owner = Owner(player);
        foreach (var same in cards.GroupBy(c => c))
        {
            var model = CardModel.FromSerializable(same.Key);
            model.Owner = owner;
            row.AddChild(NDeckHistoryEntry.Create(model, same.Count(), same.Where(c => c.FloorAddedToDeck.HasValue).Select(c => c.FloorAddedToDeck!.Value)));
        }
    }

    /// <summary>The game's own page of the run, on top of this screen: its Back leads here again.</summary>
    private static void InRunHistory(LocalRun run, NSubmenuStack stack) => HistoryScreen.Safely("Run History", () =>
    {
        var page = stack.PushSubmenuType<NRunHistory>();
        // The page opens at the newest run and has no call for another one.
        int at = ((List<string>)AccessTools.Field(typeof(NRunHistory), "_runNames").GetValue(page)!).FindIndex(n => Path.GetFileName(n) == run.File);
        if (at > 0) _ = (Task)AccessTools.Method(typeof(NRunHistory), "RefreshAndSelectRun").Invoke(page, [at])!;
        else if (at < 0) ModEntry.LogError("Run History doesn't list the run.");
    });
}
