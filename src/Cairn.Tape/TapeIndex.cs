#nullable disable
using System;
using System.Collections.Generic;
using System.Security.Cryptography;

namespace Cairn.Tape
{
    /// <summary>One record of a tape.</summary>
    public sealed class TapeRecord
    {
        /// <summary>Position in the tape, from 0, over every segment and the tail.</summary>
        public long Number;
        /// <summary>Segment index, or -1 for a record read from the tail sidecar.</summary>
        public int Segment;
        /// <summary>Byte offset of the record in its decoded segment (or in the tail's records).</summary>
        public long Offset;
        /// <summary>The record's CBOR encoding as written.</summary>
        public byte[] Bytes;
        /// <summary>Key 0, or -1 when the record is not a map with an unsigned integer key 0 (malformed).</summary>
        public long Kind;
        /// <summary>Undone by a later resume (spec 5.4): kept for analysis, never replayed.</summary>
        public bool Superseded;

        private CborValue _value;
        public CborValue Value => _value ??= CborDecoder.DecodeOne(Bytes);

        internal static TapeRecord Make(long number, int segment, long offset, byte[] bytes)
        {
            var r = new TapeRecord { Number = number, Segment = segment, Offset = offset, Bytes = bytes, Kind = -1 };
            var v = r.Value;
            if (v.IsMap && v.GetUInt(Key.Kind) is ulong k && k <= int.MaxValue) r.Kind = (long)k;
            return r;
        }
    }

    public sealed class SegmentEntry
    {
        public long FileOffset;
        public long FirstRecord;
        public long DecodedLength;
    }

    public sealed class CheckpointEntry
    {
        public long Record;
        public int Segment;
        public long Offset;
        public long Point;
        public long Floor;
    }

    public sealed class RoomEntry
    {
        public long Record;
        public int Segment;
        public long Offset;
        public long Floor;
        public string Room;
        /// <summary>Record number of the room's checkpoint, -1 when there is none.</summary>
        public long Checkpoint;
    }

    /// <summary>The index (spec 4): written in the index chunk on close, or built by the reader from the records of a
    /// file in progress. Lists live (not superseded) checkpoints and room entries only.</summary>
    public sealed class TapeIndex
    {
        public long RecordCount;
        public List<SegmentEntry> Segments = new List<SegmentEntry>();
        public List<CheckpointEntry> Checkpoints = new List<CheckpointEntry>();
        public List<RoomEntry> Rooms = new List<RoomEntry>();
        public byte[] Sha256;
        public bool Repacked;
        public CborValue Claims;
        public CborValue Integrity;
        public CborValue Console;
        /// <summary>Keys this reader does not know, kept as read.</summary>
        public List<KeyValuePair<CborValue, CborValue>> Other = new List<KeyValuePair<CborValue, CborValue>>();

        public CborValue ToCbor()
        {
            var m = CborValue.NewMap();
            m.Set(1, (ulong)RecordCount);
            var segs = CborValue.Arr();
            foreach (var s in Segments)
                segs.Items.Add(CborValue.Arr(CborValue.Int(s.FileOffset), CborValue.Int(s.FirstRecord), CborValue.Int(s.DecodedLength)));
            m.Set(2, segs);
            var cps = CborValue.Arr();
            foreach (var c in Checkpoints)
                cps.Items.Add(CborValue.Arr(CborValue.Int(c.Record), CborValue.Int(c.Segment), CborValue.Int(c.Offset), CborValue.Int(c.Point), CborValue.Int(c.Floor)));
            m.Set(3, cps);
            var rooms = CborValue.Arr();
            foreach (var r in Rooms)
                rooms.Items.Add(CborValue.Arr(CborValue.Int(r.Record), CborValue.Int(r.Segment), CborValue.Int(r.Offset), CborValue.Int(r.Floor),
                    CborValue.Str(r.Room ?? ""), CborValue.Int(r.Checkpoint)));
            m.Set(4, rooms);
            if (Sha256 != null) m.Set(5, CborValue.Bin(Sha256));
            if (Repacked) m.Set(6, CborValue.Bool(true));
            if (Claims != null) m.Set(7, Claims);
            if (Integrity != null) m.Set(9, Integrity);
            if (Console != null) m.Set(132, Console);
            foreach (var o in Other) m.Pairs.Add(o);
            return m;
        }

