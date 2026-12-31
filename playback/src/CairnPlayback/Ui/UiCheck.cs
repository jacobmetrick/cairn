using Cairn.Mods;
using System.Globalization;
using Godot;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;

namespace CairnPlayback;

/// <summary>
/// Headless check of Run History's tapes and the overlay: <c>--cairn-ui=SCRIPT</c> drives them through the same code the
/// player's input reaches (a button's own <c>pressed</c> signal, or an input action pushed into the viewport for the
/// focused control: <c>ui_left</c>/<c>ui_right</c>/<c>ui_up</c>/<c>ui_down</c> to move, <c>ui_select</c> to press), and
/// writes after each action what the panels show (<see cref="RunHistoryTapes.Describe"/>, <see cref="ReplayOverlay.Describe"/>)
/// to <c>cairn-playback/checks/ui-TIME.txt</c>; then the game quits. SCRIPT is comma-separated:
/// <list type="bullet">
/// <item><c>import:PATH</c> (Import with a file the dialog would give), <c>open</c> (the compendium's Run History), <c>pick:TEXT</c>
/// (show the run whose tape's file name contains TEXT), <c>start:FLOOR[:POINT]</c> (click that floor's glyph and pick
/// the chooser's point: the replay starts), <c>select:FLOOR</c> (the glyph alone), <c>replay</c> (the charm: from the start);</item>
/// <item><c>step</c>, <c>play:SECONDS</c>, <c>back</c>, <c>skip</c>, <c>details</c>, <c>floor:FLOOR</c> (the overlay's glyph),
/// <c>speed:X</c> (decisions a second, the slider), <c>tempo</c> (the recorded-tempo button beside it), <c>timer[:recorded|:N]</c>
/// (the run timer as the game reads it; with an argument it must read the recorded time, or N seconds), <c>quit</c>: each presses the control and waits for the replay to wait
/// again (paused at a decision, stuck or at the end; 120 s at most);</item>
/// <item><c>nav:ACTION</c> (an input action pushed for the focused control, pressed then released), <c>press</c>
/// (<c>nav:ui_select</c> and the wait), <c>focus:NAME</c> (focus the control of that name in the open panel),
/// <c>expect:TEXT</c> (the panels' text must contain TEXT; <c>+</c> stands for a space, which would end the launch
/// argument), <c>stuck</c> (Step, and the next decision waits as a stuck step would, for Skip), <c>wait:SECONDS</c>.</item>
/// <item><c>quit</c> leaves the replay through the game's pause menu, its Stop (0.31.0: the overlay has none);
/// <c>pause</c> opens the pause menu and writes its buttons (<c>pause:stop</c>, <c>pause:giveup</c>: that way out and no
/// other, then the menu is closed); <c>giveup</c> ends a taken-over run through the pause
/// menu's Give Up, its confirmation and the game over screen, back to the main menu.</item>
/// </list>
/// The result line: <c>UI check: clean</c> or <c>UI check: N failure(s)</c>. Each action's state is also logged.
/// </summary>
internal static partial class UiCheck
{
    public const string Argument = "--cairn-ui";
    private static bool _started;
    private static string? _output;
    private static int _failures;

    public static bool Requested => Script is { Length: > 0 };

    private static string? Script =>
        OS.GetCmdlineArgs().Concat(OS.GetCmdlineUserArgs())
            .FirstOrDefault(a => a.StartsWith(Argument + "=", StringComparison.Ordinal))?[(Argument.Length + 1)..].Trim('"');

    public static void OnMainMenu(NMainMenu menu)
    {
        if (_started || Script is not { Length: > 0 } script) return;
        _started = true;
        FocusKeeper.ForceFocus = true;
        _output = $"checks/ui-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.txt";
        Callable.From(() => { TaskHelper.RunSafely(RunAsync(menu, script)); }).CallDeferred();
    }

    private static async Task RunAsync(NMainMenu menu, string script)
    {
        Write($"Cairn Playback {ModEntry.BuildLabel} UI check: {script}");
        await MenuSettle.WaitOnceAsync();
        foreach (string raw in script.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int colon = raw.IndexOf(':');
            string verb = colon < 0 ? raw : raw[..colon], arg = colon < 0 ? "" : raw[(colon + 1)..];
            string? error = null;
            var took = System.Diagnostics.Stopwatch.StartNew();
            WaitWatch.Forget();
            StepBack.WrongEnemies.Clear();
            try { error = await DoAsync(menu, verb, arg); }
            catch (Exception ex) { error = $"{ex.GetType().Name}: {ex.Message}"; ModEntry.LogError(ex.ToString()); }
            await Frames(2);
            // A shown panel must be on the screen (0.18.3: it sat under the whole-screen top bar node, off the screen).
            if (error == null && State() is var st && st.Contains("off the screen")) error = "the overlay's panel is off the screen";
            if (_focusWatched && FocusProblem() is { } leak) error = error == null ? leak : error + "; " + leak;
            // The viewer would have sat through it (0.41.0).
            if (error == null && WaitWatch.TimedOut.Count > 0) error = $"{WaitWatch.TimedOut.Count} wait(s) timed out, the first at {WaitWatch.TimedOut[0]}";
            if (error == null && StepBack.WrongEnemies.Count > 0) error = "after a Back the enemies on the screen were wrong: " + StepBack.WrongEnemies[0];
            if (error == null && CombatScreen.WrongEnergy() is { } energy) error = "the energy counter shows " + energy;
            if (error != null) { _failures++; Write($"FAIL {raw}: {error}"); }
            // 0.21.1: each action's time, so a slow seek or Back shows where it was slow.
            Write($"{raw} ({took.Elapsed.TotalSeconds:0.0} s) -> {State()}");
        }
        Write(_failures == 0 ? "UI check: clean" : $"UI check: {_failures} failure(s)");
        ((SceneTree)Engine.GetMainLoop()).Quit();
    }

    private static List<(string Row, float Top, float Height)> _rows = new();
    private static bool _focusWatched;
    private static readonly List<string> _focusLeaks = new();

    /// <summary>The focus went to a control that is not the overlay's (<c>focuswatch</c>): its name and the screen.</summary>
    private static void OnFocusChanged(Control node)
    {
        if (ReplayOverlay.HasFocus()) return;
        _focusLeaks.Add($"{node.Name} ({node.GetType().Name}, {Screen()})");
    }

    /// <summary>What <c>focuswatch</c> saw since the last action, and where the focus is now; null when all is well.</summary>
    private static string? FocusProblem()
    {
        var owner = ((SceneTree)Engine.GetMainLoop()).Root.GuiGetFocusOwner();
        string? end = ReplayOverlay.HasFocus() ? null : $"the focus is on {(owner == null ? "nothing" : owner.Name)} at the end";
        string? went = _focusLeaks.Count > 0 ? "the focus left the overlay for " + string.Join(", ", _focusLeaks) : null;
        _focusLeaks.Clear();
        return went != null && end != null ? went + "; " + end : went ?? end;
    }

    private static string State()
    {
        ReplayOverlay.Refresh();
        var s = ReplaySession.Current;
        string session = s == null ? "no replay" : $"replay floor {s.Floor}, decision {s.Controller?.CurrentDecision}/{s.Controller?.Script.DecisionCount}, "
            + (s.Controller?.AtEnd == true ? "at the end" : s.Controller?.Stuck != null ? "stuck" : s.Controller?.AtOptions == true ? "waiting at the options" : s.Controller?.PausedAt != null ? "waiting" : "running")
            + $", {(s.Playing ? "playing" : "paused")}, divergences {s.Controller?.Divergences.Count ?? 0}, screen {Screen()}"
            + (LoadingScreen.Shown ? ", loading screen" : "");
        // The game is drawn again once an action settles (0.17.0): never "drawing off" here.
        return $"{RunHistoryTapes.Describe()} | {ReplayOverlay.Describe()} | {session}" + (DrawingOff.Off ? " | drawing off" : "");
    }

    /// <summary>What the player sees: the map, the overlay screen on top (rewards, a card pick), a fight, else the room.</summary>
    private static string Screen()
    {
        if (MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapScreen.Instance is { IsOpen: true }) return "map";
        if (MegaCrit.Sts2.Core.Nodes.Screens.Overlays.NOverlayStack.Instance?.Peek() is { } top) return top.GetType().Name;
        if (DeckSelectView.HandShown) return "hand selection";
        if (PlayerTarget.IsAsking) return "player target";
        if (MegaCrit.Sts2.Core.Combat.CombatManager.Instance.IsInProgress) return "combat";
        return MegaCrit.Sts2.Core.Runs.RunManager.Instance.DebugOnlyGetState()?.CurrentRoom?.GetType().Name ?? "none";
    }

