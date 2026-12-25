using System.Text.Json;
using System.Text.Json.Nodes;
using Cairn.Tape;
using CairnTool;

// cairn-tool's tests. Usage: <vectors dir> [<more vector dirs>...]
// Each directory is read as `Cairn.Tape.Check vectors` lays it out (NAME.json with `expect`, NAME.cairn[.tail]): T0
// passes the committed vectors and a copy Cairn.Tape.Check has just written again.

int checks = 0, fails = 0;

void Ok(bool cond, string what)
{
    checks++;
    if (!cond) { fails++; Console.WriteLine("FAIL " + what); }
}

(int code, string text, string err) Tool(params string[] a)
{
    var o = new StringWriter();
    var e = new StringWriter();
    int code = Cli.Run(a, o, e);
    return (code, o.ToString(), e.ToString());
}

JsonNode Json(params string[] a)
{
    var r = Tool(a);
    try { return JsonNode.Parse(r.text)!; }
    catch (JsonException x) { Ok(false, $"{string.Join(' ', a)}: not JSON ({x.Message}) {r.err}"); return new JsonObject(); }
}

if (args.Length == 0) { Console.WriteLine("usage: <vectors dir>..."); return 2; }

// ---- capability names (registry 6, format spec 5.10) ---------------------------------------------------------------
Ok(Names.Capability(13) == "openings" && Names.Capability(14) == "stand-ins" && Names.Capability(12) == "coop-seats", "capability names: 12-14");
Ok(Names.Capability(6) == "6 (unknown, must-understand)", "capability names: freed 6 is unknown");
Ok(Names.Capability(15) == "15 (unknown, must-understand)" && Names.Capability(150) == "150 (unknown, may-ignore)", "capability names: unknown flags by kind");
Ok(Enumerable.Range(1, 14).Where(i => i != 6).All(i => !Names.Capability((ulong)i).Contains("unknown")), "capability names: every known flag named");
{
    string vectors = args[0];
    var must = Tool("info", Path.Combine(vectors, "unknown-capability-must.cairn"));
    var may = Tool("info", Path.Combine(vectors, "unknown-capability-may.cairn"));
    var named = Tool("info", Path.Combine(vectors, "player-names-branched.cairn"));
    var hostile = Tool("info", Path.Combine(vectors, "player-names-hostile.cairn"));
    Ok(named.code == 0 && named.text.Contains("name typed") && named.text.Contains("(from record "), "info: the names players typed: " + named.err);
    Ok(hostile.code == 0 && hostile.text.Contains("(b)Bob(/b)"), "info: a hostile name made plain: " + hostile.err);
    Ok(must.code == 0 && must.text.Contains("15 (unknown, must-understand)") && must.text.Contains("stand-ins"), "info: an unknown must-understand flag: " + must.err);
    Ok(may.code == 0 && may.text.Contains("150 (unknown, may-ignore)"), "info: an unknown may-ignore flag: " + may.err);
}

