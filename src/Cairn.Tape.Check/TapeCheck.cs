using System.Text.Json;
using Cairn.Tape;

/// <summary>
/// <c>check &lt;tape&gt;...</c>: reads recorded tapes (with their tail sidecars) and says whether each reads clean: no
/// problem at all from the reader, and the recorder's own promises hold (every checkpoint's save is JSON, a room
/// entry's key 41 names a checkpoint, the header has the keys a recorder writes). Prints sizes and counts only, never
/// the header's text values (seeds and net IDs are the user's data). Exit code 1 when any tape is not clean.
/// </summary>
static class TapeCheck
{
    public static int Run(IEnumerable<string> paths)
    {
        int bad = 0, n = 0;
        foreach (var path in paths)
        {
            n++;
            if (!CheckOne(path)) bad++;
        }
        Console.WriteLine(bad == 0 ? $"check: {n} tape(s), all clean" : $"check: {bad} of {n} tape(s) not clean");
        return bad == 0 && n > 0 ? 0 : 1;
    }

    static readonly Dictionary<long, string> KindNames = new()
    {
        [1] = "Action", [2] = "Choice", [3] = "Boundary", [4] = "Session", [5] = "Aux", [6] = "Fault", [7] = "Checksum",
        [8] = "RewardClaim", [9] = "ShopBuy", [10] = "RestOption", [12] = "PlayResolved", [13] = "NetMessage", [14] = "ModState",
        [15] = "ConsoleCommand", [16] = "ModChoice", [17] = "ConsoleResult", [19] = "Opened", [20] = "Checkpoint", [21] = "ChoiceReserved",
        [22] = "RewardSetBegun", [23] = "RunEnd",
    };

    static bool CheckOne(string path)
    {
        var name = Path.GetFileName(path);
        var file = File.ReadAllBytes(path);
        var tailPath = path + TapeFormat.TailSuffix;
        var tail = File.Exists(tailPath) ? File.ReadAllBytes(tailPath) : null;
        Tape t;
        try { t = TapeReader.Read(file, tail); }
        catch (TapeFormatException e)
        {
            Console.WriteLine($"{name}: REJECTED ({e.Message})");
            return false;
        }
        var issues = new List<string>();
        foreach (var p in t.Problems) issues.Add(p.ToString());

        var h = t.Header;
        foreach (ulong k in new ulong[] { 1, 2, 3, 5, 6, 8, 10, 100, 101, 103, 110, 140, 141, 142 })
            if (h.Get(k) == null) issues.Add($"header key {k} missing");

        var kinds = new SortedDictionary<long, int>();
        var checkpoints = new HashSet<long>();
        int saves = 0, counters = 0, points0 = 0;
        long saveBytes = 0;
        foreach (var r in t.Records)
        {
            kinds[r.Kind] = kinds.GetValueOrDefault(r.Kind) + 1;
            if (r.Kind != 20) continue;
            checkpoints.Add(r.Number);
            var v = r.Value;
            var save = v.Get(4);
            if (save?.Type != CborType.Bytes) { issues.Add($"checkpoint #{r.Number} has no save bytes"); continue; }
            saves++;
            saveBytes += save.Bytes.Length;
            try { using var _ = JsonDocument.Parse(save.Bytes, new JsonDocumentOptions { MaxDepth = 512 }); }
            catch (JsonException e) { issues.Add($"checkpoint #{r.Number}: save is not JSON ({e.Message})"); }
            if (v.Get(5) != null) counters++;
            if (v.GetUInt(1) == 0) points0++;
        }
        foreach (var r in t.Records)
        {
            if (r.Kind != 3 || r.Value.GetUInt(2) != 1) continue;
            if (r.Value.GetInt(41) is { } cp && !checkpoints.Contains(cp)) issues.Add($"room entry #{r.Number}: key 41 names #{cp}, not a checkpoint");
        }
        if (saves == 0) issues.Add("no checkpoint");

        var idx = t.Index;
        string claims = idx.Claims == null ? "-" : $"result {idx.Claims.GetInt(1)}, floor {idx.Claims.GetInt(2)}";
        Console.WriteLine($"{name}: {t.Status.ToString().ToLowerInvariant()}{(idx.Repacked ? ", repacked" : "")}, {file.Length:N0} bytes, " +
                          $"{t.Records.Count} records ({t.TailRecords} from the tail), {idx.Segments.Count} segment(s), " +
                          $"{idx.Checkpoints.Count} live checkpoints ({points0} at point 0, {counters} with counters; saves {saveBytes / 1024:N0} KB raw), " +
                          $"{idx.Rooms.Count} rooms; claims: {claims}");
        Console.WriteLine("  kinds: " + string.Join(" ", kinds.Select(kv => $"{(KindNames.TryGetValue(kv.Key, out var s) ? s : kv.Key.ToString())}={kv.Value}")));
        if (t.Status == TapeStatus.Closed && !t.Damaged && idx.Repacked)
        {
            // A one-session tape re-encoded at the live quality with the same cuts is the file the writer had before its
            // repack (to the index's repacked flag): the q5 size of the size measure.
            var q5 = TapeRepack.Repack(file, TapeFormat.LiveQuality);
            Console.WriteLine($"  q5 (live) size: {q5.Length:N0} bytes{(idx.Segments.Count > 1 ? " (one segment; the live file had " + idx.Segments.Count + ")" : "")}");
        }
        foreach (var i in issues) Console.WriteLine("  " + i);
        Console.WriteLine(issues.Count == 0 ? "  clean" : $"  NOT CLEAN ({issues.Count} issue(s))");
        return issues.Count == 0;
    }
}
