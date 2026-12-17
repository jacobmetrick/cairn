#nullable disable
using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace Cairn.Tape
{
    public sealed class TapeWriterOptions
    {
        public int Quality = TapeFormat.LiveQuality;
        public int Window = TapeFormat.Window;
        /// <summary>Write each record to the tail sidecar as well (spec 3.2). Off only for whole-file rewrites (repack),
        /// whose output is replaced at once.</summary>
        public bool Tail = true;
    }

    /// <summary>The one writer of `.cairn` files (format/spec.md section 3). Synchronous and not thread-safe: a mod calls
    /// it from one background thread. Every call leaves a valid file behind: body chunks on the tape, the records since
    /// the last <see cref="Cut"/> in the tail sidecar.</summary>
    public sealed class TapeWriter : IDisposable
    {
        private readonly ITapeStorage _s;
        private readonly string _name, _tailName;
        private readonly TapeWriterOptions _o;
        private readonly MemoryStream _pending = new MemoryStream();
        private readonly byte[] _scratch = new byte[1 << 16];
        private BrotliEncoder _enc;
        private bool _haveEncoder, _segmentStartPending, _closed;
        private IndexBuilder _ib;
        private int _seg = -1;
        private long _segDecoded, _chunkFirst, _next, _fileLength, _tailLength, _bodyBytes, _items;
        private int _chunks;

        public long NextRecord => _next;
        public long FileLength => _fileLength;
        public string Name => _name;

        private TapeWriter(ITapeStorage s, string name, TapeWriterOptions o)
        {
            _s = s;
            _name = name;
            _tailName = name + TapeFormat.TailSuffix;
            _o = o ?? new TapeWriterOptions();
        }

        /// <summary>Starts a new tape: the lead and header chunk at once, and an empty tail sidecar.</summary>
        public static TapeWriter Create(ITapeStorage s, string name, CborValue header, TapeWriterOptions o = null)
        {
            if (header == null || !header.IsMap) throw new ArgumentException("the header is a CBOR map");
            TapeLimitException.Check(header.Encode().Length, TapeLimits.HeaderBytes, "the header's bytes");
            var w = new TapeWriter(s, name, o);
            var ms = new MemoryStream();
            ms.Write(TapeFormat.Lead(0));
            var hp = TapeFormat.HeaderPayload(header, out var hf);
            ms.Write(Chunk.Encode(ChunkKind.Header, hf, 0, hp));
            var file = ms.ToArray();
            s.WriteAtomic(name, file);
            if (w._o.Tail) s.WriteAtomic(w._tailName, TapeFormat.Lead(TapeFormat.LeadFlagTailFile));
            w._fileLength = file.Length;
            w._ib = new IndexBuilder(header);
            w.StartSegment();
            return w;
        }

        /// <summary>Continues a tape in progress after a save and quit or a crash (spec 3.2): drops a torn last chunk,
        /// starts a new segment, and re-encodes the tail's records into it first. The caller then appends the Session
        /// record. Throws on a closed tape (never appended to) and on a damaged one (start a new tape instead).</summary>
        public static TapeWriter Resume(ITapeStorage s, string name, TapeWriterOptions o = null)
        {
            var file = s.Read(name) ?? throw new FileNotFoundException("no tape", name);
            var w = new TapeWriter(s, name, o);
            var tape = TapeReader.Read(file, s.Read(w._tailName));
            if (tape.Status == TapeStatus.Closed) throw new InvalidOperationException("the tape is closed; a closed tape is never appended to");
            if (tape.Damaged) throw new TapeFormatException("the tape is damaged (" + string.Join("; ", tape.Problems) + "); start a new tape");

            if (tape.ValidLength < file.Length) s.WriteAtomic(name, file.AsSpan(0, (int)tape.ValidLength).ToArray());
            w._fileLength = tape.ValidLength;
            w._bodyBytes = tape.BodyBytes;
            w._items = tape.Items;
            w._chunks = tape.Chunks.Count;
            TapeLimitException.Check(tape.BuiltIndex.Segments.Count + 1, TapeLimits.Segments, "segments");
            w._ib = new IndexBuilder(tape.Header);
            foreach (var seg in tape.BuiltIndex.Segments) w._ib.BeginSegment(seg.FileOffset, seg.FirstRecord);
            w._seg = tape.BuiltIndex.Segments.Count - 1;
            var tail = new List<TapeRecord>();
            foreach (var r in tape.Records)
            {
                if (r.Segment < 0) { tail.Add(r); continue; }
                w._ib.Add(TapeRecord.Make(r.Number, r.Segment, r.Offset, r.Bytes));
                w._next = r.Number + 1;
            }
            w.StartSegment();
            if (w._o.Tail)
            {
                var ms = new MemoryStream();
                ms.Write(TapeFormat.Lead(TapeFormat.LeadFlagTailFile));
                foreach (var r in tail) ms.Write(Chunk.Encode(ChunkKind.Tail, 0, (uint)r.Number, r.Bytes));
                s.WriteAtomic(w._tailName, ms.ToArray());
                w._tailLength = ms.Length;
            }
            foreach (var r in tail) w.Encode(r.Bytes);
            return w;
        }

        public void Append(CborValue record) => Append(record.Encode());

        /// <summary>Appends one record (one CBOR map with an unsigned key 0): to the encoder, and to the tail sidecar,
        /// durably, before returning. Throws <see cref="TapeLimitException"/>, with nothing written, for a record that would
        /// make a tape the reader refuses.</summary>
        public void Append(byte[] record)
        {
            if (_closed) throw new InvalidOperationException("closed");
            TapeLimitException.Check(record.Length, TapeLimits.RecordBytes, $"record {_next}'s bytes");
            CborValue v;
            int items = TapeLimits.RecordItems, p = 0;
            try { v = CborDecoder.DecodeOne(record); CborDecoder.Skip(record, ref p, ref items); items = TapeLimits.RecordItems - items; }
            catch (CborLimitException e) { throw new TapeLimitException($"record {_next}: {e.Message}"); }
            catch (CborException e) { throw new ArgumentException("a record is one CBOR item: " + e.Message); }
            if (!v.IsMap || v.GetUInt(Key.Kind) == null) throw new ArgumentException("a record is a map with an unsigned key 0");
            TapeLimitException.Check(_next + 1, TapeLimits.Records, "records");
            TapeLimitException.Check(_bodyBytes + record.Length, TapeLimits.BodyBytes, "the body's bytes");
            TapeLimitException.Check(_items + items, TapeLimits.TapeItems, "CBOR items");
            // Two chunks and the index must still fit after this one.
            TapeLimitException.Check(_chunks + 2, TapeLimits.Chunks, "chunks");
            TapeLimitException.Check(_fileLength + _pending.Length + Reserve, TapeLimits.FileBytes, "the file's bytes");
            // A very long room: its records go to the body early, as at a room entry.
            if (_o.Tail && _tailLength + record.Length + TapeFormat.ChunkOverhead > TapeLimits.FileBytes) Cut();
            if (_o.Tail)
            {
                var chunk = Chunk.Encode(ChunkKind.Tail, 0, (uint)_next, record);
                _s.Append(_tailName, chunk);
                _tailLength += chunk.Length;
            }
            _bodyBytes += record.Length;
            _items += items;
            Encode(record);
        }

        /// <summary>Room kept in the file for what one more record and the close can add: the record incompressible, the
        /// encoder's own buffer, the index and the trailer.</summary>
        private const int Reserve = TapeLimits.RecordBytes + (1 << 20);

        private void Encode(byte[] record)
        {
            Feed(record, false, false);
            _ib.Add(TapeRecord.Make(_next, _seg, _segDecoded, record));
            _segDecoded += record.Length;
            _next++;
        }

        /// <summary>Ends a body chunk (spec 3.2: at each room entry, before the room's checkpoint): flushes the encoder,
        /// appends the chunk to the tape, then empties the tail. Does nothing when no record came since the last cut.</summary>
        public void Cut()
        {
            if (_closed) throw new InvalidOperationException("closed");
            CutInternal(false);
        }

        private void CutInternal(bool final)
        {
            if (_next == _chunkFirst && !final) return;
            if (final) Feed(ReadOnlySpan<byte>.Empty, true, false);
            else Feed(ReadOnlySpan<byte>.Empty, false, true);
            var chunk = Chunk.Encode(ChunkKind.Body, _segmentStartPending ? TapeFormat.ChunkFlagSegmentStart : (byte)0, (uint)_chunkFirst,
                _pending.GetBuffer().AsSpan(0, (int)_pending.Length));
            _pending.SetLength(0);
            _s.Append(_name, chunk);
            _fileLength += chunk.Length;
            _chunks++;
            if (_o.Tail) _s.WriteAtomic(_tailName, TapeFormat.Lead(TapeFormat.LeadFlagTailFile));
            _tailLength = TapeFormat.LeadSize;
            _segmentStartPending = false;
            _chunkFirst = _next;
        }

        /// <summary>Ends the recording (the run ended): the last body chunk with the stream's final block, the index
        /// chunk and the trailer in one append, then deletes the tail sidecar. Returns the index written.</summary>
        public TapeIndex Close(CborValue claims) => Close(claims, false, null);

        internal TapeIndex Close(CborValue claims, bool repacked, List<KeyValuePair<CborValue, CborValue>> otherIndexKeys)
        {
            if (_closed) throw new InvalidOperationException("closed");
            CutInternal(true);
            var index = _ib.Finish(claims, repacked, false);
            if (otherIndexKeys != null) index.Other.AddRange(otherIndexKeys);
            var ms = new MemoryStream();
            ms.Write(Chunk.Encode(ChunkKind.Index, 0, (uint)_next, index.ToCbor().Encode()));
            ms.Write(Trailer.Encode(_fileLength));
            var bytes = ms.ToArray();
            _s.Append(_name, bytes);
            _fileLength += bytes.Length;
            if (_o.Tail) _s.Delete(_tailName);
            _closed = true;
            DisposeEncoder();
            return index;
        }

        private void StartSegment()
        {
            DisposeEncoder();
            _enc = new BrotliEncoder(_o.Quality, _o.Window);
            _haveEncoder = true;
            _seg++;
            _segDecoded = 0;
            _segmentStartPending = true;
            _chunkFirst = _next;
            _ib.BeginSegment(_fileLength, _next);
        }

        private void Feed(ReadOnlySpan<byte> src, bool final, bool flush)
        {
            while (true)
            {
                int used = 0, wrote;
                OperationStatus st = flush
                    ? _enc.Flush(_scratch, out wrote)
                    : _enc.Compress(src, _scratch, out used, out wrote, final);
                _pending.Write(_scratch, 0, wrote);
                src = src.Slice(used);
                if (st == OperationStatus.DestinationTooSmall) continue;
                if (st == OperationStatus.InvalidData) throw new InvalidOperationException("Brotli encoder failed");
                if (src.Length == 0) return;
            }
        }

        private void DisposeEncoder()
        {
            if (_haveEncoder) _enc.Dispose();
            _haveEncoder = false;
        }

        /// <summary>Drops the encoder without writing anything: what the file holds stays valid (in progress).</summary>
        public void Dispose()
        {
            DisposeEncoder();
            _ib?.Dispose();
        }
    }

    /// <summary>Repack on close (spec 3.4): the whole body re-encoded as one segment at quality 11, with the same chunk
    /// boundaries, replacing the file at once. Readers never depend on it.</summary>
    public static class TapeRepack
    {
        public static byte[] Repack(byte[] file, int quality = TapeFormat.RepackQuality, int window = TapeFormat.Window)
        {
            var t = TapeReader.Read(file);
            if (t.Status != TapeStatus.Closed) throw new InvalidOperationException("only a closed tape is repacked");
            if (t.Damaged) throw new TapeFormatException("damaged tape: " + string.Join("; ", t.Problems));
            var cuts = new HashSet<long>();
            foreach (var c in t.Chunks)
                if (c.Kind == (byte)ChunkKind.Body) cuts.Add(c.FirstRecord);
            var mem = new MemoryTapeStorage();
            using var w = TapeWriter.Create(mem, "repack", t.Header, new TapeWriterOptions { Quality = quality, Window = window, Tail = false });
            foreach (var r in t.Records)
            {
                if (cuts.Contains(r.Number)) w.Cut();
                w.Append(r.Bytes);
            }
            w.Close(t.Index.Claims, true, t.Index.Other);
            return mem.Files["repack"];
        }

        public static void Repack(ITapeStorage s, string name, int quality = TapeFormat.RepackQuality, int window = TapeFormat.Window)
        {
            s.WriteAtomic(name, Repack(s.Read(name), quality, window));
            s.Delete(name + TapeFormat.TailSuffix);
        }
    }
}