// ---- vectors -------------------------------------------------------------------------------------------------------
foreach (var dir in args)
{
    var specs = Directory.GetFiles(dir, "*.json").OrderBy(f => f, StringComparer.Ordinal).ToList();
    Ok(specs.Count >= 10, $"{dir}: vectors found");
    foreach (var spec in specs)
    {
        string name = Path.GetFileNameWithoutExtension(spec);
        string tape = Path.ChangeExtension(spec, ".cairn");
        var want = JsonNode.Parse(File.ReadAllText(spec))!["expect"]!;
        var before = File.ReadAllBytes(tape);

        if ((string)want["status"]! == "rejected")
        {
            foreach (var cmd in new[] { "info", "dump", "verify" })
                Ok(Tool(cmd, tape).code == Exit.Unreadable, $"{name}: {cmd} refuses it");
            Ok((string?)Json("verify", tape, "--json")[0]?["result"] == "unreadable", $"{name}: verify --json says unreadable");
            continue;
        }

        var problems = want["problems"]!.AsArray().Select(p => (string)p!).ToList();
        int code = problems.Any(p => p.StartsWith("damage ")) ? Exit.Damaged : Exit.Ok;
        var records = want["records"]!.AsArray().Select(r => (string)r!).ToList();
        int superseded = records.Count(r => r.Split(' ')[2] == "superseded");

        var v = Tool("verify", tape);
        Ok(v.code == code, $"{name}: verify exits {code}, got {v.code}");
        Ok(problems.All(p => v.text.Contains(p + ":")), $"{name}: verify lists every problem");
        var vj = Json("verify", tape, "--json")[0]!;
        Ok((int)vj["records"]! == records.Count && (int)vj["superseded"]! == superseded &&
            (int)vj["tailRecords"]! == (int)want["tail_records"]! && (int)vj["staleTailRecords"]! == (int)want["stale_tail_records"]! &&
            (long)vj["validLength"]! == (long)want["valid_length"]!, $"{name}: verify's counts");
        Ok(vj["problems"]!.AsArray().Select(p => $"{p!["severity"]} {p["code"]}").SequenceEqual(problems), $"{name}: verify --json problems");

        var d = Json("dump", tape, "--json", "--header");
        var got = d["records"]?.AsArray() ?? new JsonArray();
        Ok(got.Count == records.Count, $"{name}: dump --json has every record");
        Ok(got.Select((r, i) => ((long)r!["n"]!, (bool?)r["superseded"] ?? false))
            .SequenceEqual(records.Select((r, i) => ((long)i, r.Split(' ')[2] == "superseded"))), $"{name}: numbers and superseded flags");
        var live = Json("dump", tape, "--json", "--live")["records"]!.AsArray();
        Ok(live.Count == records.Count - superseded, $"{name}: dump --live leaves out the superseded");
        var text = Tool("dump", tape, "--header", "--bytes", "--full");
        Ok(text.code == Exit.Ok && text.text.Split('\n').Count(l => l.Length > 8 && l[0] is ' ' or '~' && char.IsDigit(l[6])) == records.Count,
            $"{name}: dump prints a line per record");

        var i = Tool("info", tape);
        Ok(i.code == Exit.Ok && i.text.Contains(name == "big-header" ? "decoded" : "seed"), $"{name}: info");
        var ij = Json("info", tape, "--json");
        Ok((int?)ij["records"]?["total"] == records.Count && (string?)ij["status"] == (string?)want["status"], $"{name}: info --json");

        Ok(File.ReadAllBytes(tape).AsSpan().SequenceEqual(before), $"{name}: the tape is not changed");
    }
}

// ---- filters -------------------------------------------------------------------------------------------------------
{
    var tape = Path.Combine(args[0], "minimal-closed.cairn");
    long[] Numbers(params string[] a) =>
        Json(new[] { "dump", tape, "--json" }.Concat(a).ToArray())["records"]!.AsArray().Select(r => (long)r!["n"]!).ToArray();
    Ok(Numbers("--from", "3", "--to", "5").SequenceEqual(new long[] { 3, 4, 5 }), "dump --from --to");
    Ok(Numbers("--kind", "checkpoint").SequenceEqual(new long[] { 1, 2, 10, 12 }), "dump --kind by name");
    Ok(Numbers("--kind", "20,reward-claim", "--from", "11").SequenceEqual(new long[] { 11, 12 }), "dump --kind by number and name");

    var cp = Json("dump", tape, "--json", "--from", "1", "--to", "1")["records"]![0]!["fields"]!;
    Ok((string?)cp["point"] == "start/resume" && (int?)cp["save"]?["$bytes"] == 11 && cp["save"]!["hex"] == null, "named fields, bytes as a length");
    cp = Json("dump", tape, "--json", "--bytes", "--from", "1", "--to", "1")["records"]![0]!["fields"]!;
    Ok((string?)cp["save"]?["hex"] == "7b22666c6f6f72223a307d", "dump --bytes");

    Ok(Tool().code == Exit.Usage && Tool("nonsense", tape).code == Exit.Usage && Tool("dump").code == Exit.Usage &&
        Tool("dump", tape, "--kind", "nonsense").code == Exit.Usage && Tool("info", tape, "--from", "1").code == Exit.Usage &&
        Tool("dump", tape, "--from").code == Exit.Usage, "usage errors");
    Ok(Tool("info", tape + ".missing").code == Exit.Usage, "a missing file");
    Ok(Tool("verify", tape, Path.Combine(args[0], "corrupt-middle-chunk.cairn")).code == Exit.Damaged, "verify's exit is the worst tape's");

    var withTail = Path.Combine(args[0], "in-progress-tail.cairn");
    int all = (int)Json("verify", withTail, "--json")[0]!["records"]!;
    int body = (int)Json("verify", withTail, "--json", "--no-tail")[0]!["records"]!;
    Ok(all == 15 && body == 12, "--no-tail reads the body only");
    Ok(Tool("verify", tape, "--tail", withTail + ".tail").text.Contains("tail-ignored"), "--tail");
}

