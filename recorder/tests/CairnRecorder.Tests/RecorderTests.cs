using System.Text;
using Cairn.Tape;
using CairnRecorder;
using Xunit;

namespace CairnRecorder.Tests;

public class RecordsTests
{
    [Fact]
    public void Records_are_maps_with_a_kind_and_no_anchor()
    {
        var a = Records.MakeAction(3, 1, new byte[] { 1, 2 }, "NetPlayCardAction", 7);
        Assert.Equal(1ul, a.GetUInt(0));
        Assert.Null(a.Get(1));
        Assert.Equal(7ul, a.GetUInt(6));
        var aux = Records.MakeAux(Records.AuxHookAction, 1, gameActionId: 4, hookId: 9, actionType: "Hook");
        Assert.Equal("hook_action", aux.GetText(2));
        Assert.Equal(4ul, aux.GetUInt(8));
        Assert.Equal(9ul, aux.GetUInt(9));
        Assert.Null(aux.Get(4));
    }

    [Fact]
    public void A_direct_end_turn_is_an_end_turn_aux()
    {
        // Registry 3.5 end_turn: owner, key 5 the turn number, key 4 whether the turn may be taken back; no action ID.
        var e = Records.MakeEndTurn(1, 3, canBackOut: false);
        Assert.Equal(5ul, e.GetUInt(0));
        Assert.Equal("end_turn", e.GetText(2));
        Assert.Equal(1ul, e.GetUInt(3));
        Assert.Equal("cannot_back_out", e.GetText(4));
        Assert.Equal(3ul, e.GetUInt(5));
        Assert.Null(e.Get(8));
        Assert.Equal("can_back_out", Records.MakeEndTurn(1, 1, canBackOut: true).GetText(4));
    }

    [Fact]
    public void RunEnd_holds_the_result_and_the_run_history_entry()
    {
        // Registry 3.11: the result and the RunHistory as the game writes its .run (key 11); none of 1.12.0's save keys.
        var r = Records.MakeRunEnd(2, Encoding.UTF8.GetBytes("{\"schema_version\":12}"));
        Assert.Equal(23ul, r.GetUInt(0));
        Assert.Equal(2ul, r.GetUInt(1));
        Assert.Equal("{\"schema_version\":12}", Encoding.UTF8.GetString(r.Get(11).Bytes));
        foreach (ulong k in new ulong[] { 3, 4, 8, 9, 10 }) Assert.Null(r.Get(k));
    }

    [Fact]
    public void Checkpoint_holds_save_counters_and_mod_state()
    {
        var c = new Counters(12, 5, new[] { (1ul, 3u, 2) });
        var cp = Records.MakeCheckpoint(Records.PointRoom, 4, Encoding.UTF8.GetBytes("{}"), 8, c,
            new Dictionary<string, byte[]> { ["SomeMod"] = new byte[] { 0x80 } });
        Assert.Equal(20ul, cp.GetUInt(0));
        Assert.Equal(1ul, cp.GetUInt(1));
        Assert.Equal(4ul, cp.GetUInt(2));
        Assert.Equal(0ul, cp.GetUInt(3));
        Assert.Equal(8ul, cp.GetUInt(8));
        var k5 = cp.Get(5);
        Assert.Equal(12ul, k5.GetUInt(1));
        Assert.Equal(5ul, k5.GetUInt(2));
        var player = k5.Get(3).Get(1);
        Assert.Equal(3ul, player.Items[0].U);
        Assert.Equal(2ul, player.Items[1].U);
        Assert.Equal(CborType.Bytes, cp.Get(7).Pairs[0].Value.Type);
        Assert.Null(cp.Get(6));
    }

    [Fact]
    public void Checkpoint_holds_combat_leftovers_per_player()
    {
        var cp = Records.MakeCheckpoint(Records.PointRoom, 30, Encoding.UTF8.GetBytes("{}"), 8, null, null,
            new[] { new CombatLeftovers(1, 7, 5, 0, 3), new CombatLeftovers(2, 4, 3, -1, 0) });
        var k6 = cp.Get(6);
        Assert.True(k6.IsMap);
        var p1 = k6.Get(1).Items;
        Assert.Equal(new ulong[] { 7, 5, 0, 3 }, p1.Select(x => x.U).ToArray());
        var p2 = k6.Get(2).Items;
        Assert.Equal(CborType.NInt, p2[2].Type);
        var keys = cp.Pairs.Select(p => p.Key.U).ToList();
        Assert.True(keys.IndexOf(5) < 0 && keys.IndexOf(6) < keys.IndexOf(8));
        Assert.Null(Records.MakeCheckpoint(Records.PointRoom, 1, Encoding.UTF8.GetBytes("{}"), 8, null, null,
            Array.Empty<CombatLeftovers>()).Get(6));
    }

