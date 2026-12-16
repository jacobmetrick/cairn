#nullable disable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Cairn.Tape;

namespace CairnPlayback.Core
{
    /// <summary>
    /// A `.cairn` tape opened for playback: the whole file (and its `.tail` sidecar, when one is beside it) read through
    /// the one reader (`src/Cairn.Tape`), with its index: the stored one on a closed tape, the built one on a tape in
    /// progress. No game types here, so <c>tools/Playback.Check</c> tests it outside the game.
    /// </summary>
    public sealed partial class PlaybackTape
    {
        public string Path { get; private set; }
        public Tape Tape { get; private set; }
        /// <summary>Milliseconds to read the file, decode its body and build or load the index.</summary>
        public double OpenMs { get; private set; }

        public TapeIndex Index => Tape.Index;
        public string Seed => TapeText.Plain(Tape.Header.GetText(1), 100);
        public string GameVersion => TapeText.Plain(Tape.Header.GetText(2), 40);
        public bool Multiplayer => Tape.Header.Get(Key.HeaderMultiplayer) is CborValue m && m.IsTrue;
        /// <summary>Co-op: the net ID of the player whose machine recorded the tape (header key 142). Never print it:
        /// on a Steam run it is a Steam ID.</summary>
        public ulong? LocalNetId => Tape.Header.GetUInt(142);

        /// <summary>The producer (header key 6, <c>[name, version]</c>), or null.</summary>
        public (string Name, Version Version)? Recorder =>
            Tape.Header.Get(6) is { IsArray: true, Items: { Count: >= 2 } items } && items[0].Text is { } name
            && Version.TryParse(items[1].Text ?? "", out var v) ? (name, v) : null;

        /// <summary>
        /// A fight-end checkpoint's key 6 is the players' combat state once the fight's end settled: Cairn Recorder
        /// 1.6.0 on. Earlier ones read it at the save, before a fight won as the enemies' turn ends counts the turn up
        /// (29NTCMDF6R1Q #1265), so a load of one takes the room's next checkpoint's key 6 instead.
        /// </summary>
        public bool FightEndLeftoversSettled =>
            Recorder is { } r && (r.Name != "cairn-recorder" || r.Version >= new Version(1, 6, 0));

        // Opening a tape by its OS path (Open(string), OpenCached(string)) is in tools/Playback.Check (TapeFilesOnDisk.cs):
        // the mod reads tapes through its storage (the game side's TapeFiles), never by path.

        /// <summary>A tape already read (and its tail, or null); <paramref name="path"/> is its location, for messages.</summary>
        public static PlaybackTape Open(byte[] file, byte[] tail, string path, Stopwatch since = null)
        {
            since ??= Stopwatch.StartNew();
            var tape = TapeReader.Read(file, tail);
            // What is worked out room by room (the floor strip, the seeks) costs more than the records do. Largest seen: 46 rooms.
            if (tape.Index.Rooms.Count > MaxRooms || tape.Index.Checkpoints.Count > MaxCheckpoints)
                throw new InvalidDataException($"the tape holds {tape.Index.Rooms.Count} rooms and {tape.Index.Checkpoints.Count} saves (at most {MaxRooms} and {MaxCheckpoints})");
            return new PlaybackTape { Path = path, Tape = tape, OpenMs = since.Elapsed.TotalMilliseconds };
        }

        public const int MaxRooms = 2_000, MaxCheckpoints = 10_000;

        private static (string Path, byte[] File, byte[] Tail, PlaybackTape Tape)? _last;

        /// <summary>
        /// <see cref="Open(byte[], byte[], string, Stopwatch)"/>, but the tape opened last is used again while it is the same
        /// location with the same bytes (tape and `.tail`). A Back by load and a seek during a replay open the same copy
        /// each time; decoding and indexing it again took about 40 ms of each load (docs/REPLAY-SPEED.md), comparing the
        /// bytes takes well under one. A tape is read-only once open (its records, header and index are never changed), so
        /// the one object serves every replay of it. A reuse reports only the read and compare in <see cref="OpenMs"/>.
        /// </summary>
        public static PlaybackTape OpenCached(byte[] file, byte[] tail, string path, Stopwatch since = null)
        {
            since ??= Stopwatch.StartNew();
            if (_last is { } last && last.Path == path && file.AsSpan().SequenceEqual(last.File)
                && (tail == null ? last.Tail == null : last.Tail != null && tail.AsSpan().SequenceEqual(last.Tail)))
                return new PlaybackTape { Path = path, Tape = last.Tape.Tape, OpenMs = since.Elapsed.TotalMilliseconds };
            var opened = Open(file, tail, path, since);
            _last = (path, file, tail, opened);
            return opened;
        }

