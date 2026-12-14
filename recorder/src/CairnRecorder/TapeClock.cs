using System.Diagnostics;
using Cairn.Tape;

namespace CairnRecorder;

/// <summary>
/// Decision timing (format spec 5.13, registry 2: record keys 22–28, capability 9), ported from cairn-old-spgn's
/// <c>TapeClock</c> (SPGN E12). Every record gets the ms since the record before it; the local player's decisions get
/// how long the game had been waiting for them. One clock runs per play session (a segment): it starts with a new
/// tape, a resume's Session record or a hand-off's first live record, whose record carries the segment's Unix start.
/// <para>
/// New here: a record's moment is taken when the session makes it (<see cref="Take"/>) and its keys are added when it
/// is written (<see cref="Apply"/>), in tape order. The session holds some records back (a fight end's checkpoint until
/// the fight settles, spec 5.4), and their gaps must still be measured between the moments they stand for.
/// </para>
/// Game-free (the unit tests compile it); "active" time leaves out paused and unfocused time; whole ms from a
/// monotonic clock.
/// </summary>
internal sealed class TapeClock
{
    /// <summary>A local input: when it happened (clock ms) and the think time before it (null when unknown).</summary>
    public readonly record struct Input(long AtMs, long? ThinkMs);

    /// <summary>A record's moment, taken when it was made.</summary>
    public readonly record struct Stamp(long AtMs, long PausedTotal, long UnfocusedTotal, long? ThinkMs, long? InputAtMs,
        (string FastMode, long TimeScale)? Speed);

    private enum Away { No, Paused, Unfocused }

    private readonly Func<long> _nowMs;
    private readonly Func<long> _unixMs;

    private bool _started;
    // Set by StartSegment; written as key 24 on the next record applied.
    private long? _pendingSegmentUnixMs;
    private long _segmentStartMs;
    // The last applied record's moment.
    private long _lastMs, _pausedAtLast, _unfocusedAtLast;

    private bool _paused, _unfocused;
    private Away _away = Away.No;
    private long _awaySinceMs, _pausedTotal, _unfocusedTotal;

    private (string FastMode, long TimeScale)? _speed, _speedWritten;
    private long? _readyActiveMs;

