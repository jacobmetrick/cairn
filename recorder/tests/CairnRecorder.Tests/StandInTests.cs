using System.Text;
using Cairn.Tape;
using CairnRecorder;
using Xunit;

namespace CairnRecorder.Tests;

/// <summary>Player stand-ins in the Recorder's game-free parts (format spec 5.14): the sink, the last check, the resume plan.</summary>
public class StandInTests
{
    // Made-up IDs of Steam's shape, the seat order (host first) not the IDs' order.
    const ulong Host = 76561198000266030, Joiner = 76561197990265829;
    static readonly RunKey Key = new("SEED2", 1700000001, "CHARACTER.IRONCLAD", 1);

    static CborValue Header() => CborValue.NewMap().Set(1, Key.Seed)
        .Set(5, CborValue.NewMap().Set(1, CborValue.Arr(CborValue.Str(Key.Character))).Set(3, (ulong)Key.GameMode).Set(9, (ulong)Key.StartTime))
        .Set(141, Records.Ints(new long[] { TapeCatalog.OpenedCapability, (long)PlayerNumbers.Capability }))
        .Set(142, Host);

    static string Save(int floor, int saveTime) =>
        $"{{\"save_time\":{saveTime},\"num_reloads\":0,\"floor\":{floor},\"players\":[{{\"net_id\":{Host}}},{{\"net_id\":{Joiner}}}]}}";

    static (PlayerIdMap, IdScan) Map() { var m = PlayerIdMap.For(new[] { Host, Joiner }); return (m, new IdScan(m.Map.Keys)); }

    [Fact]
    public void A_coop_tape_holds_stand_ins_and_a_resume_with_real_ids_still_matches()
    {
        var (map, scan) = Map();
        var mem = new MemoryTapeStorage();
        string name = TapeCatalog.NewName(Key, mem.Files.Keys);
        var sink = TapeSink.Create(mem, name, Header(), _ => { }, map, scan);
        sink.Cut();
        long cp = sink.Append(Records.MakeCheckpoint(1, 2, map.Bytes(Encoding.UTF8.GetBytes(Save(2, 10))), 8,
            new Counters(1, 1, new[] { (Host, 0u, 0), (Joiner, 0u, 0) }), null));
        sink.Append(Records.MakeAction(1, Joiner, new byte[] { 1, 2, 3 }, "NetPlayCardAction", 1));
        sink.Append(Records.MakeChecksum(1, 5, $"finished action execution UsePotionAction player {Joiner}", null));
        sink.Detach();
        Assert.True(sink.Drain(TimeSpan.FromSeconds(10)));
        Assert.Null(sink.Failed);

        var tape = TapeReader.Read(mem.Read(name), mem.Read(name + TapeFormat.TailSuffix));
        Assert.Equal(2ul, tape.Header.GetUInt(142)); // the host's ID is the larger: stand-in 2, though it is seat 1
        Assert.Equal(1ul, tape.Records[1].Value.GetUInt(3));
        Assert.Equal("finished action execution UsePotionAction player 1", tape.Records[2].Value.GetText(4));
        foreach (var r in tape.Records) Assert.Null(scan.Find(r.Bytes));
        Assert.Null(scan.Find(tape.Header.Encode()));

        // A rejoin loads the host's save, with the real IDs: it goes through the same replacement and matches.
        string loaded = Encoding.UTF8.GetString(map.Bytes(Encoding.UTF8.GetBytes(Save(2, 999))));
        var plan = TapeCatalog.PlanResume(mem, mem.Files.Keys.ToList(), Key, SaveHash.Of(loaded));
        Assert.Equal(ResumeAction.Continue, plan.Action);
        Assert.Equal(cp, plan.Checkpoint);
        // Without it, it would not.
        Assert.Equal(ResumeAction.Gap, TapeCatalog.PlanResume(mem, mem.Files.Keys.ToList(), Key, SaveHash.Of(Save(2, 999))).Action);
    }

    [Fact]
    public void The_last_check_stops_the_tape_at_a_record_with_an_id()
    {
        var (_, scan) = Map();
        var mem = new MemoryTapeStorage();
        string name = TapeCatalog.NewName(Key, mem.Files.Keys);
        // No map: the IDs go through to the writer thread, where the last check must catch them.
        var sink = TapeSink.Create(mem, name, Header().Set(142, 2ul), _ => { }, PlayerIdMap.None, scan);
        sink.Append(Records.MakeAction(1, 1, new byte[] { 1 }, "NetPlayCardAction", 1));
        var packed = new byte[12];
        for (int i = 0; i < 64; i++) if (((Joiner >> i) & 1) != 0) packed[(i + 3) / 8] |= (byte)(1 << ((i + 3) % 8));
        sink.Append(Records.MakeAction(1, 1, packed, "NetUsePotionAction", 2));
        sink.Append(Records.MakeAction(1, 1, new byte[] { 2 }, "NetPlayCardAction", 3));
        sink.Detach();
        Assert.True(sink.Drain(TimeSpan.FromSeconds(10)));
        Assert.NotNull(sink.IdFound);
        Assert.Contains("bit offset 3", sink.IdFound);
        Assert.DoesNotContain(Joiner.ToString(), sink.IdFound);
        var tape = TapeReader.Read(mem.Read(name), mem.Read(name + TapeFormat.TailSuffix));
        Assert.Equal(2, tape.Records.Count); // the first action, then the Fault in place of the second; nothing after
        Assert.Equal(6, tape.Records[1].Kind);
        Assert.Equal(TapeStatus.InProgress, tape.Status);
        foreach (var r in tape.Records) Assert.Null(scan.Find(r.Bytes));
    }

