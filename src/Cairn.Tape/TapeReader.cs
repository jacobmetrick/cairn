#nullable disable
using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO.Compression;
using System.Linq;

namespace Cairn.Tape
{
    public enum TapeStatus
    {
        /// <summary>The file ends in a valid trailer and index: the recording ended.</summary>
        Closed,
        /// <summary>No trailer: being recorded, or the game stopped before the run ended.</summary>
        InProgress,
    }

    public sealed class TapeProblem
    {
        /// <summary>A stable code, listed in format/spec.md section 6.</summary>
        public string Code;
        public string Message;
        /// <summary>True when records may be missing or wrong; false for what the format expects after a crash.</summary>
        public bool Damage;
        public override string ToString() => (Damage ? "damage " : "note ") + Code + ": " + Message;
    }

    public sealed class Tape
    {
        public byte Major, Minor, Flags;
        public CborValue Header;
        public TapeStatus Status;
        public List<Chunk> Chunks = new List<Chunk>();
        public List<TapeRecord> Records = new List<TapeRecord>();
        /// <summary>The stored index on a closed file, the built one otherwise and when the stored one is wrong: what it
        /// names is in the file.</summary>
        public TapeIndex Index;
        /// <summary>The index built from the records read (equal to the stored one on an intact closed file).</summary>
        public TapeIndex BuiltIndex;
        public List<TapeProblem> Problems = new List<TapeProblem>();
        /// <summary>Bytes of the tape file up to the end of its last good chunk (the trailer included when closed). A
        /// writer that resumes keeps exactly these.</summary>
        public long ValidLength;
        /// <summary>Records taken from the tail sidecar.</summary>
        public int TailRecords;
        /// <summary>Tail chunks dropped because the body already holds them.</summary>
        public int StaleTailRecords;

        public bool Damaged => Problems.Any(p => p.Damage);

        internal List<SegmentEntry> BuiltIndexSegments;

        /// <summary>The records' CBOR bytes and items so far (<see cref="TapeLimits"/>).</summary>
        internal long BodyBytes, Items;

        /// <summary>The records a replay plays from record <paramref name="from"/> on: superseded ones left out.</summary>
        public IEnumerable<TapeRecord> LiveFrom(long from) => Records.Where(r => r.Number >= from && !r.Superseded);

        internal void Note(string code, string message, bool damage) =>
            Problems.Add(new TapeProblem { Code = code, Message = message, Damage = damage });
    }

    /// <summary>The one reader of `.cairn` files (format/spec.md). Never throws on damage after the header: it reads
    /// what it can and lists problems. Throws <see cref="TapeFormatException"/> only for a file that is not a tape it can
    /// read at all (wrong magic, unsupported major version, no header) or one beyond <see cref="TapeLimits"/>.</summary>
    public static class TapeReader
    {
        public static Tape Read(byte[] file, byte[] tail = null)
        {
            CheckSizes(file, tail);
            var t = ReadLeadAndChunks(file);
            DecodeBody(t);
            if (tail != null) ReadTail(t, tail);
            FinishIndex(t);
            return t;
        }

        /// <summary>Header and stored index of a closed file without decoding the body; the index is null when the file
        /// is in progress (decode it with <see cref="Read"/> then).</summary>
        public static (CborValue header, TapeIndex index) ReadSummary(byte[] file)
        {
            CheckSizes(file, null);
            CheckLead(file, out _, out _, out _);
            var first = ChunkScanner.Scan(file, TapeFormat.LeadSize, Math.Min(file.Length, TapeFormat.LeadSize + TapeFormat.ChunkOverhead + (long)HeaderLength(file)), out _, out _);
            if (first.Count == 0 || first[0].Kind != (byte)ChunkKind.Header) throw new TapeFormatException("no header chunk");
            var header = TapeFormat.ReadHeader(first[0]);
            long idx = Trailer.Find(file);
            if (idx < TapeFormat.LeadSize) return (header, null);
            var ic = ChunkScanner.Scan(file, idx, file.Length - TapeFormat.TrailerSize, out var stop, out _);
            if (stop != ScanStop.End || ic.Count != 1 || ic[0].Kind != (byte)ChunkKind.Index) return (header, null);
            return (header, TapeIndex.Parse(ic[0].Payload));
        }

