using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cairn.Tape;

/// <summary>Tape size through the real writer (docs/MIGRATION-MEASURES.md): an old lean `.spgn` tape's records, without
/// anchors, with the run's kept room-entry saves (cairn-playback seek cache, `fNNN-rRRR.cairnstart.json`) inserted as
/// point-1 Checkpoints before the record each was kept at, a cut before each. Written live (q5, tail sidecar on), closed,
/// then repacked (q11). Not a recorder: there are no fight-end checkpoints, raw inputs or new record kinds. Use copies of
/// test data only (the user's tapes and saves); the output folder should be git-ignored (`tapes/`).</summary>
static class SizeMeasure
{
    /// <summary>CAIRN_DROP_TIMING=1: keys 22–28 (decision timing, registry 2) left out, to measure their cost.</summary>
    static bool DropTiming => Environment.GetEnvironmentVariable("CAIRN_DROP_TIMING") == "1";
    /// <summary>CAIRN_DROP_ATTENTION=1: keys 33 and 34 (attention and offers, registry 2) left out, to measure their cost.</summary>
    static bool DropAttention => Environment.GetEnvironmentVariable("CAIRN_DROP_ATTENTION") == "1";

    public static int Run(string spgnPath, string savesDir, string outDir)
    {
        var spgn = File.ReadAllBytes(spgnPath);
        var (oldHeader, records) = ReadSpgn(spgn);
        var header = CborValue.NewMap();
        foreach (ulong k in new ulong[] { 1, 2, 3, 5, 6, 100, 101, 103, 104, 105, 106 })
            if (oldHeader.Get(k) is CborValue v) header.Set(k, v);
        if (records.FirstOrDefault(x => x.GetUInt(0) == 11)?.GetText(2) is string netIds) header.Set(110, netIds);
        header.Set(140, 1).Set(141, CborValue.Arr(CborValue.UInt(1), CborValue.UInt(2), CborValue.UInt(5), CborValue.UInt(7)));

        var saves = Directory.GetFiles(savesDir, "*.cairnstart.json")
            .Select(f => (file: f, floor: int.Parse(Path.GetFileName(f)[1..4]), node: JsonNode.Parse(File.ReadAllText(f))!))
            .OrderBy(s => (int)s.node["record"]!).ToList();

        Directory.CreateDirectory(outDir);
        string name = Path.GetFileNameWithoutExtension(spgnPath) + ".cairn";
        var storage = new FileTapeStorage(outDir);
        var sw = Stopwatch.StartNew();
        long encodeTicks = 0;
        int si = 0, checkpoints = 0;
        var preambleTiming = new List<(ulong Key, CborValue Value)>();
        long lastCheckpoint = -1;
        bool pendingRoomRef = false;
        using (var w = TapeWriter.Create(storage, name, header, new TapeWriterOptions { Window = int.Parse(Environment.GetEnvironmentVariable("CAIRN_WINDOW") ?? "22") }))
        {
            for (int r = 0; r < records.Count; r++)
            {
                var rec = records[r];
                long kind = (long)(rec.GetUInt(0) ?? 999);
                if (kind == 0)
                {
                    // preamble: in the header. Its E12 segment start (keys 23, 24, 28) goes onto the first record.
                    foreach (ulong k in new ulong[] { 23, 24, 28 }) if (rec.Get(k) is CborValue tv) preambleTiming.Add((k, tv));
                    continue;
                }
                if (Environment.GetEnvironmentVariable("CAIRN_SAVES_ONLY") == "1" && r > 2 && r < records.Count - 1 && !(si < saves.Count && (int)saves[si].node["record"]! <= r)) continue; // saves only: to compare with design 7.1
                if (kind == 11) continue; // net ID table: header key 110
                while (si < saves.Count && (int)saves[si].node["record"]! <= r)
                {
                    var save = saves[si].node["save"]!;
                    var c = save["cairn_counters"];
                    var cp = CborValue.NewMap().Set(0, (ulong)Kind.Checkpoint).Set(1, 1).Set(2, (ulong)saves[si].floor).Set(3, 0)
                        .Set(4, CborValue.Bin(Encoding.UTF8.GetBytes(save.ToJsonString(new JsonSerializerOptions { WriteIndented = false }))));
                    if (c != null)
                        cp.Set(5, CborValue.NewMap().Set(1, (ulong)(long)c["next_action_id"]!).Set(2, (ulong)(long)c["next_hook_id"]!));
                    long t0 = Stopwatch.GetTimestamp();
                    w.Cut();
                    lastCheckpoint = w.NextRecord;
                    w.Append(cp);
                    encodeTicks += Stopwatch.GetTimestamp() - t0;
                    checkpoints++;
                    pendingRoomRef = true;
                    si++;
                }
                var m = CborValue.NewMap();
                if (preambleTiming.Count > 0 && !DropTiming && rec.Get(24) == null && rec.Get(23) is CborValue gap && preambleTiming[0].Value is CborValue first)
                {
                    foreach (var (k, v) in preambleTiming) rec.Set(k, k == 23 ? CborValue.UInt(gap.U + first.U) : v);
                    preambleTiming.Clear();
                }
                else preambleTiming.Clear();
                foreach (var p in rec.Pairs)
                    if (!(p.Key.Type == CborType.UInt && p.Key.U == 1 && kind != 0)) m.Pairs.Add(p); // no anchors
                if (DropTiming) m.Pairs.RemoveAll(p => p.Key.Type == CborType.UInt && p.Key.U is >= 22 and <= 28);
                if (DropAttention) m.Pairs.RemoveAll(p => p.Key.Type == CborType.UInt && p.Key.U is 33 or 34);
                if (kind == Kind.Boundary && m.GetUInt(2) == BoundaryType.RoomEnter && pendingRoomRef)
                { m.Set(41, (ulong)lastCheckpoint); pendingRoomRef = false; }
                long t1 = Stopwatch.GetTimestamp();
                w.Append(m);
                encodeTicks += Stopwatch.GetTimestamp() - t1;
            }
            w.Close(oldHeader.Get(7));
        }
        double writeMs = sw.Elapsed.TotalMilliseconds;
        var live = storage.Read(name)!;
        sw.Restart();
        TapeRepack.Repack(storage, name);
        double repackMs = sw.Elapsed.TotalMilliseconds;
        var packed = storage.Read(name)!;
        sw.Restart();
        var t = TapeReader.Read(packed);
        double readMs = sw.Elapsed.TotalMilliseconds;
        if (t.Damaged || t.Status != TapeStatus.Closed) { Console.WriteLine("FAIL: " + string.Join("; ", t.Problems)); return 1; }

        string K(long n) => (n / 1024.0).ToString("0.0") + " KB";
        Console.WriteLine($"{Path.GetFileName(spgnPath)}: old .spgn {K(spgn.Length)}, {records.Count} records; {checkpoints} saves");
        Console.WriteLine($"  .cairn live q5:      {K(live.Length)} ({t.Chunks.Count(c => c.Kind == 2)} body chunks); written in {writeMs:0} ms (append+encode {encodeTicks * 1000.0 / Stopwatch.Frequency:0} ms, tail writes included)");
        Console.WriteLine($"  .cairn repacked q11: {K(packed.Length)}; repack {repackMs:0} ms; full read {readMs:0.0} ms");
        Console.WriteLine($"  decoded records: {K(t.Index.Segments.Sum(s => s.DecodedLength))}; checkpoints in index: {t.Index.Checkpoints.Count}");
        return 0;
    }

    static (CborValue header, List<CborValue> records) ReadSpgn(byte[] f)
    {
        if (f.Length < 19 || Encoding.ASCII.GetString(f, 0, 4) != "SPGN") throw new Exception("not an .spgn");
        int h = (int)BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(6));
        var header = CborDecoder.DecodeOne(f.AsSpan(10, h));
        int b = (int)BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(11 + h));
        var body = CborDecoder.DecodeOne(f.AsSpan(15 + h, b));
        return (header, body.Items);
    }
}
