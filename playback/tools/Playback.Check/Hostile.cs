using System.Text;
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
        }
        return 0;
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

    /// <summary>The tape with one record put in, references to record numbers moved on, no tail, closed.</summary>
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
                if (v.GetUInt(0) == (ulong)kind && v.GetUInt(key) is { } n && n >= (ulong)at) v.Set(key, n + 1);
            w.Append(v);
        }
        w.Close(source.Index.Claims);
        var back = TapeReader.Read(File.ReadAllBytes(Path.Combine(outDir, file)));
        Console.WriteLine($"{file}: {back.Records.Count} records, put in at #{at}" + (back.Damaged ? " DAMAGED" : ""));
    }
}