        /// <summary>Forgets the tape <see cref="OpenCached(byte[], byte[], string, Stopwatch)"/> keeps.</summary>
        public static void ForgetCached() => _last = null;

        public static PlaybackTape FromTape(Tape tape, string path = "") => new PlaybackTape { Path = path, Tape = tape };

        /// <summary>The checkpoints a seek to a room can start from: room entries (point 1), and recording starts or
        /// resumes (point 0), which also stand at a room's start. Superseded ones are already out of the index.</summary>
        public IEnumerable<CheckpointEntry> RoomCheckpoints => Index.Checkpoints.Where(c => c.Point == 0 || c.Point == 1);

        /// <summary>Room entries (Boundary room enter) whose checkpoint is a room checkpoint of the index.</summary>
        private List<(RoomEntry Room, CheckpointEntry Checkpoint)> RoomsWithCheckpoints
        {
            get
            {
                if (_rooms != null) return _rooms;
                var byRecord = RoomCheckpoints.ToDictionary(c => c.Record);
                return _rooms = Index.Rooms.Where(r => r.Floor is > 0 and <= int.MaxValue && byRecord.ContainsKey(r.Checkpoint)).Select(r => (r, byRecord[r.Checkpoint])).ToList();
            }
        }

        private List<(RoomEntry, CheckpointEntry)> _rooms;

        /// <summary>The floors a seek can land on, in tape order, each once: the room entries' floors, or on a tape
        /// without room entries, the checkpoints' own.</summary>
        public IReadOnlyList<int> Floors
        {
            get
            {
                var rooms = RoomsWithCheckpoints.Select(x => (int)x.Room.Floor).Distinct().ToList();
                return rooms.Count > 0 ? rooms : RoomCheckpoints.Where(c => c.Floor is > 0 and <= int.MaxValue).Select(c => (int)c.Floor).Distinct().ToList();
            }
        }

        public int LastFloor => Floors.Count > 0 ? Floors.Max() : 0;

        /// <summary>
        /// The checkpoint a seek to <paramref name="floor"/> loads: the one the floor's first room entry names (Boundary
        /// key 41, or the last checkpoint before it), which is the save that loads onto that room. The floor written in
        /// a map move's checkpoint (key 2) is not used when the tape has room entries: recorders have written there the floor
        /// being left as well as the one being entered. On a tape without room entries: a checkpoint whose own floor
        /// is <paramref name="floor"/> (room entry first). Null when the tape has neither.
        /// </summary>
        public CheckpointEntry FindRoom(int floor) =>
            RoomsWithCheckpoints.Where(x => x.Room.Floor == floor).Select(x => x.Checkpoint).FirstOrDefault()
            ?? (RoomsWithCheckpoints.Count > 0 ? null
                : RoomCheckpoints.FirstOrDefault(c => c.Floor == floor && c.Point == 1) ?? RoomCheckpoints.FirstOrDefault(c => c.Floor == floor));

        /// <summary>
        /// The rooms entered at the checkpoint's map point before it: since the last save made on entering one (point 1) or at
        /// a start or resume (point 0). More than one where the console opened rooms or an event its fight. The game
        /// numbers them, and a co-op message names the room it is for by that number (0.39.0).
        /// </summary>
        public int RoomsEnteredAtMapPoint(long checkpoint)
        {
            long since = RoomCheckpoints.Where(c => c.Record <= checkpoint).Select(c => (long?)c.Record).Max() ?? -1;
            return Index.Rooms.Count(r => r.Record > since && r.Record < checkpoint);
        }

        /// <summary>The checkpoint record <paramref name="entry"/> names, decoded.</summary>
        public Checkpoint Load(CheckpointEntry entry)
        {
            var record = Tape.Records.FirstOrDefault(r => r.Number == entry.Record)
                ?? throw new InvalidDataException($"the index names record #{entry.Record}, which the tape does not hold");
            if (record.Kind != Kind.Checkpoint) throw new InvalidDataException($"record #{entry.Record} is not a checkpoint (kind {record.Kind})");
            return Checkpoint.From(record.Number, record.Value);
        }
    }

