#nullable disable
using System;
using System.Collections.Generic;

namespace Cairn.Tape
{
    /// <summary>
    /// When a record was written, in its clock segment (format spec 5.13, registry 2: keys 22–28). <see cref="Ms"/>
    /// counts from the segment's start, which was at <see cref="SegmentStartUnixMs"/> on the recording computer's clock.
    /// </summary>
    public struct RecordTime
    {
        /// <summary>0 for the tape's first timed segment, then 1, 2, … (a new run, a resume or a hand-off starts one).</summary>
        public int Segment;
        /// <summary>Ms from the segment's start to this record.</summary>
        public long Ms;
        /// <summary>Key 23: ms since the previous record of the segment (since the segment's start on its first).</summary>
        public long DeltaMs;
        /// <summary>Key 24 of the segment's first record: when the segment started, Unix ms (UTC).</summary>
        public long SegmentStartUnixMs;
        /// <summary>Key 22, on the local player's decisions: active ms the game had been waiting for this input.</summary>
        public long? ThinkMs;
        /// <summary>Key 25: of <see cref="DeltaMs"/>, ms with the game paused.</summary>
        public long PausedMs;
        /// <summary>Key 26: of <see cref="DeltaMs"/>, ms with the window unfocused and the game not paused.</summary>
        public long UnfocusedMs;
        /// <summary>Key 27: ms between the input this record stands for and the record.</summary>
        public long InputLagMs;
        /// <summary>Key 28 key 1 in effect (carried forward in the segment): <c>Normal</c>, <c>Fast</c>, <c>Instant</c>.</summary>
        public string FastMode;
        /// <summary>Key 28 key 2 in effect: the engine time scale in thousandths (1000 = normal).</summary>
        public long? TimeScaleMilli;

        /// <summary>The record's wall-clock time, Unix ms (UTC).</summary>
        public long UnixMs => SegmentStartUnixMs + Ms;

        /// <summary>Of <see cref="DeltaMs"/>, the time the player was there: not paused, window focused.</summary>
        public long ActiveMs => Math.Max(0, DeltaMs - PausedMs - UnfocusedMs);

        /// <summary>Of <see cref="DeltaMs"/>, what the game's run timer counts: everything but the pause menu.</summary>
        public long RunMs => Math.Max(0, DeltaMs - PausedMs);
    }

    /// <summary>
    /// Decision timing (format spec 5.13): every record a timing recorder writes carries key 23, the ms since the record
    /// before it; a segment's first record also key 24, its start in Unix ms. A record without key 23 is untimed and ends
    /// the segment it is in; records with key 23 after it are untimed too until one with key 24 starts a new segment.
    /// </summary>
    public static class TapeTiming
    {
        public const ulong ThinkKey = 22, DeltaKey = 23, SegmentStartKey = 24, PausedKey = 25, UnfocusedKey = 26, InputLagKey = 27, SpeedKey = 28;

        /// <summary>The capability flag that promises the keys (registry 6).</summary>
        public const ulong Capability = 9;

        private static long? Key(CborValue r, ulong key) => r != null && r.IsMap && r.Get(key) is CborValue v && v.IsUInt ? (long)Math.Min(v.U, long.MaxValue) : null;

        /// <summary>Key 23 of a record, or null when it is untimed.</summary>
        public static long? DeltaMs(TapeRecord r) => Key(r?.Value, DeltaKey);

        /// <summary>Each record's time, or null for a record outside any timed segment; same order and length as <paramref name="records"/>.</summary>
        public static RecordTime?[] Times(IReadOnlyList<TapeRecord> records)
        {
            var times = new RecordTime?[records.Count];
            int segment = -1;
            bool inSegment = false;
            long start = 0, ms = 0;
            string fastMode = null;
            long? timeScale = null;
            for (int i = 0; i < records.Count; i++)
            {
                var v = records[i].Value;
                if (Key(v, DeltaKey) is not long delta) { inSegment = false; continue; }
                if (Key(v, SegmentStartKey) is long unix)
                {
                    segment++;
                    inSegment = true;
                    start = unix;
                    ms = 0;
                    fastMode = null;
                    timeScale = null;
                }
                if (!inSegment) continue;
                ms += delta;
                if (v.Get(SpeedKey) is CborValue speed && speed.IsMap)
                {
                    fastMode = speed.GetText(1);
                    timeScale = speed.GetInt(2);
                }
                times[i] = new RecordTime
                {
                    Segment = segment, Ms = ms, DeltaMs = delta, SegmentStartUnixMs = start, ThinkMs = Key(v, ThinkKey),
                    PausedMs = Key(v, PausedKey) ?? 0, UnfocusedMs = Key(v, UnfocusedKey) ?? 0, InputLagMs = Key(v, InputLagKey) ?? 0,
                    FastMode = fastMode, TimeScaleMilli = timeScale,
                };
            }
            return times;
        }

        /// <summary>True when any record is timed.</summary>
        public static bool HasTiming(IReadOnlyList<TapeRecord> records)
        {
            var times = Times(records);
            foreach (var t in times) if (t != null) return true;
            return false;
        }
    }

