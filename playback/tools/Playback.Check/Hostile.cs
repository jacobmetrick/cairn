using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Cairn.Tape;

/// <summary>
/// <c>hostile &lt;tape&gt; &lt;out dir&gt;</c>: copies of a real tape with what a stranger could put in one, for the game test of
/// docs/SAFE-TO-OPEN.md (tools/Hostile-Check.ps1). The source is only read; the copies go in a git-ignored folder. The
/// forbidden command is the harmless <c>log Generic VeryDebug</c> (not networked: this game process's log level), never
/// one that could touch an account or a profile.
/// </summary>
static class Hostile
{
    const string Command = "log", Args = "Generic VeryDebug";

    public static int Run(string path, string outDir)
    {
        Directory.CreateDirectory(outDir);
        if (Path.GetFullPath(outDir) == Path.GetDirectoryName(Path.GetFullPath(path))) throw new ArgumentException("the out folder holds the source tape");
        string tail = path + TapeFormat.TailSuffix;
        var source = TapeReader.Read(File.ReadAllBytes(path), File.Exists(tail) ? File.ReadAllBytes(tail) : null);
        var records = source.Records.Select(r => CborDecoder.DecodeOne(r.Bytes)).ToList();
        int at = FirstDecision(records);
        var players = source.Header.Get(142) is { } me ? (Local: me.U, Other: TeammateOf(records, me.U)) : (Local: 1UL, Other: (ulong?)null);

        // Row 1, the solo path: a console record that says its command is networked.
        Write(source, records, outDir, "hostile-console-record", at, CborValue.NewMap().Set(0, (ulong)Kind.ConsoleCommand).Set(2, Command)
            .Set(3, CborValue.Arr(Args.Split(' ').Select(CborValue.Str).ToArray())).Set(4, players.Local).Set(6, CborValue.Bool(true)));
        // Row 1, the co-op path: an action of the local player, one of a teammate, and one inside a teammate's message.
        Write(source, records, outDir, "hostile-console-action", at, ActionOf(players.Local));
        if (players.Other is { } other)
        {
            Write(source, records, outDir, "hostile-console-teammate", at, ActionOf(other));
            var bits = new Bits();
            // RequestEnqueueActionMessage: a RunLocation with nothing set (6 bits; the game holds it as visited), the action type's ID.
            bits.Put(0, 6); bits.Put(0, 8); Payload(bits);
            Write(source, records, outDir, "hostile-console-message", at, CborValue.NewMap().Set(0, (ulong)Kind.NetMessage).Set(2, other)
                .Set(3, "RequestEnqueueActionMessage").Set(4, CborValue.Bin(bits.ToArray())));
            // Row 6: a loaded mod's message type (the test environments' BaseLib) with a payload of rubbish, and a type no mod has.
            foreach (var (name, type, mod) in new[] { ("modmessage-rubbish", "CustomMessageWrapper", "BaseLib"), ("modmessage-unnamed", "CustomMessageWrapper", null), ("modmessage-unknown", "NoSuchMessage", "NoSuchMod") })
            {
                var m = CborValue.NewMap().Set(0, (ulong)Kind.NetMessage).Set(2, other).Set(3, type).Set(4, CborValue.Bin(Enumerable.Range(0, 60).Select(i => (byte)(i * 37)).ToArray()));
                Write(source, records, outDir, name, at, mod == null ? m : m.Set(7, mod));
            }
        }
        Saves(source, records, outDir);
        Texts(source, records, outDir);
        return 0;
    }

