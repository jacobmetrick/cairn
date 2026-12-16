using Cairn.Tape;

/// <summary>
/// <c>timing &lt;tape&gt;...</c>: what decision timing (record keys 22–28, format spec 5.13) costs a recorded tape, and
/// what it says. Each tape's records are written again through <see cref="TapeWriter"/> twice, as they are and with
/// the seven keys left out, a cut before each room checkpoint (point 1) as the recorder cuts, then closed and repacked
/// (q11); the difference is their cost. Also prints the segments, the run's time as the game's timer counted it
/// (<see cref="RunClock"/>), the time paused and away, and the think times. Sizes, counts and times only
/// (docs/MIGRATION-MEASURES.md "Decision timing"); run it on copies.
/// </summary>
static class TimingCost
{
    public static int Run(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            var tailPath = path + TapeFormat.TailSuffix;
            var t = TapeReader.Read(File.ReadAllBytes(path), File.Exists(tailPath) ? File.ReadAllBytes(tailPath) : null);
            var times = TapeTiming.Times(t.Records);
            var clock = new RunClock(t.Records);
            int timed = times.Count(x => x != null), segments = times.Where(x => x != null).Select(x => x!.Value.Segment).Distinct().Count();
            var thinks = times.Where(x => x?.ThinkMs != null).Select(x => x!.Value.ThinkMs!.Value).OrderBy(x => x).ToList();
            long paused = times.Sum(x => x?.PausedMs ?? 0), unfocused = times.Sum(x => x?.UnfocusedMs ?? 0);
            long last = t.Records.Count > 0 ? t.Records[^1].Number : -1;
            string Clock(long ms) => $"{ms / 3_600_000}:{ms / 60_000 % 60:00}:{ms / 1000 % 60:00}";
            long with = Write(t, keep: true), without = Write(t, keep: false);
            long d = with - without;
            Console.WriteLine($"{Path.GetFileName(path)}: {t.Records.Count} records, {timed} timed in {segments} segment(s); run time {Clock(clock.MsAt(last))}, " +
                              $"active {Clock(clock.ActiveMsAt(last))}, paused {Clock(paused)}, unfocused {Clock(unfocused)}; " +
                              $"{thinks.Count} think times" + (thinks.Count > 0 ? $" (median {thinks[thinks.Count / 2] / 1000.0:0.0} s, max {thinks[^1] / 1000.0:0.0} s)" : "") +
                              $"; q11 {with:N0} B with, {without:N0} B without: {(d >= 0 ? "+" : "")}{d:N0} B ({100.0 * d / Math.Max(1, without):0.0}%)");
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
                    m.Pairs.AddRange(v.Pairs.Where(p => !(p.Key.Type == CborType.UInt && p.Key.U is >= 22 and <= 28)));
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

/// <summary>
/// <c>timing-stretch &lt;in&gt; &lt;out&gt; &lt;factor&gt;</c>: a test tape for Playback's timer and recorded tempo. A headless
/// re-record's timing is the replay's (tens of ms a decision); this writes a copy with keys 22, 23 and 27 times
/// <c>factor</c>, and on every 40th think time a 30 s pause (key 25) and on every 55th 20 s with the window unfocused
/// (key 26) added to the gap. The saves' <c>run_time</c> and the RunEnd's follow
/// the new gaps and header key 146 is left out, so the copy reads as a played tape. Only for tests: it is no recording.
/// </summary>
static class TimingStretch
{
    public static int Run(string input, string output, double factor)
    {
        var tailPath = input + TapeFormat.TailSuffix;
        var t = TapeReader.Read(File.ReadAllBytes(input), File.Exists(tailPath) ? File.ReadAllBytes(tailPath) : null);
        var dir = Path.GetDirectoryName(Path.GetFullPath(output))!;
        var name = Path.GetFileName(output);
        var storage = new FileTapeStorage(dir);
        int thinks = 0, pauses = 0, away = 0;
        // The saves' times as the game's timer would have them: the new gaps less the pauses, superseded records out.
        long runMs = 0;
        var header = CborValue.NewMap();
        foreach (var (k, v) in t.Header.Pairs) if (!(k.IsUInt && k.U == ReplayedRun.HeaderKey)) header.Set(k.U, v);
        using (var w = TapeWriter.Create(storage, name, header))
        {
            foreach (var r in t.Records)
            {
                var v = CborDecoder.DecodeOne(r.Bytes);
                ulong Scaled(ulong k) => (ulong)Math.Round((v.GetUInt(k) ?? 0) * factor);
                if (v.GetUInt(23) is not null)
                {
                    ulong gap = Scaled(23);
                    v.Set(23, gap);
                    foreach (ulong k in new ulong[] { 22, 27 }) if (v.GetUInt(k) is not null) v.Set(k, Scaled(k));
                    if (v.GetUInt(22) is not null)
                    {
                        thinks++;
                        if (thinks % 40 == 0) { v.Set(23, v.GetUInt(23)!.Value + 30_000).Set(25, 30_000); pauses++; }
                        else if (thinks % 55 == 0) { v.Set(23, v.GetUInt(23)!.Value + 20_000).Set(26, 20_000); away++; }
                    }
                }
                if (!r.Superseded) runMs += (long)(v.GetUInt(23) ?? 0) - (long)(v.GetUInt(25) ?? 0);
                if (r.Kind == Kind.Checkpoint) SetRunTime(v, 4, runMs / 1000);
                else if (r.Kind == Kind.RunEnd) SetRunTime(v, 11, runMs / 1000);
                if (r.Kind == 20 && v.GetUInt(1) == 1 && r.Number > 0) w.Cut();
                w.Append(v);
            }
            w.Close((t.Index ?? t.BuiltIndex)?.Claims);
        }
        TapeRepack.Repack(storage, name);
        Console.WriteLine($"{name}: gaps x{factor}, {pauses} pauses of 30 s and {away} unfocused stretches of 20 s added over {thinks} think times");
        return 0;
    }

    /// <summary>The top-level <c>run_time</c> of the JSON under <paramref name="key"/> set to <paramref name="seconds"/>, the rest byte for byte.</summary>
    private static void SetRunTime(CborValue record, ulong key, long seconds)
    {
        if (record.Get(key) is not { Type: CborType.Bytes, Bytes: { } json } || RecordedTime.RunTimeOf(record) == null) return;
        var reader = new System.Text.Json.Utf8JsonReader(json);
        reader.Read();
        while (reader.Read() && reader.TokenType == System.Text.Json.JsonTokenType.PropertyName)
        {
            bool found = reader.ValueTextEquals("run_time");
            reader.Read();
            if (!found) { reader.Skip(); continue; }
            int from = (int)reader.TokenStartIndex, to = (int)reader.BytesConsumed;
            record.Set(key, CborValue.Bin([.. json.AsSpan(0, from), .. System.Text.Encoding.UTF8.GetBytes(seconds.ToString()), .. json.AsSpan(to)]));
            return;
        }
    }
}
