using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Cairn.Tape;

/// <summary>
/// <c>scan-ids [--from &lt;tape-or-run&gt;]... &lt;tape&gt;...</c>: checks an unpacked tape (and its tail sidecar) for
/// platform account IDs anywhere in the header, index or records (live and superseded alike): CBOR integers and map
/// keys, text strings, UTF-8 text inside byte strings (saves, RunEnd, dumps), base64-encoded gzip payloads inside JSON
/// saves (such as <c>map_drawings</c>), and bit-shifted 64-bit little-endian (matching the game's <c>PacketWriter</c>)
/// and big-endian patterns inside binary payloads.
/// <para>
/// Always flags any individual SteamID64 (<c>76561197960265728..+2^32</c>), plus any extra target IDs harvested via
/// <c>--from</c> (for example from a <c>.run</c> file or an older tape). Never prints any raw ID value; exits 0 when no
/// tape has a hit, 1 when any hit is found (so Phase 1 tests can gate on exit code 0).
/// </para>
/// </summary>
static class IdScan
{
    public const ulong SteamFirst = 76561197960265728UL; // 0x01100001_00000000
    public const ulong SteamEnd = SteamFirst + (1UL << 32);
    const ulong AccountIdFrom = 1UL << 32;
    const int MaxGzipOutput = 16 * 1024 * 1024;

    static readonly Regex Digits = new(@"[0-9]{10,20}", RegexOptions.Compiled);
    static readonly Regex Base64Gzip = new(@"""(H4sI[A-Za-z0-9+/=]{8,})""", RegexOptions.Compiled);

    static readonly Dictionary<long, string> KindNames = new()
    {
        [1] = "Action", [2] = "Choice", [3] = "Boundary", [4] = "Session", [5] = "Aux", [6] = "Fault", [7] = "Checksum",
        [8] = "RewardClaim", [9] = "ShopBuy", [10] = "RestOption", [12] = "PlayResolved", [13] = "NetMessage", [14] = "ModState",
        [15] = "ConsoleCommand", [16] = "ModChoice", [17] = "ConsoleResult", [19] = "Opened", [20] = "Checkpoint", [21] = "ChoiceReserved",
        [22] = "RewardSetBegun", [23] = "RunEnd",
    };

    public sealed record Hit(string Where, string How, long? Record, long? Kind, int Alias);

    public sealed class Result
    {
        public List<Hit> Hits { get; } = new();
        public int DistinctIds { get; set; }
    }

    public static bool IsSteamId64(ulong v) => v >= SteamFirst && v < SteamEnd;

