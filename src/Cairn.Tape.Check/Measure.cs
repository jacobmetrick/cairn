using System.Text;
using Cairn.Tape;

/// <summary>
/// <c>measure &lt;tapes or folders&gt;</c>: the largest of everything the reader bounds, over many tapes, and the
/// console commands they hold (names only): what the limits were set from. Prints sizes and file names, no tape content.
/// </summary>
static class Measure
{
    public static int Run(IEnumerable<string> paths)
    {
        var max = new Dictionary<string, (long Value, string File)>();
        var commands = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var refused = new List<string>();
        int n = 0;
        foreach (string path in paths.SelectMany(p => Directory.Exists(p) ? Directory.EnumerateFiles(p, "*.cairn", SearchOption.AllDirectories) : new[] { p }))
        {
            string name = Path.GetFileName(path), tail = path + TapeFormat.TailSuffix;
            void Max(string what, long v) { if (!max.TryGetValue(what, out var m) || v > m.Value) max[what] = (v, name); }
            n++;
            byte[] file = File.ReadAllBytes(path), side = File.Exists(tail) ? File.ReadAllBytes(tail) : null;
            Max("file bytes", file.Length); Max("tail bytes", side?.Length ?? 0);
            Tape t;
            try { t = TapeReader.Read(file, side); }
            catch (Exception e) { refused.Add($"{name}: {e.GetType().Name}: {e.Message}"); continue; }
            foreach (var p in t.Problems.Where(p => p.Damage)) refused.Add($"{name}: {p}");
            Max("chunks", t.Chunks.Count);
            Max("header bytes", t.Header.Encode().Length);
            Max("body bytes", t.Records.Sum(r => (long)r.Bytes.Length));
            Max("segments", t.BuiltIndex.Segments.Count);
            Max("records", t.Records.Count);
            var h = Shape(t.Header);
            Max("header items", h.Items); Max("header depth", h.Depth);
            long items = h.Items;
            foreach (var r in t.Records)
            {
                var v = r.Value;
                var s = Shape(v);
                items += s.Items;
                Max("record bytes, checkpoints aside", r.Kind == Kind.Checkpoint ? 0 : r.Bytes.Length);
                Max("record items", s.Items); Max("record depth", s.Depth);
                if (r.Kind == Kind.Checkpoint) Max("save bytes", v.Get(4)?.Bytes?.Length ?? 0);
                if (r.Kind == Kind.RunEnd) Max("run end bytes", r.Bytes.Length);
                if (r.Kind == Kind.ConsoleCommand)
                {
                    string key = (v.GetText(2) ?? "?").ToLowerInvariant() + (v.Get(6)?.IsTrue == true ? " networked" : v.Get(6) == null ? " unknown" : " local") + (v.Get(5) != null ? " co-op action" : "");
                    commands[key] = commands.GetValueOrDefault(key) + 1;
                }
            }
            Max("items, whole tape", items);
        }
        Console.WriteLine($"{n} tapes");
        foreach (var (what, m) in max) Console.WriteLine($"{what,-32} {m.Value,12:N0}  {m.File}");
        Console.WriteLine("console commands: " + string.Join(", ", commands.Select(c => $"{c.Key} {c.Value}")));
        foreach (string r in refused.Distinct()) Console.WriteLine("  " + r);
        return 0;
    }

    static (long Items, int Depth) Shape(CborValue v)
    {
        long items = 1; int depth = 0;
        foreach (var c in (v.Items ?? new()).Concat((v.Pairs ?? new()).SelectMany(p => new[] { p.Key, p.Value })))
        {
            var s = Shape(c);
            items += s.Items; depth = Math.Max(depth, s.Depth + 1);
        }
        return (items, depth);
    }
}