    [Fact]
    public void Boundary_room_entry_names_its_checkpoint()
    {
        var b = Records.MakeBoundary(1, new Dictionary<int, long> { [0] = 3 }, null, 2, 0, "MonsterRoom", null, null, null, null, null, null, 17);
        Assert.Equal(17ul, b.GetUInt(41));
        Assert.Equal("MonsterRoom", b.GetText(7));
        Assert.Null(b.Get(4));
    }

    [Fact]
    public void Session_and_new_kinds()
    {
        var s = Records.MakeSession(100, null, null, null, null, null, null, 1, 42);
        Assert.Equal(1ul, s.GetUInt(42));
        Assert.Equal(42ul, s.GetUInt(43));
        Assert.Null(Records.MakeSession(100, null, null, null, null, null, null, 0, 5).Get(42));
        var r = Records.MakeChoiceReserved(1, 6, 30, 31);
        Assert.Equal(21ul, r.GetUInt(0));
        Assert.Equal(31ul, r.GetUInt(4));
        Assert.Null(Records.MakeChoiceReserved(1, 6, null, null).Get(3));
        Assert.Equal(22ul, Records.MakeRewardSetBegun(1, 0).GetUInt(0));
        var claim = Records.MakeRewardClaim(5, 1, 7, "CARD.X", setId: 3, position: 1);
        Assert.Equal(3ul, claim.GetUInt(10));
        Assert.Equal(1ul, claim.GetUInt(11));
        Assert.Null(Records.MakeRewardClaim(1, 2, 7, gold: 10).Get(10));
    }

    [Fact]
    public void Opened_records()
    {
        var shop = Records.MakeOpened(1, Records.OpenedShop, "relic", "RELIC.X", 2, null, 0, 150);
        Assert.Equal(19ul, shop.GetUInt(0));
        Assert.Equal("relic", shop.GetText(3));
        Assert.Equal(0ul, shop.GetUInt(7));
        Assert.Equal(150ul, shop.GetUInt(8));
        Assert.Null(shop.Get(6));
        var chest = Records.MakeOpened(1, Records.OpenedChest, null, nextChoice: 4);
        Assert.Null(chest.Get(3));
        Assert.Equal(4ul, chest.GetUInt(7));
    }

    [Fact]
    public void Console_records()
    {
        var c = Records.MakeConsoleCommand("fight", new[] { "LOUSE_PROGENITOR" }, 1, null, true, true);
        Assert.Equal(15ul, c.GetUInt(0));
        Assert.Equal(1ul, c.GetUInt(4));
        Assert.Null(c.Get(5));
        Assert.True(c.Get(6)!.IsTrue);
        Assert.Null(Records.MakeConsoleCommand("help", Array.Empty<string>(), null, null, null, null).Get(3));
        var r = Records.MakeConsoleResult(true, "  " + new string('x', 300) + " ", 12345678901234567890ul, null);
        Assert.Equal(17ul, r.GetUInt(0));
        Assert.Equal(Records.ConsoleMessageLimit, r.GetText(3).Length);
        Assert.Equal(12345678901234567890ul, r.GetUInt(4));
        Assert.Null(Records.MakeConsoleResult(null, " ", null, "System.Exception").Get(3));
    }

    [Fact]
    public void Mod_choice_records_and_values()
    {
        string? Model(object o) => o is string s && s.StartsWith("RELIC.") ? s : null;
        int? Deck(object o) => o is string s && s.StartsWith("CARD.D") ? 4 : null;
        (int, int)? Combat(object o) => o is string s && s.StartsWith("CARD.C") ? (2, 1) : null;
        Assert.Equal(0, ModChoiceValues.Encode(null, Model, Deck, Combat).GetInt(1));
        Assert.Equal(4, ModChoiceValues.Encode(7, Model, Deck, Combat).GetInt(1));
        Assert.Equal(7, ModChoiceValues.Encode(new List<int> { 1, 2 }, Model, Deck, Combat).GetInt(1));
        var models = ModChoiceValues.Encode(new List<string> { "RELIC.A" }, Model, Deck, Combat);
        Assert.Equal(1, models.GetInt(1));
        Assert.Equal("RELIC.A", models.Get(2).Items[0].Text);
        Assert.Equal(6, ModChoiceValues.Encode("RELIC.B", Model, Deck, Combat).GetInt(1));
        Assert.Equal(2, ModChoiceValues.Encode(new[] { "CARD.D1" }, s => "CARD", Deck, Combat).GetInt(1));
        Assert.Equal(3, ModChoiceValues.Encode(new[] { "CARD.C1" }, s => "CARD", Deck, Combat).GetInt(1));
        var odd = ModChoiceValues.Encode(new object(), Model, Deck, Combat);
        Assert.Equal(99, odd.GetInt(1));
        Assert.Equal("System.Object", odd.GetText(2));

        var r = Records.MakeModChoice(1, "Mod.Screen", null, models, null, new Dictionary<int, long> { [3] = 9 },
            new Dictionary<ulong, IReadOnlyDictionary<int, long>>());
        Assert.Equal(16ul, r.GetUInt(0));
        Assert.Equal("Mod.Screen", r.GetText(5));
        Assert.Null(r.Get(6));
        Assert.Null(r.Get(10));
        Assert.Null(r.Get(11));
        Assert.Equal(9, r.Get(9).Pairs[0].Value.AsLong());
        var cancelled = Records.MakeModChoice(1, "Mod.Screen", "_done", null, 1, null, null);
        Assert.Null(cancelled.Get(8));
        Assert.Equal(1, cancelled.GetInt(10));
        Assert.Equal("_done", cancelled.GetText(6));
    }

