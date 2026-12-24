using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;

namespace CairnPlayback;

/// <summary>
/// <c>liverun:TAPE</c> (0.58.0): a run started, not saved, then the pause menu, the Compendium and Run History as the player goes:
/// TAPE's page shows, its charm and a floor's buttons start nothing and say why, and the run is still the same one. Ends at the main menu.
/// </summary>
internal static partial class UiCheck
{
    /// <summary><c>keep:TEXT</c>: the listed tape TEXT's bytes kept as a download under a name too long for the storage: one file in today's
    /// folder, its page shown, the folder "Show tape file" names, and no second file for the same link. The tape is left picked, to be replayed.</summary>
    private static async Task<string?> KeepAsync(string text)
    {
        if (RunHistoryTapes.ShowTape(text) is { } bad) return bad;
        byte[] tape = TapeFiles.Read(RunHistoryTapes.Seat!.Path);
        var link = new Uri("https://example.com/KEPT" + new string('x', 80) + ".cairn");
        var before = PlaybackStorage.Kept();
        string copy = PlaybackStorage.Keep(link, tape);
        var added = PlaybackStorage.Kept().Except(before).ToList();
        string folder = Core.TapeLink.FolderOf(DateTime.Now);
        Write("  kept: " + string.Join(", ", added));
        if (added.Count != 1 || !added[0].StartsWith(folder + "/", StringComparison.Ordinal) || !copy.EndsWith("/" + added[0], StringComparison.Ordinal)) return "not one new file in today's folder";
        if (PlaybackStorage.Keep(link, tape) != copy || PlaybackStorage.Kept().Count != before.Count + 1) return "the same tape again is another file";
        RunHistoryTapes.ShowKept(copy, Texts.Of("history.downloaded", "KEPT", "example.com"));
        await Frames(5);
        if (RunHistoryTapes.Run?.Seats.Any(s => s.Path == copy) != true) return "its page is not shown";
        if (RunHistoryTapes.ShowTape("KEPTx") is { } notListed) return notListed;
        var at = PlaybackStorage.LocationOf(RunHistoryTapes.Seat!);
        return at.SubPath == "data/" + folder && at.FolderPath.EndsWith(System.IO.Path.GetFileName(folder), StringComparison.Ordinal) ? null : "its folder is said to be " + at.SubPath;
    }

    private static async Task<string?> LiveRunAsync(string tape)
    {
        var player = Player.CreateForNewRun<Ironclad>(new UnlockState(SaveManager.Instance.Progress), 1uL);
        // By name: v0.111 takes the character for the player and knows no custom game; the rest is the same.
        var start = HarmonyLib.AccessTools.Method(typeof(NGame), "StartNewSingleplayerRun");
        var starting = start.Invoke(NGame.Instance, start.GetParameters().Select(p => p.Name switch
        {
            "player" => player,
            "character" => player.Character,
            "shouldSave" => false,
            "acts" => ActModel.GetDefaultList(),
            "modifiers" => Array.Empty<ModifierModel>(),
            "seed" => "CAIRNLIVE1",
            "gameMode" => GameMode.Standard,
            "isCustomGame" => false,
            _ => p.HasDefaultValue ? p.DefaultValue : (object?)null,
        }).ToArray());
        if (starting is not Task<RunState> started) return "the game started no run";
        var run = await started;
        await Frames(60);
        try { return await InRunAsync(tape, run); }
        finally
        {
            await NGame.Instance!.ReturnToMainMenu();
            await WaitAsync(() => !RunManager.Instance.IsInProgress && MainMenuHook.Menu is { } m && GodotObject.IsInstanceValid(m) && m.IsVisibleInTree(), 30);
            await Frames(30);
        }
    }

    private static async Task<string?> InRunAsync(string tape, RunState run)
    {
        if (await OpenPauseMenuAsync() is not { } buttons) return "no pause menu";
        if (buttons.GetNodeOrNull<NClickableControl>("Compendium") is not { Visible: true } compendium) return "no Compendium in the pause menu";
        compendium.ForceClick();
        await WaitAsync(() => FindAny<MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NCompendiumSubmenu>() != null, 10);
        await Frames(5);
        if (FindAny<MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NCompendiumSubmenu>()?.GetNodeOrNull<NClickableControl>("%RunHistoryButton") is not { Visible: true } history) return "no Run History in the Compendium";
        history.ForceClick();
        await WaitAsync(() => RunHistoryTapes.Screen != null, 10);
        await Frames(5);
        if (RunHistoryTapes.Screen == null) return "Run History did not open";
        if (RunHistoryTapes.ShowTape(tape) is { } bad) return bad;
        await Frames(5);
        string why = Texts.Get("history.in_run");
        if (Find<Control>(RunHistoryTapes.CharmName) is not { } charm) return "no tape charm in Run History";
        if (!charm.TooltipText.Contains(why)) return "the charm's tooltip does not say why: " + charm.TooltipText;
        if (charm.Modulate.A > 0.5f) return "the charm is not dimmed";
        if (RunHistoryTapes.Status != why) return "the status line does not say why: " + RunHistoryTapes.Status;
        if (RunHistoryTapes.GlyphOf(1) is not { } glyph) return "no floor 1 on the page";
        glyph.EmitSignal(NClickableControl.SignalName.Released, glyph);
        await Frames(5);
        if (!RunHistoryTapes.ChooserOpen) return "the floor's box did not open";
        await DoAsync(null!, "picture", "");
        if (Find<Label>("CairnChooserLabel")?.Text != why) return "the floor's box does not say why";
        if (Find<PanelContainer>(RunHistoryTapes.ChooserName)!.FindChildren("CairnPoint*", "Button", true, false).OfType<Button>().Any(b => !b.Disabled)) return "a button of the floor's box can be pressed";
        RunHistoryTapes.StartAt(null, ReplaySession.Point.Room, null); // what a click on the charm calls
        RunHistoryTapes.StartAt(1, ReplaySession.Point.Room, null);
        await Frames(30);
        if (ReplaySession.Current != null) return "a replay started";
        try { ReplaySession.Start(RunHistoryTapes.Seat!.Path, null); return "a replay can be started past the page"; }
        catch (InvalidOperationException) { }
        return RunManager.Instance.DebugOnlyGetState() == run ? null : "the run is not the same one";
    }
}