// ---- a co-op tape made here: account IDs stay out of the output ---------------------------------------------------
{
    var temp = Directory.CreateTempSubdirectory("cairn-tool-test-").FullName;
    try
    {
        // Made-up IDs: two in SteamID64's range, one account-sized ID outside it, one only inside a text.
        const ulong a = 76561197960265999, b = 76561197960266001, c = 5000000000123, loose = 76561197960267777;
        var storage = new FileTapeStorage(temp);
        using (var w = TapeWriter.Create(storage, "coop.cairn", CborDiag.Parse(
            $"{{1: \"S\", 2: \"v0.114.0\", 10: true, 120: {{{a}: {{3: 1}}, {c}: {{3: 2}}}}, 142: {a}}}")))
        {
            w.Append(CborDiag.Parse($"{{0: 3, 2: 1, 5: 1, 7: \"CombatRoom\", 12: {{{a}: {{1: 2}}, {b}: {{1: 3}}}}}}"));
            w.Append(CborDiag.Parse($"{{0: 1, 3: {b}, 4: h'00', 5: \"NetPlayCardAction\"}}"));
            w.Append(CborDiag.Parse($"{{0: 6, 2: \"no seat for {loose} or {c}\\u001b[2J\"}}"));
            w.Append(CborDiag.Parse($"{{0: 99, 2: [{a}, {{\"{b}\": {c}}}], 3: 1.5_3, 4: -7, 5: null}}"));
        }
        // The writer refuses a record that is not a map, so a malformed one goes into the tail by hand.
        storage.Append("coop.cairn.tail", Chunk.Encode(ChunkKind.Tail, 0, 4, CborDiag.Parse("[1, 2]").Encode()));
        var path = Path.Combine(temp, "coop.cairn");
        var ids = new[] { a, b, c, loose }.Select(x => x.ToString()).ToArray();
        foreach (var cmd in new[]
        {
            new[] { "info", path }, new[] { "info", path, "--json" }, new[] { "dump", path, "--header" },
            new[] { "dump", path, "--header", "--json" }, new[] { "verify", path }, new[] { "verify", path, "--json" },
        })
        {
            var r = Tool(cmd);
            Ok(r.code == Exit.Ok && !ids.Any(x => (r.text + r.err).Contains(x)), $"{cmd[0]} {string.Join(' ', cmd.Skip(2))}: no account ID printed");
        }
        var dump = Tool("dump", path, "--header").text;
        Ok(dump.Contains("localNetId=player#1") && dump.Contains("owner=player#"), "masked IDs get stable aliases");
        Ok(dump.Contains("\\u001b") && !dump.Contains('\u001b'), "control characters are written out");
        Ok(dump.Contains("Malformed") && dump.Contains("Kind99"), "unknown and malformed records are shown");
        Ok(Tool("dump", path, "--json", "--kind", "malformed") is { code: Exit.Ok } m && JsonNode.Parse(m.text)!["records"]!.AsArray().Count == 1,
            "dump --kind malformed");
        Ok(Tool("dump", path, "--show-ids").text.Contains(b.ToString()), "--show-ids prints them");
        Ok(Json("info", path, "--json")["records"]!["tail"]!.GetValue<int>() == 5, "a tape never cut is read from its tail");
    }
    finally { Directory.Delete(temp, true); }
}

Console.WriteLine(fails == 0 ? $"cairn-tool tests: {checks} checks OK" : $"cairn-tool tests: {fails} of {checks} checks FAILED");
return fails == 0 ? 0 : 1;