    /// <summary>The first room's save changed: shapes Import must refuse (<c>refused-</c>), some only this game can judge, which the load
    /// must refuse or survive (<c>loadfails-</c>), and one that loads with the odd part left out (<c>plays-</c>).</summary>
    static void Saves(Tape source, List<CborValue> records, string outDir)
    {
        int at = records.FindIndex(v => v.GetUInt(0) == Kind.Checkpoint && v.GetUInt(1) == 1);
        if (at < 0) at = records.FindIndex(v => v.GetUInt(0) == Kind.Checkpoint);
        void Changed(string name, Action<JsonObject> change)
        {
            var save = (JsonObject)JsonNode.Parse(records[at].Get(4).Bytes)!;
            change(save);
            Put(name, save.ToJsonString());
        }
        void Put(string name, string json)
        {
            var copy = records.ToList();
            copy[at] = CborDecoder.DecodeOne(records[at].Encode()).Set(4, CborValue.Bin(Encoding.UTF8.GetBytes(json)));
            Write(source, copy, outDir, name, -1, null);
        }
        static JsonObject Player(JsonObject s) => (JsonObject)s["players"]![0]!;
        static JsonObject Card(JsonObject s) => (JsonObject)Player(s)["deck"]![0]!;
        Changed("refused-upgrades", s => Card(s)["current_upgrade_level"] = 2_000_000_000);
        Changed("refused-potion-slots", s => Player(s)["max_potion_slot_count"] = 2_000_000_000);
        Changed("refused-players", s => { for (int i = 0; i < 40; i++) { var p = Player(s).DeepClone(); p["net_id"] = 5000 + i; ((JsonArray)s["players"]!).Add(p); } });
        Changed("refused-no-deck", s => Player(s)["deck"] = 5);
        Changed("refused-seed-markup", s => s["rng"]!["seed"] = "[img]user://x.png[/img]");
        Changed("refused-drawings", s =>
        {
            var ms = new MemoryStream();
            using (var gz = new GZipStream(ms, CompressionLevel.Optimal, true)) for (int i = 0; i < 300; i++) gz.Write(new byte[1 << 20]);
            s["map_drawings"] = Convert.ToBase64String(ms.ToArray());
        });
        Put("refused-deep", "{\"schema_version\":1,\"players\":" + new string('[', 5000) + new string(']', 5000) + "}");
        Put("refused-not-json", "MZ" + new string('\0', 200));
        Changed("loadfails-card", s => Card(s)["id"] = "CARD.NO_SUCH_CARD");
        Changed("loadfails-character", s => Player(s)["character_id"] = "CHARACTER.NOBODY");
        Changed("loadfails-kind", s => Card(s)["id"] = ((JsonObject)Player(s)["relics"]![0]!)["id"]!.DeepClone());
        Changed("loadfails-place", s => s["visited_map_coords"] = new JsonArray(new JsonObject { ["col"] = 250, ["row"] = 250 }));
        Changed("loadfails-no-odds", s => s["odds"] = null);
        // IsMutable is no saved property; the game would set it all the same.
        Changed("plays-props", s => Card(s)["props"] = new JsonObject { ["bools"] = new JsonArray(new JsonObject { ["name"] = "IsMutable", ["value"] = false }) });
    }

    /// <summary>Texts the game or the panel shows, as markup, control characters and very long.</summary>
    static void Texts(Tape source, List<CborValue> records, string outDir)
    {
        string evil = "[img=9999]user://x.png[/img][font_size=400]\u202Eevil\n\0" + new string('W', 3000);
        var header = CborDecoder.DecodeOne(source.Header.Encode());
        // Run History's own checks read these: the seed, the characters, the game version and the mods.
        header.Set(1, evil).Set(2, "v0.0.0" + evil).Set(3, CborValue.Arr(CborValue.Arr(CborValue.Str(evil), CborValue.Str(evil))));
        header.Pairs.RemoveAll(p => p.Key.U == 130);
        Write(new Tape { Header = header, Index = source.Index }, records, outDir, "text-header", -1, null);
        // The page of a tape-only run is the RunEnd's entry.
        int end = records.FindLastIndex(v => v.GetUInt(0) == Kind.RunEnd && v.Get(11) != null);
        if (end < 0) return;
        var entry = (JsonObject)JsonNode.Parse(records[end].Get(11).Bytes)!;
        entry["seed"] = "[img=9999]MARKUP"; entry["build_id"] = "[font_size=400]MARKUP";
        var copy = records.ToList();
        copy[end] = CborDecoder.DecodeOne(records[end].Encode()).Set(11, CborValue.Bin(Encoding.UTF8.GetBytes(entry.ToJsonString())));
        Write(source, copy, outDir, "text-entry", -1, null);
    }