        private static void CheckSizes(byte[] file, byte[] tail)
        {
            TapeLimitException.Check(file?.LongLength ?? 0, TapeLimits.FileBytes, "the file's bytes");
            TapeLimitException.Check(tail?.LongLength ?? 0, TapeLimits.FileBytes, "the tail's bytes");
        }

        private static uint HeaderLength(byte[] file) =>
            file.Length >= TapeFormat.LeadSize + 4 ? BitConverter.ToUInt32(file, TapeFormat.LeadSize) : 0;

        private static void CheckLead(byte[] file, out byte major, out byte minor, out byte flags)
        {
            if (file == null || file.Length < TapeFormat.LeadSize) throw new TapeFormatException("shorter than the lead");
            if (!TapeFormat.HasMagic(file, 0)) throw new TapeFormatException("not a Cairn file (magic)");
            major = file[5]; minor = file[6]; flags = file[7];
            if (major != TapeFormat.Major) throw new TapeFormatException($"unsupported major version {major}");
            if ((flags & TapeFormat.LeadFlagTailFile) != 0) throw new TapeFormatException("a tail sidecar, not a tape");
        }

        private static Tape ReadLeadAndChunks(byte[] file)
        {
            CheckLead(file, out var major, out var minor, out var flags);
            var t = new Tape { Major = major, Minor = minor, Flags = flags, Status = TapeStatus.InProgress };

            long idx = Trailer.Find(file);
            if (idx >= TapeFormat.LeadSize)
            {
                long end = file.Length - TapeFormat.TrailerSize;
                var chunks = ChunkScanner.Scan(file, TapeFormat.LeadSize, end, out var stop, out _);
                if (stop == ScanStop.End && chunks.Count > 0 && chunks[^1].Kind == (byte)ChunkKind.Index && chunks[^1].Offset == idx)
                {
                    t.Status = TapeStatus.Closed;
                    t.Chunks = chunks;
                    t.ValidLength = file.Length;
                }
                else t.Note("trailer-invalid", "the file ends like a trailer, but its index chunk is not where it points; read as in progress", true);
            }
            if (t.Status != TapeStatus.Closed)
            {
                t.Status = TapeStatus.InProgress;
                t.Chunks = ChunkScanner.Scan(file, TapeFormat.LeadSize, file.Length, out var stop, out long stopAt);
                t.ValidLength = stopAt;
                if (stop == ScanStop.Torn)
                    t.Note("torn-chunk", $"the last {file.Length - stopAt} bytes are a chunk cut short; dropped", false);
                else if (stop == ScanStop.BadCrc)
                {
                    long len = BitConverter.ToUInt32(file, (int)stopAt);
                    bool last = stopAt + TapeFormat.ChunkOverhead + len == file.Length;
                    if (last) t.Note("torn-chunk", "the last chunk fails its CRC; dropped", false);
                    else t.Note("corrupt-chunk", $"the chunk at {stopAt} fails its CRC; nothing after it is read", true);
                }
            }

            if (t.Chunks.Count == 0 || t.Chunks[0].Kind != (byte)ChunkKind.Header) throw new TapeFormatException("no header chunk");
            t.Header = TapeFormat.ReadHeader(t.Chunks[0]);
            return t;
        }