    [Fact]
    public void Cbor_bridge_drops_nulls_and_keeps_order()
    {
        var m = new CMap { { 0, 14 }, { 2, 1 } }.AddIf(3, null).AddIf(4, new List<object?> { "a", 1L, null, true });
        var v = Cbor.From(m);
        Assert.Equal(3, v.Pairs.Count);
        Assert.Equal(CborType.Map, v.Get(4).Items[2].Type);
        var t = new TMap { { "x", -5 }, { "y", 1.5 } };
        var tv = Cbor.From(t);
        Assert.Equal(-5, tv.Pairs[0].Value.AsLong());
        Assert.Equal("1.5", tv.Pairs[1].Value.Text);
    }
}

public class SessionTapeTests
{
    static readonly RunKey Key = new("SEED1", 1700000000, "CHARACTER.IRONCLAD", 1);

    static CborValue Header(RunKey k) => CborValue.NewMap().Set(1, k.Seed)
        .Set(5, CborValue.NewMap().Set(1, CborValue.Arr(CborValue.Str(k.Character))).Set(3, (ulong)k.GameMode).Set(9, (ulong)k.StartTime))
        .Set(141, Records.Ints(new long[] { TapeCatalog.OpenedCapability, (long)PlayerNumbers.Capability }));

    static byte[] Save(int floor, int saveTime) => Encoding.UTF8.GetBytes($"{{\"schema_version\":8,\"save_time\":{saveTime},\"num_reloads\":0,\"floor\":{floor}}}");

    static long WriteRoom(TapeSink sink, int floor, int records)
    {
        sink.Cut();
        long cp = sink.Append(Records.MakeCheckpoint(1, floor, Save(floor, floor * 10), 8, new Counters(1, 1, new[] { (1ul, 0u, 0) }), null));
        sink.Append(Records.MakeBoundary(1, null, null, floor, 0, "MonsterRoom", null, null, null, null, null, null, cp));
        for (int i = 0; i < records; i++) sink.Append(Records.MakeAction(1, 1, new byte[] { (byte)i }, "NetPlayCardAction", (uint)i));
        return cp;
    }

