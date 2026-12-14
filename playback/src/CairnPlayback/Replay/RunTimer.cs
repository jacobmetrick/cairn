using Cairn.Tape;
using CairnPlayback.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Runs;

namespace CairnPlayback;

/// <summary>
/// The game's run timer during a replay and after Take over (docs/DECISION-TIMING.md), ported from cairn-old-spgn's
/// <c>HandOffRunTime</c> (Playback 0.9.43, 0.9.46) onto <see cref="RunClock"/>.
/// <para>
/// A replay sets up a new run or loads a checkpoint, so the game's own <c>RunManager.RunTime</c> is the replay's wall
/// time (loads and fast-forward included) plus the loaded save's time. While Playback drives a timed tape,
/// <see cref="RunTimePatch"/> makes it read the recorded run's time up to the last performed record instead: the
/// tape's key 23 less key 25 over its live records (format spec 5.13), as the game's timer counted it. A function of
/// the record only, so it holds between records and while the replay is paused, and a seek, a Back and a turn seek land
/// on their record's time; between a Back's or seek's load and its replay's start it holds the last value. In recorded
/// tempo (<see cref="ReplaySession.RecordedTempo"/>) it also runs on in real time towards the next decision's
/// recorded time while the replay waits as the player did.
/// </para>
/// At Take over <see cref="HandOff"/> writes that time into the timer's fields; the player's own time adds to it. A tape
/// with no timing (before Cairn Recorder 1.19.0) reads its checkpoints' saves instead (<see cref="SaveClock"/>: their
/// <c>run_time</c> at each checkpoint, run on evenly by record between them), so a route-A re-record of a timed `.spgn`
/// shows the original player's time; one whose saves all hold 0 (a re-record of an untimed `.spgn`) keeps the game's own
/// clock, as before (Playback 0.33.0, docs/DECISION-TIMING.md section 2).
/// </summary>
internal static class RunTimer
{
    private static PlaybackTape? _tape;
    private static RunClock? _clock;
    private static SaveClock? _saveClock;
    private static long _record = -1;
    // Recorded tempo's run-on: from this tick, at most this many ms past the last record's time.
    private static ulong _runOnSince;
    private static long _runOnMs;
    private static long _runOnFrom;

    /// <summary>The clock for <paramref name="tape"/>, built once per tape.</summary>
    internal static RunClock ClockFor(PlaybackTape tape)
    {
        if (_clock == null || _tape == null || !Same(_tape, tape))
        {
            _record = -1;
            _clock = new RunClock(tape.Tape.Records);
            _saveClock = _clock.HasTiming ? null : new SaveClock(tape.Tape.Records);
            _known.Clear();
            _known.Add(tape);
        }
        _tape = tape;
        return _clock;
    }

    // The opened copies already found to be the clock's tape (Same compares their bytes once).
    private static readonly HashSet<PlaybackTape> _known = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The same tape: a seek, its replay and a Back's load each open their own <see cref="PlaybackTape"/> of one copy, so
    /// it is compared by what it holds (its records' count and last record, its header), not by reference.
    /// </summary>
    private static bool Same(PlaybackTape a, PlaybackTape b)
    {
        if (ReferenceEquals(a, b) || (_known.Contains(a) && _known.Contains(b))) return true;
        var ra = a.Tape.Records;
        var rb = b.Tape.Records;
        bool same = ra.Count == rb.Count && a.Tape.Header.SameAs(b.Tape.Header)
            && (ra.Count == 0 || ra[^1].Bytes.AsSpan().SequenceEqual(rb[^1].Bytes));
        if (same && _known.Contains(a)) _known.Add(b);
        else if (same && _known.Contains(b)) _known.Add(a);
        return same;
    }

    /// <summary>A seek opened <paramref name="tape"/> to drive it (the same tape again keeps the shown time until its replay starts).</summary>
    internal static void Use(PlaybackTape tape)
    {
        ClockFor(tape);
        StopRunOn();
    }

    /// <summary>Recorded tempo: the timer runs on in real time for at most <paramref name="ms"/> past the last record.</summary>
    /// <summary>It ends when the replay performs a record (the timer then shows that record's time).</summary>
    internal static void RunOn(long ms)
    {
        Follow();
        _runOnFrom = _record;
        _runOnSince = Godot.Time.GetTicksMsec();
        _runOnMs = Math.Max(0, ms);
    }

    internal static void StopRunOn() => _runOnMs = 0;

