#nullable disable
using System;
using System.Collections.Generic;
using System.Text.Json;
using Cairn.Tape;

namespace CairnPlayback.Core
{
    /// <summary>
    /// The run's time on a tape without decision timing (format spec 5.13: before Cairn Recorder 1.19.0), read from its
    /// checkpoints' saves: each live checkpoint's top-level <c>run_time</c> (seconds, as the game's timer had it when the
    /// save was written). <see cref="MsAt"/> is that time at each checkpoint and runs on evenly by record number to the
    /// next one (the record's own time is not on the tape), holding after the last; a checkpoint whose time went back
    /// (a resume to an earlier save) is a step, not a slope. A function of the record number only, as
    /// <see cref="TapeTiming.RunClock"/>, so a seek, a Back and a turn seek land on their record's time.
    /// <para>
    /// A route-A re-record (made by the old Playback replaying a `.spgn` of an old Cairn Recorder 0.3.0 or later) holds
    /// the original player's time in its saves, because the old Playback drove the game's timer from the `.spgn`'s
    /// timing while the new Recorder recorded; a hand-played tape of Recorder 1.18.0 or earlier holds its own. A
    /// re-record of an untimed `.spgn` holds 0 in every save: <see cref="HasTimes"/> is false and the game's own clock
    /// applies (docs/DECISION-TIMING.md section 2).
    /// </para>
    /// No game types here, so <c>tools/Playback.Check</c> tests it outside the game.
    /// </summary>
    public sealed class SaveClock
    {
        private readonly long[] _records;
        private readonly long[] _ms;

        /// <summary>Live checkpoints with a readable <c>run_time</c>.</summary>
        public int Count => _records.Length;

        /// <summary>True when some checkpoint's save holds a time above 0.</summary>
        public bool HasTimes { get; }

        public SaveClock(IReadOnlyList<Cairn.Tape.TapeRecord> records)
        {
            var at = new List<long>();
            var ms = new List<long>();
            foreach (var r in records)
            {
                if (r.Superseded || r.Kind != Kind.Checkpoint) continue;
                if (RunTimeOf(r.Value) is not long seconds) continue;
                at.Add(r.Number);
                ms.Add(seconds * 1000);
                if (seconds > 0) HasTimes = true;
            }
            _records = at.ToArray();
            _ms = ms.ToArray();
        }

        /// <summary>The run's time in ms at record <paramref name="number"/>; the first checkpoint's before it, 0 with none.</summary>
        public long MsAt(long number)
        {
            if (_records.Length == 0) return 0;
            int lo = 0, hi = _records.Length - 1, i = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (_records[mid] <= number) { i = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            if (i < 0) return _ms[0];
            if (i == _records.Length - 1 || _ms[i + 1] < _ms[i]) return _ms[i];
            long span = _records[i + 1] - _records[i];
            return _ms[i] + (_ms[i + 1] - _ms[i]) * (number - _records[i]) / span;
        }

        /// <summary>The checkpoint's save's top-level <c>run_time</c> in seconds, or null (no save, another encoding, no such field).</summary>
        public static long? RunTimeOf(CborValue checkpoint)
        {
            try
            {
                if (checkpoint == null || !checkpoint.IsMap || (checkpoint.GetUInt(3) ?? 0) != 0) return null;
                var save = checkpoint.Get(4);
                if (save == null || save.Type != CborType.Bytes) return null;
                return RunTimeOfSave(save.Bytes);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>The top-level <c>run_time</c> of the game's save JSON, in seconds, or null.</summary>
        public static long? RunTimeOfSave(ReadOnlySpan<byte> json)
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
