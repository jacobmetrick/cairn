#nullable disable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace Cairn.Tape
{
    /// <summary>Container constants (format/spec.md section 2).</summary>
    public static class TapeFormat
    {
        public static readonly byte[] Magic = { (byte)'C', (byte)'A', (byte)'I', (byte)'R', (byte)'N' };
        public const byte Major = 0;
        public const byte Minor = 1;
        /// <summary>Lead flag bit 0: this file is a tail sidecar (`&lt;tape&gt;.tail`), not a tape.</summary>
        public const byte LeadFlagTailFile = 1;
        public const int LeadSize = 8;
        public const int ChunkHeaderSize = 12;
        public const int ChunkOverhead = 16;
        public const int TrailerSize = 20;
        /// <summary>Body chunk cflags bit 0: the first chunk of a segment (a new Brotli stream).</summary>
        public const byte ChunkFlagSegmentStart = 1;
        /// <summary>Header chunk cflags bit 0: the payload is the header's CBOR as one whole Brotli stream.</summary>
        public const byte ChunkFlagHeaderBrotli = 1;
        /// <summary>A writer compresses a header whose CBOR is longer than this (the net ID table alone is ~38 KB).</summary>
        public const int HeaderCompressAbove = 1024;
        public const int HeaderQuality = 11;

        /// <summary>The header chunk's payload for a header map: compressed when long (spec 2.2).</summary>
        public static byte[] HeaderPayload(CborValue header, out byte cflags)
        {
            var raw = header.Encode();
            cflags = 0;
            if (raw.Length <= HeaderCompressAbove) return raw;
            var buf = new byte[System.IO.Compression.BrotliEncoder.GetMaxCompressedLength(raw.Length)];
            if (!System.IO.Compression.BrotliEncoder.TryCompress(raw, buf, out int n, HeaderQuality, Window)) return raw;
            cflags = ChunkFlagHeaderBrotli;
            return buf.AsSpan(0, n).ToArray();
        }

        /// <summary>The header map from a header chunk.</summary>
        public static CborValue ReadHeader(Chunk c)
        {
            if ((c.Flags & ChunkFlagHeaderBrotli) == 0) return Decode(c.Payload);
            using var dec = new System.IO.Compression.BrotliDecoder();
            var buf = new byte[Math.Clamp(c.Payload.Length * 4L, 4096, TapeLimits.HeaderBytes + 1)];
            int len = 0;
            ReadOnlySpan<byte> src = c.Payload;
            while (true)
            {
                var st = dec.Decompress(src, buf.AsSpan(len), out int used, out int wrote);
                src = src.Slice(used);
                len += wrote;
                if (st == System.Buffers.OperationStatus.Done && src.Length == 0) break;
                // .NET's decoder can say NeedMoreData with its input used up when the output filled exactly and more is
                // pending: a full buffer means "make room and call again", whatever the status.
                if (st == System.Buffers.OperationStatus.DestinationTooSmall || (st == System.Buffers.OperationStatus.NeedMoreData && len == buf.Length))
                {
                    TapeLimitException.Check(len, TapeLimits.HeaderBytes, "the header's bytes");
                    Array.Resize(ref buf, Math.Min(buf.Length * 2, TapeLimits.HeaderBytes + 1));
                    continue;
                }
                throw new TapeFormatException("header chunk does not decode as one whole Brotli stream");
            }
            return Decode(buf.AsSpan(0, len));
        }

        private static CborValue Decode(ReadOnlySpan<byte> header)
        {
            TapeLimitException.Check(header.Length, TapeLimits.HeaderBytes, "the header's bytes");
            CborValue v;
            try { v = CborDecoder.DecodeOne(header); }
            catch (CborLimitException e) { throw new TapeLimitException("the header: " + e.Message); }
            catch (CborException e) { throw new TapeFormatException("header: " + e.Message); }
            return v.IsMap ? v : throw new TapeFormatException("header is not a map");
        }
        public const string TailSuffix = ".tail";
        /// <summary>The live encoder (spec 3.3): quality 5, window 22.</summary>
        public const int LiveQuality = 5;
        public const int RepackQuality = 11;
        public const int Window = 22;

        public static byte[] Lead(byte flags)
        {
            var b = new byte[LeadSize];
            Magic.CopyTo(b, 0);
            b[5] = Major; b[6] = Minor; b[7] = flags;
            return b;
        }

        public static bool HasMagic(ReadOnlySpan<byte> b, int at) =>
            b.Length >= at + 5 && b.Slice(at, 5).SequenceEqual(Magic);
    }

    public enum ChunkKind : byte { Header = 1, Body = 2, Tail = 3, Index = 4 }

    /// <summary>Record kinds (format/registry.md).</summary>
    public static class Kind
    {
        public const int Action = 1, Choice = 2, Boundary = 3, Session = 4, Aux = 5, Fault = 6, Checksum = 7,
            RewardClaim = 8, ShopBuy = 9, RestOption = 10, PlayResolved = 12, NetMessage = 13, ModState = 14,
            ConsoleCommand = 15, ModChoice = 16, ConsoleResult = 17, Opened = 19, Checkpoint = 20, ChoiceReserved = 21,
            RewardSetBegun = 22, RunEnd = 23;
    }

    /// <summary>Keys the library itself reads (format/registry.md has them all).</summary>
    public static class Key
    {
        public const ulong Kind = 0;
        public const ulong BoundaryType = 2, BoundaryFloor = 5, BoundaryAct = 6, BoundaryRoom = 7, BoundaryCheckpoint = 41;
        public const ulong CheckpointPoint = 1, CheckpointFloor = 2, CheckpointCounters = 5, CheckpointLeftovers = 6;
        public const ulong SessionConsole = 32, SessionResume = 42, SessionFrom = 43;
        public const ulong ConsoleNetworked = 6, ConsoleDebugOnly = 7;
        public const ulong HeaderMultiplayer = 10, HeaderConsole = 133;
    }

    public static class BoundaryType
    {
        public const ulong RunStart = 0, RoomEnter = 1, RoomExit = 2, ActEnter = 3, CombatStart = 4, CombatEnd = 5, TurnStart = 6, RunEnd = 7;
    }

    /// <summary>Session key 42.</summary>
    public static class ResumeKind
    {
        public const ulong Continue = 0, Rollback = 1, Gap = 2, InPlace = 3;
    }

    public class TapeFormatException : Exception
    {
        public TapeFormatException(string message) : base(message) { }
    }

    /// <summary>One chunk as found in a file.</summary>
    public sealed class Chunk
    {
        /// <summary>File offset of the chunk's length field.</summary>
        public long Offset;
        public byte Kind;
        public byte Flags;
        public ushort Reserved;
        public uint FirstRecord;
        public byte[] Payload;
        public long End => Offset + TapeFormat.ChunkOverhead + Payload.Length;
        public bool SegmentStart => (Flags & TapeFormat.ChunkFlagSegmentStart) != 0;

        /// <summary>The chunk's bytes: u32 L, u8 kind, u8 cflags, u16 reserved, u32 first record, payload, u32 CRC-32C
        /// over kind..payload. All little-endian.</summary>
        public static byte[] Encode(ChunkKind kind, byte flags, uint firstRecord, ReadOnlySpan<byte> payload)
        {
            var b = new byte[TapeFormat.ChunkOverhead + payload.Length];
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(0), (uint)payload.Length);
            b[4] = (byte)kind;
            b[5] = flags;
            BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(6), 0);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(8), firstRecord);
            payload.CopyTo(b.AsSpan(12));
            uint crc = Crc32C.Compute(b.AsSpan(4, 8 + payload.Length));
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(12 + payload.Length), crc);
            return b;
        }
    }

    public enum ScanStop
    {
        /// <summary>Every byte up to the end was a whole, valid chunk.</summary>
        End,
        /// <summary>The last bytes are a chunk cut short (or a fragment shorter than a chunk header).</summary>
        Torn,
        /// <summary>A whole chunk whose CRC does not match.</summary>
        BadCrc,
    }

    public static class ChunkScanner
    {
        /// <summary>Reads chunks from <paramref name="start"/> to <paramref name="end"/>, stopping at the first one that is
        /// cut short or fails its CRC. <paramref name="stopAt"/> is that chunk's offset (or <paramref name="end"/>).</summary>
        public static List<Chunk> Scan(ReadOnlySpan<byte> file, long start, long end, out ScanStop stop, out long stopAt, int most = TapeLimits.Chunks)
        {
            var list = new List<Chunk>();
            long p = start;
            while (p < end)
            {
                if (end - p < TapeFormat.ChunkOverhead) { stop = ScanStop.Torn; stopAt = p; return list; }
                uint len = BinaryPrimitives.ReadUInt32LittleEndian(file.Slice((int)p));
                if (len > end - p - TapeFormat.ChunkOverhead) { stop = ScanStop.Torn; stopAt = p; return list; }
                int ip = (int)p;
                uint crc = BinaryPrimitives.ReadUInt32LittleEndian(file.Slice(ip + 12 + (int)len));
                if (Crc32C.Compute(file.Slice(ip + 4, 8 + (int)len)) != crc) { stop = ScanStop.BadCrc; stopAt = p; return list; }
                if (list.Count >= most) throw new TapeLimitException($"chunks (at most {most})");
                list.Add(new Chunk
                {
                    Offset = p,
                    Kind = file[ip + 4],
                    Flags = file[ip + 5],
                    Reserved = BinaryPrimitives.ReadUInt16LittleEndian(file.Slice(ip + 6)),
                    FirstRecord = BinaryPrimitives.ReadUInt32LittleEndian(file.Slice(ip + 8)),
                    Payload = file.Slice(ip + 12, (int)len).ToArray(),
                });
                p += TapeFormat.ChunkOverhead + len;
            }
            stop = ScanStop.End;
            stopAt = end;
            return list;
        }
    }

    /// <summary>Trailer: u64 offset of the index chunk, "CAIRN", 3 zero bytes, u32 CRC-32C of the 16 bytes before it.</summary>
    public static class Trailer
    {
        public static byte[] Encode(long indexOffset)
        {
            var b = new byte[TapeFormat.TrailerSize];
            BinaryPrimitives.WriteUInt64LittleEndian(b, (ulong)indexOffset);
            TapeFormat.Magic.CopyTo(b, 8);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(16), Crc32C.Compute(b.AsSpan(0, 16)));
            return b;
        }

        /// <summary>The index chunk's offset when the file ends in a valid trailer, else -1.</summary>
        public static long Find(ReadOnlySpan<byte> file)
        {
            if (file.Length < TapeFormat.LeadSize + TapeFormat.TrailerSize) return -1;
            var t = file.Slice(file.Length - TapeFormat.TrailerSize);
            if (!TapeFormat.HasMagic(t, 8) || t[13] != 0 || t[14] != 0 || t[15] != 0) return -1;
            if (BinaryPrimitives.ReadUInt32LittleEndian(t.Slice(16)) != Crc32C.Compute(t.Slice(0, 16))) return -1;
            ulong off = BinaryPrimitives.ReadUInt64LittleEndian(t);
            return off > long.MaxValue ? -1 : (long)off;
        }
    }

    /// <summary>Where tapes live. The mods implement it on the game's mod storage (append, atomic replace, and delete only);
    /// tools use <see cref="FileTapeStorage"/>.</summary>
    public interface ITapeStorage
    {
        /// <summary>The file's bytes, or null when it does not exist.</summary>
        byte[] Read(string name);
        /// <summary>Appends and makes the bytes durable before returning.</summary>
        void Append(string name, byte[] data);
        /// <summary>Replaces the whole file at once (a reader sees the old or the new file, never a mix).</summary>
        void WriteAtomic(string name, byte[] data);
        /// <summary>Deletes the file; nothing to delete is fine.</summary>
        void Delete(string name);
    }

    public sealed class FileTapeStorage : ITapeStorage
    {
        private readonly string _root;
        public FileTapeStorage(string root) { _root = Path.GetFullPath(root); }

        private string PathOf(string name)
        {
            var full = Path.GetFullPath(Path.Combine(_root, name));
            if (!full.StartsWith(_root, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("name leaves the storage folder");
            return full;
        }

        public byte[] Read(string name)
        {
            var p = PathOf(name);
            return File.Exists(p) ? File.ReadAllBytes(p) : null;
        }

        public void Append(string name, byte[] data)
        {
            using var fs = new FileStream(PathOf(name), FileMode.Append, FileAccess.Write, FileShare.Read);
            fs.Write(data, 0, data.Length);
            fs.Flush(true);
        }

        public void WriteAtomic(string name, byte[] data)
        {
            var p = PathOf(name);
            var tmp = p + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(data, 0, data.Length);
                fs.Flush(true);
            }
            File.Move(tmp, p, true);
        }

        public void Delete(string name)
        {
            var p = PathOf(name);
            if (!Directory.Exists(Path.GetDirectoryName(p))) return;
            File.Delete(p);
            File.Delete(p + ".tmp");
        }
    }

    public sealed class MemoryTapeStorage : ITapeStorage
    {
        public readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>(StringComparer.Ordinal);

        public byte[] Read(string name) => Files.TryGetValue(name, out var b) ? (byte[])b.Clone() : null;

        public void Append(string name, byte[] data)
        {
            Files.TryGetValue(name, out var old);
            old ??= Array.Empty<byte>();
            var n = new byte[old.Length + data.Length];
            old.CopyTo(n, 0);
            data.CopyTo(n, old.Length);
            Files[name] = n;
        }

        public void WriteAtomic(string name, byte[] data) => Files[name] = (byte[])data.Clone();

        public void Delete(string name) => Files.Remove(name);
    }
}
