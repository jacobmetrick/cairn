using System.Globalization;
using CairnPlayback.Core;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;

namespace CairnPlayback;

/// <summary>
/// Unattended check: start the game with <c>--cairn-check PATHS</c> (a <c>.cairn</c> tape or a folder of them, several
/// separated by <c>;</c>), usually with Godot's <c>--headless</c>. From the main menu, each tape is copied into
/// Playback's folder and handled, back to the main menu between runs, then the game quits:
/// <list type="bullet">
/// <item>without <c>--cairn-check-seek</c>: replayed from the start (the first room's checkpoint), to its end, with
/// every check (<see cref="ReplayController"/>), as the old Playback's check did;</item>
/// <item><c>--cairn-check-seek=SPEC</c> (floors, <c>last</c>, <c>start</c> or <c>all</c>, comma-separated): seeked to
/// each target and checked where it landed; with <c>--cairn-check-replay</c> also replayed from there to the end.</item>
/// </list>
/// Results: one line per run in <c>cairn-playback/checks/check-TIME.txt</c> in the old Playback's layout
/// (<see cref="CheckLine"/>; sts2-envs TESTING.md 8.1 contract 2), the seek measure in <c>checks/seek-TIME.tsv</c> and,
/// for replays, <c>checks/replay-TIME.tsv</c> (steps and checksums replayed). Each replay's log is in <c>logs/</c>.
/// </summary>
internal static class CheckRun
{
    public const string Argument = "--cairn-check";
    public const string SeekArgument = "--cairn-check-seek";
    public const string ReplayArgument = "--cairn-check-replay";
    /// <summary><c>--cairn-check-seat=N</c>: co-op tapes are watched as player N (<see cref="SeatChoice"/>).</summary>
    public const string SeatArgument = "--cairn-check-seat";

    private static Queue<(string Path, string Target)>? _queue;
    private static string? _output, _measure, _replayMeasure;
    private static bool _replay;
    private static readonly System.Diagnostics.Stopwatch Started = new();
    private static int _total, _clean;
    private static bool _done;

    /// <summary>
    /// A replay that reached a gap (format spec 5.6: the run was played elsewhere) goes on from the gap's point-0
    /// checkpoint, loaded as a seek loads (target <c>#RECORD</c>, back through the main menu), as one check line: what
    /// the earlier parts of it found is carried here.
    /// </summary>
    private sealed class Carry
    {
        public string Label = "";
        public SeekResult First = new();
        public int DecisionsBefore, Compared, Expected, Differing;
        public double Seconds;
        public List<Divergence> Divergences = new();
        public List<long> Gaps = new();
    }

    private static Carry? _carry;

    /// <summary>The replays a Back by load stopped, before the last (their checksums and time count in the check line).</summary>
    private static List<ReplayController> _backParts = new();
    private static double _backPartsSeconds;

    private static List<string> Args() => OS.GetCmdlineArgs().Concat(OS.GetCmdlineUserArgs()).ToList();

    /// <summary>The game was started for a test, by the command line: a check, or the overlay's script.</summary>
    internal static bool TestLaunch => RequestedPaths() != null || UiCheck.Requested;

    private static string? RequestedPaths()
    {
        var args = Args();
        int i = args.IndexOf(Argument);
        if (i >= 0 && i + 1 < args.Count) return args[i + 1];
        return args.FirstOrDefault(a => a.StartsWith(Argument + "=", StringComparison.Ordinal))?[(Argument.Length + 1)..];
    }

    /// <summary><c>--cairn-check-takeover=RECORD</c> (docs/TAKE-OVER.md section 8): at the first decision at or after
    /// RECORD the check hands the run over as Take over does, then replays the rest as the player, the Recorder recording
    /// a branch. Once per run.</summary>
    public const string TakeOverArgument = "--cairn-check-takeover";

    private static int? _takeOverAt;
    private static bool _takeOverRead;

