using System.Text;
using Cairn.Mods;
using Xunit;

namespace CairnSync.Tests;

public sealed class DismissalTests
{
    private const long Day = 24 * 60 * 60;
    private readonly MemoryFiles _files = new();
    private long _now = 1_765_000_000;

    /// <summary>The mod as each launch of the game has it.</summary>
    private Dismissals Launch() => new(_files, _ => { }, () => _now);

    [Fact]
    public void Not_now_lasts_four_days_over_launches_and_for_that_notice_alone()
    {
        string ended = Dismissals.Key("sync.ended", GameProfile.Create(1, true)), other = Dismissals.Key("sync.ended", GameProfile.Create(2, true)), full = Dismissals.Key("sync.full", GameProfile.Create(1, true));
        Assert.False(Launch().IsHidden(ended));
        Launch().PutOff(ended);
        _now += 4 * Day - 1;
        Assert.True(Launch().IsHidden(ended));
        Assert.False(Launch().IsHidden(other));
        Assert.False(Launch().IsHidden(full));
        _now += 1;
        Assert.False(Launch().IsHidden(ended));
    }

    [Fact]
    public void Never_is_for_good()
    {
        Launch().Never(Dismissals.First);
        Launch().PutOff("another");
        _now += 4000 * Day;
        Assert.True(Launch().IsHidden(Dismissals.First));
    }

    [Fact]
    public void Once_settled_it_is_said_again_when_it_happens_again()
    {
        Launch().PutOff("x");
        Launch().Settled("x");
        Assert.False(Launch().IsHidden("x"));
    }

    [Fact]
    public void It_remembers_that_a_profile_was_connected()
    {
        Assert.False(Launch().EverConnected);
        Launch().Connected();
        Assert.True(Launch().EverConnected);
    }

    [Fact]
    public void A_clock_that_was_years_ahead_hides_nothing_for_years()
    {
        _now += 4000 * Day;
        Launch().PutOff("x");
        _now -= 4000 * Day;
        Assert.False(Launch().IsHidden("x"));
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("[]")]
    [InlineData("""{"never":7,"until":{"x":"soon"},"connected":"yes"}""")]
    public void A_damaged_file_hides_nothing(string text)
    {
        _files.All[Dismissals.FileName] = Encoding.UTF8.GetBytes(text);
        Assert.False(Launch().IsHidden("x"));
        Launch().PutOff("x");
        Assert.True(Launch().IsHidden("x"));
    }

    [Fact]
    public void What_can_not_be_saved_holds_for_this_launch()
    {
        _files.FailsWriting = true;
        var now = Launch();
        now.PutOff("x");
        Assert.True(now.IsHidden("x"));
        Assert.False(Launch().IsHidden("x"));
    }
}