    [Fact]
    public void Save_and_quit_then_continue_then_close_reads_clean()
    {
        var mem = new MemoryTapeStorage();
        string name = TapeCatalog.NewName(Key, mem.Files.Keys);
        var sink = TapeSink.Create(mem, name, Header(Key), _ => { });
        WriteRoom(sink, 1, 3);
        long cp2 = WriteRoom(sink, 2, 4);
        sink.Detach();
        Assert.True(sink.Drain(TimeSpan.FromSeconds(10)));
        Assert.Null(sink.Failed);

        // The game loads floor 2's save again, with another save time and reload count.
        var plan = TapeCatalog.PlanResume(mem, mem.Files.Keys.ToList(), Key, SaveHash.Of(Encoding.UTF8.GetString(Save(2, 999)).Replace("\"num_reloads\":0", "\"num_reloads\":1")));
        Assert.Equal(ResumeAction.Continue, plan.Action);
        Assert.Equal(cp2, plan.Checkpoint);
        // A joiner's: the host's save holds the map's drawings in another form, and its clock can be a second off.
        var joiners = TapeCatalog.PlanResume(mem, mem.Files.Keys.ToList(), Key, SaveHash.Of(Encoding.UTF8.GetString(Save(2, 999)).Replace("\"num_reloads\":0", "\"num_reloads\":1,\"map_drawings\":\"H4sI\",\"run_time\":677")));
        Assert.Equal(ResumeAction.Continue, joiners.Action);
        // On Steam the host's save reaches the joiner without its platform (1H9XWQB2V0BH, both rejoins).
        Assert.Equal(SaveHash.Of("{\"a\":1,\"platform_type\":\"steam\"}"), SaveHash.Of("{\"a\":1,\"platform_type\":\"none\"}"));
        // And the texts of an event's choice in the history are written for each machine's own player.
        static string Hash(string mine, string theirs) => SaveHash.Of($"{{\"map_point_history\":[[{{\"player_stats\":[{{\"event_choices\":[{{\"key\":\"A\"{mine}}}]}},{{\"event_choices\":[{{\"key\":\"B\"{theirs}}}]}}]}}]]}}");
        Assert.Equal(Hash(",\"variables\":{\"Curse\":1}", ""), Hash("", ",\"variables\":{\"Curse\":1}"));
        Assert.NotEqual(Hash("", ""), SaveHash.Of("{\"map_point_history\":[]}"));
        // Nor does the order of keys count, the net's being another; the order of a list does.
        Assert.Equal(SaveHash.Of("{\"a\":{\"x\":[1,2],\"y\":2}}"), SaveHash.Of("{\"a\":{\"y\":2,\"x\":[1,2]}}"));
        Assert.NotEqual(SaveHash.Of("{\"a\":[1,2]}"), SaveHash.Of("{\"a\":[2,1]}"));

        var resumed = TapeSink.Resume(mem, plan.TapeName!, _ => { });
        Assert.Equal(cp2 + 6, resumed.NextRecord);
        resumed.Append(Records.MakeSession(5, null, null, null, null, null, null, 0, plan.Checkpoint));
        long start = resumed.Append(Records.MakeCheckpoint(0, 2, Save(2, 999), 8, null, null));
        resumed.Append(Records.MakeBoundary(1, null, null, 2, 0, "MonsterRoom", null, null, null, null, null, null, start));
        WriteRoom(resumed, 3, 2);
        resumed.Close(CborValue.NewMap().Set(1, 0ul), repack: true);
        Assert.True(resumed.Drain(TimeSpan.FromSeconds(30)));
        Assert.Null(resumed.Failed);

        var tape = TapeReader.Read(mem.Read(name), mem.Read(name + TapeFormat.TailSuffix));
        Assert.Empty(tape.Problems);
        Assert.Equal(TapeStatus.Closed, tape.Status);
        Assert.True(tape.Index.Repacked);
        // Floor 2's room after its checkpoint was played again: those records are superseded.
        Assert.Equal(5, tape.Records.Count(r => r.Superseded));
        Assert.Equal(new long[] { 1, 1, 0, 1 }, tape.Index.Checkpoints.Select(c => c.Point).ToArray());
        Assert.Null(mem.Read(name + TapeFormat.TailSuffix));
    }

    [Fact]
    public void A_tape_from_before_the_opened_record_is_not_resumed()
    {
        var mem = new MemoryTapeStorage();
        var old = Header(Key);
        old.Set(141, Records.Ints(new long[] { 1, 2, 3 }));
        var sink = TapeSink.Create(mem, TapeCatalog.NewName(Key, mem.Files.Keys), old, _ => { });
        WriteRoom(sink, 1, 1);
        sink.Detach();
        sink.Drain(TimeSpan.FromSeconds(10));
        Assert.Equal(ResumeAction.NewTape, TapeCatalog.PlanResume(mem, mem.Files.Keys.ToList(), Key, SaveHash.Of(Save(1, 5))).Action);
    }

    [Fact]
    public void Rollback_gap_and_new_tape_plans()
    {
        var mem = new MemoryTapeStorage();
        var sink = TapeSink.Create(mem, TapeCatalog.NewName(Key, mem.Files.Keys), Header(Key), _ => { });
        long cp1 = WriteRoom(sink, 1, 1);
        WriteRoom(sink, 2, 1);
        sink.Detach();
        sink.Drain(TimeSpan.FromSeconds(10));
        var names = mem.Files.Keys.ToList();
        Assert.Equal(ResumeAction.Rollback, TapeCatalog.PlanResume(mem, names, Key, SaveHash.Of(Save(1, 5))).Action);
        Assert.Equal(cp1, TapeCatalog.PlanResume(mem, names, Key, SaveHash.Of(Save(1, 5))).Checkpoint);
        Assert.Equal(ResumeAction.Gap, TapeCatalog.PlanResume(mem, names, Key, SaveHash.Of(Save(9, 5))).Action);
        Assert.Equal(ResumeAction.NewTape, TapeCatalog.PlanResume(mem, names, Key with { StartTime = 1 }, SaveHash.Of(Save(1, 5))).Action);
    }