        /// <summary>The index in an index chunk's payload; <see cref="TapeFormatException"/> for anything else.</summary>
        public static TapeIndex Parse(ReadOnlySpan<byte> payload)
        {
            try { return FromCbor(CborDecoder.DecodeOne(payload, TapeLimits.TapeItems)); }
            catch (CborLimitException e) { throw new TapeLimitException("the index: " + e.Message); }
            // What a value of another type than the index's own gives: no list, a short one, a number out of range.
            catch (Exception e) when (e is CborException || e is NullReferenceException || e is ArgumentException) { throw new TapeFormatException("the index does not parse: " + e.Message); }
        }

        public static TapeIndex FromCbor(CborValue m)
        {
            if (!m.IsMap) throw new TapeFormatException("index is not a map");
            var x = new TapeIndex();
            foreach (var p in m.Pairs)
            {
                if (p.Key.Type != CborType.UInt) { x.Other.Add(p); continue; }
                var v = p.Value;
                switch (p.Key.U)
                {
                    case 1: x.RecordCount = v.AsLong(); break;
                    case 2:
                        foreach (var e in v.Items)
                            x.Segments.Add(new SegmentEntry { FileOffset = e.Items[0].AsLong(), FirstRecord = e.Items[1].AsLong(), DecodedLength = e.Items[2].AsLong() });
                        break;
                    case 3:
                        foreach (var e in v.Items)
                            x.Checkpoints.Add(new CheckpointEntry { Record = e.Items[0].AsLong(), Segment = (int)e.Items[1].AsLong(), Offset = e.Items[2].AsLong(), Point = e.Items[3].AsLong(), Floor = e.Items[4].AsLong() });
                        break;
                    case 4:
                        foreach (var e in v.Items)
                            x.Rooms.Add(new RoomEntry { Record = e.Items[0].AsLong(), Segment = (int)e.Items[1].AsLong(), Offset = e.Items[2].AsLong(), Floor = e.Items[3].AsLong(), Room = e.Items[4].Text, Checkpoint = e.Items[5].AsLong() });
                        break;
                    case 5: x.Sha256 = v.Bytes; break;
                    case 6: x.Repacked = v.IsTrue; break;
                    case 7: x.Claims = v; break;
                    case 9: x.Integrity = v; break;
                    case 132: x.Console = v; break;
                    default: x.Other.Add(p); break;
                }
            }
            return x;
        }
    }

    /// <summary>Builds an index from records in tape order. The writer feeds it as it writes; the reader feeds it what
    /// it decoded. Both get the same index from the same records.</summary>
    public sealed class IndexBuilder : IDisposable
    {
        private readonly IncrementalHash _sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private readonly List<bool> _superseded = new List<bool>();
        /// <summary>The records not superseded, in order: a resume takes them off the end, so however many resumes a tape
        /// claims, they cost no more than its records.</summary>
        private readonly Stack<long> _live = new Stack<long>();
        private readonly CborValue _header;
        private long _lastLiveCheckpoint = -1;
        private long _sessions, _rollbacks, _gaps, _faults, _supersededCount;
        private long _consoleCommands, _consoleNetworked;
        private bool _consoleDebug;
        public readonly TapeIndex Index = new TapeIndex();

        public IndexBuilder(CborValue header) { _header = header; }

        public bool IsSuperseded(long record) => record < _superseded.Count && _superseded[(int)record];

        public void BeginSegment(long fileOffset, long firstRecord) =>
            Index.Segments.Add(new SegmentEntry { FileOffset = fileOffset, FirstRecord = firstRecord });

