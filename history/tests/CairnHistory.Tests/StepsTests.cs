using CairnHistory;
using Xunit;

namespace CairnHistory.Tests;

public class StepsTests
{
    // A section's title over two lines of values, and the next title.
    private static readonly Place Title = new(0, 0, 500, 40);
    private static readonly Place[] Values = [new(0, 46, 100, 86), new(108, 46, 260, 86), new(268, 46, 400, 86), new(0, 94, 150, 134), new(158, 94, 300, 134)];
    private static readonly Place NextTitle = new(0, 148, 500, 188);
    private static readonly Place[] All = [Title, .. Values, NextTitle];

    private static int? From(int at, Way way)
    {
        var others = All.Where((_, i) => i != at).ToList();
        return Steps.Next(All[at], others, way) is { } next ? Array.IndexOf(All, others[next]) : null;
    }

    [Theory]
    [InlineData(1, nameof(Way.Right), 2)]
    [InlineData(2, nameof(Way.Right), 3)]
    [InlineData(3, nameof(Way.Left), 2)]
    [InlineData(4, nameof(Way.Right), 5)]
    // The first value, though another is below the title's middle.
    [InlineData(0, nameof(Way.Down), 1)]
    [InlineData(1, nameof(Way.Up), 0)]
    [InlineData(2, nameof(Way.Down), 5)]
    [InlineData(3, nameof(Way.Down), 5)]
    [InlineData(4, nameof(Way.Down), 6)]
    [InlineData(6, nameof(Way.Up), 4)]
    public void A_step_leads_to_the_next(int from, string way, int to) => Assert.Equal(to, From(from, Enum.Parse<Way>(way)));

    [Theory]
    [InlineData(3, nameof(Way.Right))]
    [InlineData(5, nameof(Way.Right))]
    [InlineData(1, nameof(Way.Left))]
    [InlineData(0, nameof(Way.Right))]
    [InlineData(0, nameof(Way.Up))]
    [InlineData(6, nameof(Way.Down))]
    public void At_the_end_of_a_line_there_is_none(int from, string way) => Assert.Null(From(from, Enum.Parse<Way>(way)));

    [Fact]
    public void A_held_direction_waits_then_goes_faster_and_faster()
    {
        var holding = new Holding(1);
        int During(float seconds) { int lines = 0; for (int i = 0; i < seconds * 60; i++) lines += holding.After(1 / 60f); return lines; }
        Assert.Equal(0, During(0.3f));
        int first = During(1), second = During(1), third = During(1);
        Assert.InRange(first, 10, 25);
        Assert.True(second > first && third > second);
        During(3);
        // As fast as it gets.
        Assert.InRange(During(1), 88, 92);
    }
}
