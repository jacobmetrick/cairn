using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cairn.Tape;

/// <summary>The format's vectors (format/vectors/README.md). Each `NAME.json` has a `build` list of steps and an
/// `expect` object: what the reader makes of `NAME.cairn` (and `NAME.cairn.tail`). `gen` runs the steps, writes the
/// files and fills `expect`; `check` reads the committed files and compares with `expect`, then runs the steps again
/// and compares what they write with the committed files.</summary>
static class Vectors
{
    const string TapeName = "v.cairn";
    const string TailName = TapeName + TapeFormat.TailSuffix;

    sealed class Built
    {
        public byte[] Tape;
        public byte[] Tail;
    }

    static Built Build(JsonArray steps)
    {
        var s = new MemoryTapeStorage();
        TapeWriter w = null;
        byte[] savedTail = null;
        foreach (var node in steps)
        {
            var st = node!.AsObject();
            string op = (string)st["op"]!;
            switch (op)
            {
                case "create": w = TapeWriter.Create(s, TapeName, CborDiag.Parse((string)st["header"]!)); break;
                case "append": w!.Append(CborDiag.Parse((string)st["record"]!)); break;
                case "cut": w!.Cut(); break;
                case "close": w!.Close(st["claims"] is JsonNode c ? CborDiag.Parse((string)c!) : null); w.Dispose(); w = null; break;
                case "craft": s.WriteAtomic(TapeName, Craft.FromJson(st)); break;
                case "crash": w?.Dispose(); w = null; break;
                case "resume": w = TapeWriter.Resume(s, TapeName); break;
                case "repack": TapeRepack.Repack(s, TapeName); break;
                case "save-tail": savedTail = s.Read(TailName); break;
                case "restore-tail": s.WriteAtomic(TailName, savedTail!); break;
                case "truncate":
                    {
                        string f = File(st);
                        var b = s.Read(f)!;
                        s.WriteAtomic(f, b.AsSpan(0, b.Length - (int)st["bytes"]!).ToArray());
                        break;
                    }
                case "xor":
                    {
                        string f = File(st);
                        var b = s.Read(f)!;
                        int off;
                        if (st["chunk"] is JsonNode ci)
                        {
                            // a byte of the payload of the file's chunk number `chunk` (0 = the header chunk)
                            var chunks = ChunkScanner.Scan(b, TapeFormat.LeadSize, b.Length, out _, out _);
                            off = (int)chunks[(int)ci].Offset + TapeFormat.ChunkHeaderSize + (int)st["offset"]!;
                        }
                        else
                        {
                            off = (int)st["offset"]!;
                            if (off < 0) off += b.Length;
                        }
                        b[off] ^= (byte)(int)st["value"]!;
                        s.WriteAtomic(f, b);
                        break;
                    }
                default: throw new Exception("unknown step " + op);
            }
        }
        w?.Dispose();
        var tail = s.Read(TailName);
        if (tail != null && tail.Length <= TapeFormat.LeadSize) tail = null;
        return new Built { Tape = s.Read(TapeName)!, Tail = tail };
    }

    static string File(JsonObject st) => (string?)st["file"] == "tail" ? TailName : TapeName;

    /// <summary>What the reader makes of a file, as JSON.</summary>
    public static JsonObject Expect(byte[] tape, byte[]? tail)
    {
        var o = new JsonObject();
        Tape t;
        try { t = TapeReader.Read(tape, tail); }
        catch (TapeFormatException e)
        {
            o["status"] = "rejected";
            o["reason"] = e.Message;
            return o;
        }
        o["status"] = t.Status == TapeStatus.Closed ? "closed" : "in_progress";
        o["version"] = $"{t.Major}.{t.Minor}";
        o["header"] = t.Header.ToDiag();
        // Capability flags this reader does not know, by kind (spec 5.10); only when there are some.
        var must = TapeCapabilities.UnknownMustUnderstand(t.Header);
        var may = TapeCapabilities.UnknownMayIgnore(t.Header);
        if (must.Count + may.Count > 0)
            o["unknown_capabilities"] = new JsonObject { ["must"] = new JsonArray(must.Select(x => (JsonNode)JsonValue.Create(x)).ToArray()), ["may"] = new JsonArray(may.Select(x => (JsonNode)JsonValue.Create(x)).ToArray()) };
        // Who says they played which part (spec 5.16), as a reader may show it; only when the header has a name key.
        if (t.Header.Get(PlayerName.HeaderKey) != null || t.Header.Get(BranchInfo.HeaderKey)?.Get(8) != null || t.Header.Get(BranchInfo.HeaderKey)?.Get(9) != null)
            o["played_by"] = new JsonArray(PlayedParts.Of(t.Header).Select(p => (JsonNode)new JsonArray(p.First, p.Name)).ToArray());
        var chunks = new JsonArray();
        foreach (var c in t.Chunks)
        {
            string k = c.Kind switch { 1 => (c.Flags & TapeFormat.ChunkFlagHeaderBrotli) != 0 ? "header-brotli" : "header", 2 => c.SegmentStart ? "body+" : "body", 3 => "tail", 4 => "index", _ => "kind" + c.Kind };
            chunks.Add($"{c.Offset} {k} r{c.FirstRecord} len {c.Payload.Length}");
        }
        o["chunks"] = chunks;
        o["valid_length"] = t.ValidLength;
        var recs = new JsonArray();
        foreach (var r in t.Records)
            recs.Add($"{r.Number} {(r.Segment < 0 ? "tail" : "s" + r.Segment)}@{r.Offset}{(r.Superseded ? " superseded" : "")} {Diag(r)}");
        o["records"] = recs;
        o["tail_records"] = t.TailRecords;
        o["stale_tail_records"] = t.StaleTailRecords;
        var probs = new JsonArray();
        foreach (var p in t.Problems) probs.Add((p.Damage ? "damage " : "note ") + p.Code);
        o["problems"] = probs;
        o["index"] = t.Index.ToCbor().ToDiag();
        o["index_built_matches"] = t.Index.ToCbor().SameAs(t.BuiltIndex.ToCbor());
        return o;
    }

