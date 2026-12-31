using CairnSync;
using Xunit;

namespace CairnSync.Tests;

public class HistoryListTests
{
    private static HistoryCopy Copy(string run, long start, string seed = "SEED") => new(run, start, seed);

    [Fact]
    public void Runs_of_other_computers_stand_where_they_were_played()
    {
        var (names, added) = HistoryList.Merge(["100.run", "300.run", "cairn:400_X_file"], [Copy("c", 500), Copy("a", 50), Copy("b", 200)]);
        Assert.Equal(["cairnsync:50_a", "100.run", "cairnsync:200_b", "300.run", "cairn:400_X_file", "cairnsync:500_c"], names);
        Assert.Equal(3, added.Count);
    }

    [Fact]
    public void A_run_that_is_there_already_is_not_added()
    {
        // The game's own file, and one that Cairn Playback draws from a tape. Another run of the same second is another one.
        var (names, added) = HistoryList.Merge(["100.run", "cairn:200_SEED"], [Copy("a", 100), Copy("b", 200), Copy("c", 200, "OTHER"), Copy("c", 200, "OTHER")]);
        Assert.Equal(["100.run", "cairn:200_SEED", "cairnsync:200_c"], names);
        Assert.Equal("c", Assert.Single(added).Run);
    }

    [Fact]
    public void A_name_that_says_no_time_keeps_its_place()
    {
        Assert.Equal(["odd.run", "100.run", "copy of it.run", "cairnsync:150_a", "200.run"], HistoryList.Merge(["odd.run", "100.run", "copy of it.run", "200.run"], [Copy("a", 150)]).Names);
        Assert.Equal(["cairnsync:1_a"], HistoryList.Merge([], [Copy("a", 1)]).Names);
    }
}