    /// <summary>One action; returns why it failed, or null.</summary>
    private static async Task<string?> DoAsync(NMainMenu menu, string verb, string arg)
    {
        switch (verb)
        {
            case "import": // a path the player wrote into the check script on the game's command line
                Cairn.Mods.OutsideFiles.Current.Pick(arg);
                // Or another mod's page asked for it (TapeDoor.Import).
                if (RunHistoryTapes.Screen == null && RunHistoryTapes.BroughtIn == null) return "Import is on the Run History screen: open it first";
                return RunHistoryTapes.Import(arg);
            case "link": // link:URL (0.55.0): Open from link pressed, the link put in as Paste does, Download pressed; needs the internet
            case "linkagain": // linkagain:URL: a tape already here: its page opens, no second file (0.58.0)
            case "linkrefused": // linkrefused:URL: the box says why, stays open to try again, and nothing is kept
            case "linkcancel": // linkcancel:URL: Cancel pressed as soon as the download runs; nothing is kept
            {
                if (RunHistoryTapes.Screen == null) return "Open from link is on the Run History screen: open it first";
                var before = PlaybackStorage.Kept();
                int kept = before.Count;
                foreach (string step in new[] { RunHistoryTapes.LinkName, "", LinkBox.DownloadName })
                {
                    if (step.Length == 0) { LinkBox.SetLink(arg); continue; }
                    if (Find<Button>(step) is not { } b) return $"no button {step}";
                    b.EmitSignal(BaseButton.SignalName.Pressed);
                    if (step == RunHistoryTapes.LinkName) await Frames(3);
                }
                if (verb == "linkcancel")
                {
                    if (!LinkBox.Running) return "no download ran: " + LinkBox.Line;
                    Find<Button>(LinkBox.CancelName)!.EmitSignal(BaseButton.SignalName.Pressed);
                    await Frames(120);
                    if (LinkBox.IsOpen) return "the box is still open";
                    return PlaybackStorage.Kept().Count == kept ? null : "a tape was kept";
                }
                for (int i = 0; i < 6000 && LinkBox.Running; i++) await Frames(1);
                await Frames(3);
                string line = LinkBox.Line;
                Write($"  box {(LinkBox.IsOpen ? "open" : "closed")}: {line}; status: {RunHistoryTapes.Status}");
                if (verb is "link" or "linkagain")
                {
                    if (LinkBox.IsOpen) return "not opened: " + line;
                    var added = PlaybackStorage.Kept().Except(before).ToList();
                    Write("  kept: " + (added.Count == 0 ? "nothing new" : string.Join(", ", added)));
                    if (added.Count > (verb == "link" ? 1 : 0)) return "too many files kept";
                    if (added.Any(n => !n.StartsWith(Core.TapeLink.FolderOf(DateTime.Now) + "/", StringComparison.Ordinal))) return "not kept in today's folder";
                    return null; // its page: keep:TEXT (the tape a link in our repository leads to has no rooms, so no page)
                }
                if (!LinkBox.IsOpen) return "the link was opened";
                await DoAsync(menu, "picture", "");
                bool retry = Find<Button>(LinkBox.DownloadName) is { Disabled: false };
                LinkBox.Close();
                if (line.Length == 0) return "the box does not say why";
                if (!retry) return "Download can't be pressed again";
                return PlaybackStorage.Kept().Count == kept ? null : "a tape was kept";
            }
            case "keep": return await KeepAsync(arg); // keep:TEXT: a listed tape kept as if downloaded, twice (0.58.0, UiCheckLiveRun.cs)
            case "liverun": return await LiveRunAsync(arg); // liverun:TAPE: no replay starts from Run History during a run (0.58.0, UiCheckLiveRun.cs)
            case "typein": return await TypeInAsync(arg); // typein:NODE:TEXT[:cancel]: typed in a text box of a screen (0.59.0, UiCheckTyping.cs)
            case "labelled": await Frames(3); return Labelled(arg); // labelled:NODE:TEXT: that label or text box shows TEXT
            case "boxpad": return await BoxPadAsync(); // a controller, then the mouse, in Open from link and Import (0.57.1, UiCheckBoxes.cs)
            case "importrefused": // importrefused:PATH: the tape is refused, the line over Import says so, and nothing is copied (0.43.0)
            {
                Cairn.Mods.OutsideFiles.Current.Pick(arg);
                if (RunHistoryTapes.Screen == null) return "Import is on the Run History screen: open it first";
                string copy = PlaybackStorage.TapesFolder + "/" + System.IO.Path.GetFileName(arg);
                var took = System.Diagnostics.Stopwatch.StartNew();
                string? why = RunHistoryTapes.Import(arg);
                if (why == null) return "the tape was imported";
                Write($"  refused in {took.Elapsed.TotalSeconds:0.00} s: {why}");
                if (PlaybackStorage.Files.Exists(copy)) return "refused, but its copy is there";
                return RunHistoryTapes.Status?.Contains(why, StringComparison.Ordinal) == true ? null : $"the page does not say why: {RunHistoryTapes.Status}";
            }
            case "loadfails": // the charm clicked on a tape whose save the game can't load: back in Run History, which says why (0.43.0)
            {
                if (Find<Control>(RunHistoryTapes.CharmName) == null) return "no tape charm in Run History";
                RunHistoryTapes.StartAt(null, ReplaySession.Point.Room, null);
                await WaitAsync(() => ReplaySession.Current == null && RunHistoryTapes.Screen != null && !RunHistoryTapes.Returning, 150);
                if (ReplaySession.Current != null) return "the replay goes on";
                if (RunHistoryTapes.Screen == null) return "Run History is not open";
                await Frames(10);
                if (MegaCrit.Sts2.Core.Runs.RunManager.Instance.DebugOnlyGetState() != null) return "a run is still up";
                Write("  the page says: " + RunHistoryTapes.Status);
                return RunHistoryTapes.Status?.Contains("could not be replayed", StringComparison.Ordinal) == true ? null : "the page does not say why";
            }
            case "nomarkup": // no label on Run History's page that reads markup holds TEXT, a piece of it from the tape (0.43.0)
            {
                if (RunHistoryTapes.Screen is not { } page) return "Run History is not open";
                var held = All(page).Select(n => n is RichTextLabel r ? r.Text : null).FirstOrDefault(t => t?.Contains(arg, StringComparison.OrdinalIgnoreCase) == true);
                return held == null ? null : $"a label holds it: {held}";
            }
            case "importarea": // Run History has one import area, all of it on the screen (0.37.2)
                await Frames(3);
                return RunHistoryTapes.ImportAreaWrong();
            case "showfile": // Run History's "Show tape file" button (0.46.0): visible on a taped run, names file (+ .tail when in progress)
            {
                if (RunHistoryTapes.Screen == null) return "showfile: Run History is not open";
                var btn = Find<Button>(RunHistoryTapes.ShowFileName);
                if (RunHistoryTapes.Seat == null)
                    return btn != null && btn.Visible ? "showfile: button shown on a run with no tape" : null;
                if (btn == null || !btn.Visible) return "showfile: button missing or hidden on a taped run";
                string? msg = RunHistoryTapes.ShowTapeFile(openInOs: false);
                if (string.IsNullOrEmpty(msg) || !msg.Contains(RunHistoryTapes.Seat.FileName, StringComparison.Ordinal))
                    return $"showfile: status \"{msg}\" does not name {RunHistoryTapes.Seat.FileName}";
                bool hasTail = msg.Contains(".tail", StringComparison.Ordinal);
                if (hasTail != RunHistoryTapes.Seat.InProgress)
                    return $"showfile: inProgress={RunHistoryTapes.Seat.InProgress} but status was \"{msg}\"";
                await Frames(2);
                return RunHistoryTapes.ImportAreaWrong();
            }
            case "open":
            {
                // The compendium from the main menu, then its Run History button, as the player goes.
                if (RunHistoryTapes.Screen != null) return null; // already open: a replay's end came back to it
                if (MainMenuHook.Menu is not { } m || !GodotObject.IsInstanceValid(m)) return "no main menu";
                var compendium = m.SubmenuStack.PushSubmenuType<MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NCompendiumSubmenu>();
                await Frames(3);
                if (compendium.GetNodeOrNull<MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl>("%RunHistoryButton") is not { } rh) return "the compendium has no Run History button";
                if (!rh.Visible) return "the compendium's Run History button is hidden";
                rh.EmitSignal(MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl.SignalName.Released, rh);
                await WaitAsync(() => RunHistoryTapes.Screen != null, 10);
                await Frames(5);
                return RunHistoryTapes.Screen != null ? null : "Run History did not open";
            }
            case "language": return await SwitchLanguageAsync(arg); // language:CODE, loading, fits, tooltip:NAME (UiCheckLanguage.cs)
            case "loading": return await LoadingAsync();
            case "fits": await Frames(3); return TextProblem();
            case "tooltip": return await TooltipAsync(arg);
            case "mods": // mods:MODID: the game's Mods screen from the main menu, that mod's row selected (its info panel filled)
            {
                if (MainMenuHook.Menu is not { } mm || !GodotObject.IsInstanceValid(mm)) return "no main menu";
                var screen = mm.SubmenuStack.PushSubmenuType<MegaCrit.Sts2.Core.Nodes.Screens.ModdingScreen.NModdingScreen>();
                await Frames(3);
                var row = All(screen).OfType<MegaCrit.Sts2.Core.Nodes.Screens.ModdingScreen.NModMenuRow>().FirstOrDefault(r => r.Mod?.manifest?.id == arg);
                if (row == null) return $"no row for {arg} on the Mods screen";
                screen.OnRowSelected(row);
                await Frames(5);
                // The info panel's children and where they sit (a settings panel must not cover the name or the text).
                if (All(screen).OfType<MegaCrit.Sts2.Core.Nodes.Screens.ModdingScreen.NModInfoContainer>().FirstOrDefault() is { } info)
                    Write("  mods screen info: " + string.Join("; ", info.GetChildren().OfType<Control>()
                        .Select(c => $"{c.Name} {(c.Visible ? "shown" : "hidden")} at ({c.GlobalPosition.X:0},{c.GlobalPosition.Y:0}) size ({c.Size.X:0},{c.Size.Y:0})")));
                return null;
            }
            case "click": return await ClickAsync(arg); // click:NODE: the left mouse button on that control of any screen (UiCheckProfile.cs)
            case "profile": return await SwitchProfileAsync(arg); // profile:N: the game's own button of profile N pressed (UiCheckProfile.cs)
            case "tick": // tick:NODE: press the check box of that name (a mod's settings panel), as a click does
            {
                if (Find<CheckBox>(arg) is not { } box) return $"no check box {arg}";
                bool before = box.ButtonPressed;
                box.ButtonPressed = !before;
                await Frames(5);
                if (!GodotObject.IsInstanceValid(box)) { Write($"  {arg}: {(before ? "off" : "on")}, the panel made again"); return null; }
                Write($"  {arg}: {(box.ButtonPressed ? "on" : "off")}");
                return box.ButtonPressed != before ? null : $"{arg} did not change";
            }
            case "menu": // back to the main menu from a submenu (the Mods screen)
            {
                if (MainMenuHook.Menu is not { } mn || !GodotObject.IsInstanceValid(mn)) return "no main menu";
                mn.SubmenuStack.Pop();
                await Frames(5);
                return null;
            }
            case "autoslay": // autoslay:SEED: the game's own AutoSlay plays a saved run from the main menu to its end
            {
                // A test of Run History's tape-only pages (0.23.0): a run the game keeps (it writes its .run) that the
                // Recorder records to the end. The game's AutoSlay is compiled into release builds but its command line
                // is switched off there; it quits the game when the run is over, so this is the script's last action.
                FocusKeeper.ForceFocus = false;
                var slayer = new MegaCrit.Sts2.Core.AutoSlay.AutoSlayer();
                // By name, with what each game has besides the seed left at its default.
                var start = HarmonyLib.AccessTools.Method(typeof(MegaCrit.Sts2.Core.AutoSlay.AutoSlayer), "Start");
                start.Invoke(slayer, start.GetParameters().Select((p, i) => i == 0 ? string.IsNullOrEmpty(arg) ? "CAIRNRH1" : arg : p.HasDefaultValue ? p.DefaultValue : null).ToArray());
                await WaitAsync(() => !MegaCrit.Sts2.Core.AutoSlay.AutoSlayer.IsActive, 40 * 60);
                return MegaCrit.Sts2.Core.AutoSlay.AutoSlayer.IsActive ? "AutoSlay still playing after 40 min" : null;
            }
            case "migratevs": // migratevs:PATH: a .run file (perhaps from an older game) read through SaveMigrations
            {                 // against the game's own loader of the copy of it in this profile's history folder
                Cairn.Mods.OutsideFiles.Current.Pick(arg);
                string json = System.Text.Encoding.UTF8.GetString(Cairn.Mods.OutsideFiles.Current.ReadPicked(arg, 64 << 20));
                var ours = SaveMigrations.Read<MegaCrit.Sts2.Core.Runs.RunHistory>(json, out string? how);
                return RunHistoryTapes.CompareWithGame(ours, System.IO.Path.GetFileName(arg), $"{System.IO.Path.GetFileName(arg)} ({how ?? "read as it is"})", Write);
            }
            case "historyvs":// historyvs:TEXT: the tape's own page against the game's .run, field by field (after open)
                if (RunHistoryTapes.Screen == null) return "open Run History first";
                return RunHistoryTapes.CompareWithRunFile(arg, Write);
            case "unlisted": // unlisted:TEXT: Run History is open and lists no tape whose file name holds TEXT (0.60.0)
                return RunHistoryTapes.Screen == null ? "open Run History first" : RunHistoryTapes.SourceOf(arg) is { } source ? $"{arg} is listed, from {source}" : null;
            case "pick":
            {
                // pick:TEXT: the run whose tape's file name holds TEXT (pick:TEXT@SOURCE: the source part is ignored now).
                string name = arg.Contains('@') ? arg[..arg.IndexOf('@')] : arg;
                if (RunHistoryTapes.ShowTape(name) is { } bad) return bad;
                await Frames(3);
                return null;
            }
            case "start":
            {
                // start:FLOOR or start:FLOOR:POINT (Room, Fight, Rewards, TurnK): the floor's glyph clicked in Run History
                // and the chooser's point picked, which starts the replay.
                var (sf, sp) = FloorAndPoint(arg);
                if (RunHistoryTapes.GlyphOf(int.Parse(sf, CultureInfo.InvariantCulture)) is not { } g) return $"no floor {sf} in Run History";
                g.EmitSignal(MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl.SignalName.Released, g);
                await Frames(3);
                if (RunHistoryTapes.ChooserOpen && await PickPoint(sp) is { } bad) return bad;
                await Frames(3);
                if (ReplaySession.Current == null) return "no replay started";
                return await SettledAsync();
            }
            case "replay":
                // The charm (from the tape's start); a replay a start: already began just settles.
                if (ReplaySession.Current == null)
                {
                    if (Find<Control>(RunHistoryTapes.CharmName) == null) return "no tape charm in Run History";
                    RunHistoryTapes.StartAt(null, ReplaySession.Point.Room, null);
                    await Frames(3);
                    if (ReplaySession.Current == null) return "no replay started";
                }
                return await SettledAsync();
            case "refused":
                // The mod build check: the shown tape's charm clicked starts nothing, and the page says why.
                if (Find<Control>(RunHistoryTapes.CharmName) == null) return "no tape charm in Run History";
                RunHistoryTapes.StartAt(null, ReplaySession.Point.Room, null);
                await Frames(30);
                if (ReplaySession.Current != null) return "a replay started";
                return RunHistoryTapes.Describe().Contains("; refused \"", StringComparison.Ordinal) ? null : "the page shows no refusal";
            case "seat": // seat:N: Run History's icon of player N picked (docs/SEAT-CHOICE.md); the page says whose tape it shows
                if (RunHistoryTapes.Screen == null) return "open Run History first";
                return await RunHistoryTapes.PickPlayer(int.Parse(arg, CultureInfo.InvariantCulture)) is { } noSeat ? noSeat : null;
            case "watch": // watch:N: the overlay's "Watch as" button of player N: the run goes on as that player from here
                return await PressAndSettle("CairnSeat" + arg);
            case "step": return await PressAndSettle("CairnStep");
            case "steps": // steps:N: Step, then N-1 more presses a frame apart while that step still runs (impatient clicks
                          // during a slow step): one decision (0.33.3; each press was kept before, and ran a decision)
            {
                if (ReplaySession.Current?.Controller?.PausedAt is not { } from) return "the replay does not wait at a decision";
                Press(Find<Button>("CairnStep"));
                await Frames(1);
                int extra = 0;
                for (int i = 1; i < int.Parse(arg, CultureInfo.InvariantCulture) && ReplaySession.Current?.Controller is { PausedAt: null }; i++, extra++)
                {
                    Press(Find<Button>("CairnStep"));
                    await Frames(1);
                }
                ModEntry.Log($"ui steps: {extra} press(es) while step {from.Number} ran");
                await Frames(3);
                if (await SettledAsync() is { } why) return why;
                var to = ReplaySession.Current?.Controller?.PausedAt;
                await Frames(30);
                var after = ReplaySession.Current?.Controller?.PausedAt;
                return after != to ? $"the replay went on past step {to?.Number} to {after?.Number} by itself"
                    : to != null && to.Number - from.Number > 1 ? $"{to.Number - from.Number} decisions for one wait's Steps (step {from.Number} to {to.Number})" : null;
            }
            case "options": // options[:off]: the replay waits at a decision's options, its choice not open yet (0.35.0); off: it does not
            {
                bool at = ReplaySession.Current?.Controller?.AtOptions == true;
                return at == (arg != "off") ? null : at ? "the replay waits at the options" : "the replay does not wait at the options";
            }
            case "to": // to:RECORD[:back] (or to:end): Step until the replay waits at RECORD, writing at each of the watched player's
                       // picks on the way which screen shows it; "not shown" is a pick waited at over the room or the fight (0.34.0).
                       // With :back, at each such pick a Back and the Steps to it again, then the pick, a Back into it and the pick again
            {
                bool backs = arg.EndsWith(":back", StringComparison.Ordinal);
                if (backs) arg = arg[..^5];
                int record = arg == "end" ? int.MaxValue : int.Parse(arg, CultureInfo.InvariantCulture);
                int picks = 0, unseen = 0, stops = 0;
                string options = "";
                for (int n = 0; n < 5000; n++)
                {
                    if (ReplaySession.Current?.Controller is not { } c) return "no replay";
                    if (c.Stuck != null) return $"stuck at {c.PausedAt?.Record.Describe()}: {c.Stuck}";
                    if (c.AtOptions && c.PausedAt!.Record.Index < record)
                    {
                        // The stop before a choice opens (0.35.0): what is on screen there, then the Step that opens it.
                        options = Screen();
                        stops++;
                        Write($"  options #{c.PausedAt!.Record.Index} floor {ReplaySession.Current.Floor}: {options}");
                        int at0 = c.PausedAt.Record.Index;
                        if (await PressAndSettle("CairnStep") is { } shut) return shut;
                        if (c.PausedAt?.Record.Index == at0) return $"the Step from the options of #{at0} stayed there";
                        if (c.PausedAt is { } next && c.Script.Openers.GetValueOrDefault(next.Record.Index, -1) == at0 && Screen() == options)
                            return $"the Step from the options of #{at0} opened nothing ({options})";
                        // What was opened asked for nothing, and the next opening is waited at.
                        if (c.AtOptions && c.PausedAt!.Record.Index < record) continue;
                    }
                    if (c.PausedAt is { Role: Core.StepRole.Choice } pick && !c.Script.IsTeammates(pick.Record))
                    {
                        string on = Screen();
                        bool shown = on.EndsWith("Screen", StringComparison.Ordinal) || on.EndsWith("Selection", StringComparison.Ordinal) || on is "hand selection" or "player target";
                        picks++;
                        if (!shown) unseen++;
                        Write($"  pick #{pick.Record.Index} floor {ReplaySession.Current.Floor}: {(shown ? on : $"not shown ({on})")}");
                        if (backs && pick.Record.Index <= record && await BackAndAgainAsync(pick.Record.Index, on, StepBack.PreviousDecision(c, pick.Record.Index) is int opener && c.Script.Openers.GetValueOrDefault(pick.Record.Index, -1) == opener ? (opener, options) : null) is { } lost) return lost;
                    }
                    // A Back by a load starts a new replay.
                    c = ReplaySession.Current?.Controller ?? c;
                    if (c.AtEnd || c.PausedAt is { } at && at.Record.Index >= record)
                    {
                        Write($"  {picks} pick(s) waited at, {unseen} not shown; {stops} stop(s) at the options");
                        return record != int.MaxValue && c.PausedAt?.Record.Index != record ? $"went past #{record} to {(c.AtEnd ? "the end" : "#" + c.PausedAt?.Record.Index)}" : null;
                    }
                    if (await PressAndSettle("CairnStep") is { } why) return why;
                }
                return $"#{record} not reached";
            }
            case "screen": // screen:NAME: what is on screen, as each line's "screen" says it (+ for a space; 0.34.0)
                return Screen() == arg.Replace('+', ' ') ? null : $"the screen is {Screen()}, not {arg.Replace('+', ' ')}";
            case "back": return await PressAndSettle("CairnBack");
            case "hold": return await HoldAsync(arg); // hold:NAME[:picture][:fire]: the mouse held down on a button (UiCheckHold.cs)
            case "duringplay": return await DuringPlayAsync(arg); // Back, turns and floors pressed while the replay plays (UiCheckDuringPlay.cs)
            case "cards": // each hand card node's state, in the game's log (a card drawn blank after a turn seek)
            {
                foreach (string line in HandFacts()) ModEntry.Log("ui cards: " + line);
                // A hand card's node at rest is at scale 1 in its holder (0.32.1: a teammate's card intent tween, resumed
                // on a pooled node, left one at 0.25).
                var small = MegaCrit.Sts2.Core.Nodes.Combat.NPlayerHand.Instance?.CardHolderContainer.GetChildren()
                    .OfType<MegaCrit.Sts2.Core.Nodes.Cards.Holders.NHandCardHolder>().Select(h => h.CardNode)
                    .Where(c => c != null && GodotObject.IsInstanceValid(c) && !LeftoverCardVfx.AtRest(c))
                    .Select(c => $"{c!.Model?.Id.ToString() ?? "?"} at scale {c.Scale}, at {c.Position}").ToList() ?? new List<string>();
                return small.Count > 0 ? "hand card node(s) not at rest (scale 1 at the holder's origin): " + string.Join(", ", small) : null;
            }
            case "target": // a co-op Mend's arrow at the wait (0.40.5): the cursor shown, the viewer's mouse neither aims nor ends it
            {
                if (PlayerTarget.Describe(out var aim, out bool cursor, out bool lit) is not { } facts) return "no player is asked for";
                Write("  " + facts);
                if (!cursor && !MegaCrit.Sts2.Core.Nodes.CommonUi.NControllerManager.Instance!.IsUsingDirectionalNavigation) return "the cursor is hidden";
                if (lit) return "a player is lit before the answer";
                // Over each player a motion and a click, then the right button, as the viewer's mouse makes them.
                foreach (var who in MegaCrit.Sts2.Core.Nodes.Rooms.NRestSiteRoom.Instance!.Characters)
                {
                    var at = who.Hitbox.GetGlobalTransform() * (who.Hitbox.Size * 0.5f);
                    Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });
                    await Frames(2);
                    foreach (var button in new[] { MouseButton.Left, MouseButton.Right })
                        foreach (bool down in new[] { true, false })
                        {
                            Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = button, Pressed = down, Position = at, GlobalPosition = at });
                            await Frames(2);
                        }
                    if (PlayerTarget.Describe(out var now, out cursor, out lit) is not { } after) return "the viewer's click ended the targeting";
                    Write($"  clicked at {at}: {after}");
                    if (now.DistanceTo(aim) > 1f) return "the arrow follows the viewer's mouse";
                    if (!cursor) return "the cursor is hidden after a click";
                    if (lit) return "the viewer's mouse lights a player";
                }
                return null;
            }
            case "hands": // a co-op chest's relic screen (docs/TREASURE-HANDS.md): the cursor shown, no hand following the mouse
            {
                if (!await WaitAsync(() => TreasureHands.Describe(out _, out _) != null, 30)) return "no relic screen's hands";
                await Frames(3);
                var lines = TreasureHands.Describe(out var hc, out var local)!;
                foreach (string line in lines) Write("  " + line);
                if (local == null) return "no local hand";
                if (!TreasureHands.Watching) return "no replay holds the run";
                if (!TreasureHands.CursorShown) return "the cursor is hidden";
                // A mouse motion as the player's mouse makes it: the local hand must not take it.
                var before = TreasureHands.DesiredOf(local);
                var to = hc!.GetViewportRect().Size * 0.37f;
                Input.ParseInputEvent(new InputEventMouseMotion { Position = to, GlobalPosition = to });
                await Frames(3);
                var after = TreasureHands.DesiredOf(local);
                Write($"  mouse moved to {to}: local hand's target {before} -> {after}, cursor shown {TreasureHands.CursorShown}");
                if (after.DistanceTo(to) < 1f) return "the local hand follows the viewer's mouse";
                if (!TreasureHands.CursorShown) return "the cursor is hidden after a mouse motion";
                if (local.IsShown && lines.Any(l => l.Contains("(local)") && l.Contains("state 0"))) return "the local hand is shown while the players pick";
                return null;
            }
            case "chest": // chest:N or chest:closed: the treasure room as the replay waits: open, its relics on offer, N of the round's picks made; chest alone: N as the tape has it, nothing to check when the wait is not at a relic pick (0.34.3)
            {
                int expected;
                if (arg is "closed" or "") expected = TreasureAwards.PicksBeforeWait() ?? -1;
                else expected = int.Parse(arg, CultureInfo.InvariantCulture);
                if (arg == "" && expected < 0) return null;
                string facts = TreasureAwards.Describe(out bool open, out int picks);
                Write("  " + facts);
                if (arg == "closed") return open ? "the chest is open" : null;
                if (!open) return "the chest's relics are not on offer";
                if (TreasureAwards.InProgress) return "the last round's awards are still running";
                return picks == expected ? null : $"{picks} pick(s) made, expected {expected}";
            }
            case "handsgone": // after a co-op chest's last award (0.32.2): the relic screen gone, every hand off the screen
            {
                List<string>? all = null;
                int onScreen = 0;
                bool gone = await WaitAsync(() => (all = TreasureHands.DescribeAll(out onScreen)) == null || onScreen == 0, 5);
                foreach (string line in all ?? new List<string> { "no hand collection" }) Write("  " + line);
                return gone ? null : $"{onScreen} hand(s) still on the screen";
            }
            case "kbmode": // the game's keyboard-only mode, as a directional key sets it in a window (headless has no window focus)
            {
                var cm = MegaCrit.Sts2.Core.Nodes.CommonUi.NControllerManager.Instance;
                if (cm == null) return "no controller manager";
                HarmonyLib.AccessTools.PropertySetter(cm.GetType(), "InputType")?.Invoke(cm, new object[] { MegaCrit.Sts2.Core.ControllerInput.InputType.KeyboardOnlyMode });
                await Frames(2);
                return cm.IsUsingDirectionalNavigation ? null : "keyboard-only mode not set";
            }
            case "padmode": // a controller is the input, as its first button sets it in a window (0.35.6)
            {
                var cm = MegaCrit.Sts2.Core.Nodes.CommonUi.NControllerManager.Instance;
                if (cm == null) return "no controller manager";
                HarmonyLib.AccessTools.PropertySetter(cm.GetType(), "InputType")?.Invoke(cm, new object[] { MegaCrit.Sts2.Core.ControllerInput.InputType.Controller });
                await Frames(2);
                return cm.IsUsingDirectionalNavigation ? null : "controller mode not set";
            }
            case "pad": // pad:BUTTON[:SECONDS]: a controller's button pressed, held so long and let go (Godot's JoyButton: RightStick), through the game's input
            {
                var pad = arg.Split(':');
                if (!Enum.TryParse<JoyButton>(pad[0], out var padButton)) return $"no controller button '{arg}'";
                Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = padButton, Pressed = true });
                await Frames(3);
                if (pad.Length > 1) await WaitAsync(() => false, double.Parse(pad[1], CultureInfo.InvariantCulture));
                Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = padButton, Pressed = false });
                await Frames(3);
                return null;
            }
            case "along": // along:ACTION:NAME: the action (nav:ui_right) until NAME has the focus, 40 times at most; the way is written
            {
                string action = arg[..arg.IndexOf(':')], name = arg[(arg.IndexOf(':') + 1)..];
                var way = new List<string>();
                for (int i = 0; i < 40; i++)
                {
                    await PushAsync(action);
                    var owner = ((SceneTree)Engine.GetMainLoop()).Root.GuiGetFocusOwner();
                    way.Add(owner?.Name.ToString() ?? "nothing");
                    if (owner?.Name == name) break;
                }
                Write("  " + string.Join(" > ", way));
                return way[^1] == name ? null : $"{name} not reached";
            }
            case "mousemode": // the mouse is the input again, as a nudge of it in a window (0.34.2)
                MegaCrit.Sts2.Core.Nodes.CommonUi.NControllerManager.Instance?.ForceMouseMode();
                await Frames(2);
                return null;
            case "overlayfocus": // the overlay holds the focus (after key:F8 in keyboard mode); the owner is written
            {
                var owner = ((SceneTree)Engine.GetMainLoop()).Root.GuiGetFocusOwner();
                Write($"  focus: {(owner == null ? "none" : owner.Name + " (" + owner.GetType().Name + ")")}");
                return ReplayOverlay.HasFocus() ? null : "the overlay does not have the focus";
            }
            case "gamefocus": // the focus is on a control of the game's (after a game key, F8 hiding the overlay, Take over), not the overlay's
            {
                var owner = ((SceneTree)Engine.GetMainLoop()).Root.GuiGetFocusOwner();
                Write($"  focus: {(owner == null ? "none" : owner.Name + " (" + owner.GetType().Name + ")")}");
                return ReplayOverlay.HasFocus() ? "the overlay has the focus" : owner == null ? "nothing has the focus" : null;
            }
            case "barfocus": // the focus is on a control of the game's top bar (a potion), not the charm nor a screen's (0.35.6)
            {
                var owner = ((SceneTree)Engine.GetMainLoop()).Root.GuiGetFocusOwner();
                Write($"  focus: {(owner == null ? "none" : owner.Name + " (" + owner.GetType().Name + ")")}; window in front {MegaCrit.Sts2.Core.Nodes.NGame.IsGameFocusedWindow()}, input {MegaCrit.Sts2.Core.Nodes.CommonUi.NControllerManager.Instance?.InputType}");
                return owner != null && owner != ReplayOverlay.Charm && MegaCrit.Sts2.Core.Nodes.NRun.Instance?.GlobalUi?.TopBar?.IsAncestorOf(owner) == true ? null : "the focus is not in the top bar";
            }
            case "focuswatch": // focuswatch[:off]: from here on an action fails when the focus leaves the overlay during it,
                               // even for a moment (the viewport's own signal), or is gone at its end
            {
                var root = ((SceneTree)Engine.GetMainLoop()).Root;
                if (_focusWatched) root.GuiFocusChanged -= OnFocusChanged;
                _focusLeaks.Clear();
                _focusWatched = arg != "off";
                if (_focusWatched) root.GuiFocusChanged += OnFocusChanged;
                return null;
            }
            case "shines": // shines[:off]: from here on the pass that takes frozen card shines off runs at every frame (in play it
                           // runs when a fast-forward ends and 1.5 s later): it must never take one the game waits for (0.53.2)
            {
                var tree = (SceneTree)Engine.GetMainLoop();
                tree.ProcessFrame -= LeftoverCardVfx.Sweep;
                if (arg != "off") tree.ProcessFrame += LeftoverCardVfx.Sweep;
                return null;
            }
            case "prevturn": return await PressAndSettle("CairnPrevTurn");
            case "nextturn": return await PressAndSettle("CairnNextTurn");
            case "skip": return await PressAndSettle("CairnSkip");
            case "takeover": // the overlay's Take over: armed, the replay paused (docs/TAKE-OVER.md)
            case "resume":   // the same button again (Resume replay): called off
            {
                if (ReplaySession.Current is not { } ts) return "no replay";
                if (Find<Button>("CairnTakeOver") is not { } tb) return "no Take over button";
                if (tb.Disabled || !tb.Visible) return $"Take over is {(tb.Disabled ? "disabled" : "hidden")}: {ts.CannotTakeOver}";
                Press(tb);
                await Frames(3);
                return ts.TakeOverPending == (verb == "takeover") ? null : $"Take over is {(ts.TakeOverPending ? "still armed" : "not armed")}";
            }
            case "handoff": // handoff:MOVE (card, endturn, cardpick, map): the player's first move after Take over, or at the tape's end (0.36.0), hands the run over and goes through
            {
                if (ReplaySession.Current is not { } hs) return "no replay";
                int before = hs.RefusedCount;
                await WaitAsync(() => hs.Controller?.EndJustReached != true, 2); // no player moves that soon after the end
                // As a player would: the move again while the game finishes the replay's last move (Take over stays armed).
                for (int tries = 0; tries < 60 && !hs.TakenOver && (hs.TakeOverPending || hs.Controller?.AtEnd == true) && (hs.RefusedCount == before || hs.Notice == ReplayController.StillFinishingNote); tries++)
                {
                    before = hs.RefusedCount;
                    // At the tape's end the hand may still be dealt (the enemies' turn the tape stopped in going on).
                    if (TryMove(arg) is { } why && (hs.Controller?.AtEnd != true || hs.Controller.EndSettled)) return why;
                    await WaitAsync(() => hs.TakenOver, 0.5);
                }
                if (!hs.TakenOver) return $"'{arg}' did not hand the run over{(hs.RefusedCount > before ? " (refused)" : "")}: {hs.Notice}";
                await Frames(10);
                return ReplayOverlay.Visible ? "the overlay is still up after the hand-off" : null;
            }
            case "potionslots": // the top bar draws as many potion slots as the player has (0.38.0)
            {
                int drawn = RewardScreen.PotionSlotsDrawn(), have = ReplayController.Me?.MaxPotionCount ?? -1;
                Write($"  potion slots: {drawn} drawn, {have} the player's");
                return drawn == have ? null : $"{drawn} potion slots drawn, the player has {have}";
            }
            case "blitztour": // blitztour[:TYPE+TYPE][:SHOPS]: a taken-over Blitz run buys those items and closes the others' choices (0.38.0)
                return await BlitzTourAsync(arg);
            case "openings": // a taken-over run opens, closes and takes a removal reward, a card reward, a Smith and a shop's removal (0.40.0)
                return await OpeningsAsync();
            case "pause": // the game's pause menu opened (as Escape or the top bar's pause button): its buttons written
            {
                // pause:stop or pause:giveup (0.36.0): that button and no other way out must be there, then the menu is closed.
                if (await OpenPauseMenuAsync() is not { } menuButtons) return "no pause menu";
                if (arg == "") return null;
                bool Shown(string name) => menuButtons.GetNodeOrNull<Control>(name) is { Visible: true };
                bool stopWanted = arg == "stop";
                string? wrongMenu = Shown(PauseMenuStop.NodeName) != stopWanted ? $"Stop is {(stopWanted ? "not " : "")}in the pause menu"
                    : Shown("GiveUp") == stopWanted ? $"Give Up is {(stopWanted ? "" : "not ")}in the pause menu"
                    : Shown("SaveAndQuit") ? "Save and Quit is in the pause menu" : null;
                menuButtons.GetNode<MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl>("Resume").ForceClick();
                await WaitAsync(() => FindAny<MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu.NPauseMenu>() == null, 10);
                return wrongMenu ?? (FindAny<MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu.NPauseMenu>() != null ? "the pause menu did not close" : null);
            }
            case "giveup": // a taken-over run ended through the pause menu's Give Up, as the player would (0.31.0)
            {
                // The menu must offer Give Up only (no Save and Quit, no Stop); its confirmation's Yes; the game over
                // screen's Continue and Main Menu, as the game's AutoSlay clicks them; back at the main menu.
                if (ReplaySession.Current is not { TakenOver: true }) return "no taken-over run";
                if (await OpenPauseMenuAsync() is not { } pm) return "no pause menu";
                if (pm.GetNodeOrNull<MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl>("GiveUp") is not { Visible: true } giveUp) return "no Give Up in the pause menu";
                if (pm.GetNodeOrNull<Control>("SaveAndQuit") is { Visible: true }) return "Save and Quit is in the pause menu";
                if (pm.GetNodeOrNull<Control>(PauseMenuStop.NodeName) is { Visible: true }) return "Stop is in the pause menu";
                giveUp.ForceClick();
                await WaitAsync(() => FindAny<MegaCrit.Sts2.Core.Nodes.CommonUi.NAbandonRunConfirmPopup>() != null, 10);
                if (FindAny<MegaCrit.Sts2.Core.Nodes.CommonUi.NAbandonRunConfirmPopup>() is not { } popup) return "no Give Up confirmation";
                await Frames(3);
                popup.GetNode<MegaCrit.Sts2.Core.Nodes.CommonUi.NVerticalPopup>("VerticalPopup").YesButton.ForceClick();
                await WaitAsync(() => FindAny<MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen.NGameOverScreen>() != null, 60);
                if (FindAny<MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen.NGameOverScreen>() is not { } over) return "no game over screen after Give Up";
                Write("  game over screen up");
                if (await GameOverAsync("abandon") is { } quoteWrong) return quoteWrong; // its quote the game's own (0.31.1)
                // Out through the game over screen to the main menu, not Run History: the run was the player's (0.31.3).
                return await LeaveGameOverAsync(over, toHistory: false);
            }
            case "endscreen": // endscreen:history|menu: the game over screen left through Continue and its last button (0.31.3)
            {
                if (FindAny<MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen.NGameOverScreen>() is not { } end) return "no game over screen";
                return await LeaveGameOverAsync(end, toHistory: arg == "history");
            }
            case "gameover": // gameover[:abandon|combat|event|win]: the game-over screen up, its quote the game's own (0.31.1)
                return await GameOverAsync(arg);
            case "rug": // rug[:close]: the merchant's table opened as a click on the merchant does (the player looking at the
                        // stock while the replay waits), or closed; then its slots in the game's log (0.33.3)
            {
                if (MegaCrit.Sts2.Core.Nodes.Rooms.NMerchantRoom.Instance is not { } shop || !GodotObject.IsInstanceValid(shop)) return "not in a merchant room";
                ModEntry.Log($"ui rug: the hand at {(shop.Inventory.MerchantHand.GetParent() as Node2D)?.GlobalPosition}; the table's tokens " + string.Join(", ", Enumerable.Range(1, 6)
                    .Select(i => shop.MerchantButton.GetNodeOrNull<Sprite2D>($"%Token{i}")).Where(t => t != null)
                    .Select(t => $"{t!.Name} visible {t.Visible} modulate {t.Modulate} self {t.SelfModulate}")));
                if (arg == "close") { if (shop.Inventory.IsOpen) HarmonyLib.AccessTools.Method(typeof(MegaCrit.Sts2.Core.Nodes.Screens.Shops.NMerchantInventory), "Close")?.Invoke(shop.Inventory, null); }
                else shop.OpenInventory();
                await Frames(30);
                var slots = UiDriver.FindAll<MegaCrit.Sts2.Core.Nodes.Screens.Shops.NMerchantSlot>(shop.Inventory).Where(s => s.Entry != null).ToList();
                ModEntry.Log($"ui rug: open {shop.Inventory.IsOpen}; proceed enabled {shop.ProceedButton.IsEnabled}; {slots.Count} slot(s): "
                    + string.Join(", ", slots.Select(s => $"{s.Entry!.GetType().Name} stocked {s.Entry.IsStocked} visible {s.IsVisibleInTree()} modulate {s.Modulate}")));
                if (arg != "close" && shop.Inventory.IsOpen && slots.Count > 0 && slots.All(s => !s.IsVisibleInTree()))
                    return "the merchant's table shows no slot";
                // A Blitz item still on offer is drawn as one: its icon shown, not greyed (0.33.3: a Back inside the
                // merchant drew the table as after the last purchase).
                var wrong = BlitzShop.Slots(shop.Inventory)
                    .Where(s => s.Entry is { IsStocked: true } && (s.GetNodeOrNull<CanvasItem>("%Icon") is { Visible: false } || s.Modulate != Colors.White))
                    .Select(s => s.Entry!.GetType().Name).ToList();
                return wrong.Count > 0 ? $"on offer but drawn as used or left: {string.Join(", ", wrong)}" : null;
            }
            case "details": Press(Find<Button>("CairnDetails")); return null;
            case "attention": // the Attention section's header (0.28.0): open or close it
                if (Find<Button>("CairnAttention") is not { Visible: true } att) return "no Attention toggle (the tape has no attention records)";
                Press(att);
                return null;
            case "quit":
            {
                // The replay left as the player leaves it (0.31.0: the overlay has no Stop): the pause menu's Stop, which
                // stands in for Give Up and Save and Quit.
                if (ReplaySession.Current is not { TakenOver: false }) return "no replay to quit";
                if (await OpenPauseMenuAsync() is not { } pm) return "no pause menu";
                if (pm.GetNodeOrNull<MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl>(PauseMenuStop.NodeName) is not { Visible: true } stop) return "no Stop in the pause menu";
                if (pm.GetNodeOrNull<Control>("GiveUp") is { Visible: true } || pm.GetNodeOrNull<Control>("SaveAndQuit") is { Visible: true })
                    return "Give Up or Save and Quit is in the pause menu during a replay";
                stop.ForceClick();
            }
                await WaitAsync(() => ReplaySession.Current == null && MainMenuHook.Menu is { } mm && GodotObject.IsInstanceValid(mm), 60);
                if (ReplaySession.Current != null) return "the replay did not end";
                await Frames(2);
                await WaitAsync(() => !RunHistoryTapes.Returning, 20); // back to the run in Run History
                if (RunHistoryTapes.Returning) return "the way back to Run History did not finish";
                // Back on the run's page: it must be whole (0.30.1: the page before's dying icon was picked, its deck
                // drawn on this run's page and every later page out of date). Frames first, so a dying icon is gone.
                await Frames(2);
                return RunHistoryTapes.Screen != null && RunHistoryTapes.PageProblem() is { } back ? "back in Run History: " + back : null;
            case "page": // Run History's page whole: its selected player icon live and of the shown run, not out of date
                return RunHistoryTapes.PageProblem();
            case "names": // names:A/B/C: player display names (+ for a space), in a replay (game labels and overlay seat tooltips) or on Run History's page (0.44.1)
            {
                var expected = arg.Split('/').Select(s => s.Replace('+', ' ')).ToList();
                if (ReplayController.Active != null && MegaCrit.Sts2.Core.Runs.RunManager.Instance.DebugOnlyGetState() is { } st)
                {
                    var got = st.Players.Select(p => MegaCrit.Sts2.Core.Platform.PlatformUtil.GetPlayerNameRaw(MegaCrit.Sts2.Core.Platform.PlatformType.None, p.NetId)).ToList();
                    if (!got.SequenceEqual(expected))
                        return $"replay game names: expected [{string.Join(", ", expected)}], got [{string.Join(", ", got)}]";
                    for (int i = 0; i < expected.Count; i++)
                    {
                        var btn = Find<Button>($"CairnSeat{i + 1}");
                        if (btn == null) return $"overlay seat {i + 1} button not found";
                        string tip = btn.TooltipText ?? "";
                        if (!tip.Contains(expected[i], StringComparison.Ordinal))
                            return $"overlay seat {i + 1} tooltip \"{tip}\" does not contain \"{expected[i]}\"";
                    }
                    ModEntry.Log($"UiCheck: names: replay game and overlay matched {expected.Count} seat(s)");
                    return null;
                }
                if (RunHistoryTapes.Screen != null)
                {
                    var got = RunHistoryTapes.ShownPlayerNames();
                    if (!got.SequenceEqual(expected))
                        return $"Run History names: expected [{string.Join(", ", expected)}], got [{string.Join(", ", got)}]";
                    var tips = RunHistoryTapes.ShownIconTipTexts();
                    if (tips.Count == expected.Count)
                        for (int i = 0; i < expected.Count; i++)
                            if (tips[i] is { Length: > 0 } tip && !tip.Contains(expected[i], StringComparison.Ordinal))
                                return $"Run History icon {i + 1} hover tip \"{tip}\" does not contain \"{expected[i]}\"";
                    ModEntry.Log($"UiCheck: names: Run History page matched {expected.Count} seat(s)");
                    return null;
                }
                return "names: neither in a replay nor on Run History";
            }
            case "entry": // entry:next|prev: the older or newer page, as the screen's arrows; then the page must be whole
            {
                if (RunHistoryTapes.StepEntry(arg == "prev" ? -1 : 1) is { } moved) return moved;
                await Frames(2);
                return RunHistoryTapes.PageProblem();
            }
            case "play":
            {
                double seconds = double.Parse(arg, CultureInfo.InvariantCulture);
                Press(Find<Button>("CairnPlay"));
                await WaitAsync(() => false, seconds);
                Press(Find<Button>("CairnPlay"));
                return await SettledAsync();
            }
            case "tempo":
            {
                // The recorded-tempo button beside the speed slider (docs/DECISION-TIMING.md).
                if (Find<Button>("CairnTempo") is not { } tempo) return "no tempo button";
                if (tempo.Disabled) return "the tempo button is disabled";
                Press(tempo);
                await Frames(2);
                return null;
            }
            case "timer":
            {
                // The game's run timer as the top bar reads it, and the recorded time it should show (spec 5.13):
                // written to the check file; with an argument, the seconds it must read (+-1).
                // timer:recorded must read the recorded time at the last performed record, timer:N N seconds.
                long shown = MegaCrit.Sts2.Core.Runs.RunManager.Instance.RunTime;
                var s = ReplaySession.Current;
                long? recordedMs = s?.Controller is { } rc ? RunTimer.RecordedMsAt(s.Tape, Math.Max(rc.LastPerformedRecordIndex, (rc.Script.StartRecord ?? 0) - 1)) : null;
                Write($"timer: shows {shown} s ({RunTimer.Format(shown)}); recorded {(recordedMs is long m ? $"{m} ms at #{s!.Controller!.LastPerformedRecordIndex}" : "-")}; timed tape {s?.HasTiming}; recorded time from {(s != null ? RunTimer.SourceOf(s.Tape) : "-")}");
                long? want = arg == "recorded" ? recordedMs / 1000
                    : long.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out long n) ? n : null;
                if (want is long w && Math.Abs(shown - w) > 1) return $"the timer shows {shown} s, expected {w}";
                return null;
            }
            case "speed":
            {
                if (Find<HSlider>("CairnSpeed") is not { } slider) return "no speed slider (it is in the details)";
                slider.Value = Core.SpeedScale.ToSlider(double.Parse(arg, CultureInfo.InvariantCulture));
                return null;
            }
            case "floor":
            {
                var (ff, fp) = FloorAndPoint(arg);
                if (ReplayOverlay.Strip?.Buttons.FirstOrDefault(b => b.Name == $"CairnFloor{ff}") is not { } g) return $"no floor {ff} in the overlay's strip";
                Press(g);
                await Frames(2);
                if (ReplayOverlay.Strip.Choosing != null && await PickPoint(fp) is { } bad) return bad;
                await Frames(3);
                return await SettledAsync();
            }
            case "nav":
                await PushAsync(arg);
                return null;
            case "press":
                await PushAsync("ui_select");
                await Frames(2);
                return ReplaySession.Current != null ? await SettledAsync() : null;
            case "focus":
            {
                if (Find<Control>(arg) is not { } c) return $"no control {arg}";
                c.GrabFocus();
                return null;
            }
            case "pagetext": // pagetext:TEXT (+ for a space): a label on Run History's page shows TEXT (its quote, its HP; 0.31.3)
            {
                if (RunHistoryTapes.Screen is not { } hs) return "Run History is not open";
                string want = arg.Replace('+', ' ');
                var texts = All(hs).Select(n => n switch { Label l when l.IsVisibleInTree() => l.Text, RichTextLabel r when r.IsVisibleInTree() => r.Text, _ => null })
                    .Where(x => !string.IsNullOrEmpty(x)).ToList();
                if (texts.Any(x => x!.Contains(want, StringComparison.Ordinal))) return null;
                Write("  page texts: " + string.Join(" | ", texts.Select(x => x!.Replace('\n', ' '))));
                return $"no '{want}' on the page";
            }
            case "expect":
                arg = arg.Replace('+', ' ');
                return State().Contains(arg, StringComparison.Ordinal) ? null : $"expected '{arg}'";
            case "stuck":
            {
                if (ReplaySession.Current is not { } rs) return "no replay";
                rs.TestStuck = true;
                ReplayOverlay.Press(ReplayCommand.Step);
                await WaitAsync(() => rs.CanSkip, 60);
                return rs.CanSkip ? null : "the replay did not stop as stuck";
            }
            case "wait":
                await WaitAsync(() => false, double.Parse(arg, CultureInfo.InvariantCulture));
                return null;
            case "key": // a key press through the game's input, as a keyboard's (F2 hides and shows the panel)
            {
                if (!Enum.TryParse<Key>(arg, out var key)) return $"no key '{arg}'";
                Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
                await Frames(1);
                Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
                await Frames(2);
                return null;
            }
            case "shortcut": return await ShortcutAsync(arg); // shortcut:INPUT:taken|passed (0.54.0, UiCheckShortcuts.cs)
            case "inputorder": return InputOrder(); // what gets an input before the shortcuts do
            case "pausepress": return await PausePressAsync(arg); // pausepress:NAME: that button of the pause menu
            case "charm": // the tape charm in the game's top bar
                // A left click as the mouse makes it, through the charm's own gui_input (it is no Button).
                if (Find<Control>(TapeCharm.NodeName) is not { } charm) return "no charm in the top bar";
                charm.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = charm.Size / 2 });
                await Frames(2);
                return null;
            case "picture": // a picture of the window (with -Windowed; headless draws nothing) in checks/ui-picture-TIME.png
            {
                if (DisplayServer.GetName() == "headless") return null;
                await Frames(2);
                var image = ((SceneTree)Engine.GetMainLoop()).Root.GetTexture()?.GetImage();
                if (image == null) return "no picture of the window";
                string file = $"checks/ui-picture-{DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture)}.png";
                PlaybackStorage.Files.Write(file, image.SavePngToBuffer());
                ModEntry.Log($"ui picture: {WorkDir.Where(file)}");
                return null;
            }
            case "rows": // rows:keep notes where the panel's rows are; rows:same fails when one of them moved since, or the
                         // focused control's line is above another row than the details (0.35.2); both, and rows:inside alone, fail
                         // when a row is outside the panel's frame (0.35.4)
            {
                await Frames(3);
                var rows = ReplayOverlay.RowPlaces();
                Write("  rows: " + string.Join(", ", rows.Select(r => $"{r.Row} {r.Top:0.#}+{r.Height:0.#}")) + $"; frame {ReplayOverlay.PanelHeight:0.#}");
                // Every row inside the panel's frame (0.35.4): the focused control's line was drawn under it.
                if (ReplayOverlay.PanelHeight is float frame && rows.Where(r => r.Top + r.Height > frame + 0.5f).Select(r => r.Row).ToList() is { Count: > 0 } outside)
                    return $"outside the panel (room to {frame:0.#}): {string.Join(", ", outside)}";
                if (arg == "keep") { _rows = rows; return null; }
                if (arg == "inside") return null;
                int hint = rows.FindIndex(r => r.Row == "hint");
                var wrong = hint < 0 ? new List<string>() : rows.Skip(hint + 1).Where(r => r.Row is not ("details" or "speed")).Select(r => r.Row + " is under the focused control's line").ToList();
                foreach (var (row, top, _) in _rows.Where(r => r.Row is not "hint"))
                    if (rows.FindIndex(r => r.Row == row) is var i && (i < 0 || Math.Abs(rows[i].Top - top) > 0.5f)) wrong.Add(i < 0 ? $"{row} went away" : $"{row} moved from {top:0.#} to {rows[i].Top:0.#}");
                wrong.AddRange(rows.Where(r => r.Row is not "hint" && _rows.All(o => o.Row != r.Row)).Select(r => $"{r.Row} came up"));
                return wrong.Count > 0 ? string.Join("; ", wrong) : null;
            }
            case "layout": // where the charm sits: its parents up to the window and its neighbours, in the game's log
            {
                if (Find<Control>(TapeCharm.NodeName) is not { } tape) return "no charm in the top bar";
                CharmCapture.LogLayout(tape, "ui check");
                ModEntry.Log("ui layout: " + ReplayOverlay.KeyHintFacts());
                // The charm's key chiclet shows whenever a top-bar button's does (0.33.1), at its scale and the charm's lower left (0.33.5).
                return ReplayOverlay.KeyHintProblem();
            }
            case "select": // a floor's glyph clicked, the chooser left open: Run History's while it shows, else the overlay's strip
            {
                if (RunHistoryTapes.Screen != null && ReplaySession.Current == null)
                {
                    if (RunHistoryTapes.GlyphOf(int.Parse(arg, CultureInfo.InvariantCulture)) is not { } hg) return $"no floor {arg} in Run History";
                    hg.EmitSignal(MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl.SignalName.Released, hg);
                    await Frames(3);
                    return RunHistoryTapes.ChooserOpen || ReplaySession.Current != null ? null : "no chooser opened";
                }
                if (ReplayOverlay.Strip?.Buttons.FirstOrDefault(b => b.Name == $"CairnFloor{arg}") is not { } sel) return $"no floor {arg} in the strip";
                Press(sel);
                await Frames(2);
                return null;
            }
            case "glyph": // Run History's floor glyph focused, as a controller's or the arrows' focus lands on it (then nav:ui_select)
            {
                if (RunHistoryTapes.GlyphOf(int.Parse(arg, CultureInfo.InvariantCulture)) is not { } fg) return $"no floor {arg} in Run History";
                fg.GrabFocus();
                await Frames(2);
                return fg.HasFocus() ? null : "the glyph did not take the focus";
            }
            case "point": // a button of the open chooser under a strip: Room, Fight, Rewards
            {
                // In Run History a point starts the replay: then it waits for it as start: does.
                bool fromHistory = ReplaySession.Current == null;
                if (await PickPoint(arg) is { } bad) return bad;
                if (!fromHistory) return null;
                await Frames(3);
                return ReplaySession.Current == null ? "no replay started" : await SettledAsync();
            }
            case "floors":
                Press(Find<Button>("CairnFloors"));
                return null;
            case "try":   // a move of the player's own, which the input guard must refuse
            case "tryok": // one it must let through (stuck, at the end)
            {
                if (ReplaySession.Current is not { } rs) return "no replay";
                int before = rs.RefusedCount;
                if (TryMove(arg) is { } why) return why;
                await Frames(2);
                bool refused = rs.RefusedCount > before;
                return verb == "try" ? (refused ? null : $"'{arg}' was not refused") : (refused ? $"'{arg}' was refused" : null);
            }
            default:
                return $"unknown action '{verb}'";
        }
    }

    /// <summary>The hand's card holders and their card nodes as the screen has them, and card nodes outside the hand.</summary>
    private static IEnumerable<string> HandFacts()
    {
        var hand = MegaCrit.Sts2.Core.Nodes.Combat.NPlayerHand.Instance;
        if (hand == null || !GodotObject.IsInstanceValid(hand)) { yield return "no hand"; yield break; }
        var flashField = typeof(MegaCrit.Sts2.Core.Nodes.Cards.Holders.NHandCardHolder).GetField("_flash", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        var model = ReplayController.Me?.PlayerCombatState?.Hand.Cards.Select(c => c.Id.ToString()).ToList() ?? new List<string>();
        yield return $"model hand ({model.Count}): {string.Join(", ", model)}";
        int i = 0;
        foreach (var h in hand.CardHolderContainer.GetChildren().OfType<MegaCrit.Sts2.Core.Nodes.Cards.Holders.NHandCardHolder>())
        {
            var c = h.CardNode;
            var flash = flashField?.GetValue(h) as Control;
            string Body(MegaCrit.Sts2.Core.Nodes.Cards.NCard n) => n.Body is { } b ? $"body visible {b.Visible} modulate {b.Modulate} scale {b.Scale}" : "no body";
            yield return $"holder {i++}: visible {h.Visible} in tree {h.IsVisibleInTree()} modulate {h.Modulate} scale {h.Scale} pos {h.Position} flash a {flash?.Modulate.A:0.00}"
                + (c == null ? " no card node" : $"; card {(c.Model?.Id.ToString() ?? "NO MODEL")} valid {GodotObject.IsInstanceValid(c)} parent {(c.GetParent() == h ? "holder" : c.GetParent()?.Name.ToString() ?? "none")} visible {c.Visible} modulate {c.Modulate} self {c.SelfModulate} scale {c.Scale} at {c.Position} visibility {c.Visibility}; {Body(c)}"
                   + $"; overlay [{Kids(c.OverlayContainer)}] vfx [{Kids(c.CardVfxContainer)}] holder kids [{Kids(h)}]");
        }
        static string Kids(Node? n) => n == null ? "-" : string.Join(", ", n.GetChildren().Select(k => k is CanvasItem ci ? $"{k.Name}:{k.GetType().Name} visible {ci.Visible} a {ci.Modulate.A:0.00}{Overlay(k)}" : $"{k.Name}:{k.GetType().Name}"));
        static string Overlay(Node k) => k.GetType().GetField("_overlay", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(k) is CanvasItem o ? $" overlay self a {o.SelfModulate.A:0.00}" : "";
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        foreach (var n in All(root).OfType<MegaCrit.Sts2.Core.Nodes.Cards.NCard>().Where(n => n.IsVisibleInTree() && n.GetParent() is not MegaCrit.Sts2.Core.Nodes.Cards.Holders.NHandCardHolder))
            yield return $"other card node {n.Model?.Id.ToString() ?? "NO MODEL"} under {n.GetParent()?.Name} pos {n.GlobalPosition} modulate {n.Modulate} scale {n.Scale}";
    }

    private static (string Floor, string Point) FloorAndPoint(string arg)
    {
        int colon = arg.IndexOf(':');
        return colon < 0 ? (arg, "Room") : (arg[..colon], arg[(colon + 1)..]);
    }

    /// <summary>The chooser under a strip is open: presses its button for <paramref name="point"/>.</summary>
    private static async Task<string?> PickPoint(string point)
    {
        // 0.20.3: with a fight's turn ticks, turn 1 is the fight's start (a combat room's Room, an event's Fight).
        var b = Find<Button>("CairnPoint" + point) ?? (point is "Fight" or "Room" ? Find<Button>("CairnPointTurn1") : null);
        if (b == null) return $"the chooser has no {point}";
        Press(b);
        await Frames(2);
        return null;
    }

    /// <summary>At a pick (its record): a Back and Steps to it again, then past it, a Back into it. The screen must be the
    /// same each time and no divergence more; the replay is left waiting at the pick.</summary>
    /// <param name="options">The opening right before the pick and the screen there, where a Back from it goes; null for a pick without.</param>
    private static async Task<string?> BackAndAgainAsync(int pick, string screen, (int Opener, string Screen)? options)
    {
        int Diverged() => ReplaySession.Current?.Controller?.Divergences.Count ?? -1;
        int At() => ReplaySession.Current?.Controller is { } c ? c.AtEnd ? int.MaxValue : c.PausedAt?.Record.Index ?? -1 : -1;
        bool AtOptions() => ReplaySession.Current?.Controller?.AtOptions == true;
        int before = Diverged();
        if (options is { } o)
        {
            if (await PressAndSettle("CairnBack") is { } shut) return shut;
            if (At() != o.Opener || !AtOptions()) return $"a Back from the pick #{pick} went to #{At()}, not to its opening #{o.Opener}";
            if (Screen() != o.Screen) return $"the options of #{pick} show {Screen()} after a Back, {o.Screen} before";
            if (await PressAndSettle("CairnStep") is { } reopen) return reopen;
            if (At() != pick || Screen() != screen) return $"the options of #{pick} and Step again show {Screen()} at #{At()}, {screen} before";
        }
        if (await PressAndSettle("CairnBack") is { } why) return why;
        int back = At();
        if (back == pick) return $"a Back from the pick #{pick} stayed there";
        string backScreen = Screen();
        for (int i = 0; i < 20 && At() != pick; i++) if (await PressAndSettle("CairnStep") is { } no) return no;
        if (At() != pick) return $"Steps after the Back from #{pick} (to #{back}) went to #{At()}";
        if (Screen() != screen) return $"pick #{pick} shows {Screen()} after a Back and Steps, {screen} before";
        if (await PressAndSettle("CairnStep") is { } past) return past;
        int next = At();
        string nextScreen = Screen();
        if (await PressAndSettle("CairnBack") is { } again) return again;
        int into = At();
        for (int i = 0; i < 20 && At() != pick; i++) if (await PressAndSettle("CairnStep") is { } no) return no;
        if (At() != pick) return $"Steps after the Back from #{next} (to #{into}) went to #{At()}";
        if (Screen() != screen) return $"pick #{pick} shows {Screen()} after a Back into it, {screen} before";
        Write($"    Back to #{back} ({backScreen}) and again; past it to #{next} ({nextScreen}), Back to #{into}");
        return before >= 0 && Diverged() > before ? $"{Diverged()} divergence(s) after the Backs at #{pick}, {before} before" : null;
    }

    private static async Task<string?> PressAndSettle(string name)
    {
        if (ReplayOverlay.NeverShown && name == "CairnStep") // no button to press (0.54.0): as its shortcut
        {
            if (!ReplayOverlay.Press(ReplayCommand.Step)) return "a step is not possible now";
            await Frames(3);
            return await SettledAsync();
        }
        if (Find<Button>(name) is not { } b) return $"no button {name}";
        if (b.Disabled || !b.Visible) return $"{name} is {(b.Disabled ? "disabled" : "hidden")}";
        Press(b);
        await Frames(3);
        return await SettledAsync();
    }

    /// <summary>The replay waits for the player again (at a decision, stuck or at the tape's end), nothing under way.</summary>
    private static async Task<string?> SettledAsync()
    {
        bool ok = await WaitAsync(() => ReplaySession.Current is { } s && s.Busy == null && StepBack.Target == null
            && (s.Controller is { } c && (c.PausedAt != null || c.AtEnd) || s.Controller == null && s.Notice != null), 120);
        return ok ? null : $"the replay did not wait again within 120 s (busy: {ReplaySession.Current?.Busy?.English ?? "-"}; replay: "
            + $"{ReplaySession.Current?.Controller?.Status ?? "none"}, waiting \"{ReplaySession.Current?.Controller?.Waiting ?? "-"}\"; "
            + $"Back target {StepBack.Target?.ToString() ?? "none"}; wait under way: {WaitWatch.Current}; game: {WaitWatch.GameState()})";
    }

    /// <summary>A button pressed as the mouse or a shortcut would: its own <c>pressed</c> signal.</summary>
    private static void Press(BaseButton? b)
    {
        if (b == null) throw new InvalidOperationException("no such button");
        b.EmitSignal(BaseButton.SignalName.Pressed);
    }

    /// <summary>An input action pushed into the viewport (pressed, a frame, released), as the game's controller and
    /// keyboard handling hands it on: the focused control gets it, or the viewport moves the focus.</summary>
    private static async Task PushAsync(string action)
    {
        var vp = ((SceneTree)Engine.GetMainLoop()).Root;
        vp.PushInput(new InputEventAction { Action = action, Pressed = true });
        await Frames(1);
        vp.PushInput(new InputEventAction { Action = action, Pressed = false });
        await Frames(2);
    }

    /// <summary>
    /// Makes a move as the player would, through the entry point the game's own input calls: <c>card</c> (the first card
    /// in hand), <c>endturn</c> (the End Turn button), <c>cardpick</c> (the first card on an open card reward's screen). Returns why it could not, or null.
    /// </summary>
    private static string? TryMove(string what)
    {
        switch (what)
        {
            case "card":
            {
                var card = ReplayController.Me?.PlayerCombatState?.Hand.Cards.FirstOrDefault();
                if (card == null) return "no card in hand";
                card.TryManualPlay(null);
                return null;
            }
            case "relicpick":
            {
                // The first relic a treasure room offers, as its holder's click picks it (the input guard's entry point).
                var sync = MegaCrit.Sts2.Core.Runs.RunManager.Instance.TreasureRoomRelicSynchronizer;
                if (sync.CurrentRelics == null || UiDriver.ShownTreasureRelics() == 0) return "no relic on offer";
                sync.PickRelicLocally(0);
                return null;
            }
            case "chestclick":
            {
                // A treasure room's closed chest, as the player's click (0.35.0: at its options stop).
                if (FindAny<MegaCrit.Sts2.Core.Nodes.Rooms.NTreasureRoom>() is not { } treasure) return "no treasure room";
                if ((treasure.GetNodeOrNull<MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl>("%Chest")
                     ?? treasure.GetNodeOrNull<MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl>("Chest")) is not { IsEnabled: true } chest) return "no closed chest";
                chest.ForceClick();
                return null;
            }
            case "reward":
            {
                // The last reward on a rewards screen, as the player's click (0.35.0: a card reward at its options stop).
                if (FindAny<MegaCrit.Sts2.Core.Nodes.Screens.NRewardsScreen>() is not { } rewards) return "no rewards screen";
                if (All(rewards).OfType<MegaCrit.Sts2.Core.Nodes.Rewards.NRewardButton>().LastOrDefault(b => b.IsEnabled) is not { } last) return "no reward to take";
                last.ForceClick();
                return null;
            }
            case "cardpick":
            {
                // The first card on an open card reward's screen, as the player's click: its holder's Pressed signal,
                // which the screen's SelectCard answers (the input guard's entry point).
                if (MegaCrit.Sts2.Core.Nodes.Screens.Overlays.NOverlayStack.Instance?.Peek() is not MegaCrit.Sts2.Core.Nodes.Screens.CardSelection.NCardRewardSelectionScreen screen)
                    return "no card reward screen on top";
                if (All(screen).OfType<MegaCrit.Sts2.Core.Nodes.Cards.Holders.NCardHolder>().FirstOrDefault() is not { } holder)
                    return "no card on the card reward screen";
                holder.EmitSignal(MegaCrit.Sts2.Core.Nodes.Cards.Holders.NCardHolder.SignalName.Pressed, holder);
                return null;
            }
            case "deckpick":
            {
                // The first card of a card selection on screen, as the player's click (the input guard's entry points): the
                // hand in its selection mode (0.34.0: its holder's Pressed signal), the choice of up to three cards (the
                // same), or a grid (a transform, a pile: the grid's HolderPressed, which the screen's OnCardClicked answers).
                if (DeckSelectView.HandShown)
                {
                    var held = MegaCrit.Sts2.Core.Nodes.Combat.NPlayerHand.Instance?.ActiveHolders.FirstOrDefault();
                    if (held == null) return "no card to choose in the hand";
                    held.EmitSignal(MegaCrit.Sts2.Core.Nodes.Cards.Holders.NCardHolder.SignalName.Pressed, held);
                    return null;
                }
                if (MegaCrit.Sts2.Core.Nodes.Screens.Overlays.NOverlayStack.Instance?.Peek() is MegaCrit.Sts2.Core.Nodes.Screens.CardSelection.NChooseACardSelectionScreen choose)
                {
                    if (All(choose).OfType<MegaCrit.Sts2.Core.Nodes.Cards.Holders.NCardHolder>().FirstOrDefault() is not { } offered) return "no card on the choice screen";
                    offered.EmitSignal(MegaCrit.Sts2.Core.Nodes.Cards.Holders.NCardHolder.SignalName.Pressed, offered);
                    return null;
                }
                if (MegaCrit.Sts2.Core.Nodes.Screens.Overlays.NOverlayStack.Instance?.Peek() is not MegaCrit.Sts2.Core.Nodes.Screens.CardSelection.NCardGridSelectionScreen screen)
                    return "no card selection screen on top";
                if (All(screen).OfType<MegaCrit.Sts2.Core.Nodes.Cards.NCardGrid>().FirstOrDefault() is not { } grid
                    || All(grid).OfType<MegaCrit.Sts2.Core.Nodes.Cards.Holders.NCardHolder>().FirstOrDefault() is not { } holder)
                    return "no card on the card selection screen";
                grid.EmitSignal(MegaCrit.Sts2.Core.Nodes.Cards.NCardGrid.SignalName.HolderPressed, holder);
                return null;
            }
            case "rest":
            {
                // The first rest site option that can be chosen, as the player's click (0.34.0: Take over at a Smith's pick).
                if (FindAny<MegaCrit.Sts2.Core.Nodes.RestSite.NRestSiteButton>() is not { } option) return "no rest site option";
                var usable = All(((SceneTree)Engine.GetMainLoop()).Root).OfType<MegaCrit.Sts2.Core.Nodes.RestSite.NRestSiteButton>()
                    .FirstOrDefault(b => b.IsEnabled && b.Option.OptionId == "SMITH") ?? option;
                usable.ForceClick();
                return null;
            }
            case "map":
            {
                // The first room the map lets the player choose (opened if need be), as its click votes for it (0.36.0: at the tape's end).
                if (MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapScreen.Instance is not { } map) return "no map";
                if (!map.IsOpen) map.Open();
                var next = MegaCrit.Sts2.Core.Runs.RunManager.Instance.DebugOnlyGetState()?.CurrentMapPoint?.Children;
                if (next == null || All(map).OfType<MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapPoint>().FirstOrDefault(p => next.Contains(p.Point)) is not { } point) return "no room to choose on the map";
                map.OnMapPointSelectedLocally(point);
                return null;
            }
            case "event":
            {
                // The first option of the event on screen, as the player's click (0.36.0).
                if (All(((SceneTree)Engine.GetMainLoop()).Root).OfType<MegaCrit.Sts2.Core.Nodes.Events.NEventOptionButton>().FirstOrDefault(b => b.IsVisibleInTree() && b.IsEnabled) is not { } first) return "no event option";
                first.ForceClick();
                return null;
            }
            case "endturn":
            {
                var root = ((SceneTree)Engine.GetMainLoop()).Root;
                if (All(root).OfType<MegaCrit.Sts2.Core.Nodes.Combat.NEndTurnButton>().FirstOrDefault() is not { } button)
                    return "no End Turn button";
                button.CallReleaseLogic();
                return null;
            }
            default:
                return $"unknown move '{what}'";
        }
    }

    /// <summary>
    /// The game's pause menu, opened as the top bar's pause button opens it (Escape does the same) unless it is up; a few
    /// frames for <see cref="PauseMenuStop"/> to follow; its shown buttons written to the check file. Returns its button
    /// container, or null.
    /// </summary>
    private static async Task<Control?> OpenPauseMenuAsync()
    {
        static Control? Buttons() => FindAny<MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu.NPauseMenu>()?.GetNodeOrNull<Control>("%ButtonContainer");
        if (Buttons() == null)
        {
            if (FindAny<MegaCrit.Sts2.Core.Nodes.TopBar.NTopBarPauseButton>() is not { } pause) return null;
            pause.ForceClick();
            await WaitAsync(() => Buttons() != null, 10);
        }
        await Frames(5);
        if (Buttons() is not { } buttons) return null;
        Write("  pause menu: " + string.Join(", ", buttons.GetChildren().OfType<Control>().Where(c => c.Visible).Select(c => c.Name.ToString())));
        return buttons;
    }

    /// <summary>The first node of that type shown in the tree.</summary>
    private static T? FindAny<T>() where T : Node
        => All(((SceneTree)Engine.GetMainLoop()).Root).OfType<T>().FirstOrDefault(n => n is not CanvasItem c || c.IsVisibleInTree());

    /// <summary>
    /// Waits (60 s at most) for the game-over screen and checks the entry it shows (<see cref="GameOverHistory"/>): the
    /// run's own (the expected end when given), and its quote not the game's debug fallback. The quote is written.
    /// </summary>
    private static async Task<string?> LeaveGameOverAsync(MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen.NGameOverScreen over, bool toHistory)
    {
        // Continue and the last button, as the game's AutoSlay clicks them. That button says Run History after a replay
        // (it leads back there) and the game's Main Menu after a taken-over run (0.31.3).
        var cont = All(over).OfType<MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen.NGameOverContinueButton>().FirstOrDefault();
        if (cont == null) return "no Continue on the game over screen";
        await WaitAsync(() => cont.IsEnabled, 30);
        cont.ForceClick();
        MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen.NReturnToMainMenuButton? toMenu = null;
        await WaitAsync(() => !GodotObject.IsInstanceValid(over) || !over.IsVisibleInTree()
            || (toMenu = All(over).OfType<MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen.NReturnToMainMenuButton>().FirstOrDefault()) is { Visible: true, IsEnabled: true }, 90);
        if (GodotObject.IsInstanceValid(over) && over.IsVisibleInTree())
        {
            if (toMenu is not { Visible: true, IsEnabled: true }) return "the game over screen's last button never came";
            string label = GameOverButton.Label() ?? "";
            Write($"  game over screen's last button: \"{label}\"");
            string history = new MegaCrit.Sts2.Core.Localization.LocString("main_menu_ui", "RUN_HISTORY.title").GetFormattedText();
            if (toHistory != (label == history)) return $"the last button says \"{label}\", expected {(toHistory ? $"\"{history}\"" : "the game's Main Menu")}";
            toMenu.ForceClick();
        }
        await WaitAsync(() => ReplaySession.Current == null && MainMenuHook.Menu is { } gm && GodotObject.IsInstanceValid(gm), 60);
        if (ReplaySession.Current != null) return "the run did not end";
        await Frames(2);
        await WaitAsync(() => !RunHistoryTapes.Returning, 20);
        await Frames(2);
        bool inHistory = RunHistoryTapes.Screen != null;
        if (inHistory != toHistory) return toHistory ? "not back in Run History" : "Run History opened after a taken-over run";
        return toHistory && RunHistoryTapes.PageProblem() is { } page ? "back in Run History: " + page : null;
    }

    private static async Task<string?> GameOverAsync(string expected)
    {
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen.NGameOverScreen? screen = null;
        var quoteField = HarmonyLib.AccessTools.Field(typeof(MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen.NGameOverScreen), "_encounterQuote");
        if (!await WaitAsync(() => (screen = All(root).OfType<MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen.NGameOverScreen>()
                                       .FirstOrDefault(s => s.IsNodeReady())) != null && quoteField?.GetValue(screen) is string, 60))
            return "no game-over screen";
        string quote = (string)quoteField!.GetValue(screen)!;
        Write("game over quote: " + quote.Replace('\n', ' '));
        var history = MegaCrit.Sts2.Core.Runs.RunManager.Instance.History;
        if (history == null) return "the run has no history entry";
        var type = MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen.NRunHistory.GetGameOverType(history);
        Write($"game over type: {type}");
        string debug = new MegaCrit.Sts2.Core.Localization.LocString("run_history", "MAP_POINT_HISTORY.debug").GetRawText();
        // Its words after the last placeholder (it names the character): "... please let us know!"
        string debugStart = debug[(debug.LastIndexOf('}') + 1)..].Trim();
        if (type == MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen.GameOverType.None) return "the entry says nothing of how the run ended";
        if (debugStart.Length > 0 && quote.Contains(debugStart, StringComparison.Ordinal)) return "the debug quote is shown";
        string? want = expected switch
        {
            "" => null,
            "abandon" => "AbandonedRun",
            "combat" => "CombatDeath",
            "event" => "EventDeath",
            "win" => "FalseVictory",
            _ => "?" + expected,
        };
        return want == null || want == type.ToString() ? null : $"the run ended as {type}, not {expected}";
    }

    private static T? Find<T>(string name, bool byText = false) where T : Control
    {
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        return All(root).OfType<T>().FirstOrDefault(c => c.IsVisibleInTree() && (byText ? c is Button b && b.Text == name : c.Name == name));
    }

    private static IEnumerable<Node> All(Node n)
    {
        yield return n;
        foreach (var child in n.GetChildren()) foreach (var d in All(child)) yield return d;
    }

    private static async Task<bool> WaitAsync(Func<bool> done, double seconds)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < seconds)
        {
            if (done()) return true;
            await Frames(1);
        }
        return done();
    }

    private static async Task Frames(int n)
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        for (int i = 0; i < n; i++) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
    }

    private static void Write(string line)
    {
        ModEntry.Log("ui check: " + line);
        if (_output == null) return;
        try { WorkDir.AppendLine(_output, line); }
        catch (IOException) { }
    }
}
