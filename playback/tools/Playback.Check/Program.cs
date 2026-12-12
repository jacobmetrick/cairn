using System.Diagnostics;
using Cairn.Tape;
using CairnPlayback.Core;

// Cairn Playback core checks. Usage:
//   selftest        synthetic tapes (no user data): index, seek targets, checkpoints, counters, rollback, tail, facts
//   info <tape>     a tape's floors and room checkpoints, as a seek sees them (run it on copies in tapes\)
//   save <tape> N   the save of checkpoint record N, as JSON (for a diff)
//   script <tape> [N]  the replay script (every step and its role), or from the checkpoint at record N
//   leftovers <tape>   each fight-end checkpoint's key 6 beside the room's next checkpoint's (players by slot)
//   script-raw <tape> [N]  the same for a raw-fed replay (`--cairn-feed=raw`), with the raw feed's plan
var sw = Stopwatch.StartNew();
int rc;
try
{
    rc = args.Length switch
    {
        >= 1 when args[0] == "selftest" => SelfTest.Run(),
        >= 2 when args[0] == "info" => Info(args[1]),
        >= 2 when args[0] == "leftovers" => Leftovers(args[1]),
        >= 3 when args[0] == "save" => SaveOf(args[1], long.Parse(args[2])),
        >= 2 when args[0] == "script" => Script(args[1], args.Length >= 3 ? int.Parse(args[2]) : null, false),
        >= 2 when args[0] == "script-raw" => Script(args[1], args.Length >= 3 ? int.Parse(args[2]) : null, true),
        >= 4 when args[0] == "records" => Records(args[1], long.Parse(args[2]), long.Parse(args[3])),
        >= 2 when args[0] == "strip" => Strip(args[1]),
        >= 2 when args[0] == "shelf" => Shelf(args[1]),
        _ => Usage(),
    };
}
catch (Exception e)
{
    Console.WriteLine("FAIL: " + e);
    rc = 1;
}
Console.WriteLine($"({sw.ElapsedMilliseconds} ms)");
return rc;

static int Usage()
{
    Console.WriteLine("usage: selftest | info <tape.cairn> | save <tape.cairn> <record> | script[-raw] <tape.cairn> [record]");
    return 2;
}

static int Info(string path)
{
    var t = PlaybackTape.Open(path);
    Console.WriteLine($"{Path.GetFileName(path)}: seed {t.Seed}, game {t.GameVersion}, {t.Tape.Status}, {t.Index.RecordCount} records, read and indexed in {t.OpenMs:0.0} ms");
    Console.WriteLine("  floors (room entries): " + string.Join(" ", t.Floors.Select(f => $"{f}:#{t.FindRoom(f)?.Record}")));
    foreach (var p in t.Tape.Problems) Console.WriteLine("  " + p);
    foreach (var c in t.RoomCheckpoints)
    {
        var cp = t.Load(c);
        var facts = SaveFacts.FromSaveJson(cp.SaveJson);
        var pl = facts.Players.FirstOrDefault();
        Console.WriteLine($"  floor {c.Floor,2}  #{c.Record,-5} point {c.Point}  save {cp.SaveJson.Length / 1024.0,6:0.0} KB  counters {cp.NextActionId?.ToString() ?? "-"}/{cp.NextHookId?.ToString() ?? "-"}"
            + (pl != null ? $"  hp {pl.CurrentHp}/{pl.MaxHp} gold {pl.Gold} deck {pl.Deck} relics {pl.Relics}" : "")
            + (facts.Seed != t.Seed ? $"  SEED {facts.Seed}" : ""));
    }
    return t.Tape.Damaged ? 1 : 0;
}

// Each fight-end checkpoint's (point 2) key 6 and the next checkpoint's: equal from Cairn Recorder 1.6.0 on (key 6 read
// once the fight's end settles); before it, a fight won as the enemies' turn ends shows the turn one lower at the fight end.
static int Leftovers(string path)
{
    var t = PlaybackTape.Open(path);
    var all = t.Index.Checkpoints.OrderBy(c => c.Record).ToList();
    string Show(Checkpoint cp) => cp.Leftovers.Count == 0 ? "-"
        : string.Join(" ", cp.Leftovers.OrderBy(kv => kv.Key).Select((kv, i) => $"p{i}:turn {kv.Value.Turn} phase {kv.Value.Phase} energy {kv.Value.Energy} stars {kv.Value.Stars}"));
    Console.WriteLine($"{Path.GetFileName(path)}: recorder {t.Recorder?.Name} {t.Recorder?.Version}; fight-end key 6 settled: {t.FightEndLeftoversSettled}");
    int ends = 0, differ = 0;
    for (int i = 0; i < all.Count; i++)
    {
        if (all[i].Point != 2) continue;
        ends++;
        var cp = t.Load(all[i]);
        var next = i + 1 < all.Count ? t.Load(all[i + 1]) : null;
        bool same = next == null || Show(cp) == Show(next);
        if (!same) differ++;
        Console.WriteLine($"  floor {all[i].Floor,2} #{all[i].Record,-5} {Show(cp)}" + (next == null ? "  (no later checkpoint)" : same ? "  = next" : $"  DIFFERS from #{next.Record}: {Show(next)}"));
    }
    Console.WriteLine($"  {ends} fight end(s), {differ} with key 6 other than the next checkpoint's");
    return 0;
}

