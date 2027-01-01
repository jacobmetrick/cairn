using Cairn.Mods;
using System.Text;
using Cairn.Runs;
using Cairn.Server.Tests;

namespace CairnHistory.Tests;

public class RunsTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(MadeUp.Noon);

    private static LocalRun Run(string file = "1.run", int daysAgo = 0, string character = "CHARACTER.IRONCLAD", RunOutcome outcome = RunOutcome.Victory, string mode = "standard", bool custom = false, int ascension = 0, int players = 1, int? cards = 10, string[]? modifiers = null, int seconds = 0, string version = "") =>
        Of(file, new RunSummary
        {
            Seed = "S", StartTime = MadeUp.Noon - daysAgo * 86400L, Characters = Enumerable.Repeat(character, players).ToArray(), Outcome = outcome, Mode = mode, Custom = custom, Ascension = ascension, RunTimeSeconds = seconds, GameVersion = version,
        }, character, cards, modifiers ?? []);

    private static LocalRun Of(string file, RunSummary summary, string character, int? cards, string[] modifiers) => new(file, summary, character, null, cards, 1, 0, modifiers) { Record = new RunRecord(summary, null) };

    private static LocalRun Story(string seed, string offered = "CARD.LEFT_ONE", string fight = "ENCOUNTER.AMBUSH") => LocalRun.Of(seed + ".run", new MadeUp { Story = true, Seed = seed, Offered = offered, Fight = fight }.RunFile(), [])!;

    [Fact]
    public void A_run_file_gives_the_players_own_seat()
    {
        var made = new MadeUp { Story = true, Characters = ["CHARACTER.IRONCLAD", "CHARACTER.SILENT"], Players = [1, 2], Accounts = [70, 50] };
        var second = LocalRun.Of("a.run", made.RunFile(), [1, 50])!;
        Assert.Equal(("CHARACTER.SILENT", 2), (second.Character, second.Players));
        Assert.True(second.Cards > 0 && second.Relics > 0);
        // Someone else's file: whose cards they are isn't known, so none are shown.
        var others = LocalRun.Of("a.run", made.RunFile(), [1])!;
        Assert.Equal(("CHARACTER.IRONCLAD", null, null), (others.Character, others.Cards, others.Relics));
    }

    [Theory]
    [InlineData("standard", false, 7, null, RunOutcome.Defeat, "7"), InlineData("standard", false, 0, null, RunOutcome.Victory, ""), InlineData("blitz", true, 3, null, RunOutcome.Defeat, "3")]
    [InlineData("dread", false, 10, 4, RunOutcome.Victory, "5"), InlineData("dread", false, 10, 4, RunOutcome.Defeat, "4"), InlineData("dread", false, 10, 0, RunOutcome.Abandoned, ""), InlineData("dread", false, 10, null, RunOutcome.Victory, ""), InlineData("dread", true, 10, 4, RunOutcome.Victory, "")]
    public void The_number_on_a_face(string mode, bool custom, int ascension, int? streak, RunOutcome outcome, string number) =>
        Assert.Equal(number, (Run(mode: mode, custom: custom, ascension: ascension, outcome: outcome) with { DreadStreak = streak }).FaceNumber);

    [Fact]
    public void A_modifier_with_a_characters_cards_says_whose()
    {
        const string Run = """{"seed":"S","start_time":1765454400,"players":[{"character":"CHARACTER.SILENT"}],"modifiers":[{"id":"MODIFIER.CHARACTER_CARDS","props":{"model_ids":[{"name":"CharacterModel","value":"CHARACTER.REGENT"}]}},{"id":"MODIFIER.SEALED_DECK","props":{"ints":[{"name":"CustomValue","value":10}]}},{"id":"MODIFIER.FLIGHT"},{"id":7},null]}""";
        Assert.Equal(["MODIFIER.CHARACTER_CARDS|CHARACTER.REGENT", "MODIFIER.SEALED_DECK", "MODIFIER.FLIGHT"], LocalRun.Of("a.run", Encoding.UTF8.GetBytes(Run), [])!.Modifiers);
    }

    [Theory, InlineData(""), InlineData("null"), InlineData("[]"), InlineData("{}"), InlineData("{\"seed\":\"\\ud800\",\"start_time\":1765454400,\"players\":[{}]}")]
    public void Junk_is_no_run(string text) => Assert.Null(LocalRun.Of("a.run", Encoding.UTF8.GetBytes(text), []));

    [Fact]
    public void Each_file_is_read_once_and_one_that_failed_again()
    {
        var files = new Dictionary<string, byte[]?> { ["1.run"] = new MadeUp { Seed = "A", Start = MadeUp.Noon }.RunFile(), ["2.run"] = new MadeUp { Seed = "B", Start = MadeUp.Noon + 60 }.RunFile(), ["3.run"] = null, ["4.run"] = [1, 2, 3] };
        var asked = new System.Collections.Concurrent.ConcurrentBag<string>();
        var runs = new LocalRuns(name => { asked.Add(name); return files[name]; }, []);
        Assert.Equal(["B", "A"], runs.Update([.. files.Keys], (_, _) => { }).Select(r => r.Summary.Seed)); // the newest first
        Assert.Equal((4, 2), (asked.Count, runs.Unreadable));

        asked.Clear();
        files["3.run"] = new MadeUp { Seed = "C", Start = MadeUp.Noon + 120 }.RunFile();
        files.Remove("1.run");
        Assert.Equal(["C", "B"], runs.Update([.. files.Keys], (_, _) => { }).Select(r => r.Summary.Seed));
        Assert.Equal(["3.run"], asked);
        Assert.Equal(1, runs.Unreadable);
    }

    [Fact]
    public void Any_value_of_a_kind_and_every_kind()
    {
        var filter = new RunFilter();
        var silent = Run(character: "CHARACTER.SILENT");
        Assert.True(filter.Fits(silent, Now));
        filter.Toggle(FilterKind.Character, "CHARACTER.IRONCLAD");
        Assert.False(filter.Fits(silent, Now));
        filter.Toggle(FilterKind.Character, "CHARACTER.SILENT");
        Assert.True(filter.Fits(silent, Now));
        filter.Toggle(FilterKind.Result, "defeat");
        Assert.False(filter.Fits(silent, Now));
        filter.Toggle(FilterKind.Result, "defeat");
        Assert.True(filter.Fits(silent, Now));
        Assert.Equal(2, filter.Chosen.Count);
    }

    [Fact]
    public void Custom_games_are_a_mode_of_their_own()
    {
        var filter = new RunFilter();
        filter.Toggle(FilterKind.Mode, "blitz");
        Assert.True(filter.Fits(Run(mode: "blitz"), Now));
        Assert.False(filter.Fits(Run(mode: "blitz", custom: true), Now));
        filter.Toggle(FilterKind.Mode, RunFilter.CustomMode);
        Assert.True(filter.Fits(Run(mode: "blitz", custom: true), Now));
    }

    [Fact]
    public void Only_one_span_of_days()
    {
        var filter = new RunFilter();
        filter.Toggle(FilterKind.Date, "7");
        Assert.True(filter.Fits(Run(daysAgo: 6), Now));
        Assert.False(filter.Fits(Run(daysAgo: 8), Now));
        filter.Toggle(FilterKind.Date, "30");
        Assert.Equal([(FilterKind.Date, "30")], filter.Chosen);
        Assert.True(filter.Fits(Run(daysAgo: 8), Now));
    }

    [Fact]
    public void Only_values_that_the_runs_have_and_that_tell_them_apart()
    {
        LocalRun[] runs = [Run(ascension: 10), Run(ascension: 2, outcome: RunOutcome.Abandoned), Run(ascension: 2, custom: true)];
        Assert.Equal(["2", "10"], RunFilter.Values(FilterKind.Ascension, runs));
        Assert.Equal(["victory", "abandoned"], RunFilter.Values(FilterKind.Result, runs));
        Assert.Equal(["standard", "custom"], RunFilter.Values(FilterKind.Mode, runs));
        Assert.Empty(RunFilter.Values(FilterKind.Character, runs));
        Assert.Empty(RunFilter.Values(FilterKind.Date, []));
    }

    [Fact]
    public void Characters_are_in_the_games_order_and_those_of_mods_after_them()
    {
        var runs = new[] { "CHARACTER.MOD-HERO", "CHARACTER.FOOL", "CHARACTER.DEFECT", "CHARACTER.A-HERO", "CHARACTER.NECROBINDER", "CHARACTER.IRONCLAD", "CHARACTER.REGENT", "CHARACTER.SILENT" }.Select(c => Run(character: c)).ToArray();
        Assert.Equal(["CHARACTER.IRONCLAD", "CHARACTER.SILENT", "CHARACTER.REGENT", "CHARACTER.NECROBINDER", "CHARACTER.DEFECT", "CHARACTER.FOOL", "CHARACTER.A-HERO", "CHARACTER.MOD-HERO"], RunFilter.Values(FilterKind.Character, runs));
    }

    [Fact]
    public void A_run_fits_by_any_of_its_modifiers()
    {
        LocalRun plain = Run(), both = Run(modifiers: ["MODIFIER.B", "MODIFIER.A"]), other = Run(modifiers: ["MODIFIER.B"]);
        Assert.Equal(["MODIFIER.A", "MODIFIER.B"], RunFilter.Values(FilterKind.Modifier, [plain, both, other]));
        Assert.Equal(["MODIFIER.B"], RunFilter.Values(FilterKind.Modifier, [other])); // one is enough to tell runs apart
        Assert.Empty(RunFilter.Values(FilterKind.Modifier, [plain]));
        var filter = new RunFilter();
        filter.Toggle(FilterKind.Modifier, "MODIFIER.A");
        Assert.Equal([false, true, false], new[] { plain, both, other }.Select(r => filter.Fits(r, Now)));
        filter.Toggle(FilterKind.Modifier, "MODIFIER.B");
        Assert.Equal([false, true, true], new[] { plain, both, other }.Select(r => filter.Fits(r, Now)));
    }

    [Fact]
    public void Length_and_game_version()
    {
        LocalRun[] runs = [Run(seconds: 19 * 60 + 59, version: "v0.111.0"), Run(seconds: 20 * 60, version: "v0.111.1"), Run(seconds: 5 * 3600, version: "v0.99.2"), Run(seconds: 5 * 3600)];
        Assert.Equal(["0-20", "20-40", "90-"], RunFilter.Values(FilterKind.Length, runs));
        Assert.Equal(["v0.111", "v0.99"], RunFilter.Values(FilterKind.Version, runs));
        var filter = new RunFilter();
        filter.Toggle(FilterKind.Version, "v0.111");
        filter.Toggle(FilterKind.Length, "20-40");
        Assert.Equal([false, true, false, false], runs.Select(r => filter.Fits(r, Now)));
    }

    [Fact]
    public void Picks_all_or_any_with_or_without()
    {
        LocalRun[] runs = [Story("A"), Story("B", offered: "CARD.OTHER"), Story("C", fight: "ENCOUNTER.AXEBOTS")];
        RunPick left = new(PickKind.Card, "CARD.LEFT_ONE", PickHow.Skipped), axes = new(PickKind.Fight, "ENCOUNTER.AXEBOTS", PickHow.Met);
        var filter = new RunFilter();
        string Found() => string.Concat(runs.Where(filter.Ask(Now, _ => RunExtras.None)).Select(r => r.Summary.Seed));
        filter.Toggle(left);
        Assert.Equal("AC", Found());
        filter.Toggle(axes);
        Assert.Equal("C", Found());
        filter.AnyPick = true;
        Assert.Equal("AC", Found());
        filter.Toggle(left);
        filter.Toggle(axes);
        filter.Toggle(left with { Without = true });
        Assert.Equal("B", Found());
        Assert.Equal(1, filter.Count);
        filter.Clear();
        Assert.Equal(("ABC", 0, false), (Found(), filter.Count, filter.AnyPick));
    }

    [Fact]
    public void A_badge_is_asked_for_by_its_level_or_better()
    {
        LocalRun Won(string seed, string badge) => LocalRun.Of(seed + ".run", new MadeUp { Story = true, Seed = seed, Badge = badge }.RunFile(), [])!;
        LocalRun[] runs = [Won("A", "bronze"), Won("B", "silver"), Won("C", "gold")];
        string Found(params RunPick[] picks) => string.Concat(runs.Where(r => new RunQuestion(picks.Select(p => p.Asked)).Fits(r.Record)).Select(r => r.Summary.Seed));
        RunPick Speedy(int least, bool without = false) => new(PickKind.Badge, "SPEEDY", PickHow.AtEnd, least, without);
        Assert.Equal(("ABC", "BC", "C", "A"), (Found(Speedy(0)), Found(Speedy(1)), Found(Speedy(2)), Found(Speedy(0), Speedy(1, without: true))));
        Assert.Equal((3, 2, 1), (RunPick.Count(runs, PickKind.Badge, PickHow.AtEnd)["SPEEDY"], RunPick.Count(runs, PickKind.Badge, PickHow.AtEnd, 1)["SPEEDY"], RunPick.Count(runs, PickKind.Badge, PickHow.AtEnd, 2)["SPEEDY"]));
    }

    [Fact]
    public void Counts_runs_and_not_copies()
    {
        LocalRun[] runs = [Story("A"), Story("B", offered: "CARD.OTHER"), Story("C", fight: "ENCOUNTER.AXEBOTS")];
        Assert.Equal(3, RunPick.Count(runs, PickKind.Card, PickHow.AtEnd)["CARD.STRIKE"]);
        Assert.Equal((2, 1), (RunPick.Count(runs, PickKind.Card, PickHow.Skipped)["CARD.LEFT_ONE"], RunPick.Count(runs, PickKind.Card, PickHow.Skipped)["CARD.OTHER"]));
        Assert.Equal(1, RunPick.Count(runs, PickKind.Fight, PickHow.Met)["ENCOUNTER.AXEBOTS"]);
        // What is counted is what the pick finds.
        foreach (var kind in Enum.GetValues<PickKind>())
            foreach (var how in RunPick.HowsOf(kind))
                foreach (int least in new[] { 0, 1, 2 })
                    foreach (var (what, count) in RunPick.Count(runs, kind, how, least))
                        Assert.Equal(count, runs.Count(r => new RunQuestion([new RunPick(kind, what, how, least).Asked]).Fits(r.Record)));
    }

    [Fact]
    public void Words_change_nothing_until_they_are_understood()
    {
        LocalRun[] runs = [Run(ascension: 10), Run(ascension: 2)];
        var filter = new RunFilter();
        filter.Type("asc:5-", TimeSpan.Zero);
        Assert.Equal((1, 1), (filter.Count, runs.Count(r => filter.Fits(r, Now))));
        filter.Type("asc:hi", TimeSpan.Zero);
        Assert.Equal((0, 2, WordsFault.Number), (filter.Count, runs.Count(r => filter.Fits(r, Now)), filter.WordsFault!.Fault));
    }

    [Theory]
    [InlineData("score:100-")]
    [InlineData("asc:5- -score:100")]
    public void A_score_is_said_to_be_unknown_as_no_run_file_has_one(string words)
    {
        LocalRun[] runs = [Run(ascension: 10), Run(ascension: 2)];
        var filter = new RunFilter();
        filter.Type(words, TimeSpan.Zero);
        Assert.Equal((0, 2, WordsFault.NoScore), (filter.Count, runs.Count(r => filter.Fits(r, Now)), filter.WordsFault!.Fault));
        filter.Type("asc:5-", TimeSpan.Zero);
        Assert.Equal((1, null), (filter.Count, filter.WordsFault));
    }

    [Fact]
    public void Stars_and_notes_are_kept_and_found()
    {
        string? file = null;
        var marks = new Marks(() => file, text => { file = text; return true; });
        LocalRun one = Run("1.run"), two = Run("2.run", daysAgo: 1);
        Assert.True(marks.Of(one).IsEmpty);
        Assert.True(marks.Set(Marks.KeyOf(one), new RunMark(true, "So \"close\"\n很近")));
        var again = new Marks(() => file, _ => false);
        Assert.Equal(new RunMark(true, "So \"close\"\n很近"), again.Of(one));
        Assert.False(again.Set(Marks.KeyOf(two), new RunMark(true, ""))); // could not be written
        Assert.True(again.Of(two).IsEmpty);

        var filter = new RunFilter();
        filter.Toggle(FilterKind.Marked, RunFilter.Note);
        RunExtras Beside(LocalRun run) => marks.Of(run) is var mark ? new RunExtras(mark.Star, mark.Note) : RunExtras.None;
        Assert.Equal([true, false], new[] { one, two }.Select(filter.Ask(Now, Beside)));
        filter.Clear();
        filter.Type("-star:yes", TimeSpan.Zero);
        Assert.Equal([false, true], new[] { one, two }.Select(filter.Ask(Now, Beside)));

        Assert.Equal(1, marks.Count);
        marks.Set(Marks.KeyOf(one), RunMark.None);
        Assert.Equal(0, marks.Count);
    }

    [Fact]
    public void A_broken_file_of_notes_is_never_written_over()
    {
        var marks = new Marks(() => "{ \"1|S\": { \"star\": tr", _ => throw new InvalidOperationException("written"));
        Assert.True(marks.Broken);
        Assert.False(marks.Set("1|S", new RunMark(true, "")));
    }

    [Fact]
    public void What_Cairn_Sync_says_of_the_servers_runs()
    {
        var runs = SyncedRun.Read("""[{"run":"r1","start":5,"seed":"S","copy":true,"starred":true,"note":"n","agreed_starred":false,"agreed_note":"","on_server":true,"new":1,"tapes":[{"name":"a.cairn","here":false,"computer":"PC","seat":2,"shareable":true},{"computer":"LAPTOP"},{"computer":"PC"}]},{"run":"r2","seed":""},{"seed":"S"},7]""");
        var run = Assert.Single(runs);
        Assert.Equal(("5|S", true, new RunMark(true, "n"), new SyncedTape("a.cairn", false, "PC", 2, true)), (run.Key, run.Copy, run.There, run.Tapes[0]));
        Assert.Equal(["PC", "LAPTOP"], run.Computers);

        // Taken over only when nothing here is newer.
        Assert.Single(SyncedRun.ToTake(runs, _ => RunMark.None));
        Assert.Empty(SyncedRun.ToTake(runs, _ => run.There));
        Assert.Empty(SyncedRun.ToTake(runs, _ => new RunMark(false, "written here")));
        Assert.Empty(SyncedRun.ToTake([run with { OnServer = false }], _ => RunMark.None));
        var agreed = run with { Agreed = new RunMark(false, "old") };
        Assert.Single(SyncedRun.ToTake([agreed], _ => new RunMark(false, "old")));

        LocalRun[] both = [Run(), Run("2.run")];
        var filter = new RunFilter();
        filter.Toggle(FilterKind.Computer, "PC");
        Assert.Equal([true, false], both.Select(filter.Ask(Now, r => new RunExtras(Computers: r.File == "2.run" ? ["LAPTOP"] : ["LAPTOP", "PC"]))));
    }

    [Fact]
    public void What_Playback_says_of_tapes()
    {
        var runs = TapedRun.Read("""[{"run":"1765400000.run","start":1765400000,"seed":"S","run_file":true,"branch":null,"in_progress":false,"new":{},"tapes":[{"tape":"a/b.cairn","player":"2","size":44000,"own":true},{"player":"1"}]},{"run":"cairn:1_S","seed":"S","branch":1765400099,"in_progress":true,"tapes":[]},{"seed":"no name"},7]""");
        Assert.Equal(2, runs.Count);
        Assert.Equal((true, null, false, new TapeOf("a/b.cairn", 2, 44000, true)), (runs[0].HasRunFile, runs[0].Branch, runs[0].InProgress, Assert.Single(runs[0].Tapes)));
        Assert.Equal((false, 1765400099L, true), (runs[1].HasRunFile, runs[1].Branch, runs[1].InProgress));

        Assert.Equal(new SeatTape("t", 3, null), SeatTape.Read("""{"tape":"t","watch":3,"why":null}"""));
        Assert.Equal(new SeatTape("t", 0, "Too old."), SeatTape.Read("""{"tape":"t","watch":null,"why":"Too old."}"""));
        Assert.Null(SeatTape.Read(null));

        var floors = TapeFloor.Read("""[{"floor":7,"points":[{"point":"Room","name":"Fight"},{"point":"Rewards","name":"End"}],"turns":5,"turns_from":"Room"},{"floor":8,"points":[]}]""");
        Assert.Equal([("Room", "Fight"), ("Rewards", "End")], floors[7].Points);
        Assert.Equal((5, "Room"), (floors[7].Turns, floors[7].TurnsFrom));
        Assert.Equal((0, "Room"), (floors[8].Turns, floors[8].TurnsFrom));
    }

    [Theory]
    [InlineData("SEED1_CHARACTER_IRONCLAD_1_1765400000.cairn", true), InlineData("SEED1_CHARACTER_IRONCLAD_1_1765400000_2.cairn", true), InlineData("SEED1_CHARACTER_IRONCLAD_1_1765400001.cairn", false), InlineData("SEED12_CHARACTER_IRONCLAD_1_1765400000.cairn", false)]
    public void The_Recorders_names_tell_whose_tape_it_is(string file, bool its) => Assert.Equal(its, TapeNames.IsOf(file, "SEED1", 1765400000));

    [Fact]
    public void Unfinished_runs_are_neither_lost_nor_won()
    {
        LocalRun open = Run(outcome: RunOutcome.Defeat) with { Unfinished = true }, lost = Run(outcome: RunOutcome.Defeat);
        Assert.Equal(["defeat", RunFilter.Unfinished], RunFilter.Values(FilterKind.Result, [open, lost]));
        var filter = new RunFilter();
        filter.Toggle(FilterKind.Result, "defeat");
        Assert.Equal([false, true], new[] { open, lost }.Select(r => filter.Fits(r, Now)));
        filter.Clear();
        filter.Toggle(FilterKind.Tape, RunFilter.With);
        Assert.Equal([true, false], new[] { open, lost }.Select(filter.Ask(Now, r => new RunExtras(HasTape: r.Unfinished))));
    }

    [Fact]
    public void Sorted_with_unknown_ones_last_either_way()
    {
        LocalRun[] runs = [Run("a", 3, cards: 30), Run("b", 2, cards: null), Run("c", 1, cards: 20), Run("d", 0, cards: 30)];
        string Order(RunSort sort, bool up) => string.Concat(RunFilter.Sorted(runs, sort, up).Select(r => r.File));
        Assert.Equal("dacb", Order(RunSort.Cards, false));
        Assert.Equal("cdab", Order(RunSort.Cards, true));
        Assert.Equal("dcba", Order(RunSort.Date, false));
        Assert.Equal("abcd", Order(RunSort.Date, true));
    }

    [Fact]
    public void Columns_fill_any_width_and_the_least_important_go_first()
    {
        int before = 0;
        for (float width = 100; width < 2000; width += 7)
        {
            var columns = ListColumns.For(width);
            Assert.True(columns.Count >= before);
            before = columns.Count;
            if (columns.Count > 1) Assert.Equal(width, columns[^1].X + columns[^1].Width, 1f);
            Assert.All(columns.Zip(columns.Skip(1)), pair => Assert.Equal(pair.First.X + pair.First.Width, pair.Second.X, 1f));
        }
        Assert.Equal(Enum.GetValues<ColumnKey>().Length, before);
        Assert.Contains(ListColumns.For(400), c => c.Key == ColumnKey.Result);
    }
}
