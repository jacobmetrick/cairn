using CairnRecorder;
using Xunit;

namespace CairnRecorder.Tests;

/// <summary>A combat-layout event fight's checkpoint (point 4, Recorder 1.11.0): the RNG streams the event's monsters
/// moved at its start go back to before them, only while nothing has drawn from them since.</summary>
public class RngRewindTests
{
    private static Dictionary<string, (int counter, ulong s0)> Set(params (string key, int counter)[] streams) =>
        streams.ToDictionary(s => s.key, s => (s.counter, (ulong)s.counter * 7));

    [Fact]
    public void Moved_streams_go_back_when_untouched_since()
    {
        var before = Set(("niche", 2), ("shuffle", 5));
        var after = Set(("niche", 4), ("shuffle", 5));
        var now = Set(("niche", 4), ("shuffle", 9));  // the event drew from another stream: no matter
        var back = RngRewind.Plan(before, after, now, out string why);
        Assert.NotNull(back);
        Assert.Equal("", why);
        Assert.Equal(new[] { "niche" }, back!.Keys);
        Assert.Equal((2, 14UL), back["niche"]);
    }

    [Fact]
    public void Nothing_moved_nothing_to_put_back()
    {
        var set = Set(("niche", 3));
        var back = RngRewind.Plan(set, Set(("niche", 3)), Set(("niche", 8)), out _);
        Assert.NotNull(back);
        Assert.Empty(back!);
    }

    [Fact]
    public void A_moved_stream_drawn_from_since_refuses()
    {
        var back = RngRewind.Plan(Set(("niche", 2)), Set(("niche", 4)), Set(("niche", 5)), out string why);
        Assert.Null(back);
        Assert.Contains("niche", why);
    }

    [Fact]
    public void Streams_that_come_or_go_refuse()
    {
        Assert.Null(RngRewind.Plan(Set(("niche", 2)), Set(("niche", 2), ("new", 0)), Set(("niche", 2), ("new", 0)), out _));
        Assert.Null(RngRewind.Plan(Set(("niche", 2), ("old", 1)), Set(("niche", 2)), Set(("niche", 2)), out _));
    }

    [Fact]
    public void Same_compares_by_value()
    {
        Assert.True(RngRewind.Same(Set(("a", 1), ("b", 2)), Set(("b", 2), ("a", 1))));
        Assert.False(RngRewind.Same(Set(("a", 1)), Set(("a", 2))));
        Assert.False(RngRewind.Same(Set(("a", 1)), Set(("a", 1), ("b", 2))));
    }
}