    public static int? TakeOverAt
    {
        get
        {
            if (_takeOverRead) return _takeOverAt;
            _takeOverRead = true;
            string? v = Args().FirstOrDefault(a => a.StartsWith(TakeOverArgument + "=", StringComparison.Ordinal))?[(TakeOverArgument.Length + 1)..];
            _takeOverAt = int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int r) ? r : null;
            return _takeOverAt;
        }
    }

    private static string? SeekSpec() =>
        Args().FirstOrDefault(a => a.StartsWith(SeekArgument + "=", StringComparison.Ordinal))?[(SeekArgument.Length + 1)..].Trim('"');

    /// <summary>Called whenever the main menu is ready: starts the check once, then its next seek.</summary>
    public static void OnMainMenu()
    {
        PlaybackStatus.Driving = false;
        PlaybackStatus.TakenOver = false;
        // The UI check drives the browser and the overlay itself; the tapes given to the check are only its tapes folder.
        if (UiCheck.Requested) return;
        if (_done) return;
        if (_queue == null)
        {
            if (RequestedPaths() is not { Length: > 0 } paths) return;
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            _output = $"checks/check-{stamp}.txt";
            _measure = $"checks/seek-{stamp}.tsv";
            _replayMeasure = $"checks/replay-{stamp}.tsv";
            string? given = SeekSpec();
            _replay = given == null || Args().Contains(ReplayArgument);
            ModBuildGate.AnyBuild = Args().Contains(ModBuildGate.AnyBuildArgument);
            // --cairn-check-seat=N (docs/SEAT-CHOICE.md): every co-op tape of the check is watched as player N (1-based).
            string? seat = Args().FirstOrDefault(a => a.StartsWith(SeatArgument + "=", StringComparison.Ordinal))?[(SeatArgument.Length + 1)..];
            SeatChoice.Player = int.TryParse(seat, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n >= 1 ? n : null;
            string spec = given ?? SeekTargets.Start;
            var files = Files(paths).ToList();
            ReplayProgress.Guard.Begin();
            _queue = new Queue<(string, string)>(Targets(files, spec));
            _total = _queue.Count;
            Started.Start();
            string what = given == null ? "replay from the start to the end of each tape"
                : _replay ? $"seek ({SeekArgument}={spec}), then replay to the end of the tape" : $"seek by checkpoint ({SeekArgument}={spec})";
            Write($"Cairn Playback {ModEntry.BuildLabel} check of {files.Count} tape(s), {_total} run(s) from {paths}: {what}{(SeatChoice.Player is int sp ? $", co-op tapes watched as player {sp}" : "")}, then back to the main menu.");
            Write(CheckLine.Columns);
            WorkDir.AppendLine(_measure, "tape\tfloor\ttarget\tseconds\tresult\trecord\troom\topen_ms\tsave_ms\tsetup_ms\tloadrun_ms\tready_ms");
            if (_replay)
                WorkDir.AppendLine(_replayMeasure, "tape\tfrom_floor\tfrom_record\tresult\tsteps\tdecisions_replayed\tchecksums_compared\tchecksums_recorded\tchecksums_differing\tseconds\tfirst_divergence");
        }
        // From a fresh frame: the main menu is still being built.
        Callable.From(() => { TaskHelper.RunSafely(NextAsync()); }).CallDeferred();
    }

    /// <summary>Each tape's seeks. <c>all</c> opens the tape (a copy) to list its floors; a floor or <c>last</c> does
    /// not, so the first seek of a launch still opens its tape cold.</summary>
    private static IEnumerable<(string, string)> Targets(List<string> files, string spec)
    {
        foreach (string file in files)
        {
            foreach (string part in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!part.Equals(SeekTargets.All, StringComparison.OrdinalIgnoreCase)) { yield return (file, part); continue; }
                List<int>? floors = null;
                try { floors = TapeFiles.Open(TapeFiles.CopyTape(file)).Floors.ToList(); }
                catch (Exception ex) { Write(CheckLine.Format("refused", "-", null, Path.GetFileName(file), $"the tape could not be read: {ex.Message}", "-")); }
                if (floors != null) foreach (int f in floors) yield return (file, f.ToString(CultureInfo.InvariantCulture));
            }
        }
    }

    /// <summary>The tapes the command line names: a file, or a folder's <c>.cairn</c> files, each picked by the player
    /// (<c>OutsideFiles</c>: the only files outside Playback's storage it reads).</summary>
    private static IEnumerable<string> Files(string paths)
    {
        var outside = Cairn.Mods.OutsideFiles.Current;
        foreach (string raw in paths.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string path = raw.Trim('"');
            if (path.EndsWith(TapeShelf.Extension, StringComparison.OrdinalIgnoreCase))
            {
                outside.Pick(path);
                if (outside.PickedExists(path)) { yield return path; continue; }
            }
            var inFolder = outside.PickFolder(path, TapeShelf.Extension);
            if (inFolder.Count > 0)
                foreach (string f in inFolder) yield return f;
            else Write(CheckLine.Format("missing", "-", null, path, "no such tape or folder of tapes", "-"));
        }
    }

    private static async Task NextAsync()
    {
        if (_queue == null) return;
        if (_queue.Count == 0)
        {
            Write($"Done: {_clean} of {_total} run(s) clean, in {Started.Elapsed.TotalSeconds:0.0} s.");
            _queue = null;
            _done = true;
            ((SceneTree)Engine.GetMainLoop()).Quit();
            return;
        }
        var (file, target) = _queue.Dequeue();
        string name = Path.GetFileName(file);
        var carry = target.StartsWith('#') ? _carry : null;
        _carry = null;
        double waited = await MenuSettle.WaitOnceAsync();
        if (waited > 0.05) ModEntry.Log($"check: settled {waited:0.0} s at the main menu before the first seek ({MenuSettle.Argument})");
        SeekResult r;
        string tapeCopy = "";
        SeekSpeed? speed = null;
        try
        {
            string copy = tapeCopy = TapeFiles.CopyTape(file);
            // A tape from another game version or with other gameplay mods: a "refused" line (ModBuildGate).
            ModBuildGate.Require(TapeFiles.Open(copy));
            if (_replay)
            {
                // The replay's speed holds from the load to the tape's end (the seek keeps it rather than make its own).
                speed = new SeekSpeed();
                FastSwitches.On = true;
            }
            r = await Seek.RunAsync(copy, target, ModEntry.Log, _replay ? MakeReplay(copy) : null);
        }
        catch (Exception ex)
        {
            r = new SeekResult { Result = "refused", Detail = ex.Message };
            ModEntry.LogError(ex.ToString());
        }
        if (carry == null) Measure(file, target, r);
        string label = carry?.Label ?? (r.Floor > 0 ? CheckLine.SeekLabel(name, r.Floor) : $"{name} at {target}");
        if (r.Replay is { } replay)
        {
            if (carry != null) replay.Divergences.InsertRange(0, carry.Divergences);
            if (carry == null) StepBack.NewTape();
            if (carry == null) WaitWatch.Forget();
            if (r.Result == "clean") await replay.RunAsync();
            else replay.Stop($"the seek was {r.Result}: {r.Detail}");
            // Back by load (design 11.4): the replay stopped to load a checkpoint; the new replay goes on to its target.
            var parts = new List<ReplayController>();
            while (replay.PendingReload is { } reload)
            {
                parts.Add(replay);
                _backPartsSeconds += replay.ElapsedSeconds;
                SeekResult again;
                try { again = await StepBack.ReloadAsync(tapeCopy, reload, MakeReplay(tapeCopy)); }
                catch (Exception ex)
                {
                    again = new SeekResult { Result = "refused", Detail = ex.Message };
                    ModEntry.LogError(ex.ToString());
                }
                if (again.Replay is not { } next || again.Result != "clean")
                {
                    again.Replay?.Stop("the Back's load was not clean");
                    replay.Divergences.Add(new Divergence(reload.Target, 0, "Back", $"the load of checkpoint #{reload.Checkpoint} was {again.Result}: {again.Detail}"));
                    break;
                }
                replay = next;
                await replay.RunAsync();
            }
            if (parts.Count > 0) replay.Divergences.InsertRange(0, parts.SelectMany(p => p.Divergences).Where(d => !replay.Divergences.Contains(d)).Distinct().ToList());
            _backParts = parts;
            if (r.Result == "clean" && replay.Finished && replay.GapCheckpoint is int gap)
            {
                // The rest of the tape after the gap: from its checkpoint, next, before any other run.
                _carry = CarryOn(carry, label, r, replay, gap);
                _queue = new Queue<(string, string)>(new[] { (file, "#" + gap) }.Concat(_queue));
            }
            else ReplayLine(file, label, r, replay, carry);
        }
        else
        {
            if (r.Result == "clean") _clean++;
            Write(CheckLine.Format(r.Result, "-", r.Result == "refused" ? null : r.Seconds, label, r.Detail, "-"));
        }
        if (MegaCrit.Sts2.Core.Runs.RunManager.Instance.DebugOnlyGetState() != null) await SettleBeforeLeavingAsync();
        FastSwitches.On = false;
        speed?.Dispose();
        if (MegaCrit.Sts2.Core.Runs.RunManager.Instance.DebugOnlyGetState() != null)
        {
            // The next seek starts from the main menu, which calls OnMainMenu again.
            Callable.From(() => { TaskHelper.RunSafely(NGame.Instance!.ReturnToMainMenu()); }).CallDeferred();
            return;
        }
        PlaybackStatus.Driving = false;
        PlaybackStatus.TakenOver = false;
        await NextAsync();
    }

    /// <summary>
    /// Before the check leaves a run for the main menu (0.25.3): waits, at most <see cref="SettleSeconds"/>, until the
    /// game has finished what the tape's last steps started: no action running or queued, no room change under way. A
    /// tape that ends on a map vote (188_CHARACTER_REGENT_1_1797080244) leaves its map move running; left to finish
    /// after the main menu, its <c>EnterRoom</c> raised <c>RoomEntered</c> while the next tape's checkpoint loaded, and
    /// that tape's replay took it for its own next room entry (5GA605Z88E8V_CHARACTER_SILENT_1_1797080073 right after
    /// it: "RoomEnter floor 2: floor 1, recorded 2", every checksum the same). Since 0.11.0 at least.
    /// </summary>
    private static async Task SettleBeforeLeavingAsync()
    {
        var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
        bool Busy() => GameBuild.IsChangingRooms || ActEntry.ChangingActs || rm.ActionExecutor.IsRunning || GameQueues.QueuedActions().Any();
        if (!Busy()) return;
        var tree = (SceneTree)Engine.GetMainLoop();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int quiet = 0;
        while (quiet < 3 && sw.Elapsed.TotalSeconds < SettleSeconds)
        {
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            quiet = Busy() ? 0 : quiet + 1;
        }
        ModEntry.Log(quiet >= 3
            ? $"check: waited {sw.Elapsed.TotalSeconds:0.00} s for the game to finish the tape's last steps before the main menu"
            : $"check: the game was still busy after {SettleSeconds} s (room change {GameBuild.IsChangingRooms}, action running {rm.ActionExecutor.IsRunning}); to the main menu anyway");
    }

    private const double SettleSeconds = 10;

    /// <summary>The replay of the records after the checkpoint a seek loads.</summary>
    internal static Func<PlaybackTape, Checkpoint, ReplayController> MakeReplay(string copy, ReplaySession? session = null) => (tape, cp) =>
    {
        var records = tape.Tape.Records.Where(x => !x.Superseded).Select(Core.TapeRecord.From).ToList();
        // Co-op: the players in slot order are the checkpoint save's; the replay plays as the chosen seat (SeatChoice),
        // by default the tape's own.
        var players = tape.Multiplayer ? SaveFacts.FromSaveJson(cp.SaveJson).Players.Select(p => p.NetId).ToList() : null;
        var script = SeatChoice.Script(tape, records, players);
        return new ReplayController(copy, tape, script.StartingAfter((int)cp.Record, startsMidRun: tape.Tape.Header.GetUInt(143) != null))
        {
            LeftoversFromCheckpoint = cp.Leftovers.Count > 0,
            Session = session,
        };
    };

    private static Carry CarryOn(Carry? before, string label, SeekResult seek, ReplayController c, long gap)
    {
        var next = before ?? new Carry { Label = label, First = seek, DecisionsBefore = c.Script.DecisionsBefore, Expected = c.Checksums?.Expected ?? 0 };
        next.Compared += c.Checksums?.Compared ?? 0;
        next.Differing += c.Checksums?.Differing ?? 0;
        next.Seconds += seek.Seconds + c.ElapsedSeconds;
        next.Divergences = c.Divergences.ToList();
        next.Gaps.Add(gap);
        return next;
    }

    /// <summary>A replay's check line: <c>clean</c>, <c>N-divergences</c> or <c>stuck</c>, steps done/total (the whole
    /// tape's decisions), the time from the seek's start, and the first divergence or why it stopped.</summary>
    private static void ReplayLine(string file, string label, SeekResult seekNow, ReplayController c, Carry? carry = null)
    {
        // After a gap the line is the whole replay's: from the first seek, every part's checksums and time.
        var seek = carry?.First ?? seekNow;
        var parts = _backParts;
        _backParts = new();
        int decisionsBefore = carry?.DecisionsBefore ?? (parts.Count > 0 ? parts[0].Script.DecisionsBefore : c.Script.DecisionsBefore);
        string result = c.Divergences.Count > 0 ? $"{c.Divergences.Count}-divergences" : c.Finished ? "clean" : seekNow.Result != "clean" ? seekNow.Result : "stuck";
        // A Back that never got to its target (the old Playback's result of the same name).
        if (result == "clean" && StepBack.Incomplete != null) result = "back-incomplete";
        if (seekNow.Result != "clean" && result == "clean") result = seekNow.Result;
        // It got there, but stood still on the way for something that never came (0.41.0).
        var waits = WaitWatch.TimedOut;
        if (result == "clean" && waits.Count > 0) result = $"{waits.Count}-waits";
        if (result == "clean") _clean++;
        var checks = c.Checksums;
        int compared = (carry?.Compared ?? 0) + (checks?.Compared ?? 0) + parts.Sum(p => p.Checksums?.Compared ?? 0);
        int differing = (carry?.Differing ?? 0) + (checks?.Differing ?? 0) + parts.Sum(p => p.Checksums?.Differing ?? 0);
        int expected = carry?.Expected ?? (parts.Count > 0 ? parts[0].Checksums?.Expected : null) ?? checks?.Expected ?? 0;
        string summary = $"from floor {seek.Floor} (checkpoint #{seek.Record}): {c.CurrentDecision - decisionsBefore} of {c.Script.DecisionCount - decisionsBefore} decisions replayed"
            + (checks != null || carry != null ? $", {compared} of {expected} recorded checksums compared ({differing} differ)" : "")
            + (StepBack.Enabled && compared > expected ? $" ({compared - expected} again after Backs)" : "")
            + (carry != null ? $"; went on after {carry.Gaps.Count} gap(s) from checkpoint {string.Join(", ", carry.Gaps.Select(g => "#" + g))}" : "")
            + (checks?.Settled is { } settled ? $"; the last fight's leftovers settled from the first checksum ({settled})"
                : c.LeftoversFromCheckpoint ? "; the last fight's leftovers from the checkpoint (key 6)" : "")
            + (StepBack.Enabled ? "; " + StepBack.Summary() + (StepBack.Incomplete is { } inc ? $" ({inc})" : "") : "");
        string detail = c.Divergences.Count > 0 ? c.Divergences[0].ToString() + "; " + summary
            : c.Finished ? summary : (seekNow.Result != "clean" ? seekNow.Detail : c.Status) + "; " + summary;
        if (waits.Count > 0) detail = $"{waits.Count} wait(s) timed out, the first at {waits[0]} " + detail;
        double seconds = (carry?.Seconds ?? 0) + seekNow.Seconds + c.ElapsedSeconds + _backPartsSeconds;
        _backPartsSeconds = 0;
        Write(CheckLine.Format(result, $"{c.CurrentDecision}/{c.Script.DecisionCount}", seconds, label, detail, "-"));
        if (_replayMeasure == null) return;
        string line = string.Join("\t", Path.GetFileNameWithoutExtension(file), seek.Floor, seek.Record, result, $"{c.CurrentDecision}/{c.Script.DecisionCount}",
            c.CurrentDecision - decisionsBefore, compared, expected, differing,
            seconds.ToString("0.0", CultureInfo.InvariantCulture), c.Divergences.Count > 0 ? c.Divergences[0].Message.Replace('\t', ' ') : "-");
        try { WorkDir.AppendLine(_replayMeasure, line); }
        catch (IOException) { }
    }

    private static void Measure(string file, string target, SeekResult r)
    {
        if (_measure == null) return;
        string F(double v) => v.ToString("0.0", CultureInfo.InvariantCulture);
        string line = string.Join("\t", Path.GetFileNameWithoutExtension(file), r.Floor, target, r.Seconds.ToString("0.000", CultureInfo.InvariantCulture),
            r.Result, r.Record, r.Room, F(r.OpenMs), F(r.ReadSaveMs), F(r.SetUpMs), F(r.LoadRunMs), F(r.ReadyMs));
        try { WorkDir.AppendLine(_measure, line); }
        catch (IOException) { }
    }

    private static void Write(string line)
    {
        ModEntry.Log("check: " + line);
        if (_output == null) return;
        try { WorkDir.AppendLine(_output, line); }
        catch (IOException) { }
    }
}

/// <summary>The main menu is ready: an unattended check goes on from here.</summary>
[HarmonyPatch(typeof(NMainMenu), nameof(NMainMenu._Ready))]
internal static class MainMenuReady
{
    [HarmonyPostfix]
    public static void Postfix() => CheckRun.OnMainMenu();
}