    // Every machine stamps a co-op run's start with its own clock; a continued run has the host's. Found 2026-12-18: a
    // joiner's stamp one second off the host's, and its tape split in two at the save and quit.
    static byte[] CoopSave(int floor, long start, int runTime, int hp = 70) => Encoding.UTF8.GetBytes(
        $"{{\"schema_version\":8,\"save_time\":{start + runTime},\"start_time\":{start},\"run_time\":{runTime},\"num_reloads\":0,\"floor\":{floor},\"hp\":{hp}}}");

    /// <summary>A joiner's tape in progress of two rooms, a minute and then <paramref name="runTime"/> seconds into the run.</summary>
    static string JoinerTape(MemoryTapeStorage mem, long start, int runTime, int hp = 70, RunKey? of = null)
    {
        var key = (of ?? Key) with { StartTime = start };
        string name = TapeCatalog.NewName(key, mem.Files.Keys);
        var sink = TapeSink.Create(mem, name, Header(key), _ => { });
        sink.Append(Records.MakeCheckpoint(1, 1, CoopSave(1, start, 60), 8, null, null));
        sink.Append(Records.MakeCheckpoint(1, 2, CoopSave(2, start, runTime, hp), 8, null, null));
        sink.Append(Records.MakeAction(1, 1, new byte[] { 1 }, "NetPlayCardAction", 1));
        sink.Detach();
        Assert.True(sink.Drain(TimeSpan.FromSeconds(10)));
        return name;
    }

    static ResumePlan Joins(MemoryTapeStorage mem, byte[] hostSave, long hostStart, bool joiner = true) =>
        TapeCatalog.PlanResume(mem, mem.Files.Keys.ToList(), Key with { StartTime = hostStart }, SaveHash.Of(hostSave), null,
            joiner ? TapeCatalog.Clocks(hostSave).Run : null);

    [Fact]
    public void A_joiners_tape_goes_on_under_the_hosts_start_time()
    {
        var mem = new MemoryTapeStorage();
        long host = Key.StartTime, own = host + 1;
        string name = JoinerTape(mem, own, 65);
        var plan = Joins(mem, CoopSave(2, host, 66), host);
        Assert.Equal(ResumeAction.Continue, plan.Action);
        Assert.Equal(name, plan.TapeName);
        Assert.Equal(own, plan.TapeStart);
        Assert.Equal(ResumeAction.Rollback, Joins(mem, CoopSave(1, host, 61), host).Action);
        // The host and single player have the save's own stamp: another one is another run.
        Assert.Equal(ResumeAction.NewTape, Joins(mem, CoopSave(2, host, 66), host, joiner: false).Action);
        // A save no checkpoint holds does not say whose it is.
        Assert.Equal(ResumeAction.NewTape, Joins(mem, CoopSave(3, host, 90), host).Action);

        // It went on from the host's save: from here on the tape knows the host's start time, so a second rejoin is found whatever
        // it loads, a gap too.
        var sink = TapeSink.Resume(mem, name, _ => { });
        sink.Append(Records.MakeSession(5, null, null, null, null, null, null, 0, plan.Checkpoint));
        sink.Append(Records.MakeCheckpoint(Records.PointStart, 2, CoopSave(2, host, 66), 8, null, null));
        sink.Append(Records.MakeCheckpoint(1, 3, CoopSave(3, host, 90), 8, null, null));
        sink.Detach();
        Assert.True(sink.Drain(TimeSpan.FromSeconds(10)));
        plan = Joins(mem, CoopSave(3, host, 91), host);
        Assert.Equal((ResumeAction.Continue, name), (plan.Action, plan.TapeName));
        plan = Joins(mem, CoopSave(5, host, 200), host);
        Assert.Equal((ResumeAction.Gap, name), (plan.Action, plan.TapeName));
        // Not for another run of the seed, even from the same machine.
        Assert.Equal(ResumeAction.NewTape, Joins(mem, CoopSave(5, host + 900, 200), host + 900).Action);
    }

    [Fact]
    public void A_joiner_with_a_wrong_clock_is_told_by_the_run_timer()
    {
        long host = Key.StartTime, own = host - 7 * 60;
        var mem = new MemoryTapeStorage();
        string name = JoinerTape(mem, own, 600);
        Assert.Equal(name, Joins(mem, CoopSave(2, host, 602), host).TapeName);
        // The same state at another time of the run, and one too early to tell (both rooms of one seed played alike).
        Assert.Equal(ResumeAction.NewTape, Joins(mem, CoopSave(2, host, 640), host).Action);
        Assert.Equal(ResumeAction.NewTape, Joins(mem, CoopSave(1, host, 60), host).Action);
    }

