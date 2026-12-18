using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using SharpFuzz;

// A coverage-guided fuzzer for the tape reader and Playback's game-free core (tools/tape-fuzz/README.md):
//   TapeFuzz <work dir> [--seconds=60] [--runs=0] [--seed=1] [--seeds=DIR]... [--run=FILE]
// --runs: at least so many runs, in up to four times the seconds: a busy machine takes longer, it does not test less.
// Work dir (git-ignored): corpus\KIND\ what reached new code, findings\ what got out (an exception, over 10 s, over 1.5 GB).
var dirs = args.Where(a => !a.StartsWith("--")).ToList();
string? Option(string name) => args.FirstOrDefault(a => a.StartsWith("--" + name + "="))?[(name.Length + 3)..];
if (dirs.Count != 1) { Console.WriteLine("usage: TapeFuzz <work dir> [--seconds=60] [--runs=0] [--seed=1] [--seeds=DIR]... [--run=FILE]"); return 2; }
return new Fuzz(dirs[0], int.Parse(Option("seed") ?? "1")).Run(double.Parse(Option("seconds") ?? "60"), long.Parse(Option("runs") ?? "0"), args.Where(a => a.StartsWith("--seeds=")).Select(a => a[8..]), Option("run"));

sealed unsafe class Fuzz
{
    const int Map = 1 << 16, MaxInput = 1 << 17;
    static readonly TimeSpan Slow = TimeSpan.FromSeconds(10), Hung = TimeSpan.FromSeconds(30);
    const long Heavy = 1536L << 20;

    readonly string _work;
    readonly Random _r;
    readonly Action<int, byte[]> _target;
    readonly MethodInfo _fixChunk;
    readonly byte* _trace;
    readonly byte[] _seen = new byte[Map];
    readonly int _kinds;
    readonly List<byte[]>[] _corpus;
    readonly HashSet<string> _findings = new();
    readonly MemoryMappedViewAccessor _current;
    long _execs, _started, _until, _next;
    int _edges;

    public Fuzz(string work, int seed)
    {
        _work = Path.GetFullPath(work);
        _r = new Random(seed);
        foreach (string d in new[] { "corpus", "findings" }) Directory.CreateDirectory(Path.Combine(_work, d));
        // The target's copy, its branches counted into a map; SharpFuzz's own counter is the one the copy refers to.
        string bin = Path.Combine(_work, "bin" + Environment.ProcessId);
        Directory.CreateDirectory(bin);
        string copy = Path.Combine(bin, "TapeFuzz.Target.dll");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TapeFuzz.Target.dll"), copy, true);
        int methods = Fuzzer.Instrument(copy, _ => true, Options.Value).Count();
        _trace = (byte*)NativeMemory.AllocZeroed(Map);
        SharpFuzz.Common.Trace.SharedMem = _trace;
        var assembly = Assembly.LoadFrom(copy);
        var target = assembly.GetType("Target")!;
        _target = target.GetMethod("Run")!.CreateDelegate<Action<int, byte[]>>();
        _kinds = (int)target.GetField("Kinds")!.GetRawConstantValue()!;
        _fixChunk = assembly.GetType("Cairn.Tape.Crc32C")!.GetMethod("Compute", new[] { typeof(ReadOnlySpan<byte>) })!;
        _crc = _fixChunk.CreateDelegate<Crc>();
        _corpus = Enumerable.Range(0, _kinds).Select(_ => new List<byte[]>()).ToArray();
        // The input under way, in a file the system writes out even when this process dies (a stack overflow).
        _current = MemoryMappedFile.CreateFromFile(Path.Combine(_work, "current.bin"), FileMode.Create, null, MaxInput + 16).CreateViewAccessor();
        Console.WriteLine($"{methods} types instrumented");
    }

    delegate uint Crc(ReadOnlySpan<byte> data);
    readonly Crc _crc;

