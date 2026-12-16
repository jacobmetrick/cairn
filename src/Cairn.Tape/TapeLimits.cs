#nullable disable
using System;

namespace Cairn.Tape
{
    /// <summary>What a tape may hold at most (format/spec.md section 6.4). A tape can come from anyone, so the reader refuses
    /// one beyond these with <see cref="TapeLimitException"/> before it uses the memory or the time; the writer stops
    /// before them, so it never makes a tape the reader refuses. Each is at least ten times the largest of the 564
    /// tapes there were on 2026-12-16 (<c>Cairn.Tape.Check measure</c>; docs/SAFE-TO-OPEN.md).</summary>
    public static class TapeLimits
    {
        /// <summary>The tape file, and its tail sidecar, each.</summary>
        public const int FileBytes = 8 << 20;
        /// <summary>The header's CBOR.</summary>
        public const int HeaderBytes = 2 << 20;
        /// <summary>All records' CBOR, the tail's included.</summary>
        public const int BodyBytes = 128 << 20;
        /// <summary>One record's CBOR, so one save too.</summary>
        public const int RecordBytes = 4 << 20;
        public const int Records = 500_000;
        /// <summary>Chunks of the tape file (a tail has one for each record).</summary>
        public const int Chunks = 10_000;
        /// <summary>Body segments: recording sessions.</summary>
        public const int Segments = 1_000;
        /// <summary>CBOR items in one record, or in the header.</summary>
        public const int RecordItems = 100_000;
        /// <summary>CBOR items in all records together, and in the index.</summary>
        public const int TapeItems = 1_000_000;
        /// <summary>Levels of CBOR arrays, maps and tags inside one another.</summary>
        public const int Depth = 96;
    }

    /// <summary>A tape beyond <see cref="TapeLimits"/>: refused whole, never read in part.</summary>
    public sealed class TapeLimitException : TapeFormatException
    {
        public TapeLimitException(string message) : base("over the limit: " + message) { }

        internal static void Check(long value, long limit, string what)
        {
            if (value > limit) throw new TapeLimitException($"{what} (at most {limit})");
        }
    }
}