    /// <param name="nowMs">A monotonic clock in ms (tests pass their own).</param>
    /// <param name="unixMs">Wall-clock Unix ms (UTC).</param>
    public TapeClock(Func<long>? nowMs = null, Func<long>? unixMs = null)
    {
        if (nowMs == null)
        {
            var watch = Stopwatch.StartNew();
            nowMs = () => watch.ElapsedMilliseconds;
        }
        _nowMs = nowMs;
        _unixMs = unixMs ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    public long NowMs => _nowMs();
    public bool Started => _started;
    public bool Paused => _paused;
    public bool Unfocused => _unfocused;

    /// <summary>
    /// Starts a segment: the next record applied gets key 24, and its key 23 counts from now. No ready moment is known
    /// until the game next becomes ready for an input.
    /// </summary>
    public void StartSegment()
    {
        long now = _nowMs();
        _started = true;
        _segmentStartMs = now;
        _lastMs = now;
        _pendingSegmentUnixMs = _unixMs();
        _pausedAtLast = PausedTotal(now);
        _unfocusedAtLast = UnfocusedTotal(now);
        _speedWritten = null;
        _readyActiveMs = null;
    }

    /// <summary>The game speed now: fast mode by name, engine time scale in thousandths (key 28 when it changes).</summary>
    public void SetSpeed(string fastMode, long timeScaleMilli) => _speed = (fastMode, timeScaleMilli);

    /// <summary>The game's pause flag changed (the pause menu).</summary>
    public void SetPaused(bool paused) { _paused = paused; UpdateAway(); }

    /// <summary>The game window gained or lost focus.</summary>
    public void SetUnfocused(bool unfocused) { _unfocused = unfocused; UpdateAway(); }

    private void UpdateAway()
    {
        var next = _paused ? Away.Paused : _unfocused ? Away.Unfocused : Away.No;
        if (next == _away) return;
        long now = _nowMs();
        if (_away == Away.Paused) _pausedTotal += now - _awaySinceMs;
        else if (_away == Away.Unfocused) _unfocusedTotal += now - _awaySinceMs;
        _away = next;
        _awaySinceMs = now;
    }

    private long PausedTotal(long now) => _pausedTotal + (_away == Away.Paused ? now - _awaySinceMs : 0);
    private long UnfocusedTotal(long now) => _unfocusedTotal + (_away == Away.Unfocused ? now - _awaySinceMs : 0);
    private long Active(long now) => now - PausedTotal(now) - UnfocusedTotal(now);

    /// <summary>
    /// The game became ready for the local player's next input: a boundary, an action of theirs or of no player
    /// finished, an action paused for their choice, a screen opened or closed, the map opened for the next move.
    /// </summary>
    public void MarkReady()
    {
        if (_started) _readyActiveMs = Active(_nowMs());
    }

    /// <summary>
    /// The local player made an input now: its time and the think time before it. The input is also the next ready
    /// moment (the player can act again).
    /// </summary>
    public Input TakeInput()
    {
        long now = _nowMs();
        long active = Active(now);
        long? think = _readyActiveMs is { } ready ? Math.Max(0, active - ready) : null;
        if (_started) _readyActiveMs = active;
        return new Input(now, think);
    }

    /// <summary>
    /// The moment of a record being made now. <paramref name="input"/> is the local input it stands for (think time,
    /// lag); <paramref name="inputAtMs"/> an input time alone (a teammate's action, as it arrived: lag only).
    /// </summary>
    public Stamp Take(Input? input = null, long? inputAtMs = null)
    {
        long now = _nowMs();
        return new Stamp(now, PausedTotal(now), UnfocusedTotal(now), input?.ThinkMs, input?.AtMs ?? inputAtMs, _speed);
    }

    /// <summary>
    /// Adds the timing keys to <paramref name="record"/> as it is written, records in tape order. Nothing before the
    /// first segment starts. A stamp taken before the segment's start (a record held across it) counts from the start.
    /// </summary>
    public void Apply(CborValue record, Stamp stamp)
    {
        if (!_started || record == null || !record.IsMap) return;
        long at = Math.Max(stamp.AtMs, _segmentStartMs);
        long paused = Math.Max(stamp.PausedTotal, _pausedAtLast), unfocused = Math.Max(stamp.UnfocusedTotal, _unfocusedAtLast);
        if (stamp.ThinkMs is { } think) record.Set(TapeTiming.ThinkKey, CborValue.Int(think));
        long delta = Math.Max(0, at - _lastMs);
        record.Set(TapeTiming.DeltaKey, CborValue.Int(delta));
        if (_pendingSegmentUnixMs is { } unix)
        {
            record.Set(TapeTiming.SegmentStartKey, CborValue.Int(unix));
            _pendingSegmentUnixMs = null;
        }
        // Paused and unfocused shares never exceed the gap (a stamp taken out of order is clamped).
        long p = Math.Min(delta, paused - _pausedAtLast);
        long u = Math.Min(delta - p, unfocused - _unfocusedAtLast);
        if (p > 0) record.Set(TapeTiming.PausedKey, CborValue.Int(p));
        if (u > 0) record.Set(TapeTiming.UnfocusedKey, CborValue.Int(u));
        if (stamp.InputAtMs is { } input && at - input > 0) record.Set(TapeTiming.InputLagKey, CborValue.Int(at - input));
        if (stamp.Speed is { } speed && speed != _speedWritten)
        {
            record.Set(TapeTiming.SpeedKey, CborValue.NewMap().Set(1, speed.FastMode ?? "").Set(2, CborValue.Int(speed.TimeScale)));
            _speedWritten = speed;
        }
        _lastMs = Math.Max(_lastMs, at);
        _pausedAtLast = Math.Max(_pausedAtLast, paused);
        _unfocusedAtLast = Math.Max(_unfocusedAtLast, unfocused);
    }
}