    public int Run(double seconds, long least, IEnumerable<string> seedDirs, string? one)
    {
        new Thread(Watch) { IsBackground = true }.Start();
        if (one != null)
        {
            var b = File.ReadAllBytes(one);
            int kind = int.Parse(Path.GetFileName(one).Split('-')[0]);
            Try(kind, b, true);
            return _findings.Count == 0 ? 0 : 1;
        }
        foreach (var (kind, data) in Seeds(seedDirs)) Try(kind, data);
        int seeds = _corpus.Sum(c => c.Count);
        Console.WriteLine($"{seeds} seeds kept, {_edges} edges");
        var clock = Stopwatch.StartNew();
        // Whole milliseconds in fields: as doubles in locals these were seen to change under way, and the run ended early.
        _until = (long)(seconds * 1000);
        _next = 10_000;
        while (clock.ElapsedMilliseconds < _until || (_execs < least && clock.ElapsedMilliseconds < 4 * _until))
        {
            int kind = _r.Next(_kinds);
            if (_corpus[kind].Count == 0) continue;
            // The newest finds more often: they are where new code was reached last.
            var list = _corpus[kind];
            var data = list[_r.Next(3) == 0 ? list.Count - 1 - _r.Next(Math.Min(20, list.Count)) : _r.Next(list.Count)];
            Try(kind, Mutate(kind, data));
            if (clock.ElapsedMilliseconds > _next) { Report(clock); _next += Math.Max(10_000, _until / 20); }
        }
        Report(clock);
        if (_execs < least) Console.WriteLine($"fuzz: a slow machine: {_execs} of {least} runs in {clock.Elapsed.TotalSeconds:0} s");
        if (clock.ElapsedMilliseconds < _until) { Console.WriteLine($"fuzz: ended after {clock.ElapsedMilliseconds} of {_until} ms"); return 1; }
        Console.WriteLine(_findings.Count == 0 ? "fuzz: OK, nothing got out" : $"fuzz: {_findings.Count} finding(s) in {Path.Combine(_work, "findings")}");
        return _findings.Count == 0 ? 0 : 1;
    }

    void Report(Stopwatch clock) => Console.WriteLine($"{clock.Elapsed.TotalSeconds,6:0} s  {_execs,9} runs  {_edges} edges  corpus {string.Join("/", _corpus.Select(c => c.Count))}  findings {_findings.Count}");

    void Try(int kind, byte[] data, bool show = false)
    {
        if (data.Length > MaxInput) return;
        _current.Write(0, kind); _current.Write(4, data.Length); _current.WriteArray(8, data, 0, data.Length);
        new Span<byte>(_trace, Map).Clear();
        SharpFuzz.Common.Trace.PrevLocation = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        Volatile.Write(ref _started, Stopwatch.GetTimestamp());
        var sw = Stopwatch.StartNew();
        string? bad = null;
        Exception? thrown = null;
        try { _target(kind, data); }
        catch (Exception e) { thrown = e; bad = e.GetType().Name + " " + (new StackTrace(e).GetFrames().Select(f => f.GetMethod()).FirstOrDefault(m => m?.DeclaringType?.Assembly.GetName().Name == "TapeFuzz.Target") is { } at ? at.DeclaringType!.Name + "." + at.Name : ""); }
        sw.Stop();
        Volatile.Write(ref _started, 0);
        long used = GC.GetAllocatedBytesForCurrentThread() - before;
        _execs++;
        if (bad == null && sw.Elapsed > Slow) bad = "slow";
        if (bad == null && used > Heavy) bad = "heavy";
        if (show) Console.WriteLine($"{sw.ElapsedMilliseconds} ms, {used >> 20} MB allocated" + (thrown == null ? "" : "\n" + thrown));
        bool more = false;
        for (int i = 0; i < Map; i++)
        {
            byte n = _trace[i];
            if (n == 0) continue;
            byte bucket = n switch { 1 => 1, 2 => 2, 3 => 4, < 8 => 8, < 16 => 16, < 32 => 32, < 128 => 64, _ => 128 };
            if ((_seen[i] & bucket) != 0) continue;
            if (_seen[i] == 0) _edges++;
            _seen[i] |= bucket;
            more = true;
        }
        if (more) { _corpus[kind].Add(data); if (_execs > 1000) Save("corpus", kind, data, null); }
        if (bad != null && _findings.Add(kind + " " + bad)) { Save("findings", kind, data, bad); Console.WriteLine($"FINDING kind {kind}: {bad} ({sw.ElapsedMilliseconds} ms, {used >> 20} MB): {thrown?.Message}"); }
    }

    string Save(string dir, int kind, byte[] data, string? what)
    {
        string name = $"{kind}-{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data))[..12]}{(what == null ? "" : "-" + new string(what.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray()))}.bin";
        string path = Path.Combine(_work, dir, name);
        File.WriteAllBytes(path, data);
        return path;
    }