    [Fact]
    public void Two_runs_of_one_seed_are_never_joined()
    {
        long first = Key.StartTime, second = first + 400;
        var mem = new MemoryTapeStorage();
        JoinerTape(mem, first + 1, 65);
        // The seed played again by the same players, its tape not there: the same state early on is not the same run.
        Assert.Equal(ResumeAction.NewTape, Joins(mem, CoopSave(2, second, 65), second).Action);
        // Both tapes there: each save finds its own.
        string other = JoinerTape(mem, second - 1, 65, hp: 61);
        Assert.Equal(other, Joins(mem, CoopSave(2, second, 66, hp: 61), second).TapeName);
        Assert.NotEqual(other, Joins(mem, CoopSave(2, first, 66), first).TapeName);
        // Another state of the run, another character, another mode.
        Assert.Equal(ResumeAction.NewTape, Joins(mem, CoopSave(2, second, 66, hp: 5), second).Action);
        var apart = new MemoryTapeStorage();
        JoinerTape(apart, first + 1, 65, of: Key with { Character = "CHARACTER.SILENT" });
        JoinerTape(apart, first + 1, 65, of: Key with { GameMode = 2 });
        Assert.Equal(ResumeAction.NewTape, Joins(apart, CoopSave(2, first, 65), first).Action);
        // Two that fit alike: nothing says which, so neither.
        var twins = new MemoryTapeStorage();
        JoinerTape(twins, first + 1, 65);
        JoinerTape(twins, first + 2, 65);
        Assert.Equal(ResumeAction.NewTape, Joins(twins, CoopSave(2, first, 65), first).Action);
    }

    [Fact]
    public void A_run_that_ended_under_another_start_time_is_matched_by_it()
    {
        var header = Header(Key);
        Assert.Equal(Key.StartTime, ReplayedRun.OriginalStartTime(header, CborValue.NewMap().Set(1, 0ul)));
        var claims = CborValue.NewMap().Set(ReplayedRun.ClaimsStartTime, 1699999999ul);
        Assert.Equal(1699999999, ReplayedRun.OriginalStartTime(header, claims));
        header.Set(ReplayedRun.HeaderKey, new ReplayedRun { StartTime = 5 }.ToCbor());
        Assert.Equal(5, ReplayedRun.OriginalStartTime(header, claims));
    }

    [Fact]
    public void Take_over_branch_copies_the_source_and_is_never_resumed()
    {
        // The source: a closed tape of two rooms.
        var mem = new MemoryTapeStorage();
        string source = TapeCatalog.NewName(Key, mem.Files.Keys);
        var sink = TapeSink.Create(mem, source, Header(Key), _ => { });
        WriteRoom(sink, 1, 2);
        long cp2 = WriteRoom(sink, 2, 5);
        sink.Close(CborValue.NewMap().Set(1, 1ul), repack: false);
        Assert.True(sink.Drain(TimeSpan.FromSeconds(10)));

        // Handed over at record cp2 + 4 (floor 2's third action): the branch copies records before it, then goes on.
        long copyEnd = cp2 + 4;
        var start = TapeBranch.Build(mem.Read(source), mem.Read(source + TapeFormat.TailSuffix), source, copyEnd, "the player took over", 1700000100, "cairn-recorder", "test");
        string branch = TapeCatalog.BranchName(Key, mem.Files.Keys);
        Assert.EndsWith("_take1.cairn", branch);
        var b = TapeSink.CreateBranch(mem, branch, start.Header, start.Records, _ => { });
        Assert.Equal(copyEnd, b.NextRecord);
        Assert.Equal(copyEnd, b.Append(Records.MakeAction(1, 1, new byte[] { 9 }, "NetEndPlayerTurnAction", 99)));
        b.Detach();
        Assert.True(b.Drain(TimeSpan.FromSeconds(10)));
        Assert.Null(b.Failed);
        var tape = TapeReader.Read(mem.Read(branch), mem.Read(branch + TapeFormat.TailSuffix));
        Assert.Empty(tape.Problems);
        Assert.Equal(TapeStatus.InProgress, tape.Status);
        Assert.Equal(copyEnd + 1, tape.Records.Count);
        Assert.Equal(copyEnd, BranchInfo.Of(tape.Header)!.Copied);
        Assert.Equal(2, tape.Index.Checkpoints.Count);
        Assert.NotEqual(branch, TapeCatalog.BranchName(Key, mem.Files.Keys));

        // A save of floor 2 loaded later is the player's own run: the in-progress branch is never continued.
        Assert.Equal(ResumeAction.NewTape, TapeCatalog.PlanResume(mem, mem.Files.Keys.ToList(), Key, SaveHash.Of(Save(2, 999))).Action);
        Assert.True(PlaybackLink.BranchOnHandOff(enabled: true, recordTakeOver: true, sessionOpen: false));
        Assert.False(PlaybackLink.BranchOnHandOff(enabled: true, recordTakeOver: false, sessionOpen: false));
        Assert.False(PlaybackLink.BranchOnHandOff(enabled: true, recordTakeOver: true, sessionOpen: true));
        Assert.False(PlaybackLink.BranchOnHandOff(enabled: false, recordTakeOver: true, sessionOpen: false));
    }