    /// <summary>The last performed record of the replay that drives the tape now, or the start of a replay from a checkpoint.</summary>
    private static void Follow()
    {
        if (ReplayController.Active is not { IsStopped: false } rc || _tape == null) return;
        if (!ReferenceEquals(rc.Tape, _tape))
        {
            if (!Same(_tape, rc.Tape)) return;
            _tape = rc.Tape;
        }
        _record = Math.Max(rc.LastPerformedRecordIndex, (rc.Script.StartRecord ?? 0) - 1);
    }

    /// <summary>
    /// The recorded run's time in ms at record <paramref name="record"/> on <paramref name="tape"/>: its timing keys,
    /// else its checkpoints' saves; null when it has neither (the game's own clock applies).
    /// </summary>
    internal static long? RecordedMsAt(PlaybackTape tape, long record)
    {
        var clock = ClockFor(tape);
        return clock.HasTiming ? clock.MsAt(record) : _saveClock is { HasTimes: true } saves ? saves.MsAt(record) : null;
    }

    /// <summary>Where the recorded time comes from, for logs and checks: "timing", "saves" or "none".</summary>
    internal static string SourceOf(PlaybackTape tape) =>
        ClockFor(tape).HasTiming ? "timing" : _saveClock is { HasTimes: true } ? "saves" : "none";

    /// <summary>The recorded run's time in ms the timer shows now, or null when the game's own clock applies.</summary>
    internal static long? ReplayMs()
    {
        if (!PlaybackStatus.Driving || PlaybackStatus.TakenOver || _clock is not { } clock) return null;
        if (!clock.HasTiming && _saveClock is not { HasTimes: true }) return null;
        Follow();
        if (!clock.HasTiming) return _saveClock!.MsAt(_record);
        if (_record != _runOnFrom) _runOnMs = 0;
        long ms = clock.MsAt(_record);
        if (_runOnMs > 0) ms += Math.Min(_runOnMs, (long)(Godot.Time.GetTicksMsec() - _runOnSince));
        return ms;
    }

    /// <summary>
    /// Take over: sets the live run's timer to the recorded time up to the hand-off, so the player's own time adds to
    /// it and the game's pause rules apply again. Returns the seconds set, or null (no timing, or the fields are gone).
    /// </summary>
    internal static long? HandOff(PlaybackTape tape, int lastRecord, Action<string> log)
    {
        StopRunOn();
        var clock = ClockFor(tape);
        if (RecordedMsAt(tape, lastRecord) is not long recordedMs)
        {
            log("Run timer: the tape has no timing (before Cairn Recorder 1.19.0) and its saves hold no time, so the game's own clock goes on.");
            return null;
        }
        try
        {
            long seconds = recordedMs / 1000;
            var rm = RunManager.Instance;
            var t = Traverse.Create(rm);
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            long own = t.Field("_prevSessionRunTime").GetValue<long>() + t.Field("_activeRunTime").GetValue<long>()
                + now - t.Field("_startOfCurrentActiveRunTime").GetValue<long>();
            t.Field("_prevSessionRunTime").SetValue(seconds);
            t.Field("_activeRunTime").SetValue(0L);
            t.Field("_startOfCurrentActiveRunTime").SetValue(now);
            log($"Run timer set to the recorded run's time up to the hand-off: {Format(seconds)} (the replay's own clock was about {Format(own)})" +
                (!clock.HasTiming ? "; from the checkpoints' saves (the tape has no timing)."
                : clock.Untimed > 0 ? $"; {clock.Untimed} of {clock.Timed + clock.Untimed} live records have no time and count nothing." : "."));
            return seconds;
        }
        catch (Exception ex)
        {
            log($"Could not set the run timer at the hand-off: {ex.Message}");
            return null;
        }
    }

    internal static string Format(long s) => $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}";
}

/// <summary>
/// While Playback drives a timed tape, <c>RunManager.RunTime</c> reads the recorded run's time (<see cref="RunTimer"/>).
/// The top bar's <c>NRunTimer</c> reads it once a second; the win time and score read it too, and so does a save's
/// <c>run_time</c>, so a re-record's saves and run history entry carry the original run's time (spec 5.13).
/// </summary>
[HarmonyPatch(typeof(RunManager), nameof(RunManager.RunTime), MethodType.Getter)]
internal static class RunTimePatch
{
    private static void Postfix(ref long __result)
    {
        try
        {
            if (RunTimer.ReplayMs() is long ms) __result = ms / 1000;
        }
        catch
        {
            // Keep the game's own value.
        }
    }
}
