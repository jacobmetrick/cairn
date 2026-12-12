using CairnPlayback.Core;
using System.Diagnostics;
using System.Globalization;
using Godot;

namespace CairnPlayback;

/// <summary>
/// Where a replay's time goes, step by step: wall time and frames per kind of step (an action by its type, else the
/// record's role and kind), logged as one table when the replay ends or stops (<c>step timings</c>). The old Playback's
/// <c>StepTimings</c> (cairn-old-spgn, FAST-HEADLESS.md "Where the time goes now") did the same.
/// </summary>
internal sealed class StepTimings
{
    private sealed class Row
    {
        public int Count;
        public double Ms;
        public long Frames;
        public double MaxMs;
    }

    private readonly Dictionary<string, Row> _rows = new(StringComparer.Ordinal);
    private long _t0;
    private ulong _f0;
    private readonly Stopwatch _all = new();
    private ulong _framesAll0;

    public void Begin()
    {
        if (!_all.IsRunning) { _all.Start(); _framesAll0 = Engine.GetProcessFrames(); }
        _t0 = Stopwatch.GetTimestamp();
        _f0 = Engine.GetProcessFrames();
    }

    public void End(ReplayStep step) =>
        End(step.Record is ActionRecord a ? a.TypeName : $"{step.Role} {step.Record.GetType().Name.Replace("Record", "")}");

    public void End(string key)
    {
        double ms = (Stopwatch.GetTimestamp() - _t0) * 1000.0 / Stopwatch.Frequency;
        long frames = (long)(Engine.GetProcessFrames() - _f0);
        if (!_rows.TryGetValue(key, out var row)) _rows[key] = row = new Row();
        row.Count++;
        row.Ms += ms;
        row.Frames += frames;
        row.MaxMs = Math.Max(row.MaxMs, ms);
    }

    /// <summary>One line per kind, the slowest first; empty when no step ran.</summary>
    public IEnumerable<string> Lines()
    {
        if (_rows.Count == 0) yield break;
        double total = _rows.Values.Sum(r => r.Ms);
        long frames = (long)(Engine.GetProcessFrames() - _framesAll0);
        var ci = CultureInfo.InvariantCulture;
        yield return string.Format(ci, "Step timings: {0} steps, {1:0} ms in steps of {2:0} ms wall, {3} frames ({4:0.0} ms a frame):",
            _rows.Values.Sum(r => r.Count), total, _all.Elapsed.TotalMilliseconds, frames, frames > 0 ? _all.Elapsed.TotalMilliseconds / frames : 0);
        foreach (var (key, r) in _rows.OrderByDescending(kv => kv.Value.Ms))
            yield return string.Format(ci, "  {0}: {1} steps, {2:0} ms ({3:0.0} ms, {4:0.0} frames each; max {5:0} ms)",
                key, r.Count, r.Ms, r.Ms / r.Count, (double)r.Frames / r.Count, r.MaxMs);
    }
}