    [Fact]
    public void A_tape_named_before_1_13_1_is_still_resumed()
    {
        // A mod's long character ID: the old stem cut the start time off ("..._1_17971"), the new one keeps it.
        var k = new RunKey("J3JFZA5W9MSR", 1797165743, "CHARACTER.HEXAGHOST-HEXAGHOST", 1);
        Assert.NotEqual(k.LegacyStem, k.Stem);
        var mem = new MemoryTapeStorage();
        string old = k.LegacyStem + TapeCatalog.Extension;
        var sink = TapeSink.Create(mem, old, Header(k), _ => { });
        long cp1 = WriteRoom(sink, 1, 1);
        sink.Detach();
        sink.Drain(TimeSpan.FromSeconds(10));
        var plan = TapeCatalog.PlanResume(mem, mem.Files.Keys.ToList(), k, SaveHash.Of(Save(1, 5)));
        Assert.Equal(ResumeAction.Continue, plan.Action);
        Assert.Equal(old, plan.TapeName);
        // Another run whose old name shared that cut-off stem is told apart by its header, as before.
        Assert.Equal(ResumeAction.NewTape, TapeCatalog.PlanResume(mem, mem.Files.Keys.ToList(), k with { StartTime = 1797170000 }, SaveHash.Of(Save(1, 5))).Action);
    }

    // An event fight's start (point 4) is a save the game never makes: a save and quit inside that fight loads the
    // event's room entry, which is then the tape's last game save, a continue (not a rollback).
    [Fact]
    public void Event_fight_start_checkpoint_is_not_a_resume_point()
    {
        var mem = new MemoryTapeStorage();
        var sink = TapeSink.Create(mem, TapeCatalog.NewName(Key, mem.Files.Keys), Header(Key), _ => { });
        WriteRoom(sink, 1, 1);
        long cp2 = WriteRoom(sink, 2, 1);
        sink.Append(Records.MakeCheckpoint(Records.PointEventFightStart, 2, Save(3, 77), 8, null, null));
        sink.Append(Records.MakeAction(1, 1, new byte[] { 9 }, "NetPlayCardAction", 9));
        sink.Detach();
        sink.Drain(TimeSpan.FromSeconds(10));
        var names = mem.Files.Keys.ToList();
        var plan = TapeCatalog.PlanResume(mem, names, Key, SaveHash.Of(Save(2, 999)));
        Assert.Equal(ResumeAction.Continue, plan.Action);
        Assert.Equal(cp2, plan.Checkpoint);
        // Its save is never matched, even when it is the loaded one.
        Assert.Equal(ResumeAction.Gap, TapeCatalog.PlanResume(mem, names, Key, SaveHash.Of(Save(3, 77))).Action);
    }

    // Found in a played save and quit (2026-12-11): the game's load is not a faithful round trip (a map point saved
    // without can_modify loads with it true), so the loaded save never equalled the checkpoint and every continue
    // was recorded as a gap. The plan compares checkpoints after the game's round trip.
    [Fact]
    public void A_continue_matches_after_the_games_load_round_trip()
    {
        var mem = new MemoryTapeStorage();
        var sink = TapeSink.Create(mem, TapeCatalog.NewName(Key, mem.Files.Keys), Header(Key), _ => { });
        long cp1 = WriteRoom(sink, 1, 1);
        long cp2 = WriteRoom(sink, 2, 1);
        sink.Detach();
        sink.Drain(TimeSpan.FromSeconds(10));
        var names = mem.Files.Keys.ToList();
        static string RoundTrip(byte[] json) => Encoding.UTF8.GetString(json).Replace("}", ",\"can_modify\":true}");

        Assert.Equal(ResumeAction.Gap, TapeCatalog.PlanResume(mem, names, Key, SaveHash.Of(RoundTrip(Save(2, 999)))).Action);
        var plan = TapeCatalog.PlanResume(mem, names, Key, SaveHash.Of(RoundTrip(Save(2, 999))), RoundTrip);
        Assert.Equal(ResumeAction.Continue, plan.Action);
        Assert.Equal(cp2, plan.Checkpoint);
        plan = TapeCatalog.PlanResume(mem, names, Key, SaveHash.Of(RoundTrip(Save(1, 999))), RoundTrip);
        Assert.Equal(ResumeAction.Rollback, plan.Action);
        Assert.Equal(cp1, plan.Checkpoint);
        // A save the round trip cannot read is compared as written.
        Assert.Equal(ResumeAction.Continue,
            TapeCatalog.PlanResume(mem, names, Key, SaveHash.Of(Save(2, 999)), _ => throw new InvalidDataException()).Action);
    }