    /// <summary>
    /// Header key 146 (registry 1.3, spec 5.13): the run a recording replayed. A tape recorded while a replayer drove
    /// the run (a re-record) has the replay's own start time in run params key 9 and the replay's pace in its timing;
    /// this keeps the original's start beside it.
    /// </summary>
    public sealed class ReplayedRun
    {
        public const ulong HeaderKey = 146;

        /// <summary>Index claims key 5 (spec 4): the run's start time as it ended, when the header's is another.</summary>
        public const ulong ClaimsStartTime = 5;

        /// <summary>1: the replayed run's start time (its own key 146 key 1, else its run params key 9), Unix seconds; 0 when unknown.</summary>
        public long StartTime;
        /// <summary>2: the replayed tape's file name, or null.</summary>
        public string TapeName;

        public CborValue ToCbor()
        {
            var m = CborValue.NewMap();
            if (StartTime > 0) m.Set(1, (ulong)StartTime);
            if (!string.IsNullOrEmpty(TapeName)) m.Set(2, TapeName);
            return m;
        }

        /// <summary>The header's key 146, or null.</summary>
        public static ReplayedRun Of(CborValue header)
        {
            var v = header?.Get(HeaderKey);
            if (v == null || !v.IsMap) return null;
            return new ReplayedRun { StartTime = v.GetInt(1) ?? 0, TapeName = v.GetText(2) };
        }

        /// <summary>
        /// The start time of the run a tape is of, as the game named its history file: a replayed run's original
        /// (key 146 key 1), else the one it ended with (<paramref name="claims"/> key 5, a co-op joiner's tape that went on from
        /// the host's save), else run params key 9; 0 when there is none.
        /// </summary>
        public static long OriginalStartTime(CborValue header, CborValue claims = null)
        {
            if (Of(header) is ReplayedRun r && r.StartTime > 0) return r.StartTime;
            if (claims?.GetInt(ClaimsStartTime) is long ended && ended > 0) return ended;
            var run = header?.Get(5);
            return run != null && run.IsMap && run.GetInt(9) is long start && start > 0 ? start : 0;
        }
    }

    /// <summary>
    /// The run's time as the game's run timer counted it, per record (format spec 5.13, "Reading"): the timed records'
    /// key 23 less key 25 (the game's timer stops for the pause menu), summed over the live records in order. Records a
    /// resume superseded count nothing: the game's timer went back to the loaded save's time there. Untimed records
    /// count nothing. Built once per tape; <see cref="MsAt"/> is a function of the record number only, so a seek, a
    /// Back or a turn seek lands on its record's time.
    /// </summary>
    public sealed class RunClock
    {
        private readonly long[] _numbers;
        private readonly long[] _runMs;
        private readonly long[] _activeMs;
        private readonly RecordTime?[] _times;

        /// <summary>Live records with a time, and without.</summary>
        public int Timed { get; }
        public int Untimed { get; }

        public RunClock(IReadOnlyList<TapeRecord> records)
        {
            _times = TapeTiming.Times(records);
            _numbers = new long[records.Count];
            _runMs = new long[records.Count];
            _activeMs = new long[records.Count];
            long run = 0, active = 0;
            for (int i = 0; i < records.Count; i++)
            {
                if (!records[i].Superseded)
                {
                    if (_times[i] is RecordTime t) { run += t.RunMs; active += t.ActiveMs; Timed++; }
                    else Untimed++;
                }
                _numbers[i] = records[i].Number;
                _runMs[i] = run;
                _activeMs[i] = active;
            }
        }

        /// <summary>True when any live record is timed.</summary>
        public bool HasTiming => Timed > 0;

        private int Find(long number)
        {
            int lo = 0, hi = _numbers.Length - 1, found = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (_numbers[mid] <= number) { found = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return found;
        }

        /// <summary>The run's time in ms over the records up to <paramref name="number"/> (inclusive); 0 before the first.</summary>
        public long MsAt(long number) { int i = Find(number); return i < 0 ? 0 : _runMs[i]; }

        /// <summary>Like <see cref="MsAt"/>, but the time the player was there (paused and unfocused time left out).</summary>
        public long ActiveMsAt(long number) { int i = Find(number); return i < 0 ? 0 : _activeMs[i]; }

        /// <summary>The time of record <paramref name="number"/>, or null when it has none.</summary>
        public RecordTime? TimeOf(long number) { int i = Find(number); return i >= 0 && _numbers[i] == number ? _times[i] : null; }

        /// <summary>
        /// The recorded gap from record <paramref name="after"/> to record <paramref name="to"/> (exclusive, inclusive),
        /// in ms: what the run's time counted (pauses out), with the paused and unfocused ms between them apart.
        /// </summary>
        public (long RunMs, long PausedMs, long UnfocusedMs, long ActiveMs) Gap(long after, long to)
        {
            int a = Find(after), b = Find(to);
            if (b < 0 || b <= a) return (0, 0, 0, 0);
            long paused = 0, unfocused = 0;
            for (int i = Math.Max(0, a + 1); i <= b; i++)
                if (_times[i] is RecordTime t) { paused += t.PausedMs; unfocused += t.UnfocusedMs; }
            long run = _runMs[b] - (a < 0 ? 0 : _runMs[a]);
            long active = _activeMs[b] - (a < 0 ? 0 : _activeMs[a]);
            return (run, paused, unfocused, active);
        }
    }
}