    static string Diag(TapeRecord r)
    {
        try { return r.Value.ToDiag(); }
        catch (CborException) { return "h'" + Convert.ToHexString(r.Bytes).ToLowerInvariant() + "'"; }
    }

    static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    static IEnumerable<string> Specs(string dir) => Directory.GetFiles(dir, "*.json").OrderBy(f => f, StringComparer.Ordinal);

    public static int Gen(string dir)
    {
        foreach (var f in Specs(dir))
        {
            var spec = JsonNode.Parse(System.IO.File.ReadAllText(f))!.AsObject();
            var b = Build(spec["build"]!.AsArray());
            string tapePath = Path.ChangeExtension(f, ".cairn"), tailPath = tapePath + TapeFormat.TailSuffix;
            System.IO.File.WriteAllBytes(tapePath, b.Tape);
            if (b.Tail != null) System.IO.File.WriteAllBytes(tailPath, b.Tail);
            else if (System.IO.File.Exists(tailPath)) System.IO.File.Delete(tailPath);
            spec["expect"] = Expect(b.Tape, b.Tail);
            System.IO.File.WriteAllText(f, spec.ToJsonString(Pretty).Replace("\r\n", "\n") + "\n", new UTF8Encoding(false));
            Console.WriteLine($"gen {Path.GetFileName(f)}: {b.Tape.Length} bytes{(b.Tail != null ? $", tail {b.Tail.Length}" : "")}");
        }
        return 0;
    }

    public static int Check(string dir)
    {
        int fails = 0, n = 0;
        foreach (var f in Specs(dir))
        {
            n++;
            string name = Path.GetFileNameWithoutExtension(f);
            var spec = JsonNode.Parse(System.IO.File.ReadAllText(f))!.AsObject();
            string tapePath = Path.ChangeExtension(f, ".cairn"), tailPath = tapePath + TapeFormat.TailSuffix;
            if (!System.IO.File.Exists(tapePath)) { Console.WriteLine($"FAIL {name}: no {Path.GetFileName(tapePath)}"); fails++; continue; }
            var tape = System.IO.File.ReadAllBytes(tapePath);
            var tail = System.IO.File.Exists(tailPath) ? System.IO.File.ReadAllBytes(tailPath) : null;

            // 1. The committed files read as the vector says.
            var got = Expect(tape, tail);
            if (!JsonNode.DeepEquals(got, spec["expect"]))
            {
                Console.WriteLine($"FAIL {name}: reading the committed file differs from expect");
                Diff(spec["expect"]!.AsObject(), got);
                fails++;
                continue;
            }

            // 2. The steps write the same files again (the writer round trip). Brotli's bytes can change with the
            //    runtime's encoder; then the files must still read the same, chunk payload sizes and offsets aside.
            var b = Build(spec["build"]!.AsArray());
            bool same = b.Tape.AsSpan().SequenceEqual(tape) && (b.Tail ?? Array.Empty<byte>()).AsSpan().SequenceEqual(tail ?? Array.Empty<byte>());
            if (!same)
            {
                var again = Expect(b.Tape, b.Tail);
                if (!JsonNode.DeepEquals(Stable(again), Stable(got)))
                {
                    Console.WriteLine($"FAIL {name}: the steps write a file that reads differently");
                    Diff(Stable(got), Stable(again));
                    fails++;
                    continue;
                }
                Console.WriteLine($"ok   {name} (written again with other Brotli bytes, reads the same)");
                continue;
            }

            // 3. A closed vector without damage repacks to a file that reads the same records.
            if ((string?)got["status"] == "closed" && got["problems"]!.AsArray().Count == 0)
            {
                var rp = TapeReader.Read(TapeRepack.Repack(tape));
                var orig = TapeReader.Read(tape);
                if (rp.Damaged || rp.Records.Count != orig.Records.Count ||
                    !rp.Records.Zip(orig.Records).All(p => p.First.Bytes.AsSpan().SequenceEqual(p.Second.Bytes) && p.First.Superseded == p.Second.Superseded))
                { Console.WriteLine($"FAIL {name}: the repacked file reads differently"); fails++; continue; }
            }
            Console.WriteLine($"ok   {name}");
        }
        Console.WriteLine(fails == 0 ? $"vectors: {n} OK" : $"vectors: {fails} of {n} FAILED");
        return fails == 0 && n > 0 ? 0 : 1;
    }

    /// <summary>The expectation without what depends on Brotli's exact bytes.</summary>
    static JsonObject Stable(JsonObject e)
    {
        var c = e.DeepClone().AsObject();
        c.Remove("chunks");
        c.Remove("valid_length");
        if (c["index"] is JsonNode ix)
        {
            // segment file offsets (index key 2) move with the compressed sizes
            var m = CborDiag.Parse((string)ix!);
            m.Set(2, CborValue.Arr());
            c["index"] = m.ToDiag();
        }
        return c;
    }

    static void Diff(JsonObject want, JsonObject got)
    {
        foreach (var k in want.Select(p => p.Key).Union(got.Select(p => p.Key)))
        {
            var a = want[k]?.ToJsonString() ?? "(absent)";
            var b = got[k]?.ToJsonString() ?? "(absent)";
            if (a != b) Console.WriteLine($"  {k}:\n    want {Cut(a)}\n    got  {Cut(b)}");
        }
    }

    static string Cut(string s) => s.Length > 600 ? s[..600] + "…" : s;
}
