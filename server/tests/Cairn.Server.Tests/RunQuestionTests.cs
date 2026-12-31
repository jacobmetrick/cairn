using Cairn.Runs;

namespace Cairn.Server.Tests;

/// <summary>Searching in memory, as Cairn History does it in the game.</summary>
public sealed class RunQuestionTests
{
    /// <summary>What isn't in a run file alone, or is told otherwise there than in a tape.</summary>
    private static readonly string[] OnlyOnTheServer = ["result:", "time:", "score:", "floor:", "tape:", "mine:"];

    private static readonly Dictionary<string, RunRecord> Runs = SearchCases.Runs.ToDictionary(r => r.Seed, r => Of(r.RunFile(), r.Seed == "COOP" ? 1 : 0));

    private static RunRecord Of(byte[] file, int seat)
    {
        using var document = System.Text.Json.JsonDocument.Parse(file);
        return new RunRecord(RunSummary.Read(document.RootElement)!, RunEntry.Read(document.RootElement, _ => seat));
    }

    public static TheoryData<string, string, string> Same()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var (query, fits, others) in SearchCases.Asked.Where(a => !OnlyOnTheServer.Any(o => a.Query.StartsWith(o, StringComparison.Ordinal)))) data.Add(query, Known(fits), Known(others));
        return data;
        static string Known(string seeds) => string.Join(' ', seeds.Split(' ').Where(s => SearchCases.Runs.Any(r => r.Seed == s)));
    }

    private static string Find(string query)
    {
        var question = new RunQuestion(RunWords.Read(query, TimeSpan.Zero));
        return string.Join(' ', Runs.Where(r => question.Fits(r.Value, r.Key == "LOST" ? new RunExtras(Starred: true, Note: "So close!\nNext time 100%") : null)).Select(r => r.Key));
    }

    [Theory, MemberData(nameof(Same))]
    public void Finds_the_same_as_the_server(string query, string fits, string others)
    {
        Assert.Equal(fits, Find(query));
        Assert.Equal(others, Find("-" + query));
    }

    [Fact]
    public void All_words_must_fit_and_what_is_beside_the_file_counts()
    {
        Assert.Equal("COOP", Find("char:silent asc:15 -endedby:big_boss"));
        Assert.Equal("LOST", Find("result:loss"));
        var question = new RunQuestion(RunWords.Read("tape:yes computer:DESK*", TimeSpan.Zero));
        Assert.True(question.Fits(Runs["WON"], new RunExtras(HasTape: true, Computers: ["Laptop", "desktop"])));
        Assert.False(question.Fits(Runs["WON"], new RunExtras(HasTape: true, Computers: ["Laptop"])));
        Assert.Empty(Find("score:1-") + Find("-score:1-")); // no run file has one
    }

    [Fact]
    public void Of_a_co_op_run_without_a_known_seat_only_the_whole_is_known()
    {
        var made = MadeUp.Coop(1, MadeUp.Noon) with { Story = true, Seed = "OPEN" };
        using var document = System.Text.Json.JsonDocument.Parse(made.RunFile());
        var run = new RunRecord(RunSummary.Read(document.RootElement)!, RunEntry.Read(document.RootElement, _ => null));
        bool Fits(string query) => new RunQuestion(RunWords.Read(query, TimeSpan.Zero)).Fits(run);
        Assert.False(Fits("card:strike") || Fits("-card:strike") || Fits("char:silent") || Fits("-char:silent"));
        Assert.True(Fits("anychar:silent") && Fits("met:ambush") && Fits("players:2"));
    }

    [Fact]
    public void Says_where_on_the_way_it_was()
    {
        string Floors(string query) => string.Join(' ', new RunQuestion(RunWords.Read(query, TimeSpan.Zero)).Floors(Runs["LOST"]).Select(f => f.Floor + ":" + f.What));
        Assert.Equal("", Floors("char:silent"));
        Assert.Contains("ENCOUNTER.AXEBOTS", Floors("met:axebots"));
        Assert.Contains("CARD.LEFT_ONE", Floors("skipped:left_one"));
        Assert.EndsWith(":ENCOUNTER.BIG_BOSS", Floors("endedby:big_boss"));
        Assert.Equal("", Floors("-met:axebots"));
    }
}
