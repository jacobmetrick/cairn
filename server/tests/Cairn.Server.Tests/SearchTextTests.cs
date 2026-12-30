using Cairn.Server.Protocol;
using Cairn.Server.Runs;
using Cairn.V1;

namespace Cairn.Server.Tests;

/// <summary>What people type into a search box.</summary>
public sealed class SearchTextTests
{
    private static string Read(string text, int hours = 0) => string.Join(' ', SearchText.Read(text, TimeSpan.FromHours(hours)).Select(c => c.ToString().Replace("\"", "'").Replace(" ", "")));

    [Theory]
    [InlineData("", "")]
    [InlineData("  char:ironclad   result:WIN ", "{'character':{'any':['ironclad']}} {'result':{'any':['RUN_RESULT_VICTORY']}}")]
    [InlineData("-card:bash,strike*", "{'not':true,'item':{'kind':'ITEM_KIND_CARD','any':['bash','strike*']}}")]
    [InlineData("card:bash+", "{'item':{'kind':'ITEM_KIND_CARD','any':['bash'],'upgrades':1}}")]
    [InlineData("card:bash+4", "{'item':{'kind':'ITEM_KIND_CARD','any':['bash'],'upgrades':4}}")]
    [InlineData("skipped:\"burning blood\",anger", "{'item':{'any':['burningblood','anger'],'how':'ITEM_HOW_SKIPPED'}}")]
    [InlineData("asc:15-20", "{'ascension':{'from':'15','to':'20'}}")]
    [InlineData("asc:15-", "{'ascension':{'from':'15'}}")]
    [InlineData("players:-2", "{'players':{'to':'2'}}")]
    [InlineData("floor:7", "{'floor':{'from':'7','to':'7'}}")]
    [InlineData("time:30-60", "{'runTimeSeconds':{'from':'1800','to':'3659'}}")]
    [InlineData("mine:no", "{'notMine':true}")]
    [InlineData("note:\"a, b: c\"", "{'note':'a,b:c'}")]
    [InlineData("star:yes tape:no", "{'starred':true} {'hasTape':false}")]
    public void Is_understood(string text, string conditions) => Assert.Equal(conditions, Read(text));

    [Fact]
    public void Dates_are_days_where_the_player_is()
    {
        Assert.Equal("{'date':{'from':'2026-12-24T06:00:00Z','before':'2026-12-25T06:00:00Z'}}", Read("date:2026-12-24", -6));
        Assert.Equal("{'date':{'from':'2026-12-01T00:00:00Z','before':'2027-01-01T00:00:00Z'}}", Read("date:2026-12"));
        Assert.Equal("{'date':{'from':'2026-01-01T00:00:00Z','before':'2026-12-25T00:00:00Z'}}", Read("date:2026..2026-12-24"));
        Assert.Equal("{'date':{'before':'2027-01-01T00:00:00Z'}}", Read("date:..2026"));
    }

    [Theory]
    [InlineData("ironclad", "\"ironclad\" isn't understood. Say what it is")]
    [InlineData("result:win colour:red", "\"colour:red\" isn't understood. What can stand before the colon: char,")]
    [InlineData("card:", "\"card:\" isn't understood. After the colon")]
    [InlineData("card:,,", "\"card:,,\" isn't understood.")]
    [InlineData("result:maybe", "It is win, loss or abandoned.")]
    [InlineData("asc:high", "It is a number")]
    [InlineData("asc:-", "It is a number")]
    [InlineData("asc:99999999999999999999", "It is a number")]
    [InlineData("date:christmas", "It is a date")]
    [InlineData("date:2026-13", "It is a date")]
    [InlineData("date:..", "It is a date")]
    [InlineData("tape:maybe", "It is yes or no.")]
    [InlineData("star:yes,no", "Only one value")]
    [InlineData("note:\"open", "The closing quotation mark")]
    [InlineData("card:a+1,b+2", "the same +")]
    public void Says_which_word_it_does_not_understand(string text, string message)
    {
        var error = Assert.Throws<CairnError>(() => SearchText.Read(text, TimeSpan.Zero));
        Assert.Equal("BAD_REQUEST", error.Reason);
        Assert.Contains(message, error.Message);
    }

    [Fact]
    public void Is_limited()
    {
        Assert.Throws<CairnError>(() => SearchText.Read(new string('a', 1001), TimeSpan.Zero));
        Assert.Throws<CairnError>(() => RunSearch.Conditions(null, string.Join(' ', Enumerable.Repeat("asc:1", 51)), 0));
        Assert.Throws<CairnError>(() => RunSearch.Conditions(null, "", 5000));
        Assert.Equal(50, RunSearch.Conditions(new RunFilter { Conditions = { Enumerable.Repeat(new Condition { Branch = true }, 25) } }, string.Join(' ', Enumerable.Repeat("asc:1", 25)), 0).Count);
        var error = Assert.Throws<CairnError>(() => SearchText.Read("x\u0007\u202E" + new string('y', 300) + ":1", TimeSpan.Zero));
        Assert.DoesNotContain(error.Message, char.IsControl); // a terminal shows it
    }
}
