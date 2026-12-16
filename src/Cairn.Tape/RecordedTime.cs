#nullable disable
using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Cairn.Tape
{
    /// <summary>
    /// The run's time on a tape, as the player of the run saw it (format spec 5.13, "Reading"), from the tape's two
    /// clocks. The game's own run timer is in the checkpoints' saves (<c>run_time</c>, whole seconds) and in the RunEnd's
    /// history entry; the timing keys (<see cref="RunClock"/>) say how long the recording took, record by record. They
    /// agree on a played run. On a recording of a replay they do not: the replayer makes the game's timer read the
    /// original run's time, so the saves hold that, and the keys hold the replay's pace.
    /// <para>
    /// So the saves say the time, and the keys fill in between two of them where they agree with them (else it runs on
    /// evenly by record number, the records' own times not being on the tape). A function of the record number only, so a
    /// seek, a Back and a turn seek land on their record's time. <see cref="PlayersPace"/> says whether the keys are the
    /// pace the run was played at.
    /// </para>
    /// </summary>
    public sealed class RecordedTime
    {
        /// <summary>Two clocks agree on a stretch within this, or within a twentieth of it: the saves hold whole seconds.</summary>
        private const long ToleranceMs = 2000;
        /// <summary>A stretch shorter than this on both clocks is joined with the next before they are compared.</summary>
        private const long StretchMs = 5000;

        private enum Fill { Even, Keys, KeysThenStep, WentBack }

        private readonly long[] _records;
        private readonly long[] _ms;
        // How the time runs from each anchor to the next.
        private readonly Fill[] _fill;

        /// <summary>The timing keys' clock: the time the recording took.</summary>
        public RunClock Keys { get; }

        /// <summary>Saves (and a RunEnd's entry) with a readable run time, on live records.</summary>
        public int Count => _records.Length;

        /// <summary>True when some save holds a time above 0.</summary>
        public bool SavesHaveTimes { get; }

        /// <summary>
        /// The tape records a replay, so its timing is the replay's: it says so (header key 146), or its saves' times and
        /// its keys disagree on most of it (a replayer that tells the recorder nothing, such as the old Cairn Playback).
        /// </summary>
        public bool OfReplay { get; }

        /// <summary>The timing keys are there and are the pace the run was played at.</summary>
        public bool PlayersPace => Keys.HasTiming && !OfReplay;

        /// <summary>The run's time is known; false on a tape with no timing and no time in its saves, and on a recording of a replay of one.</summary>
        public bool Known => SavesHaveTimes || PlayersPace;

        public RecordedTime(CborValue header, IReadOnlyList<TapeRecord> records)
        {
            Keys = new RunClock(records);
            var at = new List<long>();
            var ms = new List<long>();
            var fill = new List<Fill>();
            int agree = 0, disagree = 0;
            long keysMs = 0, savesMs = 0; // the stretch being compared
            void Compare(bool ended)
            {
                long longer = Math.Max(keysMs, savesMs);
                bool same = Agree(keysMs, savesMs);
                // A short end of a segment says nothing when the clocks agree on it.
                if (longer < StretchMs && (!ended || same)) { if (ended) keysMs = savesMs = 0; return; }
                if (same) agree++; else disagree++;
                keysMs = savesMs = 0;
            }

            bool timed = true, oneSegment = true; // of the live records since the last anchor
            int segment = -1;
            foreach (var r in records)
            {
                if (r.Superseded) continue;
                if (Keys.TimeOf(r.Number) is RecordTime t)
                {
                    if (t.Segment != segment) oneSegment = false;
                    segment = t.Segment;
                }
                else timed = false;
                if (RunTimeOf(r.Value) is not long seconds) continue;
                long now = seconds * 1000;
                if (at.Count > 0)
                {
                    long saves = now - ms[ms.Count - 1], keys = Keys.MsAt(r.Number) - Keys.MsAt(at[at.Count - 1]);
                    bool comparable = timed && oneSegment;
                    if (comparable) { keysMs += keys; savesMs += saves; }
                    Compare(ended: !comparable);
                    fill.Add(saves < 0 ? Fill.WentBack
                        : comparable && Agree(keys, saves) ? Fill.Keys
                        : timed && !oneSegment ? Fill.KeysThenStep
                        : Fill.Even);
                }
                at.Add(r.Number);
                ms.Add(now);
                if (now > 0) SavesHaveTimes = true;
                timed = oneSegment = true;
            }
            Compare(ended: true);
            _records = at.ToArray();
            _ms = ms.ToArray();
            _fill = fill.ToArray();
            OfReplay = ReplayedRun.Of(header) != null || disagree > agree;
        }

        private static bool Agree(long a, long b) => Math.Abs(a - b) <= Math.Max(ToleranceMs, Math.Max(a, b) / 20);

        /// <summary>
        /// The run's time in ms at record <paramref name="number"/>: the first save's before it. After the last save the
        /// player's own timing runs on, and a replay's does not.
        /// </summary>
        public long MsAt(long number)
        {
            if (!SavesHaveTimes) return PlayersPace ? Keys.MsAt(number) : 0;
            int lo = 0, hi = _records.Length - 1, i = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (_records[mid] <= number) { i = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            if (i < 0) return _ms[0];
            long keys = PlayersPace ? Keys.MsAt(number) - Keys.MsAt(_records[i]) : 0;
            if (i == _records.Length - 1) return _ms[i] + keys;
            long span = _ms[i + 1] - _ms[i];
            switch (_fill[i])
            {
                case Fill.WentBack: // a resume to an earlier save: a step
                    return _ms[i] + keys;
                case Fill.Keys:
                    return _ms[i] + Math.Min(span, Keys.MsAt(number) - Keys.MsAt(_records[i]));
                case Fill.KeysThenStep when PlayersPace: // a resume, perhaps after play the tape does not have
                    return _ms[i] + Math.Min(span, keys);
                default:
                    return _ms[i] + span * (number - _records[i]) / (_records[i + 1] - _records[i]);
            }
        }

        /// <summary>The run time in seconds a record holds: a Checkpoint's save's, a RunEnd's history entry's; else null.</summary>
        public static long? RunTimeOf(CborValue record)
        {
            try
            {
                if (record == null || !record.IsMap || record.GetUInt(0) is not ulong kind) return null;
                CborValue json = kind == Kind.RunEnd ? record.Get(11)
                    : kind == Kind.Checkpoint && (record.GetUInt(3) ?? 0) == 0 ? record.Get(4)
                    : null;
                return json != null && json.Type == CborType.Bytes ? RunTimeOfJson(json.Bytes) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>The top-level <c>run_time</c> of the game's save or history JSON, in seconds, or null.</summary>
        public static long? RunTimeOfJson(ReadOnlySpan<byte> json)
        {
            var reader = new Utf8JsonReader(json);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return null;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                bool wanted = reader.ValueTextEquals("run_time");
                if (!reader.Read()) return null;
                if (wanted) return reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out long s) && s >= 0 ? s : null;
                reader.Skip();
            }
            return null;
        }
    }
}