    public static int Run(IEnumerable<string> rawArgs)
    {
        var args = rawArgs.ToList();
        var targets = new HashSet<ulong>();
        var tapes = new List<string>();
        for (int i = 0; i < args.Count; i++)
        {
            if (args[i] == "--from" && i + 1 < args.Count)
            {
                CollectIdsFromFile(args[++i], targets);
            }
            else if (args[i].StartsWith("--from=", StringComparison.Ordinal))
            {
                CollectIdsFromFile(args[i]["--from=".Length..], targets);
            }
            else
            {
                tapes.Add(args[i]);
            }
        }
        if (tapes.Count == 0)
        {
            Console.WriteLine("usage: scan-ids [--from <tape-or-run>]... <tape>...");
            return 2;
        }

        int withHits = 0;
        foreach (var path in tapes)
        {
            var name = Path.GetFileName(path);
            var file = File.ReadAllBytes(path);
            var tailPath = path + TapeFormat.TailSuffix;
            var tail = File.Exists(tailPath) ? File.ReadAllBytes(tailPath) : null;
            Tape tape;
            try { tape = TapeReader.Read(file, tail); }
            catch (TapeFormatException e)
            {
                Console.WriteLine($"{name}: REJECTED ({e.Message})");
                withHits++;
                continue;
            }
            var res = Scan(tape, targets);
            if (res.Hits.Count == 0)
            {
                Console.WriteLine($"{name}: clean (0 ID hits)");
                continue;
            }
            withHits++;
            Console.WriteLine($"{name}: {res.Hits.Count} hit(s) across {res.DistinctIds} distinct ID(s)");
            var groups = res.Hits
                .GroupBy(h => (h.Where, h.How))
                .OrderByDescending(g => g.Count())
                .ThenBy(g => g.Key.Where, StringComparer.Ordinal)
                .ThenBy(g => g.Key.How, StringComparer.Ordinal);
            foreach (var g in groups)
            {
                var recs = g.Where(h => h.Record.HasValue).Select(h => h.Record!.Value).Distinct().OrderBy(x => x).ToList();
                string sample = recs.Count == 0 ? "" :
                    recs.Count <= 4 ? $" (records {string.Join(", ", recs.Select(r => "#" + r))})" :
                    $" (records #{recs[0]}, #{recs[1]}, ..., #{recs[^1]})";
                Console.WriteLine($"  {g.Count(),5}  {g.Key.Where} [{g.Key.How}]{sample}");
            }
        }
        Console.WriteLine(withHits == 0
            ? $"scan-ids: {tapes.Count} tape(s), all clean"
            : $"scan-ids: {withHits} of {tapes.Count} tape(s) had ID hits");
        return withHits == 0 ? 0 : 1;
    }