        private static void DecodeBody(Tape t)
        {
            var dec = default(BrotliDecoder);
            bool haveDecoder = false, streamDone = false;
            int seg = -1;
            byte[] buf = Array.Empty<byte>();
            int len = 0;
            // Where buf starts in the segment: each chunk's records are copied out of it, and the next chunk starts it again.
            long before = 0;
            long next = 0;
            try
            {
                for (int ci = 1; ci < t.Chunks.Count; ci++)
                {
                    var c = t.Chunks[ci];
                    if (c.Kind == (byte)ChunkKind.Index)
                    {
                        if (t.Status == TapeStatus.InProgress) t.Note("index-without-trailer", "an index chunk with no trailer after it (a close cut short); ignored", false);
                        continue;
                    }
                    if (c.Kind == (byte)ChunkKind.Header) { t.Note("second-header", $"a second header chunk at {c.Offset}; ignored", true); continue; }
                    if (c.Kind != (byte)ChunkKind.Body) { t.Note("unknown-chunk", $"chunk kind {c.Kind} at {c.Offset}; skipped", false); continue; }

                    if (c.SegmentStart)
                    {
                        if (haveDecoder) dec.Dispose();
                        dec = new BrotliDecoder();
                        haveDecoder = true;
                        streamDone = false;
                        seg++;
                        TapeLimitException.Check(seg + 1, TapeLimits.Segments, "segments");
                        before = 0;
                        t.Segments(seg, c.Offset, next);
                    }
                    else if (seg < 0) { t.Note("segment-start-missing", $"the first body chunk ({c.Offset}) does not start a segment", true); return; }
                    if (c.FirstRecord != next) { t.Note("record-number", $"chunk at {c.Offset} says it starts at record {c.FirstRecord}, the records before it end at {next}", true); return; }
                    if (streamDone) { t.Note("after-final-block", $"chunk at {c.Offset} follows the end of its segment's stream", true); return; }

                    len = 0;
                    var src = c.Payload.AsSpan();
                    while (true)
                    {
                        if (t.BodyBytes + len > TapeLimits.BodyBytes) throw new TapeLimitException($"the body's bytes (at most {TapeLimits.BodyBytes})");
                        if (buf.Length - len < 1 << 16) Array.Resize(ref buf, (int)Math.Max(Math.Min(buf.Length * 2L, TapeLimits.BodyBytes + (1L << 17)), 1 << 17));
                        var st = dec.Decompress(src, buf.AsSpan(len), out int used, out int wrote);
                        src = src.Slice(used);
                        len += wrote;
                        if (st == OperationStatus.InvalidData) { t.Note("brotli-invalid", $"chunk at {c.Offset} does not decode", true); return; }
                        // A full destination means more output may be pending, even when .NET's decoder says NeedMoreData
                        // with its input used up (it does when the output filled exactly): call again with more room.
                        if (st == OperationStatus.DestinationTooSmall || (st == OperationStatus.NeedMoreData && len == buf.Length)) continue;
                        if (st == OperationStatus.Done)
                        {
                            streamDone = true;
                            if (src.Length > 0) { t.Note("brotli-invalid", $"bytes after the end of the stream in chunk at {c.Offset}", true); return; }
                            break;
                        }
                        if (src.Length == 0) break;
                        if (used == 0 && wrote == 0) { t.Note("brotli-invalid", $"chunk at {c.Offset} stalls the decoder", true); return; }
                    }

                    TapeLimitException.Check(t.BodyBytes + len, TapeLimits.BodyBytes, "the body's bytes");
                    int p = 0;
                    while (p < len)
                    {
                        int s = p;
                        int items = TapeLimits.RecordItems;
                        try { CborDecoder.Skip(buf.AsSpan(0, len), ref p, ref items); }
                        catch (CborLimitException e) { throw new TapeLimitException($"record {next}: {e.Message}"); }
                        catch (CborException e) { t.Note("record-cut", $"chunk at {c.Offset} ends inside a record or holds bad CBOR ({e.Message})", true); return; }
                        CheckRecord(t, next, p - s, TapeLimits.RecordItems - items);
                        AddRecord(t, next++, seg, before + s, buf.AsSpan(s, p - s).ToArray());
                    }
                    before += len;
                }
            }
            finally
            {
                if (haveDecoder) dec.Dispose();
            }
        }

        private static void Segments(this Tape t, int seg, long fileOffset, long firstRecord)
        {
            t.BuiltIndexSegments ??= new List<SegmentEntry>();
            t.BuiltIndexSegments.Add(new SegmentEntry { FileOffset = fileOffset, FirstRecord = firstRecord });
        }

        /// <summary>Counts one more record against the limits, before it is copied and built.</summary>
        private static void CheckRecord(Tape t, long number, int bytes, int items)
        {
            TapeLimitException.Check(number + 1, TapeLimits.Records, "records");
            TapeLimitException.Check(bytes, TapeLimits.RecordBytes, $"record {number}'s bytes");
            TapeLimitException.Check(t.BodyBytes += bytes, TapeLimits.BodyBytes, "the body's bytes");
            TapeLimitException.Check(t.Items += items, TapeLimits.TapeItems, "CBOR items");
        }

