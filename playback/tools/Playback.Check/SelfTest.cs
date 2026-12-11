using System.Text;
using Cairn.Tape;
using CairnPlayback.Core;

/// <summary>Self-tests of the core on synthetic tapes written through Cairn.Tape's writer (no user data).</summary>
static class SelfTest
{
    static int _fails, _checks;

    static void Check(bool ok, string what)
    {
        _checks++;
        if (ok) return;
        _fails++;
        Console.WriteLine("  FAIL " + what);
    }

    static void Throws<T>(Action a, string what) where T : Exception
    {
        try { a(); Check(false, what + " (no exception)"); }
        catch (T) { Check(true, what); }
        catch (Exception e) { Check(false, $"{what} ({e.GetType().Name}: {e.Message})"); }
    }

    static string Save(string seed, int gold, int deck, int hp = 70) =>
        "{\"rng\":{\"seed\":\"" + seed + "\",\"rngs\":{}},\"players\":[{\"net_id\":1,\"current_hp\":" + hp + ",\"max_hp\":80,\"gold\":" + gold
        + ",\"deck\":[" + string.Join(",", Enumerable.Range(0, deck).Select(i => "{\"id\":\"CARD.X" + i + "\"}")) + "],\"relics\":[{\"id\":\"RELIC.A\"}],"
        + "\"potions\":[{\"id\":\"POTION.P\",\"slot_index\":0}]}],\"schema_version\":1}";

    static CborValue Cp(long point, long floor, string save, CborValue counters = null, ulong encoding = 0)
    {
        var m = CborValue.NewMap().Set(0, (ulong)Kind.Checkpoint).Set(1, (ulong)point).Set(2, (ulong)floor).Set(3, encoding)
            .Set(4, CborValue.Bin(Encoding.UTF8.GetBytes(save)));
        if (counters != null) m.Set(5, counters);
        return m.Set(8, 1);
    }

    static CborValue Room(long floor, long checkpoint) =>
        CborValue.NewMap().Set(0, (ulong)Kind.Boundary).Set(2, BoundaryType.RoomEnter).Set(5, (ulong)floor).Set(7, "monster").Set(41, (ulong)checkpoint);

    static CborValue Action(ulong id) => CborValue.NewMap().Set(0, (ulong)Kind.Action).Set(2, id);