    /// <summary>Harvests account IDs (>= 2^32) from a reference .cairn tape or a text/JSON .run file without printing them.</summary>
    public static void CollectIdsFromFile(string path, HashSet<ulong> into)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length >= 5 && bytes[0] == (byte)'C' && bytes[1] == (byte)'A' && bytes[2] == (byte)'I' && bytes[3] == (byte)'R' && bytes[4] == (byte)'N')
        {
            var tailPath = path + TapeFormat.TailSuffix;
            var tail = File.Exists(tailPath) ? File.ReadAllBytes(tailPath) : null;
            var tape = TapeReader.Read(bytes, tail);
            CollectFromCbor(tape.Header, into);
            foreach (var r in tape.Records) CollectFromCbor(r.Value, into);
            return;
        }
        string text = Encoding.UTF8.GetString(bytes);
        foreach (Match m in Digits.Matches(text))
            if (ulong.TryParse(m.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var v) && IsSteamId64(v))
                into.Add(v);
    }

    static void CollectFromCbor(CborValue? v, HashSet<ulong> into)
    {
        if (v == null) return;
        switch (v.Type)
        {
            case CborType.UInt:
                if (IsSteamId64(v.U)) into.Add(v.U);
                break;
            case CborType.Text:
                foreach (Match m in Digits.Matches(v.Text))
                    if (ulong.TryParse(m.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && IsSteamId64(n))
                        into.Add(n);
                break;
            case CborType.Array:
                foreach (var item in v.Items) CollectFromCbor(item, into);
                break;
            case CborType.Map:
                foreach (var p in v.Pairs)
                {
                    if (p.Key.Type == CborType.UInt && p.Key.U >= AccountIdFrom && IsSteamId64(p.Key.U)) into.Add(p.Key.U);
                    CollectFromCbor(p.Key, into);
                    CollectFromCbor(p.Value, into);
                }
                break;
            case CborType.Tag:
                if (v.Items != null) foreach (var item in v.Items) CollectFromCbor(item, into);
                break;
        }
    }

    public static Result Scan(Tape tape, IReadOnlyCollection<ulong>? extraIds = null)
    {
        var targets = extraIds != null ? new HashSet<ulong>(extraIds) : new HashSet<ulong>();
        var aliases = new Dictionary<ulong, int>();
        var targetAscii = targets.Select(id => (id, bytes: Encoding.ASCII.GetBytes(id.ToString(CultureInfo.InvariantCulture)))).ToArray();
        var result = new Result();

        bool Matches(ulong v) => IsSteamId64(v) || targets.Contains(v);

        int AliasOf(ulong v)
        {
            if (!aliases.TryGetValue(v, out int a)) aliases[v] = a = aliases.Count + 1;
            return a;
        }

        void AddHit(string where, string how, long? rec, long? kind, ulong id) =>
            result.Hits.Add(new Hit(where, how, rec, kind, AliasOf(id)));

        void ScanText(string text, string where, string how, long? rec, long? kind)
        {
            foreach (Match m in Digits.Matches(text))
            {
                if (ulong.TryParse(m.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var v) && Matches(v))
                    AddHit(where, how, rec, kind, v);
            }
            // Also catch short synthetic target IDs (< 10 digits) bounded by non-digits.
            foreach (var t in targets)
            {
                if (t >= 1_000_000_000UL) continue;
                string s = t.ToString(CultureInfo.InvariantCulture);
                int idx = 0;
                while ((idx = text.IndexOf(s, idx, StringComparison.Ordinal)) >= 0)
                {
                    bool leftOk = idx == 0 || !char.IsAsciiDigit(text[idx - 1]);
                    int end = idx + s.Length;
                    bool rightOk = end == text.Length || !char.IsAsciiDigit(text[end]);
                    if (leftOk && rightOk) AddHit(where, how, rec, kind, t);
                    idx = end;
                }
            }
        }

        void ScanBytes(ReadOnlySpan<byte> data, string where, string prefix, long? rec, long? kind, bool checkGzip)
        {
            // 1. ASCII digit runs (catches UTF-8 JSON numbers, JSON keys, and embedded text strings).
            int i = 0;
            while (i < data.Length)
            {
                if (data[i] >= (byte)'0' && data[i] <= (byte)'9')
                {
                    int start = i;
                    while (i < data.Length && data[i] >= (byte)'0' && data[i] <= (byte)'9') i++;
                    int len = i - start;
                    if (len >= 10 && len <= 20)
                    {
                        ulong v = 0;
                        bool ok = true;
                        for (int j = start; j < i; j++)
                        {
                            ulong d = (ulong)(data[j] - (byte)'0');
                            if (v > (ulong.MaxValue - d) / 10) { ok = false; break; }
                            v = v * 10 + d;
                        }
                        if (ok && Matches(v)) AddHit(where, prefix + "utf8", rec, kind, v);
                    }
                    else if (targetAscii.Length > 0)
                    {
                        var slice = data.Slice(start, len);
                        foreach (var (id, ascii) in targetAscii)
                            if (slice.SequenceEqual(ascii)) AddHit(where, prefix + "utf8", rec, kind, id);
                    }
                }
                else i++;
            }

            // 2. Bit-shifted 64-bit little-endian (LSB-first, matching STS2 PacketWriter/BitSerializationUtil)
            //    and bit-shifted 64-bit big-endian (MSB-first).
            if (data.Length >= 8)
            {
                int lastFull = data.Length - 8;
                for (int b = 0; b <= lastFull; b++)
                {
                    ulong le0 = BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(b, 8));
                    if (Matches(le0)) AddHit(where, prefix + "bits-le", rec, kind, le0);
                    ulong be0 = BinaryPrimitives.ReadUInt64BigEndian(data.Slice(b, 8));
                    if (Matches(be0)) AddHit(where, prefix + "bits-be", rec, kind, be0);
                    if (b < lastFull)
                    {
                        ulong next = data[b + 8];
                        for (int shift = 1; shift < 8; shift++)
                        {
                            ulong le = (le0 >> shift) | (next << (64 - shift));
                            if (Matches(le)) AddHit(where, prefix + "bits-le", rec, kind, le);
                            ulong be = (be0 << shift) | (next >> (8 - shift));
                            if (Matches(be)) AddHit(where, prefix + "bits-be", rec, kind, be);
                        }
                    }
                }
            }

            // 3. Base64-encoded gzip strings inside JSON saves (e.g. map_drawings).
            if (checkGzip && data.Length >= 16 && data.IndexOf("H4sI"u8) >= 0)
            {
                string utf8 = Encoding.UTF8.GetString(data);
                foreach (Match m in Base64Gzip.Matches(utf8))
                {
                    byte[] compressed;
                    try { compressed = Convert.FromBase64String(m.Groups[1].Value); }
                    catch (FormatException) { continue; }
                    byte[]? unpacked = TryGunzip(compressed, MaxGzipOutput);
                    if (unpacked != null) ScanBytes(unpacked, where + "(gzip)", "gzip-", rec, kind, checkGzip: false);
                }
            }
        }

        void Walk(CborValue? v, string where, long? rec, long? kind)
        {
            if (v == null) return;
            switch (v.Type)
            {
                case CborType.UInt:
                    if (Matches(v.U)) AddHit(where, "uint", rec, kind, v.U);
                    break;
                case CborType.Text:
                    ScanText(v.Text, where, "text", rec, kind);
                    break;
                case CborType.Bytes:
                    ScanBytes(v.Bytes, where, "", rec, kind, checkGzip: true);
                    break;
                case CborType.Array:
                    foreach (var item in v.Items) Walk(item, where + "[]", rec, kind);
                    break;
                case CborType.Map:
                    foreach (var p in v.Pairs)
                    {
                        string seg;
                        if (p.Key.Type == CborType.UInt)
                        {
                            if (Matches(p.Key.U))
                            {
                                AddHit(where + ".<id>", "key", rec, kind, p.Key.U);
                                seg = "<id>";
                            }
                            else seg = p.Key.U.ToString(CultureInfo.InvariantCulture);
                        }
                        else if (p.Key.Type == CborType.Text)
                        {
                            ScanText(p.Key.Text, where + ".<key>", "key", rec, kind);
                            seg = Digits.Replace(p.Key.Text, m =>
                                ulong.TryParse(m.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && Matches(n) ? "<id>" : m.Value);
                        }
                        else
                        {
                            Walk(p.Key, where + ".<key>", rec, kind);
                            seg = "<key>";
                        }
                        Walk(p.Value, where + "." + seg, rec, kind);
                    }
                    break;
                case CborType.Tag:
                    if (v.Items != null) foreach (var item in v.Items) Walk(item, where, rec, kind);
                    break;
            }
        }

        Walk(tape.Header, "header", null, null);
        if (tape.Index != null)
        {
            Walk(tape.Index.Claims, "index.claims", null, null);
            Walk(tape.Index.Integrity, "index.integrity", null, null);
            Walk(tape.Index.Console, "index.console", null, null);
            foreach (var p in tape.Index.Other)
            {
                Walk(p.Key, "index.other.<key>", null, null);
                Walk(p.Value, "index.other", null, null);
            }
        }
        foreach (var r in tape.Records)
        {
            string kname = KindNames.TryGetValue(r.Kind, out var s) ? s : $"kind{r.Kind}";
            Walk(r.Value, kname, r.Number, r.Kind);
        }

        result.DistinctIds = aliases.Count;
        return result;
    }

    static byte[]? TryGunzip(byte[] compressed, int maxBytes)
    {
        try
        {
            using var ms = new MemoryStream(compressed);
            using var gz = new GZipStream(ms, CompressionMode.Decompress);
            using var outMs = new MemoryStream();
            var buf = new byte[8192];
            int total = 0;
            while (true)
            {
                int n = gz.Read(buf, 0, buf.Length);
                if (n == 0) break;
                total += n;
                if (total > maxBytes) return null;
                outMs.Write(buf, 0, n);
            }
            return outMs.ToArray();
        }
        catch (InvalidDataException) { return null; }
        catch (IOException) { return null; }
    }
}
