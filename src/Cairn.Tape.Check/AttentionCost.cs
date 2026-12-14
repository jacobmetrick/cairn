using Cairn.Tape;

/// <summary>
/// <c>attention &lt;tape&gt;...</c>: what record keys 33 and 34 (attention and offers, format spec 5.12) cost a recorded tape.
/// Each tape's records are written again through <see cref="TapeWriter"/> twice, as they are and with the two keys left
/// out, a cut before each room checkpoint (point 1) as the recorder cuts, then closed and repacked (q11); the difference
/// is their cost. Also counts the entries. Sizes and counts only (docs/MIGRATION-MEASURES.md "Attention"); run it on copies.
/// </summary>
static class AttentionCost
{
    public static int Run(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            var tailPath = path + TapeFormat.TailSuffix;
            var t = TapeReader.Read(File.ReadAllBytes(path), File.Exists(tailPath) ? File.ReadAllBytes(tailPath) : null);
            int withAttention = 0, withOffers = 0, attention = 0, offers = 0;
            foreach (var r in t.Records)
            {
                if (r.Value.Get(33) is { } a) { withAttention++; attention += a.Items?.Count ?? 0; }
                if (r.Value.Get(34) is { } o) { withOffers++; offers += o.Items?.Count ?? 0; }
            }
            long with = Write(t, keep: true), without = Write(t, keep: false);
            long d = with - without;
            Console.WriteLine($"{Path.GetFileName(path)}: {t.Records.Count} records; key 33 on {withAttention} ({attention} entries), key 34 on {withOffers} ({offers} offers); " +
                              $"q11 {with:N0} B with, {without:N0} B without: {(d >= 0 ? "+" : "")}{d:N0} B ({100.0 * d / Math.Max(1, without):0.0}%)");
        }
        return 0;
    }

    static long Write(Tape t, bool keep)
    {
        var storage = new MemoryTapeStorage();
        using (var w = TapeWriter.Create(storage, "m.cairn", t.Header))
        {
            foreach (var r in t.Records)
            {
                var v = r.Value;
                if (!keep)
                {
                    var m = CborValue.NewMap();
                    m.Pairs.AddRange(v.Pairs.Where(p => !(p.Key.Type == CborType.UInt && p.Key.U is 33 or 34)));
                    v = m;
                }
                if (r.Kind == 20 && v.GetUInt(1) == 1 && r.Number > 0) w.Cut();
                w.Append(v);
            }
            w.Close((t.Index ?? t.BuiltIndex)?.Claims);
        }
        TapeRepack.Repack(storage, "m.cairn");
        return storage.Read("m.cairn")!.Length;
    }
}