    /// <summary>An input that never ends: it is in current.bin, and the process stops there.</summary>
    void Watch()
    {
        while (true)
        {
            Thread.Sleep(500);
            long at = Volatile.Read(ref _started);
            if (at == 0 || Stopwatch.GetElapsedTime(at) < Hung) continue;
            int kind = _current.ReadInt32(0);
            var data = new byte[_current.ReadInt32(4)];
            _current.ReadArray(8, data, 0, data.Length);
            Console.WriteLine($"FINDING kind {kind}: hung; {Save("findings", kind, data, "hung")}");
            Environment.Exit(1);
        }
    }

    // ---- seeds ------------------------------------------------------------------------------------------------------

    IEnumerable<(int, byte[])> Seeds(IEnumerable<string> dirs)
    {
        foreach (string dir in dirs)
            foreach (string f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
            {
                var b = File.ReadAllBytes(f);
                string name = Path.GetFileName(f);
                if (name.EndsWith(".cairn"))
                {
                    yield return (0, b);
                    foreach (var (kind, part) in Parts(b)) yield return (kind, part);
                }
                else if (name.EndsWith(".bin") && char.IsDigit(name[0])) yield return (name[0] - '0', b);
            }
        string save = "{\"schema_version\":1,\"players\":[{\"character_id\":\"CHARACTER.A\",\"net_id\":1,\"current_hp\":5,\"max_hp\":9,\"gold\":3,\"max_potion_slot_count\":3,\"deck\":[{\"id\":\"CARD.A\",\"current_upgrade_level\":1,\"props\":{\"ints\":[{\"name\":\"X\",\"value\":1}]}}],\"relics\":[{\"id\":\"RELIC.A\"}],\"potions\":[null]}],"
            + "\"acts\":[{\"id\":\"ACT.A\",\"saved_map\":{\"width\":7,\"height\":16,\"points\":[]}}],\"current_act_index\":0,\"rng\":{\"seed\":\"AB12\",\"rngs\":{}},\"visited_map_coords\":[{\"col\":1,\"row\":2}],"
            + "\"map_point_history\":[[{\"map_point_type\":\"monster\",\"player_stats\":[{\"player_id\":1,\"current_hp\":5,\"max_hp\":9}],\"rooms\":[{\"room_type\":\"monster\",\"model_id\":\"ENCOUNTER.A\"}]}]],\"start_time\":1765400000,\"map_drawings\":\"H4sIAAAAAAAAA2NgYGAAAAAA//8=\"}";
        yield return (3, Encoding.UTF8.GetBytes(save));
        yield return (3, Encoding.UTF8.GetBytes("{}"));
    }

    /// <summary>A tape's header, body (per segment) and index, unpacked: the inputs of their own kinds.</summary>
    static IEnumerable<(int, byte[])> Parts(byte[] f)
    {
        var body = new MemoryStream();
        for (int p = 8; p + 16 <= f.Length;)
        {
            uint len = BitConverter.ToUInt32(f, p);
            if (len > f.Length - p - 16) break;
            byte kind = f[p + 4], flags = f[p + 5];
            var payload = f.AsSpan(p + 12, (int)len).ToArray();
            if (kind == 1) { if (((flags & 1) == 0 ? payload : Unpack(payload)) is { } h) yield return (2, h); }
            if (kind == 2) { if ((flags & 1) != 0) { if (Unpack(body.ToArray()) is { Length: > 0 } b) { yield return (1, b); yield return (4, b); } body.SetLength(0); } body.Write(payload); }
            if (kind == 4) yield return (5, payload);
            p += 16 + (int)len;
        }
        if (Unpack(body.ToArray()) is { Length: > 0 } last) { yield return (1, last); yield return (4, last); }
    }

    static byte[]? Unpack(byte[] packed)
    {
        var dec = new System.IO.Compression.BrotliDecoder();
        var buf = new byte[MaxInput];
        try { dec.Decompress(packed, buf, out _, out int n); return buf[..n]; } finally { dec.Dispose(); }
    }

    // ---- mutations ----------------------------------------------------------------------------------------------------

    static readonly byte[][] CborWords = new[]
    {
        "00", "01", "17", "1818", "18ff", "19ffff", "1a7fffffff", "1affffffff", "1b7fffffffffffffff", "1bffffffffffffffff", "20", "3affffffff", "3b7fffffffffffffff", "3bffffffffffffffff",
        "40", "60", "80", "a0", "81", "a100", "9a000f4240", "9affffffff", "ba00000002", "5a00ffffff", "7affffffff", "9f", "bf", "5f", "7f", "ff", "c0", "d81e", "f4", "f5", "f6", "f97e00", "fb7ff0000000000000",
        "a1000118", "a2000301", "a20014", "a2000402182a01", "182903", "182b00", "02", "03", "04", "05", "06", "07", "08", "09", "0a", "0b", "1878", "188d", "188e", "1879", "1882", "1892",
    }.Select(h => Convert.FromHexString(h.Length % 2 == 0 ? h : h + "0")).ToArray();

    static readonly byte[][] JsonWords = new[]
    {
        "null", "true", "{}", "[]", "\"\"", "-1", "0", "2147483647", "2147483648", "-2147483648", "9223372036854775807", "1e999", "1.5", "\"\\ud800\"", "\"\\u0000\"", "[[[[[[[[", "{\"a\":", "\"players\":", "\"acts\":", "\"rng\":", "\"seed\":",
        "\"net_id\":", "\"deck\":", "\"current_upgrade_level\":", "\"width\":", "\"map_drawings\":", "\"map_point_history\":", "\"rooms\":", "\"player_stats\":", "\"room_type\":", "\"model_id\":", "\"max_hp\":", "\"start_time\":", "\"current_act_index\":", ",", ":", "]", "}",
    }.Select(Encoding.UTF8.GetBytes).ToArray();

    byte[] Mutate(int kind, byte[] data)
    {
        var b = new List<byte>(data);
        var words = kind == 3 ? JsonWords : CborWords;
        int times = 1 << _r.Next(6);
        for (int i = 0; i < times; i++)
        {
            int at = _r.Next(b.Count + 1), left = b.Count - at;
            switch (_r.Next(10))
            {
                case 0: if (left > 0) b[at] ^= (byte)(1 << _r.Next(8)); break;
                case 1: if (left > 0) b[at] = (byte)_r.Next(256); break;
                case 2: if (left > 0) b[at] = (byte)(b[at] + _r.Next(-8, 9)); break;
                case 3: if (left > 0) b.RemoveRange(at, _r.Next(1, Math.Min(left, 1 << _r.Next(10)) + 1)); break;
                case 4: b.InsertRange(at, words[_r.Next(words.Length)]); break;
                case 5: { var w = words[_r.Next(words.Length)]; b.RemoveRange(at, Math.Min(left, w.Length)); b.InsertRange(at, w); break; }
                case 6: if (left > 0) { var part = b.GetRange(at, _r.Next(1, Math.Min(left, 1 << _r.Next(12)) + 1)); b.InsertRange(_r.Next(b.Count + 1), part); } break;
                case 7: if (left > 0 && b.Count < MaxInput / 4) { var part = b.GetRange(at, _r.Next(1, Math.Min(left, 64) + 1)); int n = _r.Next(2, 200); for (int k = 0; k < n && b.Count < MaxInput / 2; k++) b.InsertRange(at, part); } break;
                case 8: { var other = _corpus[kind][_r.Next(_corpus[kind].Count)]; if (other.Length > 0) { int s = _r.Next(other.Length); b.InsertRange(at, other.Skip(s).Take(_r.Next(1, Math.Min(other.Length - s, 4096) + 1))); } break; }
                case 9: if (left >= 4) { uint v = _r.Next(4) switch { 0 => 0, 1 => uint.MaxValue, 2 => (uint)b.Count, _ => (uint)_r.Next() }; for (int k = 0; k < 4; k++) b[at + k] = (byte)(v >> 8 * k); } break;
            }
            if (b.Count > MaxInput) b.RemoveRange(MaxInput, b.Count - MaxInput);
        }
        var made = b.ToArray();
        // An attacker computes the checksums too; one input in eight keeps them wrong.
        if (kind == 0 && _r.Next(8) != 0) Checksums(made);
        return made;
    }

    void Checksums(byte[] f)
    {
        int p = 8;
        int end = f.Length >= 28 && Encoding.ASCII.GetString(f, f.Length - 12, 5) == "CAIRN" ? f.Length - 20 : f.Length;
        while (p + 16 <= end)
        {
            uint len = BitConverter.ToUInt32(f, p);
            if (len > end - p - 16) break;
            BitConverter.TryWriteBytes(f.AsSpan(p + 12 + (int)len), _crc(f.AsSpan(p + 4, 8 + (int)len)));
            p += 16 + (int)len;
        }
        if (end < f.Length) BitConverter.TryWriteBytes(f.AsSpan(f.Length - 4), _crc(f.AsSpan(f.Length - 20, 16)));
    }
}