        private static void AddRecord(Tape t, long number, int seg, long offset, byte[] bytes)
        {
            TapeRecord r;
            try { r = TapeRecord.Make(number, seg, offset, bytes); }
            catch (CborException) { r = new TapeRecord { Number = number, Segment = seg, Offset = offset, Bytes = bytes, Kind = -1 }; }
            if (r.Kind < 0) t.Note("malformed-record", $"record {number} is not a map with an unsigned key 0; kept, not interpreted", false);
            t.Records.Add(r);
        }

        private static void ReadTail(Tape t, byte[] tail)
        {
            if (tail.Length == 0) return;
            if (tail.Length < TapeFormat.LeadSize || !TapeFormat.HasMagic(tail, 0) || (tail[7] & TapeFormat.LeadFlagTailFile) == 0)
            { t.Note("tail-invalid", "the tail sidecar has no tail lead; ignored", false); return; }
            if (t.Status == TapeStatus.Closed)
            {
                if (tail.Length > TapeFormat.LeadSize) t.Note("tail-ignored", "a closed tape holds every record; its tail sidecar is ignored", false);
                return;
            }
            var chunks = ChunkScanner.Scan(tail, TapeFormat.LeadSize, tail.Length, out var stop, out long stopAt, TapeLimits.Records);
            if (stop != ScanStop.End)
            {
                long rest = tail.Length - stopAt;
                bool last = stop == ScanStop.Torn ||
                    stopAt + TapeFormat.ChunkOverhead + BitConverter.ToUInt32(tail, (int)stopAt) == tail.Length;
                if (last) t.Note("tail-torn", $"the tail's last {rest} bytes are a record cut short; dropped", false);
                else t.Note("tail-corrupt", $"the tail chunk at {stopAt} fails its CRC; the tail is read up to it", true);
            }
            long next = t.Records.Count;
            long offset = 0;
            foreach (var c in chunks)
            {
                if (c.Kind != (byte)ChunkKind.Tail) { t.Note("unknown-chunk", $"tail chunk kind {c.Kind}; skipped", false); continue; }
                if (c.FirstRecord < next) { t.StaleTailRecords++; continue; }
                if (c.FirstRecord > next) { t.Note("tail-gap", $"the tail jumps from record {next} to {c.FirstRecord}; read up to the gap", true); break; }
                int items = TapeLimits.RecordItems, p = 0;
                try
                {
                    CborDecoder.Skip(c.Payload, ref p, ref items);
                    if (p != c.Payload.Length) throw new CborException("bytes after the item");
                }
                catch (CborLimitException e) { throw new TapeLimitException($"record {next}: {e.Message}"); }
                catch (CborException e) { t.Note("tail-record", $"tail record {next} is not one CBOR item ({e.Message})", true); break; }
                CheckRecord(t, next, p, TapeLimits.RecordItems - items);
                AddRecord(t, next++, -1, offset, c.Payload);
                offset += c.Payload.Length;
                t.TailRecords++;
            }
            if (t.StaleTailRecords > 0)
                t.Note("tail-stale", $"{t.StaleTailRecords} tail records are already in the body; dropped", false);
        }

        private static void FinishIndex(Tape t)
        {
            TapeIndex stored = null;
            if (t.Status == TapeStatus.Closed)
            {
                try { stored = TapeIndex.Parse(t.Chunks[^1].Payload); }
                catch (TapeFormatException e) when (e is not TapeLimitException) { t.Note("index-invalid", e.Message, true); }
            }
            using var b = new IndexBuilder(t.Header);
            foreach (var s in t.BuiltIndexSegments ?? new List<SegmentEntry>()) b.BeginSegment(s.FileOffset, s.FirstRecord);
            foreach (var r in t.Records) b.Add(r);
            foreach (var r in t.Records) r.Superseded = b.IsSuperseded(r.Number);
            bool damaged = t.Damaged;
            t.BuiltIndex = b.Finish(stored?.Claims, stored?.Repacked ?? false, damaged);
            if (stored != null)
            {
                foreach (var o in stored.Other) t.BuiltIndex.Other.Add(o);
                if (!stored.ToCbor().SameAs(t.BuiltIndex.ToCbor()))
                {
                    t.Note("index-mismatch", "the stored index differs from the records; the one built from them is used", true);
                    stored = null;
                }
            }
            t.Index = stored ?? t.BuiltIndex;
        }
    }
}
