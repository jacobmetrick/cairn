using Cairn.Tape;
using CairnPlayback.Core;

/// <summary>One input through everything that reads a stranger's tape outside the game. An exception that gets out is a finding: each
/// step lets only its documented one through.</summary>
public static class Target
{
    /// <summary>The kinds of input: a whole file (chunk CRCs put right by the driver), a body's decoded records, a header's CBOR, a
    /// save's JSON, a tail's records, an index's CBOR.</summary>
    public const int Kinds = 6;

    static readonly byte[] PlainHeader = CborDiag.Parse("{1: \"FUZZ\", 2: \"v0.114.0\", 3: [], 10: true, 141: [1, 2, 13], 142: 1}").Encode();
    static readonly byte[] PlainBody = new[]
    {
        "{0: 20, 1: 1, 2: 1, 3: 0, 4: h'7b7d'}", "{0: 3, 2: 1, 5: 1, 6: 0, 7: \"CombatRoom\", 41: 0}", "{0: 1, 3: 1, 4: h'00', 5: \"NetPlayCardAction\", 6: 1}",
    }.SelectMany(d => CborDiag.Parse(d).Encode()).ToArray();

    public static void Run(int kind, byte[] data)
    {
        switch (kind)
        {
            case 0: Tape(data, null); break;
            case 1: Tape(File(PlainHeader, data), null); break;
            case 2: Tape(File(data, PlainBody), null); break;
            case 3:
                string json = System.Text.Encoding.UTF8.GetString(data);
                SaveCheck.Problem(json); SaveCheck.HistoryProblem(json);
                Tape(File(PlainHeader, CborDiag.Parse("{0: 20, 1: 1, 2: 1, 3: 0}").Set(4, CborValue.Bin(data)).Encode().Concat(CborDiag.Parse("{0: 3, 2: 1, 5: 1, 41: 0}").Encode()).ToArray()), null);
                break;
            case 4: Tape(File(PlainHeader, PlainBody), TailOf(data)); break;
            case 5: Tape(Craft.Close(File(PlainHeader, PlainBody), 3, data), null); break;
        }
    }

    static byte[] File(byte[] header, byte[] body) => Craft.Tape(
        Chunk.Encode(ChunkKind.Header, 0, 0, header), Chunk.Encode(ChunkKind.Body, TapeFormat.ChunkFlagSegmentStart, 0, Pack(body)));

    /// <summary>Brotli at its fastest, with a small window: the packing is not what is tested, and most of a run's time otherwise.</summary>
    static byte[] Pack(byte[] body)
    {
        var packed = new byte[System.IO.Compression.BrotliEncoder.GetMaxCompressedLength(body.Length)];
        System.IO.Compression.BrotliEncoder.TryCompress(body, packed, out int n, 0, 16);
        return packed[..n];
    }

    /// <summary>Tail chunks of the records in <paramref name="data"/>, cut where CBOR items end.</summary>
    static byte[] TailOf(byte[] data)
    {
        var ms = new MemoryStream();
        ms.Write(TapeFormat.Lead(TapeFormat.LeadFlagTailFile));
        uint n = 3;
        for (int p = 0; p < data.Length;)
        {
            int s = p, items = 1000;
            try { CborDecoder.Skip(data, ref p, ref items); } catch (CborException) { p = data.Length; }
            ms.Write(Chunk.Encode(ChunkKind.Tail, 0, n++, data.AsSpan(s, p - s)));
        }
        return ms.ToArray();
    }

    static void Tape(byte[] file, byte[]? tail)
    {
        try { var (header, index) = TapeReader.ReadSummary(file); Row(header, index); } catch (TapeFormatException) { }
        Tape t;
        try { t = TapeReader.Read(file, tail); } catch (TapeFormatException) { return; }
        // What the reader gives is consistent, whatever the file said.
        if (t.Index.Checkpoints.Any(c => c.Record < 0 || c.Record >= t.Records.Count) && !t.Damaged) throw new InvalidOperationException("an index past the records, and no damage");
        if (t.Records.Where((r, i) => r.Number != i).Any()) throw new InvalidOperationException("record numbers");
        foreach (var r in t.Records) { if (r.Kind >= 0) CairnPlayback.Core.TapeRecord.From(r).Describe(); }
        var time = new RecordedTime(t.Header, t.Records);
        if (t.Records.Count > 0) { time.MsAt(t.Records.Count - 1); time.Keys.Gap(0, t.Records.Count - 1); }
        BranchInfo.Of(t.Header); ReplayedRun.OriginalStartTime(t.Header);
        ModBuildCheck.Check(t.Header, "v0.114.0", new[] { new LiveMod("A", "1", true) });
        // Import: only its own refusal gets out.
        try { TapeVet.Require(file, tail, "fuzz.cairn"); } catch (InvalidDataException) { }
        // And a tape Run History finds already stored: unreadable ones become an error line.
        TapeShelf.List(new[] { new One(file, tail) });
    }

    static void Row(CborValue header, TapeIndex? index) { try { var row = new TapeRow { Path = "x.cairn" }; TapeShelf.Fill(row, header, index, false); if (row.Parts[0].Name is { } name) SeatLabels.Of(new Dictionary<int, string> { [1] = name }, new Dictionary<int, string>(), 2); } catch (ArgumentOutOfRangeException) { } }

    sealed class One(byte[] file, byte[]? tail) : ITapeSource
    {
        public string Label => "fuzz";
        public bool Own => true;
        public IEnumerable<string> Files() => new[] { "fuzz.cairn" };
        public byte[] Read(string f) => file;
        public bool HasTail(string f) => tail != null;
        public DateTime? Modified(string f) => null;
    }
}
