using System.Diagnostics;
using CairnPlayback.Core;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Runs;

namespace CairnPlayback;

/// <summary>What one seek did, for the check line and the seek measure.</summary>
internal sealed class SeekResult
{
    /// <summary>clean (landed and the run matches the checkpoint), 1-divergences (landed on something else), stuck
    /// (the room never became ready), refused (nothing to load).</summary>
    public string Result = "refused";
    public string Detail = "";
    public int Floor;
    public long Record = -1;
    public double Seconds;
    public double OpenMs, MakeMs, PrepareMs, ReadSaveMs, SetUpMs, LoadRunMs, ReadyMs;
    public string Room = "";
    /// <summary>The replay made before the load (<see cref="Seek.RunAsync"/>'s <c>replay</c>), ready to run once the
    /// seek is clean; null when none was asked for or the seek did not get as far as the load.</summary>
    public ReplayController? Replay;
}

/// <summary>
/// Seek to a room by its checkpoint (design 11.1, GAME-SEEK.md (c) with the saves in the tape): open the tape and its
/// index, take the floor's room checkpoint, load its save as the game's Continue does (<see cref="CheckpointLoad"/>),
/// and wait until the room is ready for the first decision. The time is from opening the tape to that moment, the same
/// span the old Playback's seek measure took (its first log line to its first step).
/// </summary>
internal static class Seek
{
    public const double ReadyTimeoutSeconds = 60;