    /// <summary>A Checkpoint record (kind 20, format/registry.md 3.9) as Playback uses it.</summary>
    public sealed class Checkpoint
    {
        public long Record;
        public long Point;
        public long Floor;
        /// <summary>The game's save, `SaveManager.ToJson` of `SerializableRun` (encoding 0).</summary>
        public string SaveJson;
        /// <summary>Key 8, when present.</summary>
        public long? SaveSchemaVersion;
        /// <summary>Key 5's counters, each null when the recorder left it out (flag 4 off, or a field it could not read).</summary>
        public uint? NextActionId, NextHookId;
        /// <summary>Key 5's per-player counters: net ID → (next choice ID, next reward set ID).</summary>
        public Dictionary<ulong, (uint Choice, uint RewardSet)> PerPlayer = new Dictionary<ulong, (uint, uint)>();
        /// <summary>Key 6, combat leftovers (registry 3.9): net ID → the player's combat state as the last fight left it;
        /// phase is the game's <c>PlayerTurnPhase</c> as a number. Empty when the checkpoint has no key 6.</summary>
        public Dictionary<ulong, (int Turn, int Phase, int Energy, int Stars)> Leftovers = new Dictionary<ulong, (int, int, int, int)>();

        public static Checkpoint From(long number, CborValue v)
        {
            if (v == null || !v.IsMap) throw new InvalidDataException($"checkpoint #{number} is not a map");
            ulong encoding = v.GetUInt(3) ?? 0;
            if (encoding != 0) throw new NotSupportedException($"checkpoint #{number} has save encoding {encoding}; this Playback reads 0 (the game's JSON)");
            var save = v.Get(4);
            if (save == null || save.Type != CborType.Bytes) throw new InvalidDataException($"checkpoint #{number} holds no save (key 4)");
            var c = new Checkpoint
            {
                Record = number,
                Point = v.GetInt(1) ?? 0,
                Floor = v.GetInt(2) ?? 0,
                SaveJson = Encoding.UTF8.GetString(save.Bytes),
                SaveSchemaVersion = v.GetInt(8),
            };
            if (v.Get(5) is CborValue counters && counters.IsMap)
            {
                c.NextActionId = U32(counters.GetUInt(1));
                c.NextHookId = U32(counters.GetUInt(2));
                if (counters.Get(3) is CborValue players && players.IsMap)
                    foreach (var p in players.Pairs)
                        if (p.Key.IsUInt && p.Value.IsArray && p.Value.Items.Count >= 2 && p.Value.Items[0].IsUInt && p.Value.Items[1].IsUInt)
                            c.PerPlayer[p.Key.U] = ((uint)p.Value.Items[0].U, (uint)p.Value.Items[1].U);
            }
            if (v.Get(6) is CborValue leftovers && leftovers.IsMap)
                foreach (var p in leftovers.Pairs)
                    if (p.Key.IsUInt && p.Value.IsArray && p.Value.Items.Count >= 4
                        && I32(p.Value.Items[0]) is int turn && I32(p.Value.Items[1]) is int phase
                        && I32(p.Value.Items[2]) is int energy && I32(p.Value.Items[3]) is int stars)
                        c.Leftovers[p.Key.U] = (turn, phase, energy, stars);
            return c;
        }

        private static int? I32(CborValue v) =>
            v.Type == CborType.UInt && v.U <= int.MaxValue ? (int)v.U
            : v.Type == CborType.NInt && v.U < int.MaxValue ? -1 - (int)v.U
            : (int?)null;

        private static uint? U32(ulong? v) => v is ulong u && u <= uint.MaxValue ? (uint)u : (uint?)null;
    }

    /// <summary>What a check seeks to (<c>--cairn-check-seek=</c>): floors, <c>last</c>, <c>start</c> (the first room)
    /// or <c>all</c> (every room checkpoint), comma-separated.</summary>
    public static class SeekTargets
    {
        public const string All = "all";
        /// <summary>The tape's first room (a replay "from the start": every decision of the tape).</summary>
        public const string Start = "start";

        /// <summary>The floors <paramref name="spec"/> names on <paramref name="tape"/>, in order; a floor the tape
        /// does not reach stays in the list (the seek then reports it).</summary>
        public static List<int> Resolve(string spec, PlaybackTape tape)
        {
            var floors = new List<int>();
            foreach (string part in (spec ?? All).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (part.Equals(All, StringComparison.OrdinalIgnoreCase)) floors.AddRange(tape.Floors);
                else if (part.Equals("last", StringComparison.OrdinalIgnoreCase)) { if (tape.LastFloor > 0) floors.Add(tape.LastFloor); }
                else if (part.Equals(Start, StringComparison.OrdinalIgnoreCase)) { if (tape.Floors.Count > 0) floors.Add(tape.Floors[0]); }
                else if (int.TryParse(part, out int f) && f > 0) floors.Add(f);
                else throw new FormatException($"'{part}' is not a floor, 'last' or 'all'");
            }
            return floors;
        }
    }
}
