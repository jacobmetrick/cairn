using System.IO.Compression;
using System.Text.Json.Nodes;
using Cairn.Tape;

/// <summary>Writes tapes the writer never would: any chunk with any payload and a right CRC (an attacker computes it too).
/// For the hostile vectors (op <c>craft</c>, format/vectors/README.md), the self-tests and the fuzzer's seeds.</summary>
static class Craft
{
    public sealed record Part(byte[] Bytes, int Times = 1);

    /// <summary>The parts one after another, as one whole Brotli stream; a small file however much they repeat.</summary>
    public static byte[] Brotli(params Part[] parts)
    {
        var ms = new MemoryStream();
        using (var b = new BrotliStream(ms, CompressionLevel.Optimal, true))
            foreach (var p in parts)
            {
                // In blocks, so a short part repeated half a million times is not half a million writes.
                int per = Math.Max(1, Math.Min(p.Times, (1 << 16) / Math.Max(1, p.Bytes.Length)));
                var block = new byte[per * p.Bytes.Length];
                for (int i = 0; i < per; i++) p.Bytes.CopyTo(block, i * p.Bytes.Length);
                int left = p.Times;
                for (; left >= per; left -= per) b.Write(block);
                for (; left > 0; left--) b.Write(p.Bytes);
            }
        return ms.ToArray();
    }

    public static byte[] Tape(params byte[][] chunks)
    {
        var ms = new MemoryStream();
        ms.Write(TapeFormat.Lead(0));
        foreach (var c in chunks) ms.Write(c);
        return ms.ToArray();
    }

    public static byte[] Header(CborValue header) => Chunk.Encode(ChunkKind.Header, 0, 0, header.Encode());

    public static byte[] Body(uint first, byte flags, params Part[] parts) => Chunk.Encode(ChunkKind.Body, flags, first, Brotli(parts));

    /// <summary>A closed tape's end: the index chunk with any payload, and the trailer pointing at it.</summary>
    public static byte[] Close(byte[] tape, uint records, byte[] index)
    {
        var ms = new MemoryStream();
        ms.Write(tape);
        ms.Write(Chunk.Encode(ChunkKind.Index, 0, records, index));
        ms.Write(Trailer.Encode(tape.Length));
        return ms.ToArray();
    }

    /// <summary>The <c>craft</c> step of a vector: <c>header</c> (diagnostic notation) or <c>header_parts</c> (compressed), <c>body</c>
    /// (parts: <c>hex</c> or <c>zeros</c>, with <c>times</c>; one body chunk), <c>index</c> (closes the tape with it).</summary>
    public static byte[] FromJson(JsonObject step)
    {
        static Part[] Parts(JsonNode n) => n.AsArray().Select(p => new Part(
            p!["hex"] is JsonNode hex ? Convert.FromHexString((string)hex!) : new byte[(int)p["zeros"]!], (int?)p["times"] ?? 1)).ToArray();
        var chunks = new List<byte[]>
        {
            step["header_parts"] is JsonNode hp ? Chunk.Encode(ChunkKind.Header, TapeFormat.ChunkFlagHeaderBrotli, 0, Brotli(Parts(hp)))
                : Header(CborDiag.Parse((string)step["header"]!)),
        };
        if (step["body"] is JsonNode body) chunks.Add(Body(0, TapeFormat.ChunkFlagSegmentStart, Parts(body)));
        var tape = Tape(chunks.ToArray());
        return step["index"] is JsonNode index ? Close(tape, (uint?)(long?)step["records"] ?? 0, CborDiag.Parse((string)index!).Encode()) : tape;
    }
}