    /// <param name="target">A floor, <c>last</c>, or <c>start</c> (the tape's first room).</param>
    /// <param name="replay">When given, makes the replay of the records after the checkpoint
    /// (<see cref="ReplayController"/>); it is prepared before the load and set up with the run.</param>
    public static async Task<SeekResult> RunAsync(string tapeCopy, string target, Action<string> log,
        Func<PlaybackTape, Checkpoint, ReplayController>? replay = null)
    {
        var r = new SeekResult();
        var total = Stopwatch.StartNew();
        PlaybackStatus.Driving = true;
        PlaybackStatus.TakenOver = false;
        // A replay keeps its own speed on from before the seek to its end (CheckRun).
        using var speed = SeekSpeed.Current == null ? new SeekSpeed() : null;
        PlaybackTape tape;
        try { tape = TapeFiles.Open(tapeCopy); }
        catch (Exception ex) { r.Detail = $"the tape could not be read: {ex.Message}"; return r; }
        r.OpenMs = tape.OpenMs;
        PlaybackStatus.SetReplayed(tape.Tape, Path.GetFileName(tapeCopy));
        RunTimer.Use(tape);
        log($"Run timer: the recorded time comes from {RunTimer.SourceOf(tape) switch
        {
            "timing" => "the checkpoints' saves and the tape's decision timing",
            "saves" => $"the checkpoints' saves ({(RunTimer.ClockFor(tape).OfReplay ? "the tape records a replay: its timing is not the player's" : "the tape has no timing")})",
            _ => "nowhere (no timing of the player's, every save at 0): the game's own clock",
        }}.");
        if (tape.Tape.Damaged) log($"the tape reports damage: {string.Join("; ", tape.Tape.Problems.Where(p => p.Damage))}");
        // A co-op seat's tape loads as the host of an empty lobby whose other players are the tape (ReplayHostService).
        if (tape.Multiplayer && tape.LocalNetId == null) { r.Detail = "a co-op tape that does not say whose seat recorded it (header key 142)"; return r; }
        // "#RECORD": that checkpoint itself (a gap's point-0 checkpoint, which a replay goes on from: CheckRun).
        long? byRecord = target.StartsWith('#') && long.TryParse(target[1..], out long rec) ? rec : null;
        var byRecordEntry = byRecord is { } want ? tape.Index.Checkpoints.FirstOrDefault(c => c.Record == want) : null;
        int floor = byRecord != null ? RoomFloorOf(tape, byRecord.Value)
            : target.Equals("last", StringComparison.OrdinalIgnoreCase) ? tape.LastFloor
            : target.Equals(SeekTargets.Start, StringComparison.OrdinalIgnoreCase) ? tape.Floors.FirstOrDefault()
            : int.TryParse(target, out int f) ? f : 0;
        r.Floor = floor;
        var entry = byRecord != null ? byRecordEntry : tape.FindRoom(floor);
        if (byRecord != null && entry == null) { r.Detail = $"no live checkpoint at record #{byRecord}"; return r; }
        if (entry == null)
        {
            r.Detail = tape.Floors.Count == 0 ? "the tape holds no room checkpoint" : $"no room checkpoint at floor {floor} (the tape has floors {tape.Floors.Min()}-{tape.LastFloor})";
            return r;
        }
        Checkpoint cp;
        try { cp = tape.Load(entry); }
        catch (Exception ex) { r.Detail = $"checkpoint #{entry.Record}: {ex.Message}"; return r; }
        r.Record = cp.Record;
        if (cp.Point == 2 && (!tape.FightEndLeftoversSettled || cp.Leftovers.Values.Any(l => l.Phase != 0)) && LeftoversAfterFightEnd(tape, cp) is { } later)
        {
            log($"checkpoint #{cp.Record} is a fight's end: the last fight's leftovers from checkpoint #{later.Record}, the room's next save");
            cp.Leftovers = later.Leftovers;
        }
        var expected = SaveFacts.FromSaveJson(cp.SaveJson);
        if (!string.IsNullOrEmpty(tape.Seed) && !string.IsNullOrEmpty(expected.Seed) && expected.Seed != tape.Seed)
        {
            r.Detail = $"checkpoint #{cp.Record}'s save is of seed {expected.Seed}, the tape's header says {tape.Seed}";
            return r;
        }
        log($"seek to floor {floor}: checkpoint #{cp.Record} (point {cp.Point}), tape read and indexed in {r.OpenMs:0.0} ms");

        if (replay != null)
        {
            var prep = Stopwatch.StartNew();
            try { r.Replay = replay(tape, cp); r.MakeMs = prep.Elapsed.TotalMilliseconds; r.Replay.Prepare(); r.PrepareMs = prep.Elapsed.TotalMilliseconds - r.MakeMs; }
            catch (Exception ex) { r.Replay?.Stop("not started"); r.Replay = null; r.Detail = $"the replay could not start: {ex.Message}"; return r; }
        }
        var t = new CheckpointLoad.Timings();
        RunState state;
        try { state = await CheckpointLoad.LoadAsync(cp, t, log, r.Replay == null ? null : r.Replay.AfterSetUp, SeatChoice.Local(tape, expected.Players.Select(p => p.NetId).ToList()), tape.RoomsEnteredAtMapPoint(cp.Record)); }
        catch (Exception ex)
        {
            // The line is shown: a reason of our own as it is, what the game threw with its name.
            r.Detail = ex is InvalidDataException or TimeoutException ? $"the save of checkpoint #{cp.Record} was not loaded: {ex.Message}"
                : $"checkpoint #{cp.Record} did not load: {ex.GetType().Name}: {ex.Message}";
            ModEntry.LogError(ex.ToString());
            r.Result = RunManager.Instance.DebugOnlyGetState() != null ? "stuck" : "refused";
            return r;
        }
        r.ReadSaveMs = t.ReadSaveMs;
        r.SetUpMs = t.SetUpMs;
        r.LoadRunMs = t.LoadRunMs;
        var ready = Stopwatch.StartNew();
        bool isReady = await WaitReadyAsync(state, ReadyTimeoutSeconds);
        r.ReadyMs = ready.Elapsed.TotalMilliseconds;
        r.Seconds = total.Elapsed.TotalSeconds;
        r.Room = state.CurrentRoom?.GetType().Name ?? "no room";
        string phases = $"open {r.OpenMs:0} ms, save {r.ReadSaveMs:0} ms, set-up {r.SetUpMs:0} ms, LoadRun {r.LoadRunMs:0} ms, ready {r.ReadyMs:0} ms";
        if (!isReady)
        {
            r.Result = "stuck";
            r.Detail = $"floor {floor} loaded from checkpoint #{cp.Record}, but the room ({r.Room}) was not ready for a decision after {ReadyTimeoutSeconds:0} s; {phases}";
            return r;
        }
        var problems = new List<string>();
        if (state.TotalFloor != floor && byRecord == null) problems.Add($"the run is on floor {state.TotalFloor}");
        if (byRecord != null) r.Floor = floor = state.TotalFloor;
        // The run as set up from the save must match it; what the room's entry then changed is noted, not a mismatch
        // (room-entered hooks run inside the room's Enter: Lord's Parasol buys a shop's whole stock, 9LJM56441HVB floor 46).
        var (mismatches, notes) = expected.Compare(t.BeforeRoom ?? CheckpointLoad.LiveFacts(state));
        problems.AddRange(mismatches);
        if (t.BeforeRoom != null)
            notes.AddRange(expected.Compare(CheckpointLoad.LiveFacts(state)).Mismatches.Select(m => $"after the room's entry: {m}"));
        r.Result = problems.Count == 0 ? "clean" : $"{problems.Count}-divergences";
        r.Detail = (problems.Count == 0 ? $"seek to floor {floor} ({r.Room}) from checkpoint #{cp.Record} in {r.Seconds:0.00} s"
                : $"seek to floor {floor} from checkpoint #{cp.Record} landed on a different run state: {string.Join("; ", problems)}")
            + (notes.Count > 0 ? $" (noted: {string.Join("; ", notes)})" : "") + $"; {phases}";
        return r;
    }

