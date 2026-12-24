using System.Diagnostics;
using Cairn.Tape;
using CairnPlayback.Core;

// Cairn Playback core checks. Usage:
//   selftest        synthetic tapes (no user data): index, seek targets, checkpoints, counters, rollback, tail, facts
//   info <tape>     a tape's floors and room checkpoints, as a seek sees them (run it on copies in tapes\)
//   save <tape> N   the save of checkpoint record N, as JSON (for a diff)
//   script <tape> [N]  the replay script (every step and its role), or from the checkpoint at record N
//   clock <tapes>   where the run timer's recorded time comes from (timing keys, checkpoint saves, none) and the end's
//   hostile <tape> <dir>  copies of a tape with what a stranger could put in one (docs/SAFE-TO-OPEN.md)
//   leftovers <tape>   each fight-end checkpoint's key 6 beside the room's next checkpoint's (players by slot)
var sw = Stopwatch.StartNew();
int rc;
try
{
    rc = args.Length switch
    {
        >= 1 when args[0] == "selftest" => SelfTest.Run(),
        >= 2 when args[0] == "info" => Info(args[1]),
        >= 2 when args[0] == "fetch" => LinkTest.Fetch(args[1]),
        >= 2 when args[0] == "leftovers" => Leftovers(args[1]),
        >= 3 when args[0] == "save" => SaveOf(args[1], long.Parse(args[2])),
        >= 2 when args[0] == "script" => Script(args[1], args.Length >= 3 ? int.Parse(args[2]) : null),
        >= 4 when args[0] == "records" => Records(args[1], long.Parse(args[2]), long.Parse(args[3])),
        >= 2 when args[0] == "strip" => Strip(args[1]),
        >= 2 when args[0] == "shelf" => Shelf(args[1]),
        >= 2 when args[0] == "fights" => Fights(args.Skip(1).ToArray()),
        >= 2 when args[0] == "builds" => Builds(args.Skip(1).ToArray()),
        >= 3 when args[0] == "hostile" => Hostile.Run(args[1], args[2]),
        >= 2 when args[0] == "saves" => Saves(args.Skip(1).ToArray()),
        >= 2 when args[0] == "clock" => Clock(args.Skip(1).ToArray()),
        >= 2 when args[0] == "history" => History(args[1], args.Length >= 3 ? args[2] : null),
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

// The recorded run time a replay's timer shows (docs/DECISION-TIMING.md section 2): its
// source and value at the last record, and what the keys alone say; --each: at each save (the re-records' two clocks).
static int Clock(string[] args)
{
    var paths = args.Where(a => !a.StartsWith("--"));
    foreach (string path in paths.SelectMany(a => Directory.Exists(a) ? Directory.EnumerateFiles(a, "*.cairn", SearchOption.TopDirectoryOnly) : new[] { a }))
    {
        var t = PlaybackTape.Open(path);
        var time = new RecordedTime(t.Tape.Header, t.Tape.Records);
        long last = t.Tape.Records.Count > 0 ? t.Tape.Records[^1].Number : -1;
        string source = time.PlayersPace ? "timing" : time.Known ? "saves" : "none";
        if (args.Contains("--each"))
            foreach (var r in t.Tape.Records)
                if (!r.Superseded && RecordedTime.RunTimeOf(r.Value) is long sec)
                    Console.WriteLine($"  #{r.Number}\tkeys {time.Keys.MsAt(r.Number) / 1000.0:0.0} s\tsave {sec} s\tthe run {time.MsAt(r.Number) / 1000.0:0.0} s");
        Console.WriteLine($"{Path.GetFileName(path)}\t{source}{(time.OfReplay ? " (of a replay)" : "")}\t{(time.Known ? (time.MsAt(last) / 1000).ToString() : "-")}\t{time.Count} saves\tkeys end {time.Keys.MsAt(last) / 1000}");
    }
    return 0;
}

// Every tape vetted as Import does (Core/TapeVet), and the largest of what SaveCheck bounds over all their saves.
static int Saves(string[] args)
{
    var m = new SaveCheck.Measured();
    int n = 0, bad = 0;
    long rooms = 0, checkpoints = 0; double slowest = 0; string slow = "";
    foreach (string path in args.SelectMany(a => Directory.Exists(a) ? Directory.EnumerateFiles(a, "*.cairn", SearchOption.AllDirectories) : new[] { a }))
    {
        n++;
        string tail = path + TapeFormat.TailSuffix;
        var time = Stopwatch.StartNew();
        try
        {
            var t = TapeVet.Require(File.ReadAllBytes(path), File.Exists(tail) ? File.ReadAllBytes(tail) : null, path);
            if (time.Elapsed.TotalSeconds > slowest) { slowest = time.Elapsed.TotalSeconds; slow = Path.GetFileName(path); }
            TapeVet.SavesProblem(t, m);
            rooms = Math.Max(rooms, t.Index.Rooms.Count); checkpoints = Math.Max(checkpoints, t.Index.Checkpoints.Count);
        }
        catch (Exception e) { bad++; Console.WriteLine($"  {Path.GetFileName(path)}: {(e is InvalidDataException ? "" : e.GetType().Name + ": ")}{e.Message}"); }
    }
    Console.WriteLine($"{n} tapes, {bad} refused; the slowest took {slowest:0.00} s ({slow}); most rooms {rooms}, checkpoints {checkpoints}");
    Console.WriteLine($"saves: values {m.Values}, depth {m.Depth}, longest list {m.LongestList}, longest string {m.LongestString}, players {m.Players}, acts {m.Acts}, map drawings {m.DrawingBytes} bytes; "
        + string.Join(", ", m.Counts.Select(c => $"{c.Key} {c.Value}")));
    return 0;
}

static int Usage()
{
    Console.WriteLine("usage: selftest | info <tape.cairn> | save <tape.cairn> <record> | script <tape.cairn> [record]");
    return 2;
}

// Each tape's game version and mods (header keys 2, 3 and 130), and the mod build check against a game given as
// --game=vX.Y.Z and --mod=ID@VERSION[@nogameplay] (repeatable; none: a game with no mods loaded).
static int Builds(string[] args)
{
    string? game = args.FirstOrDefault(a => a.StartsWith("--game="))?["--game=".Length..];
    var live = args.Where(a => a.StartsWith("--mod=")).Select(a => a["--mod=".Length..].Split('@'))
        .Select(p => new LiveMod(p[0], p.Length > 1 ? p[1] : "", !(p.Length > 2 && p[2] == "nogameplay"))).ToList();
    var files = args.Where(a => !a.StartsWith("--")).SelectMany(a => Directory.Exists(a)
        ? Directory.EnumerateFiles(a, "*.cairn", SearchOption.AllDirectories) : new[] { a });
    foreach (string path in files)
    {
        var t = PlaybackTape.Open(path);
        var mods = ModBuildCheck.RecordedMods(t.Tape.Header);
        Console.WriteLine($"{Path.GetFileName(path)}: game {t.GameVersion}, mods " + (mods.Count == 0 ? "none" : string.Join(", ",
            mods.Select(m => $"{m.Id} {m.Version}" + (m.AffectsGameplay ? "" : " (no gameplay)")))));
        if (game == null) continue;
        var v = ModBuildCheck.Check(t.Tape.Header, game, live);
        Console.WriteLine("  " + (v.Refused ? "REFUSED: " + v.Reason : "plays") + string.Concat(v.Notes.Select(n => " | " + n)));
    }
    return 0;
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

static int Script(string path, int? from)
{
    var t = PlaybackTape.Open(path);
    var records = t.Tape.Records.Where(r => !r.Superseded).Select(CairnPlayback.Core.TapeRecord.From).ToList();
    var script = ReplayScript.Build(records);
    if (from is int f) script = script.StartingAfter(f);
    foreach (var s in script.Steps) Console.WriteLine($"{s.Record.Index,6} {s.Number,5} {s.Role,-10} {s.Record.Describe()}");
    Console.WriteLine($"{script.Steps.Count} steps, {script.DecisionCount} decisions" + (from != null ? $", {script.DecisionsBefore} before record {from}" : ""));
    return 0;
}

static int Fights(string[] paths)
{
    var files = paths.SelectMany(p => Directory.Exists(p) ? Directory.GetFiles(p, "*.cairn") : new[] { p }).OrderBy(f => f, StringComparer.Ordinal).ToList();
    var all = new List<(string Tape, int Floor, int Decisions, int Turns, int MaxPerTurn)>();
    foreach (var f in files)
    {
        PlaybackTape t;
        try { t = PlaybackTape.Open(f); } catch (Exception e) { Console.WriteLine($"{Path.GetFileName(f)}: {e.Message}"); continue; }
        var records = t.Tape.Records.Where(r => !r.Superseded).Select(CairnPlayback.Core.TapeRecord.From).ToList();
        var script = ReplayScript.Build(records);
        var decisions = script.Steps.Where(s => s.IsDecision).GroupBy(s => s.Number).Select(g => g.First().Record.Index).ToList();
        foreach (var fight in FightTurns.Of(script))
        {
            var inFight = decisions.Where(fight.Holds).ToList();
            var perTurn = Enumerable.Range(1, fight.Turns.Count).Select(k => inFight.Count(d => fight.TurnOf(d) == k)).ToList();
            all.Add((Path.GetFileNameWithoutExtension(f), fight.Floor, inFight.Count, fight.Turns.Count, perTurn.Count == 0 ? 0 : perTurn.Max()));
            if (files.Count == 1)
                Console.WriteLine($"  floor {fight.Floor,2} fight #{fight.Start}-#{fight.End}: {inFight.Count} decisions, turns at " + string.Join(" ", fight.Turns.Select(r => "#" + r)));
        }
    }
    foreach (var x in all.OrderByDescending(x => x.Decisions).Take(15))
        Console.WriteLine($"  {x.Decisions,4} decisions {x.Turns,3} turns (max {x.MaxPerTurn,2} a turn)  {x.Tape} floor {x.Floor}");
    if (all.Count == 0) return 0;
    var d = all.Select(x => x.Decisions).OrderBy(x => x).ToList();
    int Q(double q) => d[(int)Math.Min(d.Count - 1, Math.Floor(q * d.Count))];
    Console.WriteLine($"{all.Count} fights in {files.Count} tapes: decisions median {Q(0.5)}, p90 {Q(0.9)}, p99 {Q(0.99)}, max {d[^1]}; over 80: {d.Count(x => x > 80)}, over 120: {d.Count(x => x > 120)}, over 160: {d.Count(x => x > 160)}");
    var tu = all.Select(x => x.Turns).OrderBy(x => x).ToList();
    Console.WriteLine($"turns median {tu[tu.Count / 2]}, max {tu[^1]}; decisions a turn max {all.Max(x => x.MaxPerTurn)}");
    int[] edges = { 0, 10, 20, 40, 80, 120, 160, int.MaxValue };
    for (int i = 0; i + 1 < edges.Length; i++)
        Console.WriteLine($"  {edges[i],3}-{(edges[i + 1] == int.MaxValue ? "" : (edges[i + 1] - 1).ToString()),-4} {d.Count(x => x >= edges[i] && x < edges[i + 1]),5}");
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

// history <tape folder> [history folder]: the tapes as Run History lists them (docs/RUN-HISTORY.md): each run once, with
// or without the game's .run file (a folder of <start>.run files); history <tape.cairn>: a tape-only run's save as the
// converter completes it (its floors and end).
static int History(string path, string historyDir)
{
    if (File.Exists(path))
    {
        var t = PlaybackTape.Open(path);
        var rooms = RoomStrip.Of(t);
        var f = TapeHistory.Of(t, rooms);
        var glyphs = RoomStrip.FromSaveJson(f.HistoryJson ?? f.SaveJson); // a RunHistory has the same map_point_history
        Console.WriteLine($"{Path.GetFileName(path)}: end {f.End}, {(f.HistoryJson != null ? "RunEnd entry" : f.FromRunEnd ? "RunEnd save" : "checkpoint")} #{f.Checkpoint}{(f.DreadStreak is int ds ? $", dread streak {ds}" : "")}, {glyphs.Count} floor(s) ({f.FloorsAdded} from records): "
            + string.Join(" ", glyphs.Select(g => $"{g.Floor}:{g.MapPointType}{(g.RoomType != g.MapPointType ? "/" + g.RoomType : "")}")));
        return 0;
    }
    var rows = TapeShelf.List(new ITapeSource[] { new FolderTapeSource(path, Path.GetFileName(path), own: true) });
    var names = historyDir != null && Directory.Exists(historyDir) ? Directory.GetFiles(historyDir, "*.run").Select(Path.GetFileName).OrderBy(n => n).ToList() : new List<string>();
    var runs = RunHistoryShelf.Runs(names, rows);
    // Seats told apart by their local net ID's order of first appearance (never the ID itself: Steam IDs).
    var seatNumbers = rows.Where(s => s.LocalNetId != null).Select(s => s.LocalNetId!.Value).Distinct().Select((id, i) => (id, i)).ToDictionary(p => p.id, p => p.i + 1);
    string Seat(TapeRow s) => s.Coop ? $" (co-op {s.Players}p, seat {(s.LocalNetId is ulong id ? seatNumbers[id].ToString() : "?")})" : "";
    foreach (var r in runs)
        Console.WriteLine($"{r.Name,-40} {(r.HasRunFile ? ".run" : "tape")}  {r.Seats.Count} seat(s): {string.Join(", ", r.Seats.Select(s => s.FileName + Seat(s)))}");
    var merged = RunHistoryShelf.Merge(names, runs);
    Console.WriteLine($"{rows.Count} tape(s), {runs.Count} run(s), {runs.Count(r => r.HasRunFile)} with a .run; Run History lists {merged.Count} entries");
    return 0;
}