    public static int Run()
    {
        string dir = Path.Combine(Path.GetTempPath(), "cairn-playback-selftest-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        try
        {
            Closed(dir);
            InProgressWithTail(dir);
            FloorLeft(dir);
            Facts();
            Lines();
        }
        finally { Directory.Delete(dir, true); }
        Console.WriteLine(_fails == 0 ? $"selftest: OK ({_checks} checks)" : $"selftest: {_fails} of {_checks} checks FAILED");
        return _fails == 0 ? 0 : 1;
    }

    static CborValue Header(bool multiplayer = false) =>
        CborValue.NewMap().Set(1, "SEEDX").Set(2, "v0.114.0").Set(10, CborValue.Bool(multiplayer)).Set(140, 1);

    /// <summary>A closed, repacked tape: start, three rooms, a fight end, a rollback that supersedes floor 3's first entry.</summary>
    static void Closed(string dir)
    {
        var s = new FileTapeStorage(dir);
        long cp1, cp2, cp3old, cp3;
        using (var w = TapeWriter.Create(s, "a.cairn", Header()))
        {
            cp1 = w.NextRecord; w.Append(Cp(0, 1, Save("SEEDX", 99, 10)));
            w.Append(Room(1, cp1)); w.Append(Action(1));
            w.Cut();
            var counters = CborValue.NewMap().Set(1, 10).Set(2, 3).Set(3, CborValue.NewMap().Set(1, CborValue.Arr(CborValue.UInt(4), CborValue.UInt(2))));
            cp2 = w.NextRecord; w.Append(Cp(1, 2, Save("SEEDX", 120, 11), counters));
            w.Append(Room(2, cp2)); w.Append(Action(10));
            w.Append(Cp(2, 2, Save("SEEDX", 140, 11)));
            w.Cut();
            cp3old = w.NextRecord; w.Append(Cp(1, 3, Save("SEEDX", 150, 12)));
            w.Append(Room(3, cp3old)); w.Append(Action(11));
            // A rollback to floor 2's fight end: floor 3's first entry is superseded, then entered again.
            w.Append(CborValue.NewMap().Set(0, (ulong)Kind.Session).Set(42, ResumeKind.Rollback).Set(43, (ulong)(cp2 + 3)));
            w.Cut();
            cp3 = w.NextRecord; w.Append(Cp(1, 3, Save("SEEDX", 155, 12)));
            w.Append(Room(3, cp3));
            w.Close(null);
        }
        TapeRepack.Repack(s, "a.cairn");
        var t = PlaybackTape.Open(Path.Combine(dir, "a.cairn"));
        Check(t.Tape.Status == TapeStatus.Closed && !t.Tape.Damaged, "closed tape reads clean: " + string.Join("; ", t.Tape.Problems));
        Check(t.Seed == "SEEDX" && t.GameVersion == "v0.114.0" && !t.Multiplayer, "header facts");
        Check(t.Floors.SequenceEqual(new[] { 1, 2, 3 }), "floors 1, 2, 3: " + string.Join(",", t.Floors));
        Check(t.LastFloor == 3, "last floor 3");
        Check(t.FindRoom(1)?.Record == cp1, "floor 1: the recording start (point 0)");
        Check(t.FindRoom(2)?.Record == cp2, "floor 2: its room entry, not the fight end");
        Check(t.FindRoom(3)?.Record == cp3, $"floor 3: the entry after the rollback (#{cp3}), not the superseded #{cp3old}: got #{t.FindRoom(3)?.Record}");
        Check(t.FindRoom(4) == null, "floor 4: none");
        var c2 = t.Load(t.FindRoom(2));
        Check(c2.Point == 1 && c2.Floor == 2 && c2.SaveSchemaVersion == 1, "floor 2 checkpoint keys");
        Check(c2.NextActionId == 10 && c2.NextHookId == 3, "counters 1 and 2");
        Check(c2.PerPlayer.TryGetValue(1, out var pp) && pp.Choice == 4 && pp.RewardSet == 2, "per-player counters");
        Check(SaveFacts.FromSaveJson(c2.SaveJson).Players[0].Gold == 120, "floor 2's save");
        var c1 = t.Load(t.FindRoom(1));
        Check(c1.NextActionId == null && c1.NextHookId == null && c1.PerPlayer.Count == 0, "no counters when key 5 is absent");
        Check(SaveFacts.FromSaveJson(t.Load(t.FindRoom(3)).SaveJson).Players[0].Gold == 155, "floor 3's save is the re-entered one");
        Check(SeekTargets.Resolve("all", t).SequenceEqual(new[] { 1, 2, 3 }), "targets: all");
        Check(SeekTargets.Resolve("19, last,2", t).SequenceEqual(new[] { 19, 3, 2 }), "targets: floors and last");
        Throws<FormatException>(() => SeekTargets.Resolve("x", t), "targets: not a floor");
        Throws<NotSupportedException>(() => Checkpoint.From(9, Cp(1, 2, "{}", encoding: 1)), "save encoding 1 is refused");
        Throws<InvalidDataException>(() => Checkpoint.From(9, CborValue.NewMap().Set(0, 20).Set(1, 1)), "a checkpoint without a save");
        Throws<InvalidDataException>(() => t.Load(new CheckpointEntry { Record = 2 }), "loading a record that is not a checkpoint");
    }

    /// <summary>A tape in progress: its last room is only in the tail sidecar, which Open reads beside it.</summary>
    static void InProgressWithTail(string dir)
    {
        var s = new FileTapeStorage(dir);
        var w = TapeWriter.Create(s, "b.cairn", Header());
        w.Append(Cp(0, 1, Save("SEEDX", 99, 10))); w.Append(Room(1, 0));
        w.Cut();
        long cp = w.NextRecord;
        w.Append(Cp(1, 2, Save("SEEDX", 101, 10))); w.Append(Room(2, cp)); w.Append(Action(5));
        // Not closed: the game stopped mid-room (no Dispose, which would flush nothing more anyway).
        string path = Path.Combine(dir, "b.cairn");
        var t = PlaybackTape.Open(path);
        Check(t.Tape.Status == TapeStatus.InProgress, "in progress");
        Check(t.Tape.TailRecords > 0, "records taken from the tail: " + t.Tape.TailRecords);
        Check(t.FindRoom(2)?.Record == cp, "floor 2 from the tail");
        File.Delete(path + ".tail");
        var noTail = PlaybackTape.Open(path);
        Check(noTail.FindRoom(2) == null && noTail.FindRoom(1) != null, "without the tail, floor 2 is not there");
        Throws<TapeFormatException>(() => PlaybackTape.FromTape(TapeReader.Read(Encoding.ASCII.GetBytes("not a tape at all"))), "not a tape");
    }

    /// <summary>A recorder that writes a map move's checkpoint with the floor being left (key 2 = N - 1): the room
    /// entry (floor N, key 41) decides where the checkpoint lands.</summary>
    static void FloorLeft(string dir)
    {
        var s = new FileTapeStorage(dir);
        long a, b;
        using (var w = TapeWriter.Create(s, "c.cairn", Header()))
        {
            w.Append(Cp(0, 0, Save("SEEDX", 99, 0)));
            w.Cut();
            a = w.NextRecord; w.Append(Cp(1, 0, Save("SEEDX", 99, 10))); w.Append(Room(1, a)); w.Append(Action(1));
            w.Cut();
            b = w.NextRecord; w.Append(Cp(1, 1, Save("SEEDX", 110, 10))); w.Append(Room(2, b));
            w.Append(Cp(2, 2, Save("SEEDX", 120, 11)));
            w.Close(null);
        }
        var t = PlaybackTape.Open(Path.Combine(dir, "c.cairn"));
        Check(t.Floors.SequenceEqual(new[] { 1, 2 }), "floors from the room entries: " + string.Join(",", t.Floors));
        Check(t.FindRoom(1)?.Record == a && t.FindRoom(2)?.Record == b, "each floor's checkpoint is the one its room entry names");
        Check(t.FindRoom(0) == null && t.FindRoom(3) == null, "no floor 0 or 3");
    }

    static void Facts()
    {
        var a = SaveFacts.FromSaveJson(Save("S1", 50, 12, hp: 60));
        Check(a.Seed == "S1" && a.Players.Count == 1, "facts: seed and players");
        var p = a.Players[0];
        Check(p.NetId == 1 && p.CurrentHp == 60 && p.MaxHp == 80 && p.Gold == 50 && p.Deck == 12 && p.Relics == 1 && p.Potions == 1, "facts: player");
        var (bad, notes) = a.Compare(SaveFacts.FromSaveJson(Save("S1", 65, 12, hp: 66)));
        Check(bad.Count == 0 && notes.Count == 2, "HP and gold are noted, not mismatches");
        (bad, _) = a.Compare(SaveFacts.FromSaveJson(Save("S1", 50, 13)));
        Check(bad.Count == 1 && bad[0].Contains("deck"), "a deck that differs is a mismatch");
        (bad, _) = a.Compare(SaveFacts.FromSaveJson(Save("S2", 50, 12, hp: 60)));
        Check(bad.Count == 1 && bad[0].Contains("seed"), "a seed that differs is a mismatch");
    }

    static void Lines()
    {
        string l = CheckLine.Format("clean", "-", 1.25, CheckLine.SeekLabel("a.cairn", 19), "seek\tto floor 19\n", null);
        var c = l.Split('\t');
        Check(c.Length == 6 && c[0] == "clean" && c[2] == "1.25" && c[3] == "a.cairn at floor 19" && c[4] == "seek to floor 19 " && c[5] == "-", "check line: " + l);
        Check(CheckLine.Columns.Split('\t').Length == 6, "check line columns");
    }
}
