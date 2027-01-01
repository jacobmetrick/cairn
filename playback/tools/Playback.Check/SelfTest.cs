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

    static void ConsoleCommands()
    {
        RunCommands.Live? Game(string n) => n switch
        {
            "gold" or "fight" => new(true, true), "draw" => new(false, true), "kill" => new(true, false), "log" or "cloud" => new(true, false), "modded" => new(false, true), _ => null,
        };
        Check(RunCommands.WhyNot("gold 50", Game) == null && RunCommands.WhyNot("GOLD 50", Game) == null && RunCommands.WhyNot("fight X 12345", Game) == null, "console: the game's run-changing commands run");
        foreach (string line in new[] { "log Generic Info", "cloud", "help", "", " gold 50", "\tgold 50", "gold\n50", "draw 1", "kill", "heal 5", "modded", "modded gold", "gold " + new string(' ', 400) })
            Check(RunCommands.WhyNot(line, Game) != null, "console: refused: " + TapeText.Plain(line));
        Check(RunCommands.WhyNot(null, Game) != null, "console: no line");
        // Whatever the list says, the running game has the last word.
        Check(RunCommands.Names.All(n => RunCommands.WhyNot(n, _ => new(true, false)) != null && RunCommands.WhyNot(n, _ => new(false, true)) != null && RunCommands.WhyNot(n, _ => null) != null), "console: the list alone is not enough");
    }

    static void PlainText()
    {
        Check(TapeText.Plain("Ironclad é 戦士 \U0001F600") == "Ironclad é 戦士 \U0001F600", "text: real text stays");
        Check(TapeText.Plain("a\u202Eb\u200Bc\nd\u2028e\0f\uD800g\u2066h") == "abc d e fgh", "text: control, direction and broken characters go");
        Check(TapeText.Plain(new string('x', 50_000_000), 10) == "xxxxxxxxxx…" && TapeText.Plain(null) == "", "text: cut");
        Check(TapeText.Plain("ab\U0001F600", 3) == "ab…", "text: a pair is never split");
    }

    /// <summary>The names co-op seats take from their players' tapes (format spec 5.16). Made-up names.</summary>
    static void SeatNames()
    {
        static string Labels(Dictionary<int, string> typed, Dictionary<int, string> known) =>
            string.Join(", ", SeatLabels.Of(typed, known, 3).OrderBy(l => l.Key).Select(l => $"{l.Key}={l.Value.English}"));
        Check(Labels(new() { [1] = "Ann", [2] = "Bob" }, new()) == "1=Ann, 2=Bob", "names: seats");
        Check(Labels(new() { [1] = "Ann", [2] = "Bob" }, new() { [1] = "Real" }) == "2=Bob", "names: the viewer's own name for a player wins");
        Check(Labels(new() { [1] = "Ann", [2] = "ann" }, new()) == "1=Ann (Player 1), 2=ann (Player 2)", "names: two with one name");
        Check(Labels(new() { [2] = "Real" }, new() { [1] = "Real" }) == "2=Real (Player 2)", "names: one that takes a known player's");
        Check(Labels(new() { [2] = "player 1" }, new()) == "2=player 1 (Player 2)", "names: one that reads as another seat");
    }

    const string Shape = "\"players\":[{\"character_id\":\"CHARACTER.A\",\"net_id\":1,\"deck\":[{\"id\":\"CARD.A\",\"current_upgrade_level\":1}]}],\"acts\":[{}],\"current_act_index\":0,\"rng\":{\"seed\":\"AB12\"}";

    static void Saves()
    {
        static string Run(string from = null, string to = null) => "{" + (from == null ? Shape : Shape.Replace(from, to)) + "}";
        Check(SaveCheck.Problem(Run()) == null, "save: a sound one: " + SaveCheck.Problem(Run()));
        foreach (var (why, json) in new (string, string)[]
        {
            ("null", null), ("empty", ""), ("not an object", "[1]"), ("cut", "{\"players\":["), ("a bad escape", Run("AB12", "\\uD800")),
            ("upgrades", Run("level\":1", "level\":2000000000")), ("a fraction", Run("level\":1", "level\":1.5")), ("below zero", Run("level\":1", "level\":-5")),
            ("no players", Run("\"players\":[", "\"playerz\":[")), ("a player twice", Run("}],\"acts", "},{\"character_id\":\"CHARACTER.A\",\"net_id\":1}],\"acts")),
            ("no character", Run("\"character_id\":\"CHARACTER.A\",", "")), ("a deck of no list", Run("[{\"id\":\"CARD.A\",\"current_upgrade_level\":1}]", "7")),
            ("no acts", Run("[{}]", "[]")), ("act past the last", Run("index\":0", "index\":3")), ("act below the first", Run("index\":0", "index\":-1")), ("no seed", Run("\"seed\"", "\"sead\"")),
            ("a seed of markup", Run("AB12", "[b]x[/b]")), ("a long seed", Run("AB12", new string('A', 500))), ("a map too wide", Run("[{}]", "[{\"saved_map\":{\"width\":100000,\"height\":2}}]")),
            ("a long list", Run("[{}]", "[{\"x\":[" + string.Join(",", Enumerable.Repeat("0", SaveCheck.MaxList + 1)) + "]}]")), ("deep", Run("[{}]", new string('[', 200) + new string(']', 200))),
            ("drawings of no base64", "{" + Shape + ",\"map_drawings\":\"!!\"}"), ("drawings of no gzip", "{" + Shape + ",\"map_drawings\":\"AAAA\"}"), ("a time past the calendar", "{" + Shape + ",\"start_time\":999999999999999}"),
        })
            Check(SaveCheck.Problem(json) is { Length: > 0 }, "save refused: " + why);
        var ms = new MemoryStream();
        using (var gz = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionLevel.Optimal, true)) for (int i = 0; i < 64; i++) gz.Write(new byte[1 << 20]);
        Check(SaveCheck.Problem("{" + Shape + ",\"map_drawings\":\"" + Convert.ToBase64String(ms.ToArray()) + "\"}")?.Contains("unpack to over") == true, "save refused: drawings that unpack to 64 MB");
        Check(SaveCheck.HistoryProblem("{\"seed\":\"x\"}") == null && SaveCheck.HistoryProblem("{\"start_time\":1e30}") != null, "history entry: bounds alone");
        Check(TapeText.WithoutMarkup("{\"seed\":\"AB12\",\"acts\":[\"ACT.A\"]}") == null && TapeText.WithoutMarkup("{\"a\":[{\"s\":\"[img]x[/img]\\u202E\"}]}") == "{\"a\":[{\"s\":\"(img)x(/img)\"}]}", "history entry: no markup");
    }

    /// <summary>Import's look at a whole tape: sound ones pass, and whatever else is in one is refused with a plain reason.</summary>
    static void Vet()
    {
        static (byte[] File, string Why) Tape(Action<TapeWriter> write)
        {
            var s = new MemoryTapeStorage();
            using (var w = TapeWriter.Create(s, "v.cairn", CborDiag.Parse("{1: \"AB12\", 2: \"v0.114.0\", 3: [], 141: [1, 2, 13]}"))) { write(w); w.Close(CborValue.NewMap().Set(1, 1)); }
            string why = null;
            try { TapeVet.Require(s.Read("v.cairn"), null, "v.cairn"); } catch (InvalidDataException e) { why = e.Message; } catch (Exception e) { why = "THREW " + e.GetType().Name; }
            return (s.Read("v.cairn"), why);
        }
        string save = "{" + Shape + "}";
        Check(Tape(w => { w.Append(Cp(1, 1, save)); w.Append(Room(1, 0)); }).Why == null, "vet: a sound tape");
        Check(Tape(w => { w.Append(Cp(1, 1, save)); w.Append(Room(1, 0)); w.Append(Cp(1, 2, save.Replace("level\":1", "level\":99999"))); }).Why?.Contains("record 2") == true, "vet: a bad save further on");
        Check(Tape(w => { w.Append(Cp(1, 1, save)); w.Append(Room(1, 0).Set(6, 2_000_000_000)); }).Why == null, "vet: a room in act 2,000,000,000 costs nothing");
        {
            var s = new MemoryTapeStorage();
            using (var w = TapeWriter.Create(s, "n.cairn", CborDiag.Parse("{1: \"AB12\", 2: \"v0.114.0\", 3: [], 141: [1, 2, 13, 15]}"))) { w.Append(Cp(1, 1, save)); w.Append(Room(1, 0)); w.Close(CborValue.NewMap().Set(1, 1)); }
            string why = null, flags = null;
            try { TapeVet.Require(s.Read("n.cairn"), null, "n.cairn"); } catch (InvalidDataException e) { why = e.Message; flags = e.Data[TapeVet.FlagsKey] as string; } catch (Exception e) { why = "THREW " + e.GetType().Name; }
            Check(why == ModBuildCheck.NewerTapeReason && flags?.Contains("must-understand 15") == true, $"vet: a newer Recorder's tape is refused at the import ({why})");
            s = new MemoryTapeStorage();
            using (var w = TapeWriter.Create(s, "m.cairn", CborDiag.Parse("{1: \"AB12\", 2: \"v0.114.0\", 3: [], 141: [1, 2, 13, 150]}"))) { w.Append(Cp(1, 1, save)); w.Append(Room(1, 0)); w.Close(CborValue.NewMap().Set(1, 1)); }
            why = null;
            try { TapeVet.Require(s.Read("m.cairn"), null, "m.cairn"); } catch (Exception e) { why = e.Message; }
            Check(why == null, $"vet: an unknown may-ignore flag is imported ({why})");
        }
        Check(Tape(w => { w.Append(Cp(1, 1, save)); for (int i = 1; i <= PlaybackTape.MaxRooms + 1; i++) w.Append(Room(i, 0)); }).Why?.Contains("rooms") == true, "vet: too many rooms");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        string many = Tape(w => { for (int i = 1; i <= PlaybackTape.MaxRooms; i++) { w.Append(Cp(1, i, save)); w.Append(Room(i, 2 * (i - 1))); } }).Why;
        Check(many == null && clock.Elapsed.TotalSeconds < 10, $"vet: {PlaybackTape.MaxRooms} rooms in {clock.Elapsed.TotalSeconds:0.0} s ({many})");
        foreach (string odd in new[] { "{0: 1}", "{0: 3, 2: 4, 5: -9000000000000000000}", "{0: 2, 4: \"x\"}", "{0: 4, 42: 99, 43: 18446744073709551615}", "{0: 14, 1: [1], 2: {1: 1}}", "{0: 23, 4: h'00', 11: h'7b7d'}", "{0: 19, 2: 900}", "{0: 5}", "{0: 13, 4: 1}", "{0: 15, 3: 1}", "{0: 8, 3: -1}" })
        {
            string why = Tape(w => { w.Append(Cp(1, 1, save)); w.Append(Room(1, 0)); w.Append(CborDiag.Parse(odd)); }).Why;
            Check(why == null || !why.StartsWith("THREW"), $"vet: {odd}: {why}");
        }
    }

    /// <summary>Tapes of very many records of one kind (a few hundred bytes as a file): looked at whole in seconds, whatever the kind.</summary>
    static void Heavy()
    {
        string save = "{" + Shape + "}";
        var worst = (Seconds: 0.0, What: "");
        foreach (string record in new[]
        {
            "{0: 1, 3: 1, 4: h'00', 5: \"NetPlayCardAction\"}", "{0: 2, 2: 1, 3: 1, 4: h'0300', 5: 3}", "{0: 3, 2: 4, 5: 1}", "{0: 3, 2: 6, 5: 1}", "{0: 3, 2: 5, 5: 1}", "{0: 3, 2: 2, 5: 1}",
            "{0: 4, 42: 1, 43: 0}", "{0: 4, 42: 0}", "{0: 4, 42: 2}", "{0: 5, 2: \"event_option\", 3: 1}", "{0: 5, 2: \"action_resumed\", 3: 2}", "{0: 7, 2: 1, 3: 5}", "{0: 8, 3: 1, 9: 1}", "{0: 9, 2: 0, 8: 1}",
            "{0: 10, 2: \"SMITH\", 5: 1}", "{0: 13, 2: 2, 3: \"OptionIndexChosenMessage\", 4: h'00'}", "{0: 13, 2: 1, 3: \"MerchantEntryPurchasedMessage\", 4: h'00'}", "{0: 14, 1: 3}", "{0: 15, 2: \"gold\", 6: true}", "{0: 16, 1: \"S\"}",
            "{0: 17, 1: true}", "{0: 19, 1: 1, 2: 2, 3: \"card\", 7: 1}", "{0: 19, 1: 2, 2: 1, 3: \"MEND\", 7: 1}", "{0: 21, 1: 1, 2: 1}", "{0: 22, 1: 1, 2: 1}", "{0: 23}",
        })
            foreach (bool coop in new[] { false, true })
            {
                var s = new MemoryTapeStorage();
                string one = save, header = "{1: \"AB12\", 2: \"v0.114.0\", 3: [], 141: [13]}";
                if (coop) { one = save.Replace("}],\"acts", "},{\"character_id\":\"CHARACTER.B\",\"net_id\":2}],\"acts"); header = "{1: \"AB12\", 2: \"v0.114.0\", 3: [], 10: true, 141: [13], 142: 1}"; }
                var bytes = CborDiag.Parse(record).Encode();
                using (var w = TapeWriter.Create(s, "h.cairn", CborDiag.Parse(header), new TapeWriterOptions { Tail = false, Quality = 1 }))
                {
                    w.Append(Cp(1, 1, one)); w.Append(Room(1, 0));
                    for (int i = 0; i < 25_000; i++) w.Append(bytes);
                    w.Close(null);
                }
                var clock = System.Diagnostics.Stopwatch.StartNew();
                string why = null;
                try { TapeVet.Require(s.Read("h.cairn"), null, "h.cairn"); } catch (InvalidDataException e) { why = e.Message; }
                if (clock.Elapsed.TotalSeconds > worst.Seconds) worst = (clock.Elapsed.TotalSeconds, record + (coop ? " co-op" : ""));
                Check(clock.Elapsed.TotalSeconds < 4, $"25,000 of {record}{(coop ? " co-op" : "")}: {clock.Elapsed.TotalSeconds:0.0} s ({why})");
            }
        Console.WriteLine($"  25,000 records of one kind: at most {worst.Seconds:0.0} s ({worst.What})");
    }

    static void Asides()
    {
        var a = new SetAside("P on G");
        Check(a.Add("tapes/x.cairn", 10, "bad\nline") && !a.Add("tapes/x.cairn", 10, "again") && a.Why("tapes/x.cairn", 10) == "bad line" && a.Why("tapes/x.cairn", 11) == null, "aside: a tape, until it grows");
        Check(new SetAside("P on G", a.ToJson()).Why("tapes/x.cairn", 10) == "bad line" && new SetAside("P2 on G", a.ToJson()).Count == 0, "aside: kept, until Playback changes");
        foreach (string junk in new[] { "", "{", "[]", "{\"build\":5}", "{\"build\":\"P on G\",\"tapes\":[]}", "null" }) Check(new SetAside("P on G", junk).Count == 0, "aside: junk is nothing");
        Check(a.Forget("tapes/x.cairn") && a.Count == 0, "aside: imported again");
        // A tape that does not read is tried once.
        var bad = new Junk();
        int failed = 0;
        for (int i = 0; i < 2; i++) TapeShelf.List(new[] { bad }, a.Why, (f, n, why) => { failed++; a.Add(f, n, why); });
        Check(failed == 1 && a.Count == 1 && bad.Reads == 2, "aside: Run History tries a bad tape once");
    }

    sealed class Junk : ITapeSource
    {
        public int Reads;
        public string Label => "junk";
        public bool Own => true;
        public IEnumerable<string> Files() => new[] { "junk.cairn" };
        public byte[] Read(string file) { Reads++; return new byte[100]; }
        public bool HasTail(string file) => false;
        public DateTime? Modified(string file) => null;
    }

    static CborValue Cp(long point, long floor, string save, CborValue counters = null, ulong encoding = 0)
    {
        var m = CborValue.NewMap().Set(0, (ulong)Kind.Checkpoint).Set(1, (ulong)point).Set(2, (ulong)floor).Set(3, encoding)
            .Set(4, CborValue.Bin(Encoding.UTF8.GetBytes(save)));
        if (counters != null) m.Set(5, counters);
        return m.Set(8, 1);
    }

    static CborValue Room(long floor, long checkpoint) =>
        CborValue.NewMap().Set(0, (ulong)Kind.Boundary).Set(2, Cairn.Tape.BoundaryType.RoomEnter).Set(5, (ulong)floor).Set(7, "monster").Set(41, (ulong)checkpoint);

    static CborValue Action(ulong id) => CborValue.NewMap().Set(0, (ulong)Kind.Action).Set(2, id);

    public static int Run()
    {
        string dir = Path.Combine(Path.GetTempPath(), "cairn-playback-selftest-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        try
        {
            Closed(dir);
            InProgressWithTail(dir);
            CachedOpen(dir);
            FloorLeft(dir);
            Facts();
            Lines();
            Script();
            CoopScript();
        CancelledActionIds();
            EarlyChoices();
            QueuedBehindAChoice();
            LateVotes();
            ResumeScript();
            ConsoleCommands();
            PlainText();
        SeatNames();
            LinkTest.Run(Check);
            Saves();
            Vet();
            Heavy();
            Asides();
            FightEndScript();
            FightTurnsScript();
            FightEndLeftovers(dir);
            OpenedScript();
            OldTapes();
            Browser(dir);
            RunHistory(dir);
            ModBuilds();
            Attention();
            RecordedTimeCheck();
        }
        finally { Directory.Delete(dir, true); }
        Console.WriteLine(_fails == 0 ? $"selftest: OK ({_checks} checks)" : $"selftest: {_fails} of {_checks} checks FAILED");
        return _fails == 0 ? 0 : 1;
    }

    /// <summary>The run's time from the checkpoints' saves on a tape without timing (Playback 0.33.0).</summary>
    static void RecordedTimeCheck()
    {
        static string Timed(long seconds) => "{\"run_time\":" + seconds + ",\"players\":[{\"run_time\":999}],\"rng\":{\"seed\":\"S\"}}";
        static Cairn.Tape.TapeRecord Rec(long number, CborValue v, bool superseded = false) =>
            new Cairn.Tape.TapeRecord { Number = number, Kind = v.GetUInt(0) is ulong k ? (long)k : -1, Bytes = CborEncoder.Encode(v), Superseded = superseded };
        Check(RecordedTime.RunTimeOfJson(Encoding.UTF8.GetBytes(Timed(42))) == 42, "save clock: the top-level run_time, not a nested one");
        Check(RecordedTime.RunTimeOfJson(Encoding.UTF8.GetBytes("{\"players\":[{\"run_time\":5}]}")) == null, "save clock: no top-level run_time");
        var records = new List<Cairn.Tape.TapeRecord>
        {
            Rec(0, Cp(0, 1, Timed(0))), Rec(1, Action(1)),
            Rec(10, Cp(1, 2, Timed(100))), Rec(15, Action(2)),
            Rec(20, Cp(2, 2, Timed(300))),
            Rec(25, Cp(1, 3, Timed(9999)), superseded: true),
            Rec(30, Cp(0, 3, Timed(250))), // a resume to an earlier save: a step
            Rec(40, Cp(1, 4, Timed(350))), Rec(50, Action(3)),
        };
        var c = new RecordedTime(null, records);
        Check(c.SavesHaveTimes && !c.PlayersPace && c.Count == 5, $"save clock: five live checkpoints ({c.Count})");
        Check(c.MsAt(-1) == 0 && c.MsAt(0) == 0, "save clock: 0 at the start");
        Check(c.MsAt(5) == 50_000, $"save clock: halfway between 0 s and 100 s by record ({c.MsAt(5)})");
        Check(c.MsAt(10) == 100_000 && c.MsAt(15) == 200_000 && c.MsAt(20) == 300_000, "save clock: each checkpoint's own time, evenly between");
        Check(c.MsAt(25) == 300_000 && c.MsAt(29) == 300_000, "save clock: a superseded checkpoint counts nothing; before a time that went back it holds");
        Check(c.MsAt(30) == 250_000 && c.MsAt(35) == 300_000, "save clock: from the resume's save on");
        Check(c.MsAt(50) == 350_000 && c.MsAt(1000) == 350_000, "save clock: holds after the last checkpoint");
        var zero = new RecordedTime(null, new List<Cairn.Tape.TapeRecord> { Rec(0, Cp(0, 1, Timed(0))), Rec(9, Cp(1, 2, Timed(0))) });
        Check(!zero.Known && zero.MsAt(5) == 0, "save clock: every save at 0 (a re-record of an untimed tape) has no times");
        Check(!new RecordedTime(null, new List<Cairn.Tape.TapeRecord> { Rec(0, Cp(0, 1, Save("S", 1, 1))) }).Known, "save clock: saves without run_time have no times");

        // Timed tapes (format spec 5.13): each record is (ms since the last, its save's run_time or -1, starts a segment).
        static RecordedTime Timing(bool replayed, params (long Gap, long Save, bool Segment)[] rows)
        {
            var list = new List<Cairn.Tape.TapeRecord>();
            foreach (var (gap, save, segment) in rows)
            {
                var v = save >= 0 ? Cp(1, 2, Timed(save)) : Action(1);
                if (gap >= 0) v.Set(TapeTiming.DeltaKey, (ulong)gap);
                if (segment) v.Set(TapeTiming.SegmentStartKey, 1ul);
                list.Add(Rec(list.Count, v));
            }
            var header = CborValue.NewMap();
            if (replayed) header.Set(ReplayedRun.HeaderKey, new ReplayedRun { StartTime = 5 }.ToCbor());
            return new RecordedTime(header, list);
        }
        var played = Timing(false, (200, 1, true), (9_000, -1, false), (10_300, 20, false), (4_000, -1, false), (36_000, 61, false), (7_000, -1, false));
        Check(played.PlayersPace && !played.OfReplay, "run time: a played tape's timing is the player's");
        Check(played.MsAt(1) == 10_000 && played.MsAt(2) == 20_000 && played.MsAt(3) == 24_000 && played.MsAt(4) == 61_000 && played.MsAt(5) == 68_000,
            "run time: the saves' times, the keys between them and after the last");
        // The same run recorded again from a replay of it: the saves hold its time, the keys the replay's.
        (long, long, bool)[] again = { (200, 1, true), (40, -1, false), (60, 20, false), (30, -1, false), (170, 61, false), (500, -1, false) };
        foreach (bool marked in new[] { true, false })
        {
            var re = Timing(marked, again);
            Check(re.OfReplay && !re.PlayersPace && re.Known, $"run time: a re-record's timing is not the player's (header key 146: {marked})");
            Check(re.MsAt(1) == 10_500 && re.MsAt(2) == 20_000 && re.MsAt(3) == 40_500 && re.MsAt(5) == 61_000, $"run time: a re-record shows the original run's time ({marked})");
        }
        var frozen = Timing(false, (200, 0, true), (3_000, 0, false), (3_000, 0, false), (3_000, 0, false), (500, -1, false));
        Check(frozen.OfReplay && !frozen.Known, "run time: a re-record of an untimed tape (every save at 0) does not say the run's time, and its timing is not the player's");
        var begun = Timing(false, (200, 0, true), (4_000, -1, false), (9_000, -1, false));
        Check(begun.PlayersPace && begun.MsAt(2) == 13_200, "run time: a tape of the run's first moments goes by its keys");
        var gapped = Timing(false, (200, 0, true), (30_000, 30, false), (5_000, -1, false), (100, 300, true), (20_000, 320, false));
        Check(gapped.PlayersPace && gapped.MsAt(2) == 35_000 && gapped.MsAt(3) == 300_000 && gapped.MsAt(4) == 320_000,
            "run time: play the tape does not have is a step at the save after it");
        var slept = Timing(false, (0, 0, true), (10_000, 10, false), (12_000, 4_000, false), (10_000, 4_010, false), (10_000, 4_020, false));
        Check(slept.PlayersPace, "run time: one stretch where the clocks differ does not make a played tape a replay's");
        var end = CborValue.NewMap().Set(0, (ulong)Kind.RunEnd).Set(11, CborValue.Bin(Encoding.UTF8.GetBytes(Timed(77))));
        Check(RecordedTime.RunTimeOf(end) == 77, "run time: the RunEnd's history entry");
    }

    /// <summary>Attention and offers (format spec 5.12) as the overlay's lines, from the format's own vector; none on a tape without them.</summary>
    static void Attention()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "format", "vectors", "attention.cairn"))) dir = Path.GetDirectoryName(dir);
        Check(dir != null, "attention: the format's vector attention.cairn found");
        if (dir == null) return;
        var t = TapeReader.Read(File.ReadAllBytes(Path.Combine(dir, "format", "vectors", "attention.cairn")));
        var records = t.Records.Select(CairnPlayback.Core.TapeRecord.From).ToList();
        Check(AttentionLines.Any(records), "attention: the vector has attention records");
        var before = AttentionLines.Between(records, 3, 4).Select(l => l.Text).ToList();
        Check(before.SequenceEqual(new[] { "Hovered Bash (0.8 s)", "Looked at the discard pile (1.2 s)", "Inspected Burning Blood (0.6 s)", "Emote: thumbs up", "Pinged End Turn" }),
            "attention: the hovers, screens and moments before the first action, oldest first: " + string.Join(" | ", before));
        var claim = AttentionLines.Between(records, 4, 6, name: id => id == "CARD.ANGER" ? "Anger!" : null).Select(l => l.Text).ToList();
        Check(claim.SequenceEqual(new[] { "Rewards: 15 gold, Fire Potion, a card", "Card reward: Anger!, Clothesline+, Shrug It Off", "Rewards screen (4.8 s)", "Hovered Anger! (0.7 s)" }),
            "attention: offers first, names from the game when it has them: " + string.Join(" | ", claim));
        var shop = AttentionLines.Between(records, 6, 10).Select(l => l.Text).ToList();
        Check(shop.Contains("Player 2: Looked at Newscreentype (0.5 s)") && shop.Contains("Player 2: Pinged the map at column 4, row 8") && shop.Contains("… and 3 more")
              && shop.Contains("Shop: Cleave 50g, Finesse+ 75g on sale, Anchor 150g, Block Potion 50g sold out, card removal 75g")
              && shop.Contains("Options: Take, Trade (Anchor), Leave (locked)"),
            "attention: a teammate, a name the tables lack, an overflow, a shop and an event: " + string.Join(" | ", shop));
        Check(AttentionLines.Between(records, 6, 10, localSlot: 1).Any(l => l.Text == "Looked at Newscreentype (0.5 s)"), "attention: the replayed seat's own entries have no prefix");
        var plain = t.Records.Select(r =>
        {
            var v = CborValue.NewMap();
            v.Pairs.AddRange(r.Value.Pairs.Where(p => !(p.Key.Type == CborType.UInt && p.Key.U is 33 or 34)));
            return CairnPlayback.Core.TapeRecord.From(new Cairn.Tape.TapeRecord { Number = r.Number, Bytes = v.Encode() });
        }).ToList();
        Check(!AttentionLines.Any(plain) && AttentionLines.Between(plain, -1, int.MaxValue).Count == 0, "attention: a tape without the keys gives nothing");
    }
    /// <summary>The mod build check (ModBuildCheck): game major.minor, gameplay mods by version, hashes only noted.</summary>
    static void ModBuilds()
    {
        static CborValue Mod(string id, string v) => CborValue.Arr(CborValue.Str(id), CborValue.Str(v));
        static CborValue Build(bool gameplay, byte dll = 1)
        {
            var m = CborValue.NewMap().Set(1, 1).Set(4, CborValue.Bin(Enumerable.Repeat(dll, 16).ToArray()));
            if (!gameplay) m.Set(3, CborValue.Bool(false));
            return m;
        }
        var header = CborValue.NewMap().Set(2, "v0.114.0")
            .Set(3, CborValue.Arr(Mod("Lib", "v3.4.9"), Mod("Recorder", "1.7.0"), Mod("Rules", "0.10.3")))
            .Set(130, CborValue.Arr(Build(false), Build(false), Build(true))).Set(141, CborValue.Arr(CborValue.UInt(13)));
        var mods = ModBuildCheck.RecordedMods(header);
        Check(mods.Count == 3 && !mods[0].AffectsGameplay && !mods[1].AffectsGameplay && mods[2].AffectsGameplay && mods[2].DllHash?.Length == 16,
            "builds: key 3 read with key 130's gameplay flags and hashes");
        var same = new List<LiveMod> { new("Lib", "v3.4.9", false), new("Rules", "0.10.3", true), new("Viewer", "2.0", false) };
        Check(!ModBuildCheck.Check(header, "v0.114.0", same).Refused, "builds: same game and gameplay mods plays (non-gameplay mods differ)");
        var patch = ModBuildCheck.Check(header, "v0.114.1", same);
        Check(!patch.Refused && patch.Notes.Any(n => n.Contains("v0.114.1")), "builds: a patch version difference is a note");
        Check(ModBuildCheck.Check(header, "v0.115.0", same).Reason?.Contains("Recorded on game v0.114.0; this game is v0.115.0.") == true,
            "builds: another minor version refuses");
        Check(ModBuildCheck.Check(CborValue.NewMap().Set(2, "v0.113.1"), "v0.114.0", new List<LiveMod>()).Refused,
            "builds: an older game version refuses too");
        var unknown = ModBuildCheck.Check(header, null, same);
        Check(!unknown.Refused && unknown.Notes.Count == 1, "builds: an unknown running version is not compared (a note)");
        Check(ModBuildCheck.Check(CborValue.NewMap(), "v0.114.0", new List<LiveMod>()).Refused, "builds: a tape with no game version refuses");
        Check(ModBuildCheck.Check(header, "v0.114.0", new List<LiveMod>()).Reason == "Recorded with Rules 0.10.3, which this game has not loaded.",
            "builds: a missing gameplay mod refuses, by name and version");
        Check(ModBuildCheck.Check(header, "v0.114.0", new List<LiveMod> { new("Rules", "0.10.4", true) }).Reason == "Recorded with Rules 0.10.3 (loaded: 0.10.4).",
            "builds: a gameplay mod at another version refuses");
        Check(ModBuildCheck.Check(header, "v0.114.0", same.Append(new LiveMod("Extra", "1.0", true)).ToList()).Reason
              == "This game has Extra 1.0 loaded, which the recording had not.", "builds: an added gameplay mod refuses");
        Check(ModBuildCheck.Check(header, "v0.114.0", new List<LiveMod> { new("Rules", "0.10.3", true), new("Recorder", "1.8.0", true) }).Reason
              == "Recorded with Recorder 1.7.0 (loaded: 1.8.0).", "builds: a mod gameplay on either side is compared");
        var rebuilt = ModBuildCheck.Check(header, "v0.114.0", new List<LiveMod> { new("Rules", "0.10.3", true, Enumerable.Repeat((byte)2, 16).ToArray()) });
        Check(!rebuilt.Refused && rebuilt.Notes.Any(n => n.Contains("dll hash differs")), "builds: same version, another dll: a note");
        var unpaired = CborValue.NewMap().Set(2, "v0.114.0").Set(3, CborValue.Arr(Mod("Lib", "1"), Mod("Tool", "1")))
            .Set(130, CborValue.Arr(Build(false))).Set(141, CborValue.Arr(CborValue.UInt(13)));
        Check(ModBuildCheck.Check(unpaired, "v0.114.0", new List<LiveMod>()).Reason == "Recorded with Lib 1 and Tool 1, which this game has not loaded.",
            "builds: without a key 130 entry per mod, every recorded mod counts as gameplay");
        Check(ModBuildCheck.MajorMinor("v0.114.0") == "0.114" && ModBuildCheck.MajorMinor("0.115") == "0.115" && ModBuildCheck.MajorMinor("x") == null,
            "builds: major.minor");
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
        Check(c1.Leftovers.Count == 0, "no combat leftovers when key 6 is absent");
        var k6 = CborValue.NewMap();
        k6.Pairs.Add(new(CborValue.UInt(1), CborValue.Arr(CborValue.UInt(7), CborValue.UInt(5), CborValue.Int(-1), CborValue.UInt(3))));
        k6.Pairs.Add(new(CborValue.UInt(2), CborValue.Arr(CborValue.UInt(1), CborValue.Str("x"), CborValue.UInt(0), CborValue.UInt(0))));
        var lo = Checkpoint.From(9, Cp(1, 2, "{}").Set(6, k6)).Leftovers;
        Check(lo.Count == 1 && lo.TryGetValue(1, out var l1) && l1 == (7, 5, -1, 3), "combat leftovers (key 6), a malformed entry skipped");
        Throws<NotSupportedException>(() => Checkpoint.From(9, Cp(1, 2, "{}", encoding: 1)), "save encoding 1 is refused");
        Throws<InvalidDataException>(() => Checkpoint.From(9, CborValue.NewMap().Set(0, 20).Set(1, 1)), "a checkpoint without a save");
        Throws<InvalidDataException>(() => t.Load(new CheckpointEntry { Record = 2 }), "loading a record that is not a checkpoint");
    }

    /// <summary>A tape in progress: its last room is only in the tail sidecar, which Open reads beside it.</summary>

    /// <summary>A tape opened again while its file and tail are unchanged is the same tape (a Back's load reuses it).</summary>
    static void CachedOpen(string dir)
    {
        string a = Path.Combine(dir, "e.cairn");
        File.Copy(Path.Combine(dir, "a.cairn"), a, true);
        PlaybackTape.ForgetCached();
        var first = PlaybackTape.OpenCached(a);
        var again = PlaybackTape.OpenCached(a);
        Check(ReferenceEquals(first.Tape, again.Tape), "an unchanged tape is opened once");
        File.SetLastWriteTimeUtc(a, File.GetLastWriteTimeUtc(a).AddSeconds(2));
        Check(ReferenceEquals(first.Tape, PlaybackTape.OpenCached(a).Tape), "the same bytes, touched, are the same tape");
        File.Copy(Path.Combine(dir, "b.cairn"), a, true);
        var rewritten = PlaybackTape.OpenCached(a);
        Check(!ReferenceEquals(first.Tape, rewritten.Tape), "a rewritten tape is read again");
        File.Delete(a);
        // A tape in progress: its tail decides what it holds.
        var s = new FileTapeStorage(dir);
        var w = TapeWriter.Create(s, "d.cairn", Header());
        w.Append(Cp(0, 1, Save("SEEDD", 99, 10))); w.Append(Room(1, 0));
        w.Cut();
        long cp = w.NextRecord;
        w.Append(Cp(1, 2, Save("SEEDD", 101, 10))); w.Append(Room(2, cp));
        string d = Path.Combine(dir, "d.cairn");
        Check(PlaybackTape.OpenCached(d).FindRoom(2)?.Record == cp, "cached: floor 2 from the tail");
        File.Delete(d + ".tail");
        Check(PlaybackTape.OpenCached(d).FindRoom(2) == null, "cached: the tail gone, the tape is read again");
        PlaybackTape.ForgetCached();
    }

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

    /// <summary>A fight's turns for the overlay's turn seeks: the player's turns are the turn starts with a decision after
    /// them (the enemies' turn start has none), each turn's first decision its seek target.</summary>
    static void FightTurnsScript()
    {
        var records = new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Bnd(4, 2, "CombatRoom")),
            Rec(1, Bnd(1, 2, "CombatRoom", 0)),
            Rec(2, Bnd(6, 2, "CombatRoom")),
            Rec(3, Act("NetPlayCardAction", 0)),
            Rec(4, Act("NetPlayCardAction", 0)),
            Rec(5, Act("NetEndPlayerTurnAction", 0)),
            Rec(6, Act("NetReadyToBeginEnemyTurnAction", 0)),
            Rec(7, Bnd(6, 2, "CombatRoom")),
            Rec(8, Bnd(6, 2, "CombatRoom")),
            Rec(9, Act("NetPlayCardAction", 0)),
            Rec(10, Bnd(5, 2, "CombatRoom")),
            Rec(11, Act("NetVoteForMapCoordAction", 1)),
        };
        var fights = FightTurns.Of(ReplayScript.Build(records));
        Check(fights.Count == 1 && fights[0].Floor == 2 && fights[0].Start == 0 && fights[0].End == 10, "turns: one fight, floor 2, #0 to #10");
        var f = fights[0];
        Check(f.Turns.SequenceEqual(new[] { 3, 9 }), "turns: turn 1 at #3, turn 2 at #9 (the enemies' turn start has no decision): " + string.Join(",", f.Turns));
        Check(f.TurnOf(4) == 1 && f.TurnOf(5) == 1 && f.TurnOf(9) == 2 && f.TurnOf(2) == 0, "turns: a record's turn");
        Check(f.TurnStart(2) == 9 && f.TurnStart(3) == null && f.TurnStart(0) == null, "turns: a turn's first decision");
        Check(FightTurns.At(fights, 9) == f && FightTurns.At(fights, 11) == null, "turns: the map vote after the fight is in none");
        // A turn's start that asks something before the player's own turn start is written: a hook's action (ZA1D8XB8TS64 floor 16), a choice.
        var hook = CborValue.NewMap().Set(0, (ulong)Kind.Aux).Set(2, "hook_action").Set(3, 1000).Set(8, 5ul).Set(9, 0ul);
        var choice = CborValue.NewMap().Set(0, (ulong)Kind.Choice).Set(1, 0).Set(2, 1000);
        List<int> Turns(params CborValue[] second) => FightTurns.Of(ReplayScript.Build(new[]
            {
                Bnd(4, 2, "CombatRoom"), Bnd(6, 2, "CombatRoom"), Act("NetPlayCardAction", 0), Act("NetEndPlayerTurnAction", 0), Act("NetReadyToBeginEnemyTurnAction", 0), Bnd(6, 2, "CombatRoom"),
            }.Concat(second).Select((v, i) => Rec(i, v)).ToList()))[0].Turns;
        Check(Turns(hook, Bnd(6, 2, "CombatRoom"), choice, Act("NetPlayCardAction", 0)).SequenceEqual(new[] { 2, 8 }), "turns: a hook's action before the turn start is no turn");
        Check(Turns(hook, choice, Bnd(6, 2, "CombatRoom"), Act("NetPlayCardAction", 0)).SequenceEqual(new[] { 2, 7 }), "turns: a choice before the turn start is the turn's first decision");
    }


    /// <summary>Back's load of a fight-end checkpoint (point 2): saved before the fight's CombatEnd is written, so a
    /// replay from it does not expect that boundary; a room entry's checkpoint keeps it.</summary>
    static void FightEndScript()
    {
        var records = new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Cp(1, 3, Save("SEEDX", 99, 10))),
            Rec(1, Bnd(4, 4, "CombatRoom")),
            Rec(2, Bnd(1, 4, "CombatRoom", 0)),
            Rec(3, Act("NetPlayCardAction", 0)),
            Rec(4, Cp(2, 4, Save("SEEDX", 120, 11))),
            Rec(5, CborValue.NewMap().Set(0, 22).Set(1, 1).Set(2, 3)),
            Rec(6, Bnd(5, 4, "CombatRoom")),
            Rec(7, CborValue.NewMap().Set(0, (ulong)Kind.RewardClaim).Set(2, 0).Set(3, 1).Set(4, "GoldReward")),
            Rec(8, Act("NetVoteForMapCoordAction", 1)),
        };
        var script = ReplayScript.Build(records);
        Check(script.IsFightEndCheckpoint(4) && !script.IsFightEndCheckpoint(0) && !script.IsFightEndCheckpoint(3), "fight end: point 2 is a fight's end, point 1 and an action are not");
        var fromEnd = script.StartingAfter(4);
        Check(fromEnd.StartsAtFightEnd && fromEnd.Steps.First(s => s.Record.Index == 6).Role == StepRole.Discarded
            && fromEnd.Steps.First(s => s.Record.Index == 8).Role == StepRole.Input && fromEnd.DecisionsBefore == 1,
            "fight end: a replay from it does not expect the fight's CombatEnd; the map vote is its first decision");
        var fromEntry = script.StartingAfter(0);
        Check(!fromEntry.StartsAtFightEnd && fromEntry.Steps.First(s => s.Record.Index == 6).Role == StepRole.Checkpoint, "fight end: from the room's entry the CombatEnd is checked");

        // Co-op, a teammate ahead of this game: their claim and pick came before the fight-end save, which holds neither.
        CborValue Msg(string name, ulong sender) => CborValue.NewMap().Set(0, (ulong)Kind.NetMessage).Set(2, sender).Set(3, name).Set(4, CborValue.Bin(new byte[] { 2 }));
        var early = new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Cp(1, 3, Save("SEEDX", 99, 10))),
            Rec(1, Msg("RewardSetSkippedMessage", 2)),       // the last room's rewards, left
            Rec(2, Bnd(4, 4, "CombatRoom")),
            Rec(3, Pick(2, 0)),                              // a card's choice in the fight
            Rec(4, Msg("RewardSelectedMessage", 2)),
            Rec(5, Pick(2, 1)),
            Rec(6, Cp(2, 4, Save("SEEDX", 120, 11))),
            Rec(7, CborValue.NewMap().Set(0, (ulong)Kind.Checksum).Set(2, 1).Set(3, 2).Set(4, "After player turn start")),
            Rec(8, CborValue.NewMap().Set(0, (ulong)Kind.RewardSetBegun).Set(1, 2).Set(2, 1)),
            Rec(9, Msg("RewardSelectedMessage", 2)),
        };
        var coopEnd = ReplayScript.Build(early, new ulong[] { 1, 2 }, 1).StartingAfter(6);
        Check(string.Join(",", coopEnd.Steps.Where(s => s.IsDecision && s.Role != StepRole.Discarded).Select(s => s.Record.Index)) == "4,5,9",
            "fight end: a teammate's claim and pick that came before its save are done again after its load; what came before them is not");
        Check(coopEnd.Steps.First(s => s.Record.Index == 7).Role == StepRole.Discarded, "fight end: a turn start still held for a command as the fight was won takes no checksum after the load");

        // A purchase where shops are not synchronized is two messages: each item's price is its own buyer's last payment, also
        // after a Back that landed between the two.
        var shop = new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Cp(1, 3, Save("SEEDX", 99, 10))),
            Rec(1, Msg("GoldLostMessage", 2)),               // in the room before
            Rec(2, Bnd(1, 4, "MerchantRoom")),
            Rec(3, Msg("RewardObtainedMessage", 2)),         // for nothing (Lord's Parasol)
            Rec(4, Msg("GoldLostMessage", 2)),
            Rec(5, Msg("GoldLostMessage", 3)),
            Rec(6, Msg("RewardObtainedMessage", 2)),
            Rec(7, Msg("RewardObtainedMessage", 3)),
            Rec(8, Msg("RewardObtainedMessage", 2)),
            Rec(9, Cp(1, 4, Save("SEEDX", 99, 10))),
            Rec(10, Bnd(1, 5, "TreasureRoom")),
        };
        var shopScript = ReplayScript.Build(shop, new ulong[] { 1, 2, 3 }, 1);
        int? PaidAt(int record) => shopScript.PaymentFor((NetMessageRecord)shop[record])?.Index;
        Check(PaidAt(6) == 4 && PaidAt(7) == 5, $"shop: an item's price is its own buyer's payment before it ({PaidAt(6)}, {PaidAt(7)})");
        Check(shopScript.NextRoomEntry(0)?.Index == 2 && shopScript.StartingAfter(9).NextRoomEntry(0)?.Index == 10,
            "room entry: after a load the next one is the loaded room's, not the tape's first");
        Check(PaidAt(3) == null && PaidAt(8) == null, $"shop: no price from another room or of another item ({PaidAt(3)}, {PaidAt(8)})");

        // Two players in the shop before the recording one (1): its game held their purchases until its own entry. Watched as one of
        // them, that player's come after the entry, the other's stay before it, and only the watched one's state there is the later one.
        CborValue Held(string name, ulong sender) => Msg(name, sender).Set(6, CborValue.Bool(true));
        var heldTape = new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Bnd(2, 3, "")), Rec(1, Held("GoldLostMessage", 3)), Rec(2, Held("RewardObtainedMessage", 3)), Rec(3, Held("GoldLostMessage", 2)),
            Rec(4, Held("RewardObtainedMessage", 2)), Rec(5, Bnd(1, 4, "MerchantRoom")), Rec(6, Msg("GoldLostMessage", 3)), Rec(7, Bnd(2, 4, "")), Rec(8, Bnd(1, 5, "MerchantRoom")),
        };
        ReplayScript HeldAs(ulong seat) => ReplayScript.Build(heldTape, new ulong[] { 1, 2, 3 }, 1, seat);
        string Order(ulong seat) => string.Join(",", HeldAs(seat).Steps.Select(s => s.Record.Index));
        string Ahead(int entry) => string.Join(",", HeldAs(1).AheadAt(HeldAs(1).Steps.First(s => s.Record.Index == entry)).Order());
        Check(Order(1) == "0,1,2,3,4,5,6,7,8" && Order(3) == "0,3,4,5,1,2,6,7,8" && Order(2) == "0,1,2,5,3,4,6,7,8",
            $"shop: a watched player's purchases the recording game held come behind the room's entry ({Order(3)}; {Order(2)})");
        // An event's option and the card it asked for: the pick is not held, so it is on the tape first.
        var option = new List<CairnPlayback.Core.TapeRecord> { Rec(0, Bnd(2, 2, "")), Rec(1, Pick(2, 0)), Rec(2, Held("OptionIndexChosenMessage", 2)), Rec(3, Bnd(1, 3, "EventRoom")), Rec(4, Pick(2, 1)) };
        string AsTwo = string.Join(",", ReplayScript.Build(option, new ulong[] { 1, 2 }, 1, 2).Steps.Select(s => s.Record.Index));
        var asOne = ReplayScript.Build(option, new ulong[] { 1, 2 }, 1);
        Check(asOne.IsForHeldOption(asOne.Steps[1]) && !asOne.IsForHeldOption(asOne.Steps[4]), "event: the pick for an option still held is not waited for");
        Check(AsTwo == "0,3,2,1,4", "event: a watched player's option before the recording game was there comes behind the entry, then its pick: " + AsTwo);
        Check(Ahead(5) == "2,3" && Ahead(8) == "", $"shop: whose state at the entry may have more in it than the replay's ({Ahead(5)}; {Ahead(8)})");

        // What the game itself bought as a shop was entered (Lord's Parasol): by player, up to the entry and since the room before.
        CborValue Buys(ulong owner) => CborValue.NewMap().Set(0, (ulong)Kind.ShopBuy).Set(2, 0).Set(3, 0).Set(4, "CARD.Y").Set(5, 0).Set(8, owner);
        CborValue Claims(ulong owner) => CborValue.NewMap().Set(0, (ulong)Kind.RewardClaim).Set(2, 0).Set(3, 3).Set(4, "RELIC.R").Set(9, owner);
        var byItself = ReplayScript.Build(new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Buys(1)), Rec(1, Bnd(2, 3, "")), Rec(2, Buys(2)), Rec(3, Buys(2)), Rec(4, Buys(1)), Rec(5, Bnd(1, 4, "MerchantRoom")), Rec(6, Buys(2)),
            Rec(7, Bnd(2, 4, "")), Rec(8, Bnd(1, 5, "MerchantRoom")),
        }, new ulong[] { 1, 2 }, 1);
        var had = byItself.BoughtBeforeEntry(byItself.Steps.First(s => s.Record.Index == 5), 1);
        Check(had.Count == 2 && had[1] == 1 && had[2] == 2 && byItself.BoughtBeforeEntry(byItself.Steps.First(s => s.Record.Index == 8), 1).Count == 0,
            "shop: what the game had bought for each player as the shop was entered");
        // A reward that asks for a pick, with the other player's move between the two; one that asks for none; a pick of the next reward's.
        var picks = ReplayScript.Build(new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Bnd(1, 1, "EventRoom")), Rec(1, Claims(1)), Rec(2, Claims(1)), Rec(3, Msg("OptionIndexChosenMessage", 2)), Rec(4, Pick(1, 0)),
            Rec(5, Claims(1)), Rec(6, Pick(2, 0)), Rec(7, Bnd(2, 1, "")), Rec(8, Pick(1, 1)),
        }, new ulong[] { 1, 2 }, 1, 2);
        bool Asks(int record) => picks.PickFollows(picks.Steps.First(s => s.Record.Index == record), 1);
        Check(!Asks(1) && Asks(2) && !Asks(4) && !Asks(5), $"reward: its pick is looked for past other players' moves only ({Asks(1)}, {Asks(2)}, {Asks(4)}, {Asks(5)})");

        // An event's fight with no rewards (Battleworn Dummy, ER0ZY92QYFGU #2772-#2775): the load of its end goes back
        // into the event itself, so the combat room's exit into the event is not waited for; the event's exit is.
        var inEvent = new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Cp(1, 3, Save("SEEDX", 99, 10))),
            Rec(1, Bnd(1, 4, "EventRoom", 0)),
            Rec(2, Bnd(4, 4, "CombatRoom")),
            Rec(3, Act("NetPlayCardAction", 0)),
            Rec(4, Cp(2, 4, Save("SEEDX", 120, 11))),
            Rec(5, Bnd(5, 4, "CombatRoom")),
            Rec(6, Bnd(2, 4, "EventRoom")),
            Rec(7, Act("NetVoteForMapCoordAction", 1)),
            Rec(8, Bnd(2, 4, "")),
        };
        var eventEnd = ReplayScript.Build(inEvent).StartingAfter(4);
        Check(eventEnd.Steps.First(s => s.Record.Index == 6).Role == StepRole.Discarded && eventEnd.Steps.First(s => s.Record.Index == 8).Role != StepRole.Discarded
            && ReplayScript.Build(inEvent).StartingAfter(0).Steps.First(s => s.Record.Index == 6).Role != StepRole.Discarded,
            "event fight end: a replay from it does not expect the combat room's exit into the event, which its load made");
    }

    /// <summary>Whose fight-end key 6 is read once the fight's end settled (Cairn Recorder 1.6.0 on): older tapes' loads
    /// take the room's next checkpoint's instead.</summary>
    static void FightEndLeftovers(string dir)
    {
        var s = new FileTapeStorage(dir);
        foreach (var (name, version, settled) in new (string?, string?, bool)[]
                 { (null, null, false), ("cairn-recorder", "1.5.0", false), ("cairn-recorder", "1.6.0", true), ("cairn-recorder", "1.10.1", true) })
        {
            var header = Header();
            if (name != null) header.Set(6, CborValue.Arr(CborValue.Str(name), CborValue.Str(version!)));
            string file = $"k6-{version ?? "none"}.cairn";
            using (var w = TapeWriter.Create(s, file, header)) { w.Append(Cp(0, 1, Save("SEEDX", 99, 10))); w.Close(null); }
            var t = PlaybackTape.Open(Path.Combine(dir, file));
            Check(t.FightEndLeftoversSettled == settled, $"fight-end key 6 settled for recorder {version ?? "(none)"}: {settled}");
        }
    }

    static CairnPlayback.Core.TapeRecord Rec(long n, CborValue v) =>
        CairnPlayback.Core.TapeRecord.From(new Cairn.Tape.TapeRecord { Number = n, Bytes = v.Encode(), Kind = (long)(v.GetUInt(0) ?? 0) });

    static CborValue Bnd(ulong type, ulong floor, string room = "", ulong? checkpoint = null)
    {
        var m = CborValue.NewMap().Set(0, (ulong)Kind.Boundary).Set(2, type).Set(5, floor).Set(6, 0).Set(7, room);
        if (checkpoint is ulong c) m.Set(41, c);
        return m;
    }

    static CborValue Act(string type, ulong id) =>
        CborValue.NewMap().Set(0, (ulong)Kind.Action).Set(2, 5).Set(3, 1).Set(4, CborValue.Bin(new byte[] { 1, 2 })).Set(5, type).Set(6, id);

    /// <summary>The replay script on a small run: roles, decision numbers, a start after a checkpoint, record fields.</summary>
    static void Script()
    {
        var anchor = CborValue.NewMap().Set(1, 70).Set(2, 80).Set(3, 99).Set(4, 1234).Set(5, CborValue.Arr(CborValue.Str("POTION.A"))).Set(6, 1);
        var records = new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Bnd(0, 0)),
            Rec(1, Cp(0, 0, Save("SEEDX", 99, 10))),
            Rec(2, Cp(1, 0, Save("SEEDX", 99, 10))),
            Rec(3, Bnd(1, 1, "EventRoom", 2).Set(9, anchor).Set(3, CborValue.NewMap().Set(0, 114).Set(1, 2))),
            Rec(4, Bnd(3, 1, "EventRoom")),
            Rec(5, CborValue.NewMap().Set(0, (ulong)Kind.Aux).Set(2, "event_option").Set(3, 1).Set(4, "EVENT.NEOW").Set(5, 0)),
            Rec(6, CborValue.NewMap().Set(0, (ulong)Kind.Choice).Set(2, 0).Set(3, 1).Set(4, CborValue.Bin(new byte[] { 6 })).Set(5, 6)),
            Rec(7, Act("NetVoteForMapCoordAction", 0)),
            Rec(8, Act("NetMoveToMapCoordAction", 1)),
            Rec(9, CborValue.NewMap().Set(0, (ulong)Kind.Checksum).Set(2, 0).Set(3, 4000000000).Set(4, "Exiting event room")),
            Rec(10, Bnd(2, 1)),
            Rec(11, Cp(1, 1, Save("SEEDX", 99, 10))),
            Rec(12, Bnd(1, 2, "MerchantRoom", 11)),
            Rec(13, CborValue.NewMap().Set(0, (ulong)Kind.Checksum).Set(2, 1).Set(3, 5).Set(4, "Shop")),
            Rec(14, CborValue.NewMap().Set(0, (ulong)Kind.ShopBuy).Set(2, 2).Set(3, 0).Set(4, "RELIC.X").Set(5, 0).Set(8, 1)),
            Rec(24, Opened(1, 0, "character_card", next: 1).Set(4, "CARD.Y").Set(5, 1).Set(8, 50)),
            Rec(15, CborValue.NewMap().Set(0, (ulong)Kind.ShopBuy).Set(2, 0).Set(3, 1).Set(4, "CARD.Y").Set(5, 50).Set(8, 1)),
            Rec(16, CborValue.NewMap().Set(0, (ulong)Kind.RewardClaim).Set(2, 0).Set(3, 1).Set(4, "CARD.Z").Set(9, 1)),
            Rec(17, CborValue.NewMap().Set(0, 22).Set(1, 1).Set(2, 3)),
            Rec(18, CborValue.NewMap().Set(0, 15).Set(2, "gold").Set(3, CborValue.Arr(CborValue.Str("50"))).Set(4, 1).Set(6, CborValue.Bool(true))),
            Rec(19, CborValue.NewMap().Set(0, 17).Set(2, CborValue.Bool(true)).Set(4, 12345678901234567890ul)),
            Rec(20, CborValue.NewMap().Set(0, 15).Set(2, "help").Set(6, CborValue.Bool(false))),
            Rec(21, CborValue.NewMap().Set(0, 15).Set(2, "fight").Set(5, 9).Set(6, CborValue.Bool(true))),
            Rec(22, CborValue.NewMap().Set(0, 15).Set(2, "nosuch")),
            Rec(23, CborValue.NewMap().Set(0, (ulong)Kind.Aux).Set(2, "end_turn").Set(3, 1).Set(4, "cannot_back_out").Set(5, 2)),
        };
        var script = ReplayScript.Build(records);
        StepRole Role(int record) => script.Steps.First(s => s.Record.Index == record).Role;
        CairnPlayback.Core.TapeRecord At(int record) => records.First(r => r.Index == record);
        Check(Role(0) == StepRole.Checkpoint && Role(1) == StepRole.Info && Role(9) == StepRole.Checkpoint, "script: boundaries and checksums are checks, checkpoints info");
        Check(Role(5) == StepRole.Input && Role(6) == StepRole.Choice && Role(7) == StepRole.Input && Role(8) == StepRole.Expected, "script: event option, choice, vote, the game's map move");
        Check(Role(14) == StepRole.Expected && Role(24) == StepRole.Input && Role(15) == StepRole.Info,
            "script: a purchase nobody opened is the game's (Lord's Parasol); one a player opened is driven by its opening");
        Check(Role(16) == StepRole.Expected && Role(17) == StepRole.Info && Role(18) == StepRole.Input, "script: card claim expected, reward set info, a run-changing console command an input");
        Check(Role(19) == StepRole.Info && Role(20) == StepRole.Info && Role(21) == StepRole.Info && Role(22) == StepRole.Info, "script: console results, commands that change nothing, a co-op action's command and unknown commands are info");
        var endTurn = records.OfType<AuxRecord>().Last();
        Check(Role(23) == StepRole.Input && script.Steps.First(s => s.Record.Index == 23).IsDecision && endTurn.AuxType == AuxRecord.EndTurn
            && endTurn.OptionIndex == 2 && endTurn.DataText == "cannot_back_out", "script: a direct end of the turn (aux end_turn) is an input decision with its turn number");
        var gold = (ConsoleCommandRecord)At(18);
        Check(gold.Line == "gold 50" && gold.Issuer == 1 && gold.Succeeded == true && gold.Refused == false && gold.EncounterSeed == 12345678901234567890ul && ((ConsoleCommandRecord)At(20)).Result == null && !((ConsoleCommandRecord)At(22)).Known, "records: a console command, its linked result and seed");
        Check(script.DecisionCount == 6, $"script: 6 decisions ({script.DecisionCount})");
        var from = script.StartingAfter(2);
        Check(from.Steps.Where(s => s.Record.Index <= 2).All(s => s.Role == StepRole.Discarded) && from.DecisionsBefore == 0, "script: steps up to the checkpoint are not replayed");
        Check(from.Steps.First(s => s.Record.Index == 4).Role == StepRole.Discarded && from.Steps.First(s => s.Record.Index == 3).Role == StepRole.Checkpoint,
            "script: a load runs no act entry, so the one before the room's first decision is not expected");
        Check(from.LoadSkipsActEntry && !script.StartingAfter(11).LoadSkipsActEntry, "script: a load of Neow's room runs the act's entry hooks, a later room's does not");
        var older = ReplayScript.Build(records.Where(r => r.Index != 4).ToList()); // a game before v0.113 raises no act entry there
        Check(older.StartingAfter(2).LoadSkipsActEntry && !older.StartingAfter(11).LoadSkipsActEntry && !older.StartingAfter(2, startsMidRun: true).LoadSkipsActEntry,
            "script: the same without an act entry on the tape, but not for a run the game loaded there");
        var later = script.StartingAfter(11);
        Check(later.DecisionsBefore == 3 && later.DecisionCount == 6 && later.Steps.First(s => s.Record.Index == 12).Role == StepRole.Checkpoint, "script: from floor 2's checkpoint");
        var room = (BoundaryRecord)records[3];
        Check(room.Type == CairnPlayback.Core.BoundaryType.RoomEnter && room.TotalFloor == 1 && room.Room == "EventRoom" && room.State?.Hp == 70 && room.State?.DeckCrc == 1234
            && room.State?.Potions?.Single() == "POTION.A" && room.RunRng?[1] == 2, "records: a room entry's fields and state anchor");
        var sum = (ChecksumRecord)records[9];
        Check(sum.Value == 4000000000u && sum.Context == "Exiting event room", "records: a checksum above 2^31");
        var buy = (ShopBuyRecord)At(15);
        Check(buy.EntryKind == ShopEntryKind.CharacterCard && buy.Price == 50 && buy.Owner == 1 && buy.Model == "CARD.Y", "records: a purchase");
        Check(DeckCrc.Compute(new[] { new DeckCrc.DeckCard("CARD.B", 0, null, 0), new DeckCrc.DeckCard("CARD.A", 1, "ENCHANTMENT.E", 2) })
            == Crc32C.Compute(Encoding.UTF8.GetBytes("CARD.A:1:ENCHANTMENT.E:2\nCARD.B:0:-:0")), "deck checksum: sorted lines");
        // Take over at what a player opened: the copy ends before it.
        var shop = ReplayScript.Build(new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Bnd(1, 2, "MerchantRoom")),
            Rec(1, Opened(1, 0, "character_card", next: 0)),
            Rec(2, CborValue.NewMap().Set(0, (ulong)Kind.Aux).Set(2, "shop_purchase").Set(3, 1).Set(4, "CARD.Y").Set(6, "card")),
            Rec(3, CborValue.NewMap().Set(0, (ulong)Kind.ShopBuy).Set(2, 0).Set(3, 1).Set(4, "CARD.Y").Set(5, 50).Set(8, 1)),
        });
        Check(shop.CopyEnd(1, 4) == 1 && shop.CopyEnd(4, 4) == 4, "take over: at an opening it is not copied, at the end everything is");
        // Past the end of a tape that ends in a Give Up (0.36.0): the branch does not copy the run's end.
        var given = ReplayScript.Build(new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Bnd(1, 2, "CombatRoom")),
            Rec(1, Bnd(7, 2, "CombatRoom")),
            Rec(2, CborValue.NewMap().Set(0, (ulong)Kind.RunEnd).Set(1, 2)),
        });
        Check(given.CopyEnd(given.Steps.Count, 3) == 1, $"take over: a run's end is not copied ({given.CopyEnd(given.Steps.Count, 3)})");
        // The replay of a branch: the player's first own move right after the copy, or none when the copy's last move was still finishing.
        Check(shop.FirstOwnMove(1) == 1 && shop.FirstOwnMove(0) == -1 && shop.FirstOwnMove(4) == -1, "take over: a branch's first own move");
        // A branch of a branch: the inner copy's gap shows in the checksum IDs (3, then 7 past one move), the latest by the header.
        CborValue Sum(ulong id) => CborValue.NewMap().Set(0, (ulong)Kind.Checksum).Set(2, (ulong)id).Set(3, 1).Set(4, "x");
        CborValue Turn() => CborValue.NewMap().Set(0, (ulong)Kind.Aux).Set(2, "end_turn").Set(3, 1);
        var nested = ReplayScript.Build(new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Bnd(1, 2, "CombatRoom")), Rec(1, Sum(2)), Rec(2, Turn()), Rec(3, Sum(3)), Rec(4, Turn()), Rec(5, Sum(7)), Rec(6, Turn()), Rec(7, Sum(11)),
        });
        var gaps = nested.BranchGaps(6).Select(k => nested.Steps[k].Record.Index).ToList();
        Check(gaps.SequenceEqual(new[] { 4, 6 }), $"take over: a branch of a branch has both gaps ({string.Join(",", gaps)})");
        var table = NetIdTable.Parse("v0.114.0\n");
        Check(table != null, "net-ID table parses");
    }

    /// <summary>An Opened record (kind 19, registry 3.12).</summary>
    static CborValue Opened(ulong owner, int what, string which, int next, int? set = null, int? position = null)
    {
        var m = CborValue.NewMap().Set(0, (ulong)Kind.Opened).Set(1, owner).Set(2, (ulong)what).Set(3, which).Set(7, (ulong)next);
        if (set is { } s) m.Set(6, (ulong)s);
        if (position is { } p) m.Set(5, (ulong)p);
        return m;
    }

    static CborValue Pick(ulong owner, int id, int type = 1) =>
        CborValue.NewMap().Set(0, (ulong)Kind.Choice).Set(2, (ulong)id).Set(3, owner).Set(4, CborValue.Bin(new byte[] { 6 })).Set(5, (ulong)type);

    /// <summary>What a player opens drives the replay, what came of it is information (format spec 5.7, Recorder 1.22.0).</summary>
    static void OpenedScript()
    {
        CborValue Claim(int type) => CborValue.NewMap().Set(0, (ulong)Kind.RewardClaim).Set(2, 5).Set(3, (ulong)type).Set(9, 1);
        var records = new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Bnd(1, 4, "MerchantRoom")),
            Rec(1, Opened(1, 0, "BlitzMerchantCardRewardsEntry", 5)),
            Rec(2, CborValue.NewMap().Set(0, 22).Set(1, 1).Set(2, 4)),
            Rec(3, Opened(1, 2, "card", 5, 4, 0)),   // opened and skipped
            Rec(4, Pick(1, 5)),
            Rec(5, Opened(1, 2, "card", 6, 4, 1)),   // taken
            Rec(6, Pick(1, 6)),
            Rec(7, Claim(1)),
            Rec(8, CborValue.NewMap().Set(0, (ulong)Kind.Aux).Set(2, "shop_purchase").Set(3, 1).Set(6, "BlitzMerchantCardRewardsEntry")),
            Rec(9, Opened(1, 1, "SMITH", 7)),        // a rest option closed
            Rec(10, Pick(1, 7, 2)),
            Rec(11, CborValue.NewMap().Set(0, (ulong)Kind.RestOption).Set(2, "SMITH").Set(4, CborValue.Bool(false)).Set(5, 1)),
            Rec(12, Opened(1, 2, "card_removal", 8, 5, 0)),
            Rec(13, Pick(1, 8, 2)),
            Rec(14, Claim(5)),
            Rec(15, Opened(1, 1, "HEAL", 9)),        // asks for nothing
            Rec(16, CborValue.NewMap().Set(0, (ulong)Kind.Aux).Set(2, "rest_option").Set(3, 1).Set(4, "HEAL")),
            Rec(17, CborValue.NewMap().Set(0, (ulong)Kind.RestOption).Set(2, "HEAL").Set(4, CborValue.Bool(true)).Set(5, 1)),
            Rec(18, Pick(1, 9, 2)),                  // not the rest option's
            Rec(19, Bnd(2, 4)),
        };
        var script = ReplayScript.Build(records);
        StepRole Role(int i) => script.Steps.First(s => s.Record.Index == i).Role;
        int Number(int i) => script.Steps.First(s => s.Record.Index == i).Number;
        Check(new[] { 1, 3, 5, 9, 12, 15 }.All(i => Role(i) == StepRole.Input), "opened: every opening is an input");
        Check(Role(7) == StepRole.Expected && Role(14) == StepRole.Expected && Role(8) == StepRole.Info && Role(11) == StepRole.Info && Role(16) == StepRole.Info,
            "opened: claims, purchases and rest options are what came of it");
        Check(script.Steps.Select(s => s.Record.Index).SequenceEqual(Enumerable.Range(0, 20)), "opened: the script's order is the tape's");
        Check(script.Openers.OrderBy(kv => kv.Key).Select(kv => (kv.Key, kv.Value)).SequenceEqual(new[] { (4, 3), (6, 5), (10, 9), (13, 12) }),
            $"opened: each choice's opening ({string.Join(",", script.Openers)})");
        Check(Number(4) == Number(3) && Number(6) == Number(5) && Number(10) == Number(9) + 1, "opened: a card reward and its pick are one decision, a Smith and its card two");
        Check(script.StartingAfter(2).Openers.Count == 4, "opened: the openings are known after a seek too");
        Check(script.Precedes(98, 99) && !script.Precedes(99, 98) && script.Position(99) == -1, "script: records without steps compare by number");
        Check(script.CopyEnd(4, 20) == 4 && script.CopyEnd(20, 20) == 20 && script.StartingAfter(3).CopyEnd(0, 20) == 4, "take over: the copy ends at the step to come");
        var o = (OpenedRecord)records[5];
        Check(o.What == OpenedWhat.Reward && o.RewardType == RewardType.Card && o.SetId == 4 && o.Position == 1 && o.NextChoice == 6 && o.ShopKind == null
            && ((OpenedRecord)records[1]).ShopKind == null && ((OpenedRecord)records[1]).RewardType == RewardType.None, "records: an opening's fields");
    }

    /// <summary>A tape without capability 13 is refused, whatever its game and mods.</summary>
    static void OldTapes()
    {
        CborValue Header(params ulong[] caps) => CborValue.NewMap().Set(2, "v0.114.0").Set(3, CborValue.Arr()).Set(141, CborValue.Arr(caps.Select(c => CborValue.UInt(c)).ToArray()));
        Check(ModBuildCheck.OldTape(Header(1, 2, 3)) != null && ModBuildCheck.OldTape(CborValue.NewMap()) != null && ModBuildCheck.OldTape(Header(1, 13)) == null,
            "a tape from before the Opened record is refused");
        Check(ModBuildCheck.Check(Header(1), "0.114.0", Array.Empty<LiveMod>()).Refused && !ModBuildCheck.Check(Header(13), "0.114.0", Array.Empty<LiveMod>()).Refused,
            "Run History says so for its page");
        // Capability flags (format spec 5.10): an unknown must-understand flag (1-99) refuses, plainly; an unknown may-ignore one (100 up) plays.
        Check(ModBuildCheck.Check(Header(1, 13, 15), "0.114.0", Array.Empty<LiveMod>()).Reason == ModBuildCheck.NewerTapeReason
            && ModBuildCheck.NewerTapeReason == "This tape was made by a newer Cairn Recorder. Update Cairn Playback to watch it.",
            "a tape with an unknown must-understand flag is refused: update Playback");
        Check(ModBuildCheck.Check(Header(1, 15), "0.114.0", Array.Empty<LiveMod>()).Reason == ModBuildCheck.NewerTapeReason, "a newer tape says so, not that it is old");
        Check(!ModBuildCheck.Check(Header(1, 13, 150), "0.114.0", Array.Empty<LiveMod>()).Refused && ModBuildCheck.NewerTape(Header(13, 150)) == null,
            "a tape with an unknown may-ignore flag plays");
        Check(ModBuildCheck.UnknownFlags(Header(13, 150, 15, 20)) == "capability flags this Playback does not know: must-understand 15, 20; may-ignore 150"
            && ModBuildCheck.UnknownFlags(Header(1, 2, 3, 4, 5, 7, 8, 9, 10, 11, 12, 13, 14)) == null, "the unknown flags for the log");
    }

    /// <summary>A co-op seat's script (recording seat 1000, teammate 1): the teammate's inputs, the seat's own roles.</summary>
    static void CoopScript()
    {
        const ulong me = 1000, mate = 1;
        CborValue A(string type, ulong owner) =>
            CborValue.NewMap().Set(0, (ulong)Kind.Action).Set(2, 5).Set(3, owner).Set(4, CborValue.Bin(new byte[] { 1 })).Set(5, type);
        CborValue Msg(string type, ulong sender) =>
            CborValue.NewMap().Set(0, (ulong)Kind.NetMessage).Set(2, sender).Set(3, type).Set(4, CborValue.Bin(new byte[] { 2 }));
        var records = new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Bnd(0, 0)),
            Rec(1, Cp(1, 0, Save("SEEDX", 99, 10))),
            Rec(2, A("NetPlayCardAction", me)),
            Rec(3, A("NetPlayCardAction", mate)),
            Rec(4, CborValue.NewMap().Set(0, (ulong)Kind.Choice).Set(2, 3).Set(3, mate).Set(4, CborValue.Bin(new byte[] { 6 })).Set(5, 2)),
            Rec(5, CborValue.NewMap().Set(0, (ulong)Kind.Aux).Set(2, "action_resumed").Set(3, mate).Set(8, 40)),
            Rec(6, CborValue.NewMap().Set(0, (ulong)Kind.Aux).Set(2, "action_resumed").Set(3, me).Set(8, 41)),
            Rec(7, A("NetReadyToBeginEnemyTurnAction", me)),
            Rec(8, A("NetReadyToBeginEnemyTurnAction", mate)),
            Rec(9, Msg("RewardSelectedMessage", mate)),
            Rec(10, CborValue.NewMap().Set(0, (ulong)Kind.RewardClaim).Set(2, 0).Set(3, 2).Set(4, "POTION.X").Set(9, mate)),
            Rec(11, Msg("SharedEventOptionChosenMessage", mate)),
            Rec(12, A("NetMoveToMapCoordAction", mate)),
            Rec(13, CborValue.NewMap().Set(0, (ulong)Kind.ShopBuy).Set(2, 0).Set(3, 1).Set(4, "CARD.Y").Set(5, 50).Set(8, mate)),
        };
        var script = ReplayScript.Build(records, new[] { mate, me }, me);
        StepRole Role(int record) => script.Steps.First(s => s.Record.Index == record).Role;
        Check(script.IsCoop && script.SlotOf(me) == 1 && script.IsTeammates(records[3]) && !script.IsTeammates(records[2]), "co-op script: seats and teammates");
        Check(Role(2) == StepRole.Input && Role(3) == StepRole.Input && Role(4) == StepRole.Choice, "co-op script: both players' actions and the teammate's choice drive");
        Check(Role(5) == StepRole.Input && Role(6) == StepRole.Info, "co-op script: a teammate's resume is requested, the seat's own follows from its choice");
        Check(Role(7) == StepRole.Expected && Role(8) == StepRole.Input, "co-op script: the seat's ready signal is the game's, the teammate's is sent");
        Check(Role(9) == StepRole.Input && Role(10) == StepRole.Info, "co-op script: a teammate's message drives, its reward claim is its effect");
        Check(Role(11) == StepRole.Expected && Role(12) == StepRole.Expected && Role(13) == StepRole.Expected,
            "co-op script: the host decides a shared event and moves on the map; a purchase nobody opened is the game's");
        // A host's own pick (Cairn Recorder 1.20.0), the recording player as its sender: the game's to make, as a joiner's.
        var hosts = ReplayScript.Build(records.Append(Rec(14, Msg("SharedEventOptionChosenMessage", me))).ToList(), new[] { me, mate }, me);
        Check(hosts.Steps.First(s => s.Record.Index == 14).Role == StepRole.Expected, "co-op script: a host's own shared event pick is the game's");
        Check(!ReplayScript.Build(records).IsCoop && ReplayScript.Build(records).Steps.First(s => s.Record.Index == 9).Role == StepRole.Info,
            "without players, a message is information (single-player script)");
        Throws<ArgumentException>(() => ReplayScript.Build(records, new[] { mate, me }, 7), "a recording seat that is not one of the players is refused");

        // Watched as the teammate (docs/SEAT-CHOICE.md): the same tape, the other seat local.
        var more = records.Concat(new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(14, CborValue.NewMap().Set(0, (ulong)Kind.Aux).Set(2, "event_option").Set(3, me).Set(4, "EVENT.Z").Set(5, 0)),
            Rec(15, Msg("OptionIndexChosenMessage", mate)),
            Rec(16, CborValue.NewMap().Set(0, (ulong)Kind.RewardClaim).Set(2, 0).Set(3, 2).Set(4, "POTION.W").Set(9, me)),
            Rec(17, CborValue.NewMap().Set(0, (ulong)Kind.ShopBuy).Set(2, 0).Set(3, 1).Set(4, "CARD.V").Set(5, 50).Set(8, me)),
            Rec(18, CborValue.NewMap().Set(0, (ulong)Kind.Aux).Set(2, "rest_option").Set(3, mate).Set(4, "SMITH")),
            Rec(19, CborValue.NewMap().Set(0, (ulong)Kind.Aux).Set(2, "rest_option").Set(3, me).Set(4, "HEAL")),
            Rec(20, Opened(me, 1, "HEAL", 0)),
            Rec(21, Msg("OptionIndexChosenMessage", mate)),
            Rec(22, Opened(mate, 1, "SMITH", 4)),
            Rec(23, Msg("TreasureChestOpenedMessage", mate)),
            Rec(24, Opened(mate, 3, "", 5)),
            Rec(25, Pick(mate, 5)),                      // reached this machine before its opening was made here
            Rec(26, Pick(mate, 6)),
            Rec(27, Opened(mate, 2, "card", 5, 1, 0)),
            Rec(28, CborValue.NewMap().Set(0, (ulong)Kind.RewardClaim).Set(2, 5).Set(3, 1).Set(9, me)),
        }).ToList();
        var own = ReplayScript.Build(more, new[] { mate, me }, me);
        var view = ReplayScript.Build(more, new[] { mate, me }, me, mate);
        StepRole V(int record) => view.Steps.First(s => s.Record.Index == record).Role;
        StepRole O(int record) => own.Steps.First(s => s.Record.Index == record).Role;
        Check(!own.ViewsAnotherPlayer && own.LocalPlayerId == me && view.ViewsAnotherPlayer && view.LocalPlayerId == mate && view.RecordingPlayerId == me
            && view.IsTeammates(more[2]) && !view.IsTeammates(more[3]) && view.IsRecordingPlayersAsTeammate(more[14]) && !view.IsRecordingPlayersAsTeammate(more[15]),
            "watched as the teammate: that seat is local, the recording player a teammate");
        Check(V(5) == StepRole.Info && V(6) == StepRole.Input && V(7) == StepRole.Input && V(8) == StepRole.Expected,
            "watched as the teammate: the recording player's resume and ready signal are sent, the watched seat's follow");
        Check(V(9) == StepRole.Info && V(10) == StepRole.Input && V(13) == StepRole.Expected,
            "watched as the teammate: their reward records drive the screens, their messages for them are information");
        Check(V(14) == StepRole.Input && V(15) == StepRole.Input && V(16) == StepRole.Input && V(20) == StepRole.Input && V(28) == StepRole.Expected,
            "watched as the teammate: the recording player's event option, claim and openings are sent; the watched seat's own message drives");
        Check(V(21) == StepRole.Info && V(22) == StepRole.Input && V(23) == StepRole.Info && V(24) == StepRole.Input,
            "watched as the teammate: their openings drive the screens, the messages of them are information");
        Check(view.Position(27) == view.Position(25) - 1 && view.Openers[25] == 27 && !view.Openers.ContainsKey(26) && own.Position(27) == own.Position(26) + 1,
            "watched as the teammate: an opening goes before the pick that reached the recording machine first; not in the recording seat's view");
        Check(O(14) == StepRole.Input && O(15) == StepRole.Input && O(18) == StepRole.Info && O(20) == StepRole.Input && O(22) == StepRole.Info && O(21) == StepRole.Input && O(23) == StepRole.Input,
            "the recording seat's own view is unchanged");
        Check(view.StartingAfter(1).LocalPlayerId == mate, "a seek keeps the watched seat");
        Throws<ArgumentException>(() => ReplayScript.Build(records, new[] { mate, me }, me, 7), "a seat to watch that is not one of the players is refused");
    }

    /// <summary>Action IDs the recording's game gave to a player's actions it then cancelled (0.49.2).</summary>
    static void CancelledActionIds()
    {
        CborValue Cancelled(string type, int id) =>
            CborValue.NewMap().Set(0, (ulong)Kind.Aux).Set(2, "action_cancelled").Set(3, 1).Set(4, type).Set(8, (ulong)id);
        CborValue Resumed(int id) => CborValue.NewMap().Set(0, (ulong)Kind.Aux).Set(2, "action_resumed").Set(3, 1).Set(8, (ulong)id);
        var records = new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Bnd(0, 0)),
            Rec(1, Cp(1, 0, Save("SEEDX", 99, 10))),
            Rec(2, Cancelled("PlayCardAction", 40)),             // before the resume that took 41, as on the host's tape
            Rec(3, Resumed(39)),
            Rec(4, Resumed(43)),                                 // and after it, as on a client's
            Rec(5, Cancelled("PlayCardAction", 44)),
            Rec(6, Cancelled("PlayCardAction", 45)),
            Rec(7, Cancelled("GenericHookGameAction", 47)),
            Rec(8, Cancelled("ReadyToBeginEnemyTurnAction", 48)),
            Rec(9, CborValue.NewMap().Set(0, (ulong)Kind.Session).Set(2, 1).Set(42, 3)),
            Rec(10, Cancelled("EndPlayerTurnAction", 3)),
        };
        var s = ReplayScript.Build(records);
        Check(s.SkipCancelledIds(40, 3) == 41 && s.SkipCancelledIds(40, 0) == 41 && s.SkipCancelledIds(39, 2) == 39 && s.SkipCancelledIds(41, 3) == 41,
            "a cancelled card's action ID is skipped, its neighbours are not");
        Check(s.SkipCancelledIds(44, 4) == 46, "several cancelled cards in a row, written after the resume, are skipped together");
        Check(s.SkipCancelledIds(47, 5) == 47 && s.SkipCancelledIds(48, 5) == 48, "a cancelled action the game queues by itself keeps its ID: the replay's game queues it too");
        Check(s.SkipCancelledIds(40, 10) == 40 && s.SkipCancelledIds(3, 10) == 4 && s.SkipCancelledIds(3, 5) == 3 && s.SkipCancelledIds(3, 99) == 4,
            "cancelled IDs count only up to a Session, which restarts them");
    }

    /// <summary>A second vote in a shared event after its page was decided (0.50.4).</summary>
    static void LateVotes()
    {
        CborValue Msg(string type, ulong sender, byte page) =>
            CborValue.NewMap().Set(0, (ulong)Kind.NetMessage).Set(2, sender).Set(3, type).Set(4, CborValue.Bin(new[] { page }));
        const string vote = "VotedForSharedEventOptionMessage", chosen = "SharedEventOptionChosenMessage";
        CborValue Own() => CborValue.NewMap().Set(0, (ulong)Kind.Aux).Set(2, "event_option").Set(3, 1).Set(4, "EVENT.Z").Set(5, 0);
        var s = ReplayScript.Build(new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Cp(1, 0, Save("SEEDX", 99, 10))), Rec(1, Msg(vote, 2, 0)), Rec(2, Bnd(1, 1, "EventRoom")),
            Rec(3, Own()), Rec(4, Msg(vote, 2, 0)), Rec(5, Own()), Rec(6, Msg(chosen, 1, 0)),
            Rec(7, Msg(vote, 2, 0)), Rec(8, Msg(vote, 3, 0)), Rec(9, Own()), Rec(10, Msg(vote, 2, 1)),
        }, new[] { 1ul, 2ul, 3ul }, 1);
        uint? Page(NetMessageRecord m) => m.TypeName == vote ? (uint)m.Raw.Bytes(4)![0] : null;
        bool Late(int at, uint live) => s.IsLateVote(at, live, Page);
        Check(Late(7, 1) && !Late(7, 0), "a second vote on a page that is over is late, on the page still up it is not");
        Check(!Late(8, 1), "a player's only vote on a page counts, though the tape has the outcome first");
        Check(Late(5, 1) && !Late(3, 1), "the recording player's second vote the same, by the outcomes their game had");
        Check(!Late(9, 1) && !Late(10, 1) && s.VotePage(9, Page) == 1, "votes on the next page count");
        Check(!Late(4, 1) && s.VotePage(6, Page) == null, "a vote in the room before is another event's; an outcome is no vote");
    }

    /// <summary>A card clicked while the player's card before it still ran, whose choice does not cancel it (0.50.2).</summary>
    static void QueuedBehindAChoice()
    {
        CborValue Card(ulong owner, int id) => CborValue.NewMap().Set(0, (ulong)Kind.Action).Set(2, 5).Set(3, owner)
            .Set(4, CborValue.Bin(new byte[] { 1 })).Set(5, "NetPlayCardAction").Set(6, (ulong)id);
        CborValue Resumed(ulong owner, int id) => CborValue.NewMap().Set(0, (ulong)Kind.Aux).Set(2, "action_resumed").Set(3, owner).Set(8, (ulong)id);
        var records = new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Cp(1, 0, Save("SEEDX", 99, 10))), Rec(1, Bnd(4, 1, "CombatRoom")),
            Rec(2, Card(1, 4)), Rec(3, Pick(1, 0)), Rec(4, Resumed(1, 4)),   // it goes on as 8: 5 and 7 are the player's, 6 a teammate's
            Rec(5, Card(1000, 6)), Rec(6, Card(1, 5)), Rec(7, Card(1, 7)), Rec(8, Card(1, 9)), Rec(9, Bnd(5, 1, "CombatRoom")), Rec(10, Card(1, 10)),
        };
        var s = ReplayScript.Build(records, new[] { 1ul, 1000ul }, 1);
        const string play = "NetPlayCardAction";
        Check(s.GoesOnAt(3, 1, 4, null) == 6 && s.ResumeId(5, 3, 1, 6) == 6 && s.LaterAction(6, 3)?.Owner == 1000, "a resume passes the player's own later card, then waits for the teammate's");
        Check(s.QueuedId(5, 5, 1000, play) == 6, "the teammate's card gets its recorded ID, past one still to come");
        Check(s.ResumeId(7, 6, 1, 6) == 8, "then the resume takes the ID after the player's other card");
        Check(s.QueuedId(9, 6, 1, play) == 5 && s.QueuedId(9, 7, 1, play) == 7 && s.QueuedId(9, 8, 1, play) == 9, "the cards passed over get their recorded IDs, the next one the game's");
        Check(s.QueuedId(9, 6, 1000, play) == 9 && s.QueuedId(9, 6, 1, "NetEndPlayerTurnAction") == 9 && s.QueuedId(2, 2, 1, play) == 2,
            "another player's or type's action, or a gap nothing explains, keeps the game's ID");
        // Both players choose: the first one's resume passes the cards behind the other's choice, which ran after it.
        CborValue Sum(string context) => CborValue.NewMap().Set(0, (ulong)Kind.Checksum).Set(2, 1).Set(3, 1).Set(4, context);
        var both = ReplayScript.Build(new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Cp(1, 0, Save("SEEDX", 99, 10))), Rec(1, Bnd(4, 1, "CombatRoom")),
            Rec(2, Card(1, 4)), Rec(3, Card(1000, 5)), Rec(4, Pick(1, 0)), Rec(5, Resumed(1, 4)), Rec(6, Sum("finished card: A (123) index: 1")),
            Rec(7, Pick(1000, 0)), Rec(8, Resumed(1000, 5)), Rec(9, Card(1000, 6)),
        }, new[] { 1ul, 1000ul }, 1);
        int goesOn = both.GoesOnAt(4, 1, 4, "finished card: A (9) index: 1");
        Check(goesOn == 6 && both.ResumeId(6, 4, 1, goesOn) == 7 && both.ResumeId(6, 4, 1, both.GoesOnAt(4, 1, 4, null)) == 6,
            "a resume passes another player's card that ran after the resumed one had finished, and waits when the tape does not say");
        // The teammate's card 5 ran before this player's resumed one went on, though a resume of theirs passed its ID.
        var passed = ReplayScript.Build(new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Cp(1, 0, Save("SEEDX", 99, 10))), Rec(1, Bnd(4, 1, "CombatRoom")), Rec(2, Pick(1, 0)), Rec(3, Resumed(1, 6)),
            Rec(4, Card(1000, 5)), Rec(5, Sum("finished card: B (1) index: 2")), Rec(6, Card(1, 7)),
        }, new[] { 1ul, 1000ul }, 1);
        Check(passed.PassedButFirst(2, passed.GoesOnAt(2, 1, 6, "finished card: B (2) index: 2"), 9, _ => false)?.Index == 4
            && passed.PassedButFirst(2, 5, 9, id => id == 5) == null && passed.PassedButFirst(2, 4, 9, _ => false) == null
            && passed.PassedButFirst(2, int.MaxValue, 9, _ => false) == null, "a resume waits for a passed card that ran before it went on, until that is queued");
        Check(s.LaterAction(10, 3) == null, "an action after the fight's end is not looked at");
        // From the joiner's tape (1000): the host's resume (6) reached it before the host's card ran there, so its record stands behind that
        // card and behind the joiner's own resume (5), though it was the first: the host's card finished first.
        var crossed = ReplayScript.Build(new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Cp(1, 0, Save("SEEDX", 99, 10))), Rec(1, Bnd(4, 1, "CombatRoom")), Rec(2, Card(1000, 5)), Rec(3, Pick(1000, 0)), Rec(4, Resumed(1000, 5)),
            Rec(5, Card(1, 6)), Rec(6, Resumed(1, 6)), Rec(7, Sum("finished card: A (1) index: 45")), Rec(8, Sum("finished card: A (2) index: 44")), Rec(9, Card(1, 9)),
        }, new[] { 1ul, 1000ul }, 1000, 1000);
        Check(crossed.FinishedAt(6, 1, 6, "finished card: A (8) index: 45") == 7 && crossed.FinishedAt(6, 1000, 5, "finished card: A (9) index: 44") == 8,
            "of two resumed actions the tape's finishes tell the order, not their resumes' records");
        Check(crossed.FinishedAt(6, 1, 6, null) == null && crossed.FinishedAt(6, 1, 6, "finished card: B index: 3") == null, "and nothing where the tape has no such finish");
        // A teammate's hook action (6) runs while the choice is open, with a card (5) clicked behind it already; 8 is a resume's.
        CborValue Hook(int id, int hook) => CborValue.NewMap().Set(0, (ulong)Kind.Aux).Set(2, "hook_action").Set(3, 1000).Set(8, (ulong)id).Set(9, (ulong)hook);
        var hooks = ReplayScript.Build(new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Cp(1, 0, Save("SEEDX", 99, 10))), Rec(1, Bnd(4, 1, "CombatRoom")), Rec(2, Card(1, 4)), Rec(3, Hook(6, 0)), Rec(4, Pick(1, 0)),
            Rec(5, Resumed(1, 4)), Rec(6, Card(1, 5)), Rec(7, Hook(9, 1)), Rec(8, Card(1, 10)),
        }, new[] { 1ul, 1000ul }, 1);
        Check(hooks.HookActionId(5, 3, 1000, 0) == 6 && hooks.HookActionId(5, 4, 1000, 0) == 6, "a hook action that ran before the card clicked behind the choice gets its recorded ID");
        Check(hooks.ResumeId(7, 4, 1, 6) == 7, "and the resume the ID after it");
        // The teammate's hook action (6) came after the card (4) had asked and gone on (as 5).
        var late = ReplayScript.Build(new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Cp(1, 0, Save("SEEDX", 99, 10))), Rec(1, Bnd(4, 1, "CombatRoom")), Rec(2, Card(1, 4)), Rec(3, Pick(1, 0)), Rec(4, Resumed(1, 4)), Rec(5, Hook(6, 0)),
        }, new[] { 1ul, 1000ul }, 1);
        Check(late.ResumeBeforeHook(5, 3, 1000, 0, id => id == 4) == 4 && late.ResumeBeforeHook(6, 5, 1000, 0, _ => false) == null
            && late.ResumeBeforeHook(5, 3, 1000, 0, _ => false) == null && late.ResumeBeforeHook(4, 2, 1000, 0, _ => true) == null && late.ResumeBeforeHook(5, 3, 1, 0, _ => true) == null,
            "a hook action waits for a resume that took its ID before it, until that is over");
        Check(hooks.HookActionId(5, 3, 1000, 1) == 5 && hooks.HookActionId(8, 7, 1000, 1) == 8 && hooks.HookActionId(5, 3, 1, 0) == 5 && hooks.HookActionId(5, 3, 1000, 7) == 5,
            "a hook action that ran after the card, or whose gap or record the tape does not explain, keeps the game's ID");
    }

    /// <summary>A teammate's choice that reached the recording machine before their card ran there (0.49.3).</summary>
    static void EarlyChoices()
    {
        const ulong me = 1, mate = 1000;
        CborValue Card(ulong owner, int id) => CborValue.NewMap().Set(0, (ulong)Kind.Action).Set(2, 5).Set(3, owner)
            .Set(4, CborValue.Bin(new byte[] { 1 })).Set(5, "NetPlayCardAction").Set(6, (ulong)id);
        CborValue Resumed(ulong owner, int id) => CborValue.NewMap().Set(0, (ulong)Kind.Aux).Set(2, "action_resumed").Set(3, owner).Set(8, (ulong)id);
        var records = new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Cp(1, 0, Save("SEEDX", 99, 10))),
            Rec(1, Pick(mate, 0)),                // outside a fight
            Rec(2, Bnd(4, 1, "CombatRoom")),
            Rec(3, Bnd(1, 1, "CombatRoom")),
            Rec(4, Pick(mate, 1)),                // early: asked for by #7
            Rec(5, Pick(mate, 2)),                // early: the same card's second one
            Rec(6, Card(me, 5)),
            Rec(7, Card(mate, 6)),
            Rec(8, Resumed(mate, 6)),             // it goes on as 7
            Rec(9, Resumed(mate, 7)),
            Rec(10, Card(mate, 8)),
            Rec(11, Pick(mate, 3)),               // in its place
            Rec(12, Resumed(mate, 8)),
            Rec(13, Pick(mate, 4)),               // early, asked for by #17, not by #14, whose choice the game settled
            Rec(14, Card(mate, 10)),
            Rec(15, CborValue.NewMap().Set(0, (ulong)Kind.ChoiceReserved).Set(1, mate).Set(2, 9).Set(3, 10).Set(4, 11)),
            Rec(16, Resumed(mate, 10)),
            Rec(17, Card(mate, 12)),
            Rec(18, Resumed(mate, 12)),
            Rec(19, Pick(mate, 5)),               // no resume takes it
            Rec(20, Bnd(5, 1, "CombatRoom")),
            Rec(21, Pick(mate, 6)),
        };
        string Order(ulong view) => string.Join(" ", ReplayScript.Build(records, new[] { me, mate }, me, view).Steps.Select(s => s.Record.Index));
        Check(Order(mate) == "0 1 2 3 6 7 4 8 5 9 10 11 12 14 15 16 17 13 18 19 20 21",
            "watched as the teammate: an early choice goes right behind the action that asks for it: " + Order(mate));
        Check(Order(me) == string.Join(" ", Enumerable.Range(0, 22)), "the recording seat's order is the tape's: the game keeps a teammate's early choice");

        CborValue Sum(string context) => CborValue.NewMap().Set(0, (ulong)Kind.Checksum).Set(2, 1).Set(3, 1).Set(4, context);
        // An enemy's move asks every player (no resume takes that choice), and in the next turn a card's choice comes early.
        records = new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Bnd(4, 1, "CombatRoom")), Rec(1, Pick(mate, 1)), Rec(2, Sum("After enemy turn start")), Rec(3, Pick(me, 1)), Rec(4, Pick(mate, 2)),
            Rec(5, Sum("After enemy turn end")), Rec(6, Pick(mate, 3)), Rec(7, Card(mate, 6)), Rec(8, Resumed(mate, 6)), Rec(9, Card(mate, 8)), Rec(10, Resumed(mate, 8)),
            Rec(11, Card(mate, 10)), Rec(12, Resumed(mate, 10)),      // settled by the game, and the tape does not say so
        };
        Check(Order(mate) == "0 1 2 3 5 7 4 8 9 6 10 11 12", "watched as the teammate: what an enemy's move asked for stays where it is: " + Order(mate));
    }

    /// <summary>Sessions (format spec 5.6): a reload's room entry is an echo, a Session in place echoes nothing.</summary>
    static void ResumeScript()
    {
        CborValue Session(int kind) => CborValue.NewMap().Set(0, (ulong)Kind.Session).Set(2, 1).Set(42, (ulong)kind);
        CborValue Rsb() => CborValue.NewMap().Set(0, (ulong)Kind.RewardSetBegun).Set(1, 1).Set(2, 0);
        // Boundary types: 1 room enter, 4 combat start (registry 3.3).
        var records = new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Bnd(0, 0)),
            Rec(1, Cp(1, 0, Save("SEEDX", 99, 10))),
            Rec(2, Session(0)),
            Rec(3, Cp(0, 0, Save("SEEDX", 99, 10))),
            Rec(4, Rsb()),
            Rec(5, Bnd(4, 1, "CombatRoom")),
            Rec(6, Bnd(1, 1, "CombatRoom", 3)),
            Rec(7, Session(3)),
            Rec(8, Bnd(4, 2, "CombatRoom")),
            Rec(9, Bnd(1, 2, "CombatRoom")),
            Rec(10, Session(2)),
            Rec(11, Cp(0, 5, Save("SEEDX", 99, 10))),
            Rec(12, Bnd(1, 6, "EventRoom", 11)),
        };
        var script = ReplayScript.Build(records);
        StepRole Role(int record) => script.Steps.First(s => s.Record.Index == record).Role;
        Check(Role(5) == StepRole.ResumeEcho && Role(6) == StepRole.ResumeEcho, "resume script: a continue's room entry is echoed, past its checkpoint and counter records");
        var withMods = new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Session(0)), Rec(1, Cp(0, 0, Save("SEEDX", 99, 10))), Rec(2, CborValue.NewMap().Set(0, (ulong)Kind.ModState).Set(2, 2)),
            Rec(3, Rsb()), Rec(4, Bnd(1, 1, "CombatRoom", 1)),
        };
        Check(ReplayScript.Build(withMods).Steps[4].Role == StepRole.ResumeEcho, "resume script: a room entry behind the save's mod state is echoed");
        // Co-op: a teammate whose machine loaded first acts before this machine's room entry.
        const ulong me = 1000, mate = 1;
        StepRole[] Coop(ulong first, ulong view) => ReplayScript.Build(new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Session(0)), Rec(1, Cp(0, 0, Save("SEEDX", 99, 10))), Rec(2, Rsb()), Rec(3, Pick(first, 0)),
            Rec(4, Bnd(1, 1, "EventRoom", 1)), Rec(5, Pick(mate, 0)), Rec(6, Bnd(4, 1, "CombatRoom")),
        }, new[] { mate, me }, me, view).Steps.OrderBy(s => s.Record.Index).Select(s => s.Role).ToArray();
        foreach (ulong view in new[] { me, mate })
        {
            Check(Coop(mate, view)[4] == StepRole.ResumeEcho, "resume script: a room entry behind a teammate's record is echoed");
            Check(Coop(mate, view)[6] == StepRole.Checkpoint, "resume script: a boundary behind a teammate's record after the room entry is new");
            Check(Coop(me, view)[4] == StepRole.Checkpoint, "resume script: a boundary behind the recording player's own record is new");
        }
        Check(Role(8) == StepRole.Checkpoint && Role(9) == StepRole.Checkpoint, "resume script: nothing after a Session in place is an echo");
        Check(Role(12) == StepRole.ResumeEcho, "resume script: a gap's room entry is echoed (the load of its checkpoint raises it)");
        var s2 = (SessionRecord)records[7];
        Check(s2.InPlace && !s2.Reloaded && ((SessionRecord)records[2]).Reloaded && ((SessionRecord)records[10]).IsGap, "resume script: Session kinds");

        // A continue back to a fight's end (point 2) undid its CombatEnd (type 5), written after that checkpoint: the
        // reader leaves it out, and the replay takes the one it raised itself (177V1Z0CN13T floor 5).
        CborValue Loaded(int kind, ulong checkpoint) => Session(kind).Set(43, checkpoint);
        var fight = new List<CairnPlayback.Core.TapeRecord>
        {
            Rec(0, Bnd(1, 5, "CombatRoom", 1)),
            Rec(1, Cp(1, 5, Save("SEEDX", 99, 10))),
            Rec(2, Bnd(4, 5, "CombatRoom")),
            Rec(3, Cp(2, 5, Save("SEEDX", 99, 10))),
            Rec(5, Loaded(0, 3)),
            Rec(6, Cp(0, 5, Save("SEEDX", 99, 10))),
            Rec(7, Bnd(1, 5, "CombatRoom", 6)),
            Rec(8, Bnd(5, 7, "CombatRoom")),
            Rec(9, Loaded(0, 6)),
            Rec(10, Session(1)),
            Rec(11, Bnd(5, 7, "CombatRoom")),
            Rec(12, Session(3)),
        };
        var fs = ReplayScript.Build(fight);
        Check(fs.FightEndUndoneBy((SessionRecord)fight[4]) == 3, "a continue to a fight-end checkpoint with its CombatEnd superseded undid that CombatEnd");
        Check(fs.FightEndUndoneBy((SessionRecord)fight[8]) == null, "a continue after the fight's live CombatEnd undid none");
        Check(fs.FightEndUndoneBy((SessionRecord)fight[9]) == null, "a rollback after a live CombatEnd undid none (no key 43: the last live checkpoint)");
        Check(fs.FightEndUndoneBy((SessionRecord)fight[11]) == null, "a Session in place undid nothing");
    }

    static void Lines()
    {
        string l = CheckLine.Format("clean", "-", 1.25, CheckLine.SeekLabel("a.cairn", 19), "seek\tto floor 19\n", null);
        var c = l.Split('\t');
        Check(c.Length == 6 && c[0] == "clean" && c[2] == "1.25" && c[3] == "a.cairn at floor 19" && c[4] == "seek to floor 19 " && c[5] == "-", "check line: " + l);
        Check(CheckLine.Columns.Split('\t').Length == 6, "check line columns");
    }

    /// <summary>The tape browser's row and the overlay's floor strip (design 11.3 step 5), from a synthetic tape.</summary>
    static void Browser(string dir)
    {
        string History(params string[] points) => "{\"map_point_history\":[[" + string.Join(",", points.Take(2)) + "],[" + string.Join(",", points.Skip(2)) + "]],"
            + Save("SEEDB", 99, 10)[1..];
        const string neow = "{\"map_point_type\":\"ancient\",\"rooms\":[{\"room_type\":\"event\",\"model_id\":\"EVENT.NEOW\"}]}";
        const string unknown = "{\"map_point_type\":\"unknown\",\"rooms\":[{\"room_type\":\"monster\",\"model_id\":\"ENCOUNTER.X\"}]}";
        const string rest = "{\"map_point_type\":\"rest_site\",\"player_stats\":[{\"player_id\":1,\"current_hp\":40,\"max_hp\":75,\"current_gold\":99}],\"rooms\":[{\"room_type\":\"rest_site\"}]}";
        var run = CborValue.NewMap().Set(1, CborValue.Arr(CborValue.Str("CHARACTER.THE_FOOL"))).Set(2, 3).Set(6, 1);
        var header = CborValue.NewMap().Set(1, "SEEDB").Set(2, "v0.114.0").Set(5, run).Set(8, 1797000000).Set(10, CborValue.Bool(false)).Set(140, 1);
        var s = new FileTapeStorage(dir);
        using (var w = TapeWriter.Create(s, "b.cairn", header))
        {
            long c1 = w.NextRecord; w.Append(Cp(0, 1, History()));
            w.Append(Room(1, c1)); w.Append(Action(1));
            long c2 = w.NextRecord; w.Append(Cp(1, 1, History(neow)));
            w.Append(Room(2, c2)); w.Append(Action(2));
            long c3 = w.NextRecord; w.Append(Cp(1, 2, History(neow, unknown)));
            w.Append(Room(3, c3));
            // Floor 4, a boss: its room checkpoint's save is made before the move, so its history stops at floor 3.
            long c4 = w.NextRecord; w.Append(Cp(1, 3, History(neow, unknown, rest)));
            w.Append(CborValue.NewMap().Set(0, (ulong)Kind.Boundary).Set(2, Cairn.Tape.BoundaryType.CombatStart).Set(5, 4).Set(6, 1).Set(7, "CombatRoom").Set(8, "ENCOUNTER.BIG_BOSS"));
            w.Append(CborValue.NewMap().Set(0, (ulong)Kind.Boundary).Set(2, Cairn.Tape.BoundaryType.RoomEnter).Set(5, 4).Set(6, 1).Set(7, "CombatRoom").Set(41, (ulong)c4));
            // The boss's fight ends and a reward is claimed before the room's exit: its rewards are a point to seek to.
            w.Append(CborValue.NewMap().Set(0, (ulong)Kind.Boundary).Set(2, Cairn.Tape.BoundaryType.CombatEnd).Set(5, 4).Set(6, 1).Set(7, "CombatRoom"));
            w.Append(CborValue.NewMap().Set(0, (ulong)Kind.RewardClaim).Set(1, 1));
            w.Append(CborValue.NewMap().Set(0, (ulong)Kind.Boundary).Set(2, Cairn.Tape.BoundaryType.RoomExit).Set(5, 4).Set(6, 1));
            w.Close(CborValue.NewMap().Set(1, 1));
        }
        string path = Path.Combine(dir, "b.cairn");
        var t = PlaybackTape.Open(path);
        var strip = RoomStrip.Of(t);
        Check(strip.Count == 4 && strip.Select(g => g.Floor).SequenceEqual(new[] { 1, 2, 3, 4 }), "strip: floors 1-4: " + string.Join(",", strip.Select(g => g.Floor)));
        Check(strip[0].MapPointType == "ancient" && strip[0].ModelId == "EVENT.NEOW" && strip[0].Act == 0, "strip: Neow, act 0");
        Check(strip[1].MapPointType == "unknown" && strip[1].RoomType == "monster" && strip[1].Describe().StartsWith("Floor 2: unknown (monster)"), "strip: an unknown room that was a fight: " + strip[1].Describe());
        Check(strip[2].MapPointType == "rest_site" && strip[2].Act == 1, "strip: a rest site in act 1");
        Check(strip[3].RoomType == "boss" && strip[3].ModelId == "ENCOUNTER.BIG_BOSS" && strip[3].Act == 1, "strip: the last floor from the tape's records (a boss)");
        Check(strip.All(g => g.Seekable) && strip[3].Checkpoint == t.FindRoom(4).Record, "strip: every floor has its room checkpoint");
        Check(strip[3].FightStart != null && strip[3].FightEnd > strip[3].FightStart && strip[3].RewardsDecided && !strip[3].FightInRoom,
            $"strip: the boss's fight and its rewards (fight #{strip[3].FightStart}-#{strip[3].FightEnd}, rewards {strip[3].RewardsDecided})");
        Check(strip[1].FightStart == null && !strip[1].RewardsDecided && !strip[2].FightInRoom, "strip: no fight where the tape has none");
        Check(RoomStrip.IndexOf(strip, 3) == 2 && RoomStrip.IndexOf(strip, 99) == 3 && RoomStrip.IndexOf(strip, 0) == -1, "strip: index of a floor");

        var rows = TapeShelf.List(new ITapeSource[] { new FolderTapeSource(dir, "test", own: true), new FolderTapeSource(dir, "again", own: false) });
        var row = rows.Single(r => r.FileName == "b.cairn");
        Check(rows.Count(r => r.FileName == "b.cairn") == 1 && row.Source == "test", "shelf: the same tape in two sources is listed once, from the first");
        Check(row.Seed == "SEEDB" && row.Characters == "The Fool" && row.Ascension == 3 && row.Result == "defeat" && row.LastFloor == 4 && !row.Coop && !row.InProgress,
            $"shelf: row facts ({row.Line})");
        Check(row.When == DateTimeOffset.FromUnixTimeSeconds(1797000000).UtcDateTime, "shelf: the recording's start time");
        // A co-op joiner's tape: its own clock's start in the header, the host's (which names the .run) in the claims.
        var joiners = new TapeRow();
        TapeShelf.Fill(joiners, CborValue.NewMap().Set(5, CborValue.NewMap().Set(9, 101ul)), new TapeIndex { Claims = CborValue.NewMap().Set(1, 0ul).Set(ReplayedRun.ClaimsStartTime, 100ul) }, false);
        Check(joiners.StartTime == 100, "shelf: a joiner's tape by the start time its run ended with");
        File.WriteAllText(Path.Combine(dir, "junk.cairn"), "not a tape");
        var junk = TapeShelf.Describe(Path.Combine(dir, "junk.cairn"), "test", true);
        Check(junk.Error != null && junk.Line.Contains("unreadable"), "shelf: an unreadable file is a row with its error");
        Check(TapeShelf.CharacterName("CHARACTER.IRONCLAD") == "Ironclad" && TapeShelf.Result(2) == "abandoned", "shelf: names");
        Check(Math.Abs(SpeedScale.FromSlider(0) - 0.25) < 1e-9 && Math.Abs(SpeedScale.FromSlider(1) - 16) < 1e-9
            && Math.Abs(SpeedScale.FromSlider(SpeedScale.ToSlider(2)) - 2) < 1e-9, "speed slider: 0.25 to 16 a second, log scale");
    }

    /// <summary>Run History (0.22.0, docs/RUN-HISTORY.md): a tape-only run's history from its last checkpoint, each run
    /// once, a .run file attached by start time and seed, co-op seats as one run.</summary>
    static void RunHistory(string dir)
    {
        var t = PlaybackTape.Open(Path.Combine(dir, "b.cairn"));
        var strip = RoomStrip.Of(t);
        var facts = TapeHistory.Of(t, strip);
        var floors = RoomStrip.FromSaveJson(facts.SaveJson);
        Check(facts.End == TapeHistory.End.Defeat, "history: the end from the index's claims: " + facts.End);
        Check(floors.Count == 4 && floors[3].RoomType == "boss" && floors[3].ModelId == "ENCOUNTER.BIG_BOSS" && facts.FloorsAdded >= 1,
            $"history: the last floor added from the tape's records ({facts.FloorsAdded} added: {string.Join(",", floors.Select(g => g.RoomType))})");
        string done = TapeHistory.Complete(facts.SaveJson, strip, out int again);
        Check(again == 0 && RoomStrip.FromSaveJson(done).Count == 4, "history: completing a complete history adds nothing");
        // A run lost (or given up) on a floor added from the records ends at 0 HP there, its max HP as the floor before
        // left it, and the fight's encounter names the room, as the game writes them (0.31.3: a tape without a RunEnd
        // drew full HP and no death quote).
        static string LastStats(string json, string key) =>
            System.Text.Json.Nodes.JsonNode.Parse(json)!["map_point_history"]!.AsArray().Last()!.AsArray().Last()!["player_stats"]!.AsArray()[0]![key]!.ToJsonString();
        Check(LastStats(facts.SaveJson, "current_hp") == "0" && LastStats(facts.SaveJson, "max_hp") == "75", "history: a lost run ends at 0 HP: " + LastStats(facts.SaveJson, "current_hp"));
        string living = TapeHistory.Complete(t.Load(t.Index.Checkpoints.OrderByDescending(c => c.Record).First()).SaveJson, strip, out _);
        Check(LastStats(living, "current_hp") == "40", "history: a run not lost keeps the floor before's HP");
        var slimes = new RoomGlyph { Floor = 4, Act = 1, MapPointType = "monster", RoomType = "monster", Encounter = "ENCOUNTER.SLIMES" };
        string lost = TapeHistory.Complete(t.Load(t.Index.Checkpoints.OrderByDescending(c => c.Record).First()).SaveJson, new[] { slimes }, out _, died: true);
        var lostFloors = RoomStrip.FromSaveJson(lost);
        Check(lostFloors.Count == 4 && lostFloors[3].ModelId == "ENCOUNTER.SLIMES" && LastStats(lost, "current_hp") == "0",
            $"history: a monster room added from the records is named by its encounter ({lostFloors.LastOrDefault()?.ModelId})");
        Check(strip[3].Encounter == "ENCOUNTER.BIG_BOSS", "strip: a combat room's encounter from its CombatStart");

        TapeRow Row(string seed, long? start, ulong? seat, string file, long size = 100) =>
            new TapeRow { Path = Path.Combine(dir, file), Seed = seed, StartTime = start, LocalNetId = seat, Size = size, When = DateTimeOffset.FromUnixTimeSeconds(500).UtcDateTime };
        var rows = new[]
        {
            Row("A", 100, 1, "a1.cairn", 300), Row("A", 100, 2, "a2.cairn", 200), // one co-op run, two seats
            Row("B", 200, null, "b1.cairn"), Row("C", 200, null, "c1.cairn"),     // two runs started in the same second
            Row("D", null, null, "d1.cairn"),                                     // no game start time (key 9)
            new TapeRow { Path = Path.Combine(dir, "x.cairn"), Error = "unreadable" },
        };
        var names = new[] { "50.run", "200.run", "300.run" };
        int asked = 0;
        var runs = RunHistoryShelf.Runs(names, rows, n => { asked++; return n == "200.run" ? "B" : null; });
        var a = runs.Single(r => r.Seed == "A");
        Check(runs.Count == 4, "history: four runs (co-op seats as one, the unreadable left out): " + runs.Count);
        Check(a.Seats.Count == 2 && !a.HasRunFile && a.Name == "cairn:100_A" && a.SeatFor(2).FileName == "a2.cairn" && a.SeatFor(null).FileName == "a1.cairn",
            "history: a co-op run, its seat by net ID, the fullest first");
        var b = runs.Single(r => r.Seed == "B");
        var c = runs.Single(r => r.Seed == "C");
        Check(b.HasRunFile && b.Name == "200.run" && !c.HasRunFile && c.Name == "cairn:200_C", "history: the .run is the run whose seed it holds");
        Check(asked >= 1, "history: the .run's seed was asked for");
        var d = runs.Single(r => r.Seed == "D");
        Check(!d.HasRunFile && d.Name.StartsWith("cairn:500_D_", StringComparison.Ordinal) && d.StartTime == 500, "history: a tape without key 9 by its recording's start");
        var merged = RunHistoryShelf.Merge(names, runs);
        Check(merged.SequenceEqual(new[] { "50.run", "cairn:100_A", "200.run", "cairn:200_C", "300.run", d.Name }),
            "history: merged by start time, oldest first: " + string.Join(" ", merged));
        Check(RunHistoryShelf.IsTapeName(d.Name) && !RunHistoryShelf.IsTapeName("200.run"), "history: tape names are never .run names");
        Check(RunHistoryShelf.Find(runs, 200, "B") == b && RunHistoryShelf.Find(runs, 200, "Z") == null, "history: the shown run by start time and seed");

        // Co-op re-records: each seat re-recorded apart has its replay's start time; one entry all the same (0HMKWXD21573).
        TapeRow Coop(string seed, long start, ulong seat, string file, long size, string players = "1,2", string chars = "Silent + Silent")
        {
            var r = Row(seed, start, seat, file, size);
            r.Coop = true; r.Players = 2; r.PlayerSet = players; r.Characters = chars;
            return r;
        }
        var coop = RunHistoryShelf.Runs(new[] { "400.run" }, new[]
        {
            Coop("E", 410, 1, "e1-old.cairn", 300), Coop("E", 420, 2, "e2.cairn", 200), Coop("E", 430, 1, "e1-new.cairn", 310),
            Coop("E", 440, 1, "e-others.cairn", 300, players: "1,3"),            // other players: another run
            Coop("E", 400, 2, "e2-real.cairn", 250),                             // the seat recorded in the real run: its .run
            Row("F", 450, null, "f1.cairn"), Row("F", 460, null, "f2.cairn"),    // one player, one seed, twice: two runs
        }, _ => "E");
        var e = coop.Single(r => r.Seats.Any(s => s.FileName == "e2.cairn"));
        Check(coop.Count == 4 && e.Seats.Count == 4 && e.HasRunFile && e.Name == "400.run",
            $"history: a co-op run's re-recorded seats are one entry, named by its .run ({coop.Count} runs, {e.Seats.Count} seats, {e.Name})");
        Check(e.SeatFor(1).FileName == "e1-new.cairn" && e.SeatFor(2).FileName == "e2-real.cairn",
            $"history: a seat with several tapes picks its fullest ({e.SeatFor(1).FileName}, {e.SeatFor(2).FileName})");
        Check(coop.Count(r => r.Seed == "F") == 2, "history: single-player runs of one seed are never joined");

        // Stand-in seats (format spec 5.14) and mixed old+new seats on one .run page: IDs out of seat order.
        ulong p1 = 1, p2 = 76561198000000200UL, p3 = 76561198000000100UL; // stand-ins: p1->1, p3->2, p2->3
        var pageIds = new[] { p1, p2, p3 };
        var sNew1 = Coop("G", 500, 1, "g1.cairn", 100, players: "1,2,3"); sNew1.IdFree = true;
        var sNew2 = Coop("G", 500, 3, "g2.cairn", 100, players: "1,2,3"); sNew2.IdFree = true;
        var sOld3 = Coop("G", 500, p3, "g3-old.cairn", 100, players: $"{p1},{p2},{p3}"); sOld3.IdFree = false;
        var mixed = new HistoryRun { Name = "500.run", HasRunFile = true, Seed = "G", StartTime = 500, Seats = new List<TapeRow> { sNew1, sNew2, sOld3 } };
        Check(mixed.SeatForPage(p1, pageIds) == sNew1 && mixed.SeatForPage(p2, pageIds) == sNew2 && mixed.SeatForPage(p3, pageIds) == sOld3,
            "history: SeatForPage matches stand-in seats and pre-1.23.0 seats on the same .run");
        Check(mixed.IsSeatFor(sNew2, p2, pageIds) && mixed.IsSeatFor(sOld3, p3, pageIds) && !mixed.IsSeatFor(sNew1, p2, pageIds),
            "history: IsSeatFor distinguishes stand-in and real-ID seats");
        Check(mixed.PageIdOf(sNew2.LocalNetId, pageIds, sNew2) == p2 && mixed.PageIdOf(sOld3.LocalNetId, pageIds, sOld3) == p3,
            "history: PageIdOf maps stand-in seat back to page ID and leaves old seat ID alone");

        // Take over (docs/TAKE-OVER.md section 7): a branch is its own entry, by when it was taken over, never the .run's.
        var taken = Row("B", 200, null, "b1_take1.cairn");
        taken.BranchedAt = 250;
        taken.BranchOf = "b1.cairn";
        var withBranch = RunHistoryShelf.Runs(names, rows.Append(taken), n => n == "200.run" ? "B" : null);
        var br = withBranch.Single(r => r.Branch);
        var bRun = withBranch.Single(r => r.Seed == "B" && !r.Branch);
        Check(withBranch.Count == 5 && br.Name == "cairn:250_B_b1_take1" && !br.HasRunFile && br.Seats.Single() == taken
            && bRun.HasRunFile && bRun.Seats.Count == 1, "history: a branched tape is a run of its own, its source keeps its .run");
        var mergedBranch = RunHistoryShelf.Merge(names, withBranch);
        Check(mergedBranch.IndexOf(br.Name) == mergedBranch.IndexOf("cairn:200_C") + 1, "history: a branch listed by when it was taken over: " + string.Join(" ", mergedBranch));
        Check(RunHistoryShelf.Find(withBranch, 200, "B") == bRun && RunHistoryShelf.Named(withBranch, br.Name) == br, "history: a page by start time and seed is never the branch's; by its name it is");

        // 0.23.0 (format spec 5.9): a RunEnd of Cairn Recorder 1.12.0 holds the run's final save (key 4), preferred
        // over the last checkpoint, as it is (nothing added), with its dread streak and platform.
        const string checkpointSave = "{\"map_point_history\":[[{\"map_point_type\":\"ancient\",\"rooms\":[{\"room_type\":\"event\"}]}]],\"run_time\":10}";
        const string finalSave = "{\"map_point_history\":[[{\"map_point_type\":\"ancient\",\"rooms\":[{\"room_type\":\"event\"}]},{\"map_point_type\":\"monster\",\"rooms\":[{\"room_type\":\"monster\"}]}]],\"run_time\":99}";
        CborValue RunEnd(long result, string save) => CborValue.NewMap().Set(0, (ulong)Kind.RunEnd).Set(1, CborValue.Int(result)).Set(3, 0)
            .Set(4, CborValue.Bin(System.Text.Encoding.UTF8.GetBytes(save))).Set(8, 13).Set(9, CborValue.Int(-1)).Set(10, 1);
        CborValue Bnd(long type, long floor, string room, long? cp = null)
        {
            var m = CborValue.NewMap().Set(0, (ulong)Kind.Boundary).Set(2, CborValue.Int(type)).Set(5, CborValue.Int(floor)).Set(6, 0).Set(7, room);
            return cp is long c ? m.Set(41, (ulong)c) : m;
        }
        var eHeader = CborValue.NewMap().Set(1, "SEEDE").Set(2, "v0.115.0").Set(8, 1797000000).Set(10, CborValue.Bool(false)).Set(140, 1);
        var store = new FileTapeStorage(dir);
        using (var w = TapeWriter.Create(store, "e.cairn", eHeader))
        {
            long c1 = w.NextRecord; w.Append(Cp(0, 0, checkpointSave));
            w.Append(Bnd(1, 1, "EventRoom", c1));
            w.Append(Bnd(1, 2, "CombatRoom"));
            w.Append(Bnd(7, 2, ""));
            w.Append(RunEnd(1, finalSave));
            w.Close(CborValue.NewMap().Set(1, 1));
        }
        var et = PlaybackTape.Open(Path.Combine(dir, "e.cairn"));
        var ef = TapeHistory.Of(et, RoomStrip.Of(et));
        Check(ef.FromRunEnd && ef.SaveJson == finalSave && ef.FloorsAdded == 0 && ef.Checkpoint == 4,
            $"history: the RunEnd's save as it is (from #{ef.Checkpoint}, RunEnd {ef.FromRunEnd}, {ef.FloorsAdded} added)");
        Check(ef.End == TapeHistory.End.Defeat && ef.DreadStreak == -1 && ef.Platform == 1, $"history: the RunEnd's end, dread streak and platform ({ef.End}, {ef.DreadStreak}, {ef.Platform})");
        // 0.24.0: a RunEnd of 1.13.0 holds the game's RunHistory (key 11), the page itself. In progress here (a crash after
        // the RunEnd, before the close): its result from the record's key 1.
        const string entry = "{\"schema_version\":12,\"win\":true}";
        using (var w = TapeWriter.Create(store, "f.cairn", eHeader))
        {
            long c1 = w.NextRecord; w.Append(Cp(0, 0, checkpointSave));
            w.Append(Bnd(1, 1, "EventRoom", c1));
            w.Append(CborValue.NewMap().Set(0, (ulong)Kind.RunEnd).Set(1, 0).Set(11, CborValue.Bin(System.Text.Encoding.UTF8.GetBytes(entry))));
        }
        var ff = TapeHistory.Of(PlaybackTape.Open(Path.Combine(dir, "f.cairn")), Array.Empty<RoomGlyph>());
        Check(ff.FromRunEnd && ff.HistoryJson == entry && ff.SaveJson == null && ff.FloorsAdded == 0, "history: a RunEnd's RunHistory is the page, as it is");
        Check(ff.End == TapeHistory.End.Victory, "history: a RunEnd without the close's claims gives its own result: " + ff.End);
        Check(ef.HistoryJson == null, "history: a 1.12.0 RunEnd has no RunHistory");
        // A tape without one (b.cairn, older Recorders) keeps the last checkpoint.
        Check(!facts.FromRunEnd && facts.DreadStreak == null && facts.Platform == null, "history: no RunEnd, the last checkpoint");
    }
}
