using System.Diagnostics;
using Cairn.Tape;
using CairnPlayback.Core;

// Cairn Playback core checks. Usage:
//   selftest        synthetic tapes (no user data): index, seek targets, checkpoints, counters, rollback, tail, facts
//   info <tape>     a tape's floors and room checkpoints, as a seek sees them (run it on copies in tapes\)
var sw = Stopwatch.StartNew();
int rc;
try
{
    rc = args.Length switch
    {
        >= 1 when args[0] == "selftest" => SelfTest.Run(),
        >= 2 when args[0] == "info" => Info(args[1]),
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
    Console.WriteLine("usage: selftest | info <tape.cairn>");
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