    [Fact]
    public void A_header_with_an_id_is_never_written()
    {
        var (_, scan) = Map();
        var mem = new MemoryTapeStorage();
        Assert.Throws<InvalidOperationException>(() => TapeSink.Create(mem, "x.cairn", Header(), _ => { }, PlayerIdMap.None, scan));
        Assert.Empty(mem.Files);
    }

    [Fact]
    public void A_tape_from_before_the_stand_ins_is_not_continued()
    {
        var mem = new MemoryTapeStorage();
        var old = Header().Set(141, Records.Ints(new long[] { TapeCatalog.OpenedCapability }));
        var sink = TapeSink.Create(mem, TapeCatalog.NewName(Key, mem.Files.Keys), old, _ => { });
        sink.Cut();
        sink.Append(Records.MakeCheckpoint(1, 2, Encoding.UTF8.GetBytes(Save(2, 10)), 8, null, null));
        sink.Detach();
        sink.Drain(TimeSpan.FromSeconds(10));
        Assert.Equal(ResumeAction.NewTape, TapeCatalog.PlanResume(mem, mem.Files.Keys.ToList(), Key, SaveHash.Of(Save(2, 10))).Action);
    }

    [Fact]
    public void Local_name_cache_stores_standins_sanitizes_and_never_keeps_account_ids()
    {
        string dir = Path.Combine(Path.GetTempPath(), "cairn-namecache-" + Guid.NewGuid().ToString("N"));
        try
        {
            var files = new Cairn.Mods.PlainModFiles(dir, "test");
            Assert.Null(Cairn.Mods.PlayerNameCache.CleanName(Joiner.ToString(), Joiner));
            Assert.Null(Cairn.Mods.PlayerNameCache.CleanName("76561198000000100"));
            Assert.Null(Cairn.Mods.PlayerNameCache.CleanName("User 76561198000000100"));
            Assert.Equal("Alice", Cairn.Mods.PlayerNameCache.CleanName("  Alice\r\n\u202E  "));
            Assert.Equal(32, Cairn.Mods.PlayerNameCache.CleanName(new string('A', 60))!.Length);

            // Save initial names (merging ignores raw account IDs and keeps stand-ins only).
            bool wrote = Cairn.Mods.PlayerNameCache.Save(files, "SEED1", 1797500000, new Dictionary<ulong, string>
            {
                [1] = "Alice",
                [2] = Joiner.ToString(), // rejected: raw Steam ID
                [3] = "Bob\n",
                [Joiner] = "ShouldBeSkipped", // rejected: account ID key
            }, nowUnix: 100);
            Assert.True(wrote);
            var got = Cairn.Mods.PlayerNameCache.Lookup(files, "SEED1", 1797500000);
            Assert.NotNull(got);
            Assert.Equal(2, got!.Count);
            Assert.Equal("Alice", got[1]);
            Assert.Equal("Bob", got[3]);
            Assert.False(got.ContainsKey(2));

            // Raw file never holds the Steam ID.
            string raw = Encoding.UTF8.GetString(files.Read(Cairn.Mods.PlayerNameCache.FileName));
            Assert.DoesNotContain(Joiner.ToString(), raw);

            // Later save merges seat 2 once resolved without losing seats 1 and 3.
            Assert.True(Cairn.Mods.PlayerNameCache.Save(files, "SEED1", 1797500000, new Dictionary<ulong, string>
            {
                [2] = "Carol",
            }, nowUnix: 200));
            got = Cairn.Mods.PlayerNameCache.Lookup(files, "SEED1", 1797500000)!;
            Assert.Equal(3, got.Count);
            Assert.Equal("Alice", got[1]);
            Assert.Equal("Carol", got[2]);
            Assert.Equal("Bob", got[3]);

            // Saving identical names is a no-op.
            Assert.False(Cairn.Mods.PlayerNameCache.Save(files, "SEED1", 1797500000, new Dictionary<ulong, string>
            {
                [1] = "Alice", [2] = "Carol", [3] = "Bob",
            }, nowUnix: 300));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