    static CborValue ActionOf(ulong owner)
    {
        var bits = new Bits();
        Payload(bits);
        return CborValue.NewMap().Set(0, (ulong)Kind.Action).Set(2, 0).Set(3, owner).Set(4, CborValue.Bin(bits.ToArray())).Set(5, "NetConsoleCmdGameAction");
    }

    /// <summary>The game's <c>NetConsoleCmdGameAction</c>: the line, then whether it was typed in a fight.</summary>
    static void Payload(Bits bits)
    {
        byte[] line = Encoding.UTF8.GetBytes(Command + " " + Args);
        bits.Put((ulong)line.Length, 32);
        foreach (byte b in line) bits.Put(b, 8);
        bits.Put(0, 1);
    }

    /// <summary>The game's <c>PacketWriter</c>: lowest bit first.</summary>
    sealed class Bits
    {
        readonly List<bool> _bits = new();
        public void Put(ulong value, int count) { for (int i = 0; i < count; i++) _bits.Add((value >> i & 1) != 0); }
        public byte[] ToArray()
        {
            var bytes = new byte[(_bits.Count + 7) / 8];
            for (int i = 0; i < _bits.Count; i++) if (_bits[i]) bytes[i / 8] |= (byte)(1 << i % 8);
            return bytes;
        }
    }

    static int FirstDecision(List<CborValue> records)
    {
        int room = records.FindIndex(v => v.GetUInt(0) == Kind.Boundary && v.GetUInt(2) == Cairn.Tape.BoundaryType.RoomEnter);
        int at = records.FindIndex(room + 1, v => v.GetUInt(0) is Kind.Action or Kind.Choice or Kind.Opened or Kind.NetMessage || v.GetUInt(0) == Kind.Aux && v.GetText(2) == "event_option");
        return at > 0 ? at : throw new InvalidOperationException("the tape has no decision after its first room entry");
    }

    static ulong? TeammateOf(List<CborValue> records, ulong local) =>
        records.Where(v => v.GetUInt(0) == Kind.Action).Select(v => v.GetUInt(3)).FirstOrDefault(o => o is { } id && id != local);

    /// <summary>The tape with one record put in (none for -1), references to record numbers moved on, no tail, closed.</summary>
    static void Write(Tape source, List<CborValue> records, string outDir, string name, int at, CborValue extra)
    {
        string file = name + ".cairn";
        File.Delete(Path.Combine(outDir, file));
        File.Delete(Path.Combine(outDir, file + TapeFormat.TailSuffix));
        var storage = new FileTapeStorage(outDir);
        using var w = TapeWriter.Create(storage, file, source.Header);
        for (int i = 0; i < records.Count; i++)
        {
            if (i == at) w.Append(extra);
            var v = CborDecoder.DecodeOne(records[i].Encode());
            foreach (var (kind, key) in new[] { (Kind.Boundary, 41UL), (Kind.Session, 43UL) })
                if (at >= 0 && v.GetUInt(0) == (ulong)kind && v.GetUInt(key) is { } n && n >= (ulong)at) v.Set(key, n + 1);
            w.Append(v);
        }
        w.Close(source.Index.Claims);
        var back = TapeReader.Read(File.ReadAllBytes(Path.Combine(outDir, file)));
        Console.WriteLine($"{file}: {back.Records.Count} records" + (at >= 0 ? $", put in at #{at}" : "") + (back.Damaged ? " DAMAGED" : ""));
    }
}