static int SaveOf(string path, long record)
{
    var t = PlaybackTape.Open(path);
    var entry = t.Index.Checkpoints.FirstOrDefault(c => c.Record == record) ?? throw new ArgumentException($"no live checkpoint at record {record}");
    Console.WriteLine(t.Load(entry).SaveJson);
    return 0;
}

// Records FROM..TO in CBOR diagnostic notation (a checkpoint's save, key 4, and a checksum's full dump, key 5, shown
// by their sizes). Header and payloads may hold net IDs: print to a file in tapes\, never into a commit.
static int Records(string path, long from, long to)
{
    var t = PlaybackTape.Open(path);
    foreach (var r in t.Tape.Records.Where(r => r.Number >= from && r.Number <= to))
    {
        var v = r.Value;
        string text;
        if (v.IsMap && (r.Kind == (long)RecordKind.Checkpoint || r.Kind == (long)RecordKind.Checksum))
        {
            var parts = new List<string>();
            foreach (var kv in v.Pairs)
            {
                bool big = kv.Key.Type == CborType.UInt && kv.Key.U is 4 or 5 && kv.Value.Type == CborType.Bytes;
                parts.Add($"{CborDiag.Print(kv.Key)}: " + (big ? $"<{kv.Value.Bytes.Length} bytes>" : CborDiag.Print(kv.Value)));
            }
            text = "{" + string.Join(", ", parts) + "}";
        }
        else text = CborDiag.Print(v);
        Console.WriteLine($"#{r.Number}{(r.Superseded ? " (superseded)" : "")} {text}");
    }
    return 0;
}

static int Script(string path, int? from, bool raw)
{
    var t = PlaybackTape.Open(path);
    var records = t.Tape.Records.Where(r => !r.Superseded).Select(CairnPlayback.Core.TapeRecord.From).ToList();
    var script = ReplayScript.Build(records, rawFeed: raw);
    if (from is int f) script = script.StartingAfter(f);
    foreach (var s in script.Steps) Console.WriteLine($"{s.Record.Index,6} {s.Number,5} {s.Role,-10} {s.Record.Describe()}");
    Console.WriteLine($"{script.Steps.Count} steps, {script.DecisionCount} decisions" + (from != null ? $", {script.DecisionsBefore} before record {from}" : ""));
    if (script.RawFeed is { } plan)
    {
        Console.WriteLine($"raw feed: {plan.Fed} input(s) from raw inputs, {plan.Fallbacks} room part(s) by the meaning-level records");
        foreach (var note in plan.Notes) Console.WriteLine("  " + note);
    }
    return 0;
}

static int Strip(string path)
{
    var t = PlaybackTape.Open(path);
    var glyphs = RoomStrip.Of(t);
    foreach (var g in glyphs) Console.WriteLine($"act {g.Act}  {g.Describe()}" + (g.Checkpoint is long c ? $"  #{c}" : "") + (g.FightStart is long fs ? $"  fight #{fs}" + (g.FightEnd is long fe ? $"-#{fe}" : "") + (g.FightInRoom ? " (in the room)" : "") + (g.RewardsDecided ? " rewards" : "") : ""));
    Console.WriteLine($"{glyphs.Count} floor(s), {glyphs.Count(g => g.Seekable)} with a room checkpoint; tape floors {string.Join(",", t.Floors)}");
    return 0;
}

static int Shelf(string dir)
{
    var rows = TapeShelf.List(new ITapeSource[] { new FolderTapeSource(dir, Path.GetFileName(dir), own: true) });
    foreach (var r in rows) Console.WriteLine(r.Line);
    Console.WriteLine($"{rows.Count} tape(s)");
    return 0;
}
