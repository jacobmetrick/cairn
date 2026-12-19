using System.Diagnostics;
using System.Globalization;
using CairnPlayback.Core;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Runs;

namespace CairnPlayback;

/// <summary>
/// Back: to the previous decision (design 11.4). Every Back is one of two kinds:
/// <list type="number">
/// <item>Within the current room, from an in-memory copy (ported from cairn-old-spgn <c>StepBack</c>, its
/// BACK-ROOM-LOADS.md steps 1–4): the fight copy taken before the target's action; outside a fight the room copy (reward
/// screen, rest site, shop, event, Neow included); from an event's fight back to the event, the event's copy over the
/// ended fight; inside a fight with no copy of the target, the latest fight copy before it and the game replays to
/// the target.</item>
/// <item>Everything else loads a checkpoint from the tape: the latest live one before the target (a fight-end save when
/// the target is on that fight's reward screen or after it, else the room's entry save) and replays to the target, as a
/// seek does (<see cref="ReloadAsync"/>). This is every Back into an earlier room, and the mid-room cases a copy cannot
/// take (into a fight from its reward screen, at a choice paused inside an action, a room kind without copies).</item>
/// </list>
/// The screen is covered during a write-back or a load (<see cref="ScreenCover"/>), the replay's switches stay on, and a
/// Back never returns to the main menu. Copies are made only while Back is possible (<see cref="Enabled"/>).
/// <para>
/// There is no overlay yet, so Back is driven by the check (<c>--cairn-check-back=SPEC</c>, <see cref="Spec"/>); each
/// Back is timed from its request to the game idle at the target, one row in <c>checks/back-TIME.tsv</c>.
/// </para>
/// </summary>
internal static class StepBack
{
    public const string Argument = "--cairn-check-back";

    /// <summary>A Back that loads a checkpoint (kind 2).</summary>
    internal sealed record Reload(int Target, long Checkpoint, long Point, string Path, int From);

    private static readonly List<string> Args = OS.GetCmdlineArgs().Concat(OS.GetCmdlineUserArgs()).ToList();

    /// <summary>
    /// The check's Backs, comma-separated: <c>RECORD:COUNT</c> (at the first decision at or after RECORD, COUNT Backs in
    /// a row, then the replay plays on to the tape's end), <c>rooms:COUNT</c> (at the last decision of every room: its
    /// way out, usually the map vote) and <c>first:COUNT</c> (at the first decision of every room after the first: each
    /// Back crosses into the room before); <c>every:COUNT</c> (once at every decision that has one before it).
    /// </summary>
    public static string? Spec { get; } =
        Args.FirstOrDefault(a => a.StartsWith(Argument + "=", StringComparison.Ordinal))?[(Argument.Length + 1)..].Trim('"');

    /// <summary>Back is possible: the check asks for Backs, or a replay runs from the overlay (<see cref="Interactive"/>).</summary>
    public static bool Enabled => Spec != null || Interactive;

    /// <summary>A replay started from the tape browser (<see cref="ReplaySession"/>): copies are made for the Back button.</summary>
    public static bool Interactive { get; set; }

    /// <summary>
    /// The overlay's Back, from the decision the replay is paused at (<paramref name="step"/>): one Back, by the same
    /// paths as the check's. <see cref="ReplayController.BackGate.Go"/> when there is nothing to go back to.
    /// </summary>
    public static async Task<ReplayController.BackGate> UserBackAsync(ReplayController rc, ReplayStep step)
    {
        _case = "overlay";
        _chainLeft = 0;
        return await BackAsync(rc, step);
    }

    private sealed record Case(string Id, int Record, int Count);

    private static readonly List<Case> Explicit = new();
    private static int _roomsCount, _firstCount, _everyCount;

    static StepBack()
    {
        if (Spec == null) return;
        foreach (string part in Spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var bits = part.Split(':');
            if (bits.Length != 2 || !int.TryParse(bits[1], out int n) || n <= 0) { ModEntry.LogError($"{Argument}: '{part}' is not RECORD:COUNT, rooms:COUNT, first:COUNT or every:COUNT"); continue; }
            if (bits[0] == "rooms") _roomsCount = n;
            else if (bits[0] == "first") _firstCount = n;
            else if (bits[0] == "every") _everyCount = n;
            else if (int.TryParse(bits[0], out int r)) Explicit.Add(new Case(part, r, n));
            else ModEntry.LogError($"{Argument}: '{part}' is not RECORD:COUNT, rooms:COUNT, first:COUNT or every:COUNT");
        }
    }

    // ---------------------------------------------------------------- state of the Backs under way

    /// <summary>The record a Back is on its way to (a load or the game's replay from the fight's first copy), else null.</summary>
    public static int? Target { get; private set; }
    private static long _t0;
    private static string _path = "", _case = "", _detail = "";
    private static int _from;
    private static int _chainLeft;
    /// <summary>The record where the last Back arrived with the game settled, or -1.</summary>
    private static int _settledAt = -1;
    private static readonly HashSet<string> Started = new();