        public void Add(TapeRecord r)
        {
            if (r.Number != Index.RecordCount) throw new InvalidOperationException("records must be added in order");
            Index.RecordCount++;
            _superseded.Add(false);
            _sha.AppendData(r.Bytes);
            if (r.Segment >= 0 && r.Segment < Index.Segments.Count)
                Index.Segments[r.Segment].DecodedLength = r.Offset + r.Bytes.Length;
            if (r.Kind < 0) { _live.Push(r.Number); return; }
            var v = r.Value;
            switch (r.Kind)
            {
                case Kind.Checkpoint:
                    Index.Checkpoints.Add(new CheckpointEntry
                    {
                        Record = r.Number, Segment = r.Segment, Offset = r.Offset,
                        Point = v.GetInt(Key.CheckpointPoint) ?? 0, Floor = v.GetInt(Key.CheckpointFloor) ?? 0,
                    });
                    _lastLiveCheckpoint = r.Number;
                    break;
                case Kind.Boundary:
                    if (v.GetUInt(Key.BoundaryType) == BoundaryType.RoomEnter)
                        Index.Rooms.Add(new RoomEntry
                        {
                            Record = r.Number, Segment = r.Segment, Offset = r.Offset,
                            Floor = v.GetInt(Key.BoundaryFloor) ?? 0, Room = v.GetText(Key.BoundaryRoom) ?? "",
                            Checkpoint = v.GetInt(Key.BoundaryCheckpoint) ?? _lastLiveCheckpoint,
                        });
                    break;
                case Kind.Session:
                    {
                        _sessions++;
                        ulong resume = v.GetUInt(Key.SessionResume) ?? ResumeKind.Continue;
                        if (v.Get(Key.SessionConsole) is CborValue cs && cs.Get(2) is CborValue dbg && dbg.IsTrue) _consoleDebug = true;
                        if (resume == ResumeKind.Gap) { _gaps++; break; }
                        // In place (spec 5.6): a replay reset the counters without a reload; nothing is undone.
                        if (resume == ResumeKind.InPlace) break;
                        if (resume == ResumeKind.Rollback) _rollbacks++;
                        long from = v.GetInt(Key.SessionFrom) ?? _lastLiveCheckpoint;
                        if (from < 0 || from >= r.Number) break;
                        while (_live.Count > 0 && _live.Peek() > from) { _superseded[(int)_live.Pop()] = true; _supersededCount++; }
                        while (Index.Checkpoints.Count > 0 && Index.Checkpoints[^1].Record > from) Index.Checkpoints.RemoveAt(Index.Checkpoints.Count - 1);
                        while (Index.Rooms.Count > 0 && Index.Rooms[^1].Record > from) Index.Rooms.RemoveAt(Index.Rooms.Count - 1);
                        _lastLiveCheckpoint = from;
                        break;
                    }
                case Kind.Fault: _faults++; break;
                case Kind.ConsoleCommand:
                    _consoleCommands++;
                    if (v.Get(Key.ConsoleNetworked) is CborValue n && n.IsTrue) _consoleNetworked++;
                    if (v.Get(Key.ConsoleDebugOnly) is CborValue d && d.IsTrue) _consoleDebug = true;
                    break;
            }
            _live.Push(r.Number);
        }

        /// <summary>The finished index. <paramref name="claims"/> come from the writer (the run's result); a reader of a
        /// file in progress passes null.</summary>
        public TapeIndex Finish(CborValue claims, bool repacked, bool damaged)
        {
            var x = Index;
            x.Sha256 = _sha.GetHashAndReset();
            x.Repacked = repacked;
            x.Claims = claims;
            bool multiplayer = _header?.Get(Key.HeaderMultiplayer) is CborValue mp && mp.IsTrue;
            bool midRun = _header?.Get(143) != null;
            x.Integrity = CborValue.NewMap()
                .Set(1, (ulong)(_sessions + 1))
                .Set(2, (ulong)_rollbacks)
                .Set(3, (ulong)_supersededCount)
                .Set(4, CborValue.Bool(multiplayer))
                .Set(5, (ulong)_faults)
                .Set(6, CborValue.Bool(_faults > 0 || _gaps > 0 || midRun || damaged))
                .Set(10, (ulong)_gaps);
            var consoleSettings = _header?.Get(Key.HeaderConsole);
            if (consoleSettings != null || _consoleCommands > 0)
            {
                var c = CborValue.NewMap();
                if (consoleSettings?.Get(1) is CborValue full) c.Set(1, full);
                bool debug = _consoleDebug || (consoleSettings?.Get(2) is CborValue hd && hd.IsTrue);
                c.Set(2, CborValue.Bool(debug)).Set(3, (ulong)_consoleCommands).Set(4, (ulong)_consoleNetworked);
                x.Console = c;
            }
            return x;
        }

        public void Dispose() => _sha.Dispose();
    }
}