    /// <summary>
    /// A fight-end checkpoint's (point 2, which only a Back loads) last-fight leftovers (key 6) can be from before the
    /// game's last change to them: a fight won in the enemies' turn counts the turn up after the save (29NTCMDF6R1Q
    /// #1265 says turn 2, the room's next save #1275 turn 3; the replay's first checksum leaving the next room
    /// differed). The room's next checkpoint (its way out, before any other fight: a room holds one) has them as the
    /// recording had them once the fight was over. Null when there is none, or it carries no key 6. Only for tapes from
    /// before Cairn Recorder 1.6.0, which reads key 6 once the fight's end settles (<see cref="PlaybackTape.FightEndLeftoversSettled"/>), and for
    /// a player still in a turn phase there: a fight won inside its first turn start, by a console command typed then (0.50.12).
    /// </summary>
    private static Checkpoint? LeftoversAfterFightEnd(PlaybackTape tape, Checkpoint fightEnd)
    {
        var next = tape.Index.Checkpoints.Where(c => c.Record > fightEnd.Record).OrderBy(c => c.Record).FirstOrDefault();
        if (next is not { Point: 0 or 1 }) return null;
        try { return tape.Load(next) is { Leftovers.Count: > 0 } later ? later : null; }
        catch (Exception) { return null; }
    }

    /// <summary>The floor of the room a checkpoint's save opens: the room entry naming it (Boundary key 41), else its own.</summary>
    private static int RoomFloorOf(PlaybackTape tape, long record) =>
        tape.Index.Rooms.FirstOrDefault(room => room.Checkpoint == record)?.Floor is { } f ? (int)f
            : (int)(tape.Index.Checkpoints.FirstOrDefault(c => c.Record == record)?.Floor ?? 0);

    /// <summary>
    /// The room is up and the game waits for a decision: no room change under way, nothing executing, and in a fight
    /// the player's turn with actions allowed. Held for a few frames, so a fight that starts a frame after the room
    /// loads is not missed.
    /// </summary>
    private static async Task<bool> WaitReadyAsync(RunState state, double timeoutSeconds)
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        var deadline = Stopwatch.StartNew();
        int held = 0, frames = 0;
        bool ready = false;
        using (WaitWatch.Begin("seek: the loaded room ready for a decision (Seek.WaitReadyAsync)"))
        {
            while (deadline.Elapsed.TotalSeconds < timeoutSeconds)
            {
                bool ok;
                try { ok = IsReady(state); }
                catch { ok = false; }
                held = ok ? held + 1 : 0;
                if (held >= 3) { ready = true; break; }
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                frames++;
            }
        }
        // 0.21.1: a slow or failed wait says what the room was doing (WaitWatch).
        if (WaitWatch.Report("seek: the loaded room ready for a decision", ready, deadline.Elapsed.TotalSeconds, frames, timeoutSeconds) is { } report)
            ModEntry.Log(report + " Game: " + WaitWatch.GameState());
        return ready;
    }

    private static bool IsReady(RunState state)
    {
        var rm = RunManager.Instance;
        if (GameBuild.IsChangingRooms || rm.ActionExecutor.IsRunning || state.CurrentRoom == null) return false;
        var cm = CombatManager.Instance;
        // A room entry into a fight is ready once the fight is on. A fight's end (a gap's point-0 checkpoint can be one:
        // the reload of a combat-end save, CheckRun) loads the room pre-finished, with no fight.
        if (!cm.IsInProgress) return state.CurrentRoom is not MegaCrit.Sts2.Core.Rooms.CombatRoom || state.CurrentRoom.IsPreFinished;
        if (cm.EndingPlayerTurnPhaseOne || cm.EndingPlayerTurnPhaseTwo || cm.PlayerActionsDisabled) return false;
        return cm.DebugOnlyGetState()?.CurrentSide == CombatSide.Player;
    }
}