    /// <summary>One row per Back, for the check line and <c>back-*.tsv</c>.</summary>
    internal sealed record Done(string Tape, string Case, int From, int Target, string Path, double Ms, string Detail);
    public static List<Done> Backs { get; } = new();
    private static string? _file;

    /// <summary>A new tape: forget the last one's Backs (the explicit cases start again).</summary>
    public static void NewTape()
    {
        Backs.Clear();
        Started.Clear();
        Target = null;
        _chainLeft = 0;
        Inside.Clear();
        Askers.Clear();
        _full = null;
    }

    /// <summary>A Back was asked for and never got to its target: the replay stopped or ended on its way.</summary>
    public static string? Incomplete => Target is int t ? $"a Back ({_path}) did not reach record #{t}" : null;

    /// <summary>For the check line: how many Backs and by which path, with each path's median time.</summary>
    public static string Summary()
    {
        if (Backs.Count == 0) return "no Back made";
        var groups = Backs.GroupBy(b => b.Path).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => $"{g.Key} {g.Count()} (median {Median(g.Select(b => b.Ms)):0} ms)");
        return $"{Backs.Count} Back(s): {string.Join(", ", groups)}";
    }

    private static double Median(IEnumerable<double> xs)
    {
        var s = xs.OrderBy(x => x).ToList();
        return s.Count == 0 ? 0 : s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
    }

    // ---------------------------------------------------------------- the target

    private static readonly Dictionary<(string Tape, int Decision), int> Inside = new();
    private static (string Path, ReplayScript Script)? _full;

    /// <summary><paramref name="decision"/> was reached inside the option (or purchase) made at <paramref name="option"/>.</summary>
    public static void InsideOption(string tapePath, int decision, int option) => Inside[(tapePath, decision)] = option;

    private static readonly Dictionary<(string Tape, int Choice), int> Askers = new();

    /// <summary>Choice <paramref name="choice"/> has no opening: the watched player's decision before it asked for it (a
    /// teammate's may lie in between).</summary>
    public static void AskedByPrevious(ReplayController rc, int choice)
    {
        var full = Full(rc);
        for (int k = full.Position(choice) - 1; k >= 0; k--)
        {
            if (!full.Steps[k].IsDecision || full.IsTeammates(full.Steps[k].Record)) continue;
            Askers[(rc.TapePath, choice)] = full.Steps[k].Record.Index;
            return;
        }
    }

    /// <summary>What <paramref name="target"/> was reached inside, innermost first: the opening (or the claim or console
    /// command) that asked for it, then the room's option or purchase around it. The copy from before one of them leads back to it.</summary>
    private static IEnumerable<int> Around(ReplayController rc, int target)
    {
        var full = Full(rc);
        if (full.Openers.TryGetValue(target, out int opener) || Askers.TryGetValue((rc.TapePath, target), out opener)) yield return opener;
        if (Inside.TryGetValue((rc.TapePath, target), out int option) && option != opener && full.Precedes(option, target)) yield return option;
    }

    /// <summary>The whole tape's script (a replay from a checkpoint has the steps before it discarded).</summary>
    private static (string Path, List<(int From, int To)> Spans)? _spans;

    /// <summary>Where the tape's mod state is live (<see cref="ModStateSpans"/>), worked out once per tape.</summary>
    private static List<(int From, int To)> Spans(ReplayController rc)
    {
        if (_spans is { } s && s.Path == rc.TapePath) return s.Spans;
        var spans = ModStateSpans.Of(rc.Script.Records);
        _spans = (rc.TapePath, spans);
        return spans;
    }

    internal static ReplayScript Full(ReplayController rc)
    {
        if (_full is { } f && f.Path == rc.TapePath && f.Script.LocalPlayerId == rc.Script.LocalPlayerId) return f.Script;
        var s = ReplayScript.Build(rc.Script.Records, rc.Script.IsCoop ? rc.Script.PlayerIds : null, rc.Script.IsCoop ? rc.Script.RecordingPlayerId : null,
            rc.Script.IsCoop ? rc.Script.LocalPlayerId : null);
        _full = (rc.TapePath, s);
        return s;
    }

    /// <summary>The decision before <paramref name="here"/>, or null at the tape's first: Back stops where Step does, at each
    /// opening and at each choice.</summary>
    public static int? PreviousDecision(ReplayController rc, int here)
    {
        var full = Full(rc);
        // By the script's order, not record numbers (ReplayScript.Position).
        int start = full.Position(here);
        for (int k = (start >= 0 ? start : full.Steps.Count) - 1; k >= 0; k--)
            if (full.Steps[k].IsDecision && (start >= 0 || full.Steps[k].Record.Index < here)) return full.Steps[k].Record.Index;
        return null;
    }

    // ---------------------------------------------------------------- the tape's rooms

    private static int Position(IReadOnlyList<TapeRecord> records, int record)
    {
        int lo = 0, hi = records.Count - 1, last = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (records[mid].Index < record) { last = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return last;
    }

    /// <summary>True when <paramref name="record"/> comes after a fight's end in the same room: a decision on its reward
    /// screen, or the one that leaves the room.</summary>
    internal static bool OnRewardScreen(ReplayScript script, int record)
    {
        var records = script.Records;
        for (int i = Position(records, record); i >= 0; i--)
        {
            if (records[i] is not BoundaryRecord b) continue;
            if (b.Type == BoundaryType.CombatEnd) return true;
            if (b.Type is BoundaryType.RoomEnter or BoundaryType.RoomExit or BoundaryType.CombatStart) return false;
        }
        return false;
    }

    /// <summary>No room entry between the two records (the target is in the current room).</summary>
    private static bool SameRoom(ReplayScript script, int from, int to) =>
        !script.Records.Any(r => r.Index > from && r.Index <= to && r is BoundaryRecord { Type: BoundaryType.RoomEnter });

    /// <summary>No room entry or fight end between the two records.</summary>
    private static bool SameFight(ReplayScript script, int from, int to) =>
        !script.Records.Any(r => r.Index > from && r.Index <= to && r is BoundaryRecord { Type: BoundaryType.RoomEnter or BoundaryType.CombatEnd });

    /// <summary>
    /// The checkpoint a load for <paramref name="target"/> starts from: the latest live one before it that a load lands
    /// on (a recording start or resume, a room entry, a fight's end, an event fight's start). An ancient event's end
    /// (point 3) is not used.
    /// <para>
    /// An event fight's start (point 4, Cairn Recorder 1.10.0): its load enters the event and the fight live, as the
    /// recording did (<see cref="EventFightLoad"/>). An event fight's end (point 2 with the event as the fight's parent,
    /// 0.20.0): the game's own load rebuilds the event under the finished fight, and the fight's end goes on into the
    /// event inside the load when the fight gives no rewards (Battleworn Dummy), or from its reward screen. 0.18.9 to
    /// 0.19.x passed it over, taking ER0ZY92QYFGU floor 38's divergence for a reward screen the event never shows; it was
    /// the combat room's exit back into the event, made by the load and then waited for by the replay
    /// (<see cref="ReplayScript.StartingAfter"/> now leaves it out).
    /// </para>
    /// </summary>
    internal static Cairn.Tape.CheckpointEntry? CheckpointFor(PlaybackTape tape, int target) =>
        tape.Index.Checkpoints.Where(c => c.Record < target && c.Point is 0 or 1 or 2 or CheckpointLoad.EventFightStartPoint)
            .OrderByDescending(c => c.Record).FirstOrDefault();

    // ---------------------------------------------------------------- at each decision

    /// <summary>
    /// At the replay's gate before decision <paramref name="step"/> (the game is waiting for it): arrives at a Back's
    /// target, continues a run of Backs, or starts one the check asks for here.
    /// </summary>
    public static async Task<ReplayController.BackGate> AtGateAsync(ReplayController rc, ReplayStep step)
    {
        int here = step.Record.Index;
        if (Target is int t)
        {
            if (t != here)
            {
                if (Full(rc).Precedes(t, here)) PassedTarget(rc, here);
                return ReplayController.BackGate.Go;
            }
            await ArriveAsync(rc, here);
        }
        await SceneCheck.NoteAsync(rc, here);
        if (_chainLeft > 0)
        {
            _chainLeft--;
            return await BackAsync(rc, step);
        }
        if (StartsHere(rc, step) is { } c)
        {
            _case = c.Id;
            _chainLeft = c.Count - 1;
            rc.Log.Line($"Back check: {c.Count} Back(s) from record #{here} ({c.Id}).");
            return await BackAsync(rc, step);
        }
        _settledAt = -1;
        return ReplayController.BackGate.Go;
    }

    /// <summary>
    /// The replay is at record <paramref name="here"/>, past the target it was on its way to without stopping there. The
    /// check keeps the target, so its line says <c>back-incomplete</c>. From the overlay (0.21.1) the target is given up
    /// here, logged where the game's log has it too: kept, the replay never paused again (a replay on its way to a target
    /// does not stop for the player, <see cref="ReplayController.UiWaitAsync"/>) and ran on fast and covered with Back
    /// refused, the shape of the one stall seen after an event fight's Rewards seek (WaitWatch); now it pauses at the
    /// next decision.
    /// </summary>
    internal static void PassedTarget(ReplayController rc, int here)
    {
        if (Target is not int t || !Full(rc).Precedes(t, here)) return;
        string line = $"Back: the replay passed record #{t} without stopping there (at #{here}); the Back ({_path}) is incomplete.";
        rc.Log.Line(line);
        if (!Interactive) return;
        ModEntry.Log(line + " The replay waits here instead.");
        Target = null;
        _chainLeft = 0;
        TaskHelperRun(ScreenCover.HideAsync());
    }

    private static Case? StartsHere(ReplayController rc, ReplayStep step)
    {
        int here = step.Record.Index;
        foreach (var c in Explicit)
            if (here >= c.Record && Started.Add("explicit " + c.Id)) return c;
        var steps = rc.Script.Steps;
        int at = -1;
        for (int k = rc.Cursor; k < steps.Count; k++) if (steps[k] == step) { at = k; break; }
        if (at < 0) return null;
        if (_roomsCount > 0)
        {
            // The room's way out: the room exits before the next decision.
            for (int k = at + 1; k < steps.Count; k++)
            {
                if (steps[k].IsDecision) break;
                if (steps[k].Record is BoundaryRecord { Type: BoundaryType.RoomExit } && Started.Add($"rooms {here}"))
                    return new Case($"rooms@{here}", here, _roomsCount);
            }
        }
        if (_firstCount > 0 && PreviousDecision(rc, here) is int prev && !SameRoom(rc.Script, prev, here) && Started.Add($"first {here}"))
            return new Case($"first@{here}", here, _firstCount);
        if (_everyCount > 0 && PreviousDecision(rc, here) != null && Started.Add($"every {here}"))
            return new Case($"every@{here}", here, _everyCount);
        return null;
    }

    /// <summary>One Back from the decision at <paramref name="step"/>.</summary>
    private static async Task<ReplayController.BackGate> BackAsync(ReplayController rc, ReplayStep step)
    {
        int here = step.Record.Index;
        if (PreviousDecision(rc, here) is not int target)
        {
            rc.Log.Line($"Back: record #{here} is the tape's first decision; nothing to go back to.");
            _chainLeft = 0;
            return ReplayController.BackGate.Go;
        }
        return await ToAsync(rc, step, target, "");
    }

    /// <summary>
    /// The overlay's seek to a turn of a fight (<see cref="ReplaySession.SeekTurn"/>): the replay, waiting at
    /// <paramref name="step"/> (the decision it is paused at, or the tape's last step at its end), goes to decision
    /// <paramref name="target"/>, the first of that turn. Later in the same room: the replay plays on to it, fast and
    /// covered (<c>turn-forward</c>; the copies are taken on the way). Earlier: the paths of a Back, to that decision
    /// instead of the previous one: the fight copy taken before it (<c>turn-fight-copy</c>, the turn loop at the same
    /// point, 0.18.4), the latest fight copy before it and the game replays to it (<c>turn-fight-copy+game</c>), else a
    /// load of the latest checkpoint before it and the replay to it (<c>turn-load-…</c>), as for a later room too. Timed
    /// and written as a Back is (case <c>overlay-turn</c> in <c>back-*.tsv</c>), and logged as "Turn seek".
    /// </summary>
    /// <returns>The gate, and whether the replay plays on to the target (the step at the gate is performed).</returns>
    public static async Task<(ReplayController.BackGate Gate, bool Forward)> TurnAsync(ReplayController rc, ReplayStep step, int target, string what)
    {
        _case = "overlay-turn";
        _chainLeft = 0;
        _what = what;
        int here = step.Record.Index;
        if (target == here && rc.PausedAt == step)
        {
            rc.Log.Line($"Turn seek: already at {what} (record #{target}).");
            return (ReplayController.BackGate.Go, false);
        }
        if (target > here && rc.PausedAt == step && SameRoom(rc.Script, here, target) && rc.Script.Steps.Any(s => s.Record.Index == target))
        {
            _t0 = Stopwatch.GetTimestamp();
            _from = here;
            _settledAt = -1;
            ScreenCover.Show();
            Target = target;
            _path = "turn-forward";
            _detail = $"the replay played on from record #{here} to the target";
            rc.Log.Line($"Turn seek: from record #{here} to {what} (record #{target}), forward in the room: the replay plays on to it.");
            return (ReplayController.BackGate.Go, true);
        }
        rc.Log.Line($"Turn seek: from record #{here} to {what} (record #{target}).");
        return (await ToAsync(rc, step, target, "turn-"), false);
    }

    private static string _what = "";

    /// <summary>From the decision at <paramref name="step"/> to the earlier decision <paramref name="target"/> (or, by a
    /// load, a later one in another room): a Back's paths. <paramref name="prefix"/> goes before the path's name.</summary>
    private static async Task<ReplayController.BackGate> ToAsync(ReplayController rc, ReplayStep step, int target, string prefix)
    {
        int here = step.Record.Index;
        _t0 = Stopwatch.GetTimestamp();
        _from = here;
        ScreenCover.Show();
        var executor = RunManager.Instance.ActionExecutor;
        // The game settles first (a gate can come while the previous decision's effects still run), unless the replay is at
        // the target of the Back before, where it settled already.
        bool settled = _settledAt == here || await SettledAsync(rc);
        _settledAt = -1;
        bool atChoice = step.Role == StepRole.Choice;
        bool inFight = CombatManager.Instance.IsInProgress;
        bool idleInFight = inFight && !executor.IsRunning && !atChoice;
        string? line = null;
        string path = "";
        // Co-op: a teammate's choice is answered by their message, which completes a task of the game's once. A copy from
        // before it written back does not make that task again (0HMKWXD21573 #157, a teammate's card reward: "a task
        // already completed" when the choice was delivered again), so such a target is reached by a load.
        bool noCopy = rc.Script.IsTeammates(Full(rc).Steps.First(s => s.Record.Index == target).Record)
            && Full(rc).Steps.First(s => s.Record.Index == target).Role == StepRole.Choice;
        // A choice that cancelled a screen the player opened (a Smith closed without upgrading): the room's copy from
        // before it does not bring back what the cancel then re-enables (LHDBKP9JATAT #1931: after the write-back and
        // the Smith opened and cancelled again, DIG was not available). Reached by a load too.
        noCopy |= rc.IsCancelledChoice(target) && !CombatManager.Instance.IsInProgress;
        // A tape that keeps mod state (kind 14): a copy holds the game's models, not a mod's own state outside them, so
        // writing one back parted from the tape on the next room's exit (VW1VLVVB5EQU at Neow). A checkpoint's save holds
        // the mods' saved properties and the mod-state replay puts the recorded ones back: a Back loads where mod state is
        // live between the target and here (ModStateSpans); elsewhere on the tape a copy is as good as on any other.
        noCopy |= rc.ModState is { Records: > 0 } && ModStateSpans.LiveBetween(Spans(rc), target, here);
        // A fight copy is written back only where the turn loop waits as it waited at the copy (FightCopies.TurnStage): in
        // co-op a gate can come between a turn's end and the enemies' turn, waiting for a teammate's ready message.
        bool SameTurn(int record)
        {
            if (FightCopies.SameTurnStage(record, out string? was, out string? now)) return true;
            rc.Log.Line($"Back: the fight copy of record #{record} was taken with the turn loop at \"{was}\", now \"{now}\"; not written back.");
            return false;
        }
        // The game's own drawing is the last word (0.53.0): where a write-back cannot make the screen as it was, the fight is
        // loaded and replayed to the target. Only with a checkpoint to load.
        bool wrongLook = false;
        bool LooksWrong(int record)
        {
            if (FightCopies.LookWrong.Count == 0) return false;
            wrongLook = CheckpointFor(rc.Tape, target) != null;
            string said = $"Back: the screen of record #{record} could not be put back ({string.Join("; ", FightCopies.LookWrong)}){(wrongLook ? "; the fight is loaded instead" : "")}.";
            rc.Log.Line(said);
            ModEntry.Log(said);
            return wrongLook;
        }
        // 1. Inside the current fight, from the copy taken before the target's action. Not at a choice paused inside an
        // action: a write-back there leaves that action waiting (LHDBKP9JATAT #910 in the old world).
        if (!noCopy && idleInFight && FightCopies.HasFight(target) && SameTurn(target))
        {
            line = await FightCopies.RestoreAsync(rc, target);
            path = "fight-copy";
            if (line != null && LooksWrong(target)) line = null;
        }
        // 2. Outside a fight, in the current room, from the copy taken there.
        if (line == null && !noCopy && FightCopies.HasInRoom(target) && FightCopies.CanRestoreInRoom(target))
        {
            var kind = FightCopies.KindAt(target);
            line = await FightCopies.RestoreInRoomAsync(rc, target);
            path = kind switch
            {
                CopyKind.Rewards => "room-copy-rewards",
                CopyKind.RestSite => "room-copy-rest",
                CopyKind.Shop => "room-copy-shop",
                _ => "room-copy-event",
            };
        }
        // 2b. To a pick, or a decision inside an option: no copy holds the option half done with its screen up, so the copy
        // from before what opened it, and the game does that again up to the target.
        if (line == null && !noCopy)
            foreach (int start in Around(rc, target))
            {
                if (!FightCopies.HasInRoom(start) || !FightCopies.CanRestoreInRoom(start) || TeammateChoiceBetween(rc, start, target)) continue;
                var kind = FightCopies.KindAt(start);
                if (await FightCopies.RestoreInRoomAsync(rc, start) is not { } startLine || !rc.BackRewind(start)) continue;
                rc.Log.Line($"Back: {startLine}; the game replays from record #{start} to #{target}.");
                Target = target;
                _path = prefix + kind switch
                {
                    CopyKind.Rewards => "room-copy-rewards+game",
                    CopyKind.RestSite => "room-copy-rest+game",
                    CopyKind.Shop => "room-copy-shop+game",
                    _ => "room-copy-event+game",
                };
                _detail = $"from the room's copy of record #{start}, done again in the game up to the target";
                return ReplayController.BackGate.Rewound;
            }
        // 3. From an event's fight to a decision of the event before it.
        if (line == null && !noCopy && !atChoice && FightCopies.CanRestoreOverEventFight(target))
        {
            line = await FightCopies.RestoreOverEventFightAsync(rc, target);
            path = "event-over-fight";
        }
        if (line != null)
        {
            if (!rc.BackRewind(target))
            {
                rc.Log.Line($"Back: {line}; but the replay has no step for record #{target}.");
                return Failed(rc, target, prefix + path);
            }
            rc.Log.Line($"Back: {line}; at record #{target}.");
            Target = target;
            _path = prefix + path;
            _detail = line;
            await ArriveAsync(rc, target, settle: false);
            return ReplayController.BackGate.Rewound;
        }
        // 4. Inside the fight without a copy of the target (a choice paused inside an action, a fight copy trimmed): the
        // latest fight copy before it, and the game replays from there to the target. The old Playback took the fight's
        // earliest copy; written back three turns before a choice it parted from the tape at its first card
        // (ER0ZY92QYFGU #1795 to #1897), while a copy one decision back holds in hundreds of Backs.
        if (!noCopy && !wrongLook && idleInFight && FightCopies.LatestBefore(target) is int first && SameFight(rc.Script, first, target)
            && SameTurn(first) && await FightCopies.RestoreAsync(rc, first) is { } firstLine && !LooksWrong(first) && rc.BackRewind(first))
        {
            rc.Log.Line($"Back: {firstLine}; the game replays from record #{first} to #{target}.");
            Target = target;
            _path = prefix + "fight-copy+game";
            _detail = $"from the fight's copy of record #{first}, the decisions to the target replayed in the game";
            return ReplayController.BackGate.Rewound;
        }
        // Inside a fight, why no copy was written back (a load there is the slow path; 0.20.3).
        if (inFight)
            rc.Log.Line($"Back: no copy written back for record #{target}: copy {(FightCopies.HasFight(target) ? "kept" : "none")}, latest before {FightCopies.LatestBefore(target)?.ToString() ?? "none"}, "
                + $"idle {!executor.IsRunning}, at a choice {atChoice}, no-copy rule {noCopy}; {FightCopies.Facts()}.");
        // 5. A load of the latest checkpoint before the target, then the replay to it.
        if (CheckpointFor(rc.Tape, target) is not { } cp)
        {
            rc.Log.Line($"Back: no checkpoint before record #{target} to load.");
            return Failed(rc, target, prefix + "load");
        }
        bool sameRoom = target < here ? SameRoom(rc.Script, target, here) : SameRoom(rc.Script, here, target);
        bool targetInFight = !OnRewardScreen(rc.Script, target) && rc.Script.Records.Any(r => r.Index < target && r.Index > cp.Record && r is BoundaryRecord { Type: BoundaryType.CombatStart });
        path = wrongLook ? "load-screen"
            : !sameRoom ? (target < here ? "load-previous-room" : "load-later-room")
            : OnRewardScreen(rc.Script, here) && targetInFight ? "load-rewards-into-fight"
            : inFight ? "load-in-fight"
            : "load-in-room";
        Target = target;
        _path = prefix + path;
        string which = cp.Point switch
        {
            2 => $"floor {cp.Floor}'s fight end",
            CheckpointLoad.EventFightStartPoint => $"floor {cp.Floor}'s event fight start",
            1 => rc.Tape.Index.Rooms.FirstOrDefault(room => room.Checkpoint == cp.Record) is { } entered ? $"floor {entered.Floor}'s room entry" : $"a room entry from floor {cp.Floor}",
            _ => $"a recording start or resume on floor {cp.Floor}",
        };
        _detail = $"checkpoint #{cp.Record} ({which})" + (targetInFight ? ", the fight replayed to the target" : "");
        rc.Log.Line($"Back: from record #{here} to #{target} by a load ({path}): {_detail}.");
        rc.PendingReload = new Reload(target, cp.Record, cp.Point, prefix + path, here);
        rc.RoomMoveHeld = !settled;
        rc.Stop($"Back to record #{target}: loading checkpoint #{cp.Record}");
        return ReplayController.BackGate.Reload;
    }

    /// <summary>A teammate's choice comes between the two decisions: the game takes its answer once, so a copy from before
    /// it is not replayed over it (see the no-copy rule in <see cref="ToAsync"/>).</summary>
    private static bool TeammateChoiceBetween(ReplayController rc, int from, int to)
    {
        var full = Full(rc);
        return full.Steps.Any(s => s.Role == StepRole.Choice && rc.Script.IsTeammates(s.Record)
            && full.Precedes(from, s.Record.Index) && full.Precedes(s.Record.Index, to));
    }

    private static ReplayController.BackGate Failed(ReplayController rc, int target, string path)
    {
        Target = target;
        _path = path;
        _chainLeft = 0;
        rc.Stop($"Back to record #{target} failed");
        return ReplayController.BackGate.Reload;
    }

    /// <summary>The replay is at the target, the game idle there: the Back's time, row and log line.</summary>
    private static async Task ArriveAsync(ReplayController rc, int target, bool settle = true)
    {
        // A copy written back is of a quiet gate: nothing to wait for. After the game replayed to the target, it settles.
        if (settle) await SettledAsync(rc);
        _settledAt = target;
        double ms = (Stopwatch.GetTimestamp() - _t0) * 1000.0 / Stopwatch.Frequency;
        Target = null;
        TaskHelperRun(ScreenCover.HideAsync());
        rc.Log.Line($"Back: at record #{target} after {ms:0} ms ({_path}; {_detail}).");
        await CheckEnemiesAsync(rc, target);
        if (_case == "overlay-turn")
        {
            string turnLine = $"Turn seek: at {_what} (record #{target}, from #{_from}) after {ms:0} ms by {_path} ({_detail}); {FightCopies.Facts()} kept.";
            rc.Log.Line(turnLine);
            ModEntry.Log(turnLine);
        }
        // A load's replay to the target is a new replay: its step timings are the fast-forward's.
        if (_path.Contains("load", StringComparison.Ordinal))
            foreach (string timing in rc.Timings.Lines()) rc.Log.Line("Back: fast-forward " + timing.TrimStart());
        var done = new Done(Path.GetFileNameWithoutExtension(rc.TapePath), _case, _from, target, _path, ms, _detail);
        Backs.Add(done);
        Write(done);
    }

    /// <summary>What was wrong with the enemies on the screen after the Backs so far (<see cref="EnemyNodes.Differences"/>); the UI check
    /// clears it before each action and fails on it.</summary>
    public static readonly List<string> WrongEnemies = new();

    /// <summary>
    /// After a fight copy was written back: the enemies on the screen are compared with what the copy noted of them (0.43.2).
    /// The state checks see only the model. A difference is logged, and in the unattended check it is a divergence.
    /// </summary>
    private static async Task CheckEnemiesAsync(ReplayController rc, int target)
    {
        if (!_path.EndsWith("fight-copy", StringComparison.Ordinal) || FightCopies.EnemiesAt(target) is not { } noted)
        {
            await SceneCheck.CompareAsync(rc, target, _path);
            return;
        }
        for (int i = 0; i < 3; i++) await rc.NextFrameAsync();
        var wrong = EnemyNodes.Differences(noted);
        // Twice: what flickers by itself differs otherwise each time.
        var look = FightCopies.LookNow();
        if (look.Count > 0)
        {
            await rc.NextFrameAsync();
            wrong.AddRange(look.Intersect(FightCopies.LookNow()));
        }
        await SceneCheck.CompareAsync(rc, target, _path);
        if (wrong.Count == 0) return;
        string what = string.Join("; ", wrong);
        rc.Log.Line($"Back: the enemies on the screen differ from record #{target}'s: {what}.");
        WrongEnemies.Add($"#{target}: {what}");
        if (!Interactive) rc.Divergences.Add(new Divergence(target, 0, "Back screen", what));
    }

    /// <summary>
    /// The game has settled: nothing executing and nothing queued but an action paused for a choice, for a few frames in
    /// a row. The executor alone is idle for a moment between a choice and the action it resumes (29NTCMDF6R1Q #1604: a
    /// copy written back while WAH_KI was still to resume, and the replay parted from the tape there).
    /// </summary>
    private static async Task<bool> SettledAsync(ReplayController rc)
    {
        int held = 0;
        return await rc.WaitUntilAsync(() =>
        {
            // The move out of a rest site or a shop, waiting for the very message this step delivers, gets no further (0.49.1:
            // the 5 s ran out at each).
            bool quiet = rc.AtLeavingMessageTheGameWaitsFor || !RunManager.Instance.ActionExecutor.IsRunning && !GameQueues.QueuedActions().Any(a =>
                a.State != MegaCrit.Sts2.Core.Entities.Actions.GameActionState.GatheringPlayerChoice);
            held = quiet ? held + 1 : 0;
            return held >= 3;
        }, 5);
    }

    private static void TaskHelperRun(Task t) => MegaCrit.Sts2.Core.Helpers.TaskHelper.RunSafely(t);

    private static void Write(Done d)
    {
        try
        {
            if (_file == null)
            {
                _file = $"checks/back-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.tsv";
                WorkDir.AppendLine(_file, "tape\tcase\tfrom\ttarget\tpath\tms\tdetail");
            }
            WorkDir.AppendLine(_file, string.Join("\t", d.Tape, d.Case, d.From, d.Target, d.Path,
                d.Ms.ToString("0.0", CultureInfo.InvariantCulture), d.Detail.Replace('\t', ' ')));
        }
        catch (IOException) { }
    }

    // ---------------------------------------------------------------- the load

    /// <summary>A Back's checkpoint is loading: the game's asset preloads are skipped (<see cref="BackLoadNoPreloads"/>).</summary>
    public static bool Loading { get; private set; }

    /// <summary>The last load's teardown of the run in place (<c>RunManager.CleanUp</c>), for its log line.</summary>
    public static double TeardownMs { get; private set; }

    /// <summary>
    /// A Back by load: the run is torn down in place (as the game's own load of a dropped save does: no main menu), the
    /// checkpoint loads as a seek loads it (<see cref="Seek.RunAsync"/>, target <c>#RECORD</c>) and the new replay runs
    /// from it; it stops at the target (<see cref="AtGateAsync"/>). Returns the seek's result and the new replay.
    /// </summary>
    /// <summary>
    /// The overlay's seek to a point inside a room (a fight's start, its reward screen): a load of the latest checkpoint
    /// before decision <paramref name="target"/> (a fight end's checkpoint lands on the rewards itself), then the replay to
    /// it, as a Back's load goes. Null when no checkpoint comes before it. Timed and written as a Back is (case
    /// <c>overlay-seek</c>).
    /// </summary>
    public static Reload? GoTo(PlaybackTape tape, int target, string path, string @case = "overlay-seek", string what = "")
    {
        if (CheckpointFor(tape, target) is not { } cp) return null;
        _t0 = Stopwatch.GetTimestamp();
        _from = -1;
        _case = @case;
        _what = what;
        _path = path;
        _detail = $"checkpoint #{cp.Record} (point {cp.Point}), the replay to the target";
        _chainLeft = 0;
        Target = target;
        return new Reload(target, cp.Record, cp.Point, path, -1);
    }

    /// <summary>A seek to a point was given up (the load failed): no target is waited for.</summary>
    public static void ForgetTarget() => Target = null;

    public static async Task<SeekResult> ReloadAsync(string tapeCopy, Reload reload, Func<PlaybackTape, Checkpoint, ReplayController> make)
    {
        var r = await LoadInPlaceAsync(tapeCopy, "#" + reload.Checkpoint, make);
        r.Replay?.Log.Line($"Back: loaded checkpoint #{reload.Checkpoint} in {r.Seconds * 1000:0} ms (teardown before it {TeardownMs:0} ms, open {r.OpenMs:0} ms, script {r.MakeMs:0} ms, decode {r.PrepareMs:0} ms, save {r.ReadSaveMs:0} ms, set-up {r.SetUpMs:0} ms, "
            + $"LoadRun {r.LoadRunMs:0} ms, ready {r.ReadyMs:0} ms); replaying to record #{reload.Target}.");
        _detail += $"; load {r.Seconds * 1000:0} ms (LoadRun {r.LoadRunMs:0} ms)";
        return r;
    }

    /// <summary>
    /// The run torn down in place and <paramref name="target"/> (a seek target: a floor or <c>#RECORD</c>) loaded as a
    /// seek loads it, the game's asset preloads skipped: a Back's load, and the overlay's seek to a floor during a replay.
    /// </summary>
    public static async Task<SeekResult> LoadInPlaceAsync(string tapeCopy, string target, Func<PlaybackTape, Checkpoint, ReplayController> make)
    {
        await MovesOverAsync();
        var teardown = Stopwatch.StartNew();
        RunManager.Instance.CleanUp();
        TeardownMs = teardown.Elapsed.TotalMilliseconds;
        Loading = true;
        try { return await Seek.RunAsync(tapeCopy, target, ModEntry.Log, make); }
        finally { Loading = false; }
    }

    private const double ActChangeSeconds = 20, RoomMoveSeconds = 5;

    /// <summary>
    /// Before the teardown: an act change or a room move under way is let finish in the run it belongs to (0.50.13). The game
    /// reads the run anew from <c>RunManager</c> after each of its waits (a fade, the act's assets), so one left running went
    /// on in the run loaded next: it put that run into the next act's map room with the save's gold and decks, and the replay
    /// took its events for its own (COOPACTS01 #1490 to #1488). A room move that waits for a teammate's message gets no
    /// further (<see cref="ReplayController.RoomMoveHeld"/>), nor does an act entry that asks for a pick: not waited for.
    /// </summary>
    private static async Task MovesOverAsync()
    {
        bool Acts() => ActEntry.ChangingActs && ScreenAnswer.FindWaiting() == null;
        bool Rooms() => GameBuild.IsChangingRooms && !ReplayController.LastRoomMoveHeld;
        if (RunManager.Instance.DebugOnlyGetState() == null || !Acts() && !Rooms()) return;
        var tree = (SceneTree)Engine.GetMainLoop();
        var sw = Stopwatch.StartNew();
        while (Acts() && sw.Elapsed.TotalSeconds < ActChangeSeconds || Rooms() && sw.Elapsed.TotalSeconds < RoomMoveSeconds)
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        ModEntry.Log(Acts() || Rooms()
            ? $"Load in place: the party's move was still under way after {sw.Elapsed.TotalSeconds:0.0} s (act change {ActEntry.ChangingActs}, room change {GameBuild.IsChangingRooms}); loading anyway."
            : $"Load in place: waited {sw.Elapsed.TotalMilliseconds:0} ms for the party's move to end in the run it began in.");
    }
}