    [Fact]
    public void A_closed_tape_is_never_resumed()
    {
        var mem = new MemoryTapeStorage();
        var name = TapeCatalog.NewName(Key, mem.Files.Keys);
        var sink = TapeSink.Create(mem, name, Header(Key), _ => { });
        WriteRoom(sink, 1, 1);
        sink.Close(null, repack: false);
        sink.Drain(TimeSpan.FromSeconds(10));
        Assert.Null(mem.Read(name + TapeFormat.TailSuffix));
        Assert.Equal(ResumeAction.NewTape, TapeCatalog.PlanResume(mem, mem.Files.Keys.ToList(), Key, SaveHash.Of(Save(1, 5))).Action);
        Assert.Equal(TapeCatalog.Extension, Path.GetExtension(TapeCatalog.NewName(Key, mem.Files.Keys)));
        Assert.NotEqual(name, TapeCatalog.NewName(Key, mem.Files.Keys));
    }

    [Fact]
    public void A_crash_loses_nothing_durable()
    {
        // The sink appends each record to the tail sidecar before taking the next: whatever the game thread queued and
        // the sink wrote is read back from tape plus tail without a close.
        var mem = new MemoryTapeStorage();
        var name = TapeCatalog.NewName(Key, mem.Files.Keys);
        var sink = TapeSink.Create(mem, name, Header(Key), _ => { });
        WriteRoom(sink, 1, 2);
        WriteRoom(sink, 2, 3);
        Assert.True(sink.Drain(TimeSpan.FromSeconds(10)));
        var tape = TapeReader.Read(mem.Read(name), mem.Read(name + TapeFormat.TailSuffix));
        Assert.Equal(TapeStatus.InProgress, tape.Status);
        Assert.False(tape.Damaged);
        Assert.Equal(9, tape.Records.Count);
        Assert.Equal(5, tape.TailRecords);
        sink.Dispose();
    }

    [Fact]
    public void Save_hash_ignores_reload_fields_only()
    {
        Assert.Equal(SaveHash.Of(Save(3, 1)), SaveHash.Of(Save(3, 2)));
        Assert.NotEqual(SaveHash.Of(Save(3, 1)), SaveHash.Of(Save(4, 1)));
    }

    [Fact]
    public void Stem_is_safe_and_short()
    {
        var k = new RunKey("AB/C:D", 1, new string('X', 80), 2);
        Assert.All(k.Stem, c => Assert.True(char.IsLetterOrDigit(c) || c == '_'));
        Assert.True(k.Stem.Length <= 50);
        // 1.13.1: the start time and mode are never cut; the character's end is.
        var hex = new RunKey("J3JFZA5W9MSR", 1797165743, "CHARACTER.HEXAGHOST-HEXAGHOST", 1);
        Assert.EndsWith("_1_1797165743", hex.Stem);
        Assert.True(hex.Stem.Length <= 50);
        Assert.StartsWith("J3JFZA5W9MSR_CHARACTER_HEXAGHOST_", hex.Stem);
        var huge = new RunKey(new string('S', 90), 1797165743, "CHARACTER.X", -1);
        Assert.EndsWith("__1_1797165743", huge.Stem);
        Assert.True(huge.Stem.Length <= 50);
        // A short one is as before.
        Assert.Equal("SEED1_CHARACTER_IRONCLAD_1_1700000000", new RunKey("SEED1", 1700000000, "CHARACTER.IRONCLAD", 1).Stem);
        Assert.Equal(new RunKey("SEED1", 1700000000, "CHARACTER.IRONCLAD", 1).LegacyStem, new RunKey("SEED1", 1700000000, "CHARACTER.IRONCLAD", 1).Stem);
    }
}

public class PendingRepackTests
{
    [Fact]
    public void A_closed_tape_left_at_q5_is_repacked_once()
    {
        var mem = new MemoryTapeStorage();
        using (var w = TapeWriter.Create(mem, "a.cairn", CborValue.NewMap().Set(1, "S")))
        {
            w.Append(Records.MakeCheckpoint(0, 0, Encoding.UTF8.GetBytes("{\"x\":1}"), 8, null, null));
            w.Close(null);
        }
        using (TapeWriter.Create(mem, "b.cairn", CborValue.NewMap().Set(1, "S"))) { }
        Assert.Equal(1, PendingRepacks.Run(mem, new[] { "a.cairn", "b.cairn", "missing.cairn" }, _ => { }));
        Assert.True(TapeReader.ReadSummary(mem.Read("a.cairn")).index.Repacked);
        Assert.Equal(0, PendingRepacks.Run(mem, new[] { "a.cairn" }, _ => { }));
    }
}
