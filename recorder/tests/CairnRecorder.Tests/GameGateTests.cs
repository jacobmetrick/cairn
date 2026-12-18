using Cairn.Mods;
using Xunit;

namespace CairnRecorder.Tests;

/// <summary>Whether a mod runs on the game it finds itself in (src/Cairn.Mods/Game/GameGate.cs).</summary>
public sealed class GameGateTests
{
    static bool MustNotAsk() => throw new InvalidOperationException("the test setting was read for a game the build is for");

    [Theory]
    [InlineData("v0.115.0")]
    [InlineData("v0.115.7")]
    [InlineData("0.115")]
    public void Runs_on_its_own_line_without_reading_the_test_setting(string running)
    {
        var g = GameGate.Check("0.115", running, MustNotAsk);
        Assert.True(g.Runs);
        Assert.Null(g.Message);
    }

    [Theory]
    [InlineData("v0.116.0", "newer")]
    [InlineData("v1.0.0", "newer")]
    [InlineData("v0.1150.0", "newer")]
    [InlineData("v0.114.0", "older")]
    [InlineData("v0.11.5", "older")]
    [InlineData("nightly", "can't compare")]
    [InlineData("v0", "can't compare")]
    [InlineData("v0.-115.0", "can't compare")]
    [InlineData("", "can't compare")]
    [InlineData(null, "can't compare")]
    public void Refuses_any_other_game_unless_the_test_setting_is_on(string? running, string says)
    {
        var refused = GameGate.Check("0.115", running, () => false);
        Assert.False(refused.Runs);
        Assert.Contains(says, refused.Message);
        Assert.Contains("v0.115", refused.Message);

        var forced = GameGate.Check("0.115", running, () => true);
        Assert.True(forced.Runs);
        Assert.Contains(GameGate.OverrideKey, forced.Message);
    }

    [Fact]
    public void A_build_that_does_not_know_its_own_line_is_refused() =>
        Assert.False(GameGate.Check(null, null, () => false).Runs);

    [Fact]
    public void Lines_compare_by_number()
    {
        Assert.True(GameLine.Parse("v0.99.1")!.Value.CompareTo(GameLine.Parse("v0.115.0")!.Value) < 0);
        Assert.True(GameLine.Parse("v1.0.0")!.Value.CompareTo(GameLine.Parse("v0.115.0")!.Value) > 0);
    }

    [Theory]
    [InlineData("{\"allow_untested_game_version\": true}", true)]
    [InlineData("{\"enabled\": true, \"allow_untested_game_version\": false}", false)]
    [InlineData("{\"allow_untested_game_version\": \"true\"}", false)]
    [InlineData("{\"enabled\": true}", false)]
    [InlineData("[true]", false)]
    [InlineData("{broken", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void The_test_setting_is_only_a_plain_true(string? json, bool on) => Assert.Equal(on, GameGate.OverrideIn(json));
}
