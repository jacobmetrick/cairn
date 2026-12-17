using System.Globalization;
using System.Text.Json;
using Cairn.Tape;

/// <summary>
/// `ids <tape or folder>... [--run FILE.run]...`: is a tape free of player account IDs (format spec 5.14)? Every decoded
/// byte (the header and each record) is searched with <see cref="IdScan"/> for the IDs of the given `.run` files, the IDs
/// the tape itself names (an older tape's header and owners), and any individual Steam ID, as a number, as text and at
/// every bit offset, inside gzip too. Prints counts and the forms found, never an ID. Exit code 1 when any is found.
/// </summary>
static class IdsCheck
{
    public static int Run(IEnumerable<string> args)
    {
        var tapes = new List<string>();
        var known = new HashSet<ulong>();
        var list = args.ToList();
        // --apply: the records put through PlayerIdMap first (a dry run of what the Recorder writes; checksums are not computed again).
        bool apply = list.Remove("--apply");
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] == "--run" && i + 1 < list.Count) { foreach (ulong id in RunIds(list[++i])) known.Add(id); continue; }
            if (list[i] == "--id" && i + 1 < list.Count) { known.Add(ulong.Parse(list[++i], CultureInfo.InvariantCulture)); continue; }
            if (Directory.Exists(list[i])) tapes.AddRange(Directory.GetFiles(list[i], "*.cairn", SearchOption.AllDirectories).OrderBy(f => f));
            else tapes.Add(list[i]);
        }
        Console.WriteLine($"{known.Count(PlayerNumbers.IsAccountId)} account ID(s) from .run files");
        int dirty = 0;
        foreach (string path in tapes)
        {
            var file = File.ReadAllBytes(path);
            string tail = path + TapeFormat.TailSuffix;
            var t = TapeReader.Read(file, File.Exists(tail) ? File.ReadAllBytes(tail) : null);
            var ids = new HashSet<ulong>(known);
            foreach (ulong id in Named(t)) ids.Add(id);
            var scan = new Cairn.Tape.IdScan(ids);
            var hits = new Dictionary<string, int>();
            void Look(string where, byte[] bytes)
            {
                if (scan.Find(bytes) is string form) hits[$"{where}: {form}"] = hits.GetValueOrDefault($"{where}: {form}") + 1;
            }
            var map = apply ? PlayerIdMap.For(ids) : PlayerIdMap.None;
            Look("header", map.Apply(CborDecoder.DecodeOne(t.Header.Encode())).Encode());
            foreach (var r in t.Records) Look($"kind {r.Kind}", apply && r.Kind >= 0 ? map.Apply(CborDecoder.DecodeOne(r.Bytes)).Encode() : r.Bytes);
            if (apply) Console.WriteLine($"  applied: {map.Map.Count} ID(s) replaced by stand-ins {string.Join(", ", map.Map.Values.OrderBy(v => v))}, {map.UnknownReplaced} unknown");
            bool promised = PlayerNumbers.Promised(t.Header);
            Console.WriteLine($"{Path.GetFileName(path)}: {t.Records.Count} records, {ids.Count(PlayerNumbers.IsAccountId)} account ID(s) looked for, " +
                              $"capability 14 {(promised ? "promised" : "not promised")}, {(hits.Count == 0 ? "no ID found" : hits.Values.Sum() + " place(s) with an ID")}");
            foreach (var h in hits.OrderBy(h => h.Key)) Console.WriteLine($"  {h.Value} x {h.Key}");
            if (hits.Count > 0) dirty++;
        }
        Console.WriteLine($"{tapes.Count - dirty} of {tapes.Count} tape(s) free of IDs");
        return dirty == 0 ? 0 : 1;
    }

    /// <summary>The players' IDs of a game `.run` file (its <c>players[].id</c>).</summary>
    static IEnumerable<ulong> RunIds(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
        if (doc.RootElement.TryGetProperty("players", out var players))
            foreach (var p in players.EnumerateArray())
                if (p.TryGetProperty("id", out var id) && id.TryGetUInt64(out ulong v)) yield return v;
    }

    /// <summary>Account IDs the tape names where IDs go: header keys 120 and 142, records' owners.</summary>
    static IEnumerable<ulong> Named(Tape t)
    {
        var found = new List<ulong>();
        void Add(CborValue v) { if (v is { IsUInt: true } && PlayerNumbers.IsAccountId(v.U)) found.Add(v.U); }
        void Walk(CborValue v, int depth)
        {
            if (v == null || depth > 8) return;
            if (v.IsUInt && PlayerNumbers.IsSteamShaped(v.U)) Add(v);
            if (v.IsArray) foreach (var i in v.Items) Walk(i, depth + 1);
            if (v.IsMap) foreach (var p in v.Pairs) { Walk(p.Key, depth + 1); Walk(p.Value, depth + 1); }
        }
        Add(t.Header.Get(142));
        if (t.Header.Get(120) is { IsMap: true } u) foreach (var p in u.Pairs) Add(p.Key);
        foreach (var r in t.Records)
            if (r.Value is CborValue v) Walk(v, 0);
        return found.Distinct();
    }
}
