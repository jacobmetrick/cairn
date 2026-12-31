using System.Text;
using Cairn.Server.Runs;
using Cairn.Tape;

namespace Cairn.Server.Tests;

/// <summary>What the server learns from the game's own account of a run, for search and statistics.</summary>
public sealed class EntryTests
{
    private static readonly MadeUp Story = new() { Story = true };

    private static RunEntry Read(byte[] file, Func<ulong[], int?>? own = null) => RunEntry.Read(file, own ?? (_ => throw new InvalidOperationException("only one player"))) ?? throw new InvalidDataException();
    private static string[] Show(RunEntry entry, ItemHow how) => entry.Items.Where(i => i.How == how).Select(i => $"{i.What}{(i.Upgrade > 0 ? "+" + i.Upgrade : "")}@{i.Floor}").ToArray();

    [Fact]
    public void Says_what_was_taken_left_and_kept()
    {
        var run = Read(Story.RunFile());
        Assert.Equal((0, "CHARACTER.IRONCLAD", null), (run.Own, run.Character, run.EndedBy));
        Assert.Equal(["CARD.STRIKE@1", "CARD.STRIKE@1", "CARD.MINE_1+1@2", "CARD.SCARE@3", "RELIC.MINE_1@1", "POTION.FIRE_POTION@", "SPEEDY+2@"], Show(run, ItemHow.AtEnd));
        Assert.Equal(["RELIC.MINE_1@1", "CARD.MINE_1@2", "AMBUSH.pages.INITIAL.options.FIGHT.title@4", "SMITH@5"], Show(run, ItemHow.Picked));
        Assert.Equal(["RELIC.NOT_TAKEN@1", "CARD.LEFT_ONE@2", "CARD.TOO_DEAR@3"], Show(run, ItemHow.Skipped));
        Assert.Equal(["CARD.SCARE@3"], Show(run, ItemHow.Bought));
        Assert.Empty(Show(run, ItemHow.Gained)); // the picked card isn't counted again
        Assert.Equal(["CARD.CURSE@3"], Show(run, ItemHow.Removed));
        Assert.Equal(["CARD.MINE_1@5"], Show(run, ItemHow.Upgraded));
        Assert.Equal(("ENCHANTMENT.SHARP", "gold"), (run.Items.Single(i => i is { What: "CARD.MINE_1", How: ItemHow.AtEnd }).Extra, run.Items.Single(i => i.Kind == ItemKind.Badge).Extra));
    }

    [Fact]
    public void Counts_floors_through_all_acts_and_the_damage_of_a_floor_once()
    {
        var rooms = Read(Story.RunFile()).Rooms;
        Assert.Equal([(1, 1), (2, 1), (3, 1), (4, 2), (4, 2), (5, 2)], rooms.Select(r => (r.Floor, r.Act)));
        Assert.Equal([10, 10, 10, null, 10, 10], rooms.Select(r => r.DamageTaken)); // on the fight, not on the event it came from
        Assert.Equal(("ENCOUNTER.AMBUSHERS", 5, 60, 80, 99), (rooms[4].What, rooms[4].Turns, rooms[4].Hp, rooms[4].MaxHp, rooms[4].Gold));
    }

    [Fact]
    public void A_tape_and_its_run_file_say_the_same()
    {
        foreach (var run in new[] { Story, MadeUp.Coop(2) with { Story = true, Turned = true } })
        {
            var file = Read(run.RunFile(), ids => ids.Length - 1);
            var tape = Read(RunEntry.InTape(TapeReader.Read(run.Tape()))!, ids => ids.Length - 1);
            Assert.Equal(file.Items, tape.Items);
            Assert.Equal(file.Rooms, tape.Rooms);
        }
        Assert.Null(RunEntry.InTape(TapeReader.Read(new MadeUp().Tape()))); // from an older Recorder
    }

    [Fact]
    public void Players_are_told_apart_by_their_accounts_and_not_by_their_place()
    {
        var run = MadeUp.Coop(1) with { Story = true, Turned = true, Accounts = [9_000_000_000_000_000_003, 76561190000000009] }; // more than a signed number holds
        var second = Read(run.RunFile(), ids => { Assert.Equal([76561190000000009, 9_000_000_000_000_000_003], ids); return 1; });
        Assert.Equal(("CHARACTER.IRONCLAD", 10), (second.Character, second.Rooms[0].DamageTaken));
        Assert.Contains(second.Items, i => i.What == "RELIC.MINE_1");
        Assert.DoesNotContain(second.Items, i => i.What == "RELIC.MINE_2");

        var open = Read(run.RunFile(), _ => null);
        Assert.Empty(open.Items);
        Assert.Equal(6, open.Rooms.Count); // which rooms there were is no secret of a seat
        Assert.All(open.Rooms, r => Assert.Null(r.DamageTaken));

        // Two with one ID can't be told apart.
        Assert.Null(Read((run with { Accounts = [5, 5] }).RunFile(), _ => 0).Own);
    }

    [Fact]
    public void Says_what_ended_a_run()
    {
        Assert.Equal("ENCOUNTER.BIG_BOSS", Read((Story with { Win = false }).RunFile()).EndedBy);
        var ended = Encoding.UTF8.GetString((Story with { Win = false }).RunFile()).Replace("ENCOUNTER.BIG_BOSS", "NONE.NONE");
        Assert.Null(Read(Encoding.UTF8.GetBytes(ended)).EndedBy); // given up
    }

    [Fact]
    public void Old_names_become_todays()
    {
        Assert.Equal(["CARD.SIDESTEP@3"], Show(Read((Story with { Schema = 9 }).RunFile()), ItemHow.Bought));
        Assert.Equal(["CARD.SCARE@3"], Show(Read((Story with { Schema = 10 }).RunFile()), ItemHow.Bought)); // a new card that got the free name
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"players\":[]}")]
    [InlineData("{\"players\":\"x\"}")]
    public void Junk_says_nothing(string text) => Assert.Null(RunEntry.Read(Encoding.UTF8.GetBytes(text), _ => 0));

    [Fact]
    public void Made_up_ones_do_no_harm()
    {
        string card = "{\"id\":\"CARD.A\\u0000\\u202EB\",\"current_upgrade_level\":-1e300,\"floor_added_to_deck\":99999999999}", many = string.Join(',', Enumerable.Repeat(card, 50_000));
        string point = $"{{\"rooms\":[{string.Join(',', Enumerable.Repeat("{\"model_id\":\"R\"}", 500))}],\"player_stats\":[{{\"player_id\":\"x\",\"cards_gained\":[{card}],\"card_choices\":[5,{{\"card\":7}}],\"ancient_choice\":[null],\"event_choices\":[{{}}],\"rest_site_choices\":[3,{{}}]}}]}}";
        var run = Read(Encoding.UTF8.GetBytes($"{{\"schema_version\":\"x\",\"players\":[{{\"id\":-4,\"deck\":[{many}],\"relics\":{{}},\"badges\":[null]}}],\"map_point_history\":[7,[{string.Join(',', Enumerable.Repeat(point, 2000))}]]}}"));
        Assert.Equal((3000, 800), (run.Items.Count, run.Rooms.Count));
        Assert.Equal(("CARD.AB", 0, 10_000), (run.Items[0].What, run.Items[0].Upgrade, run.Items[0].Floor));
        Assert.Null(RunEntry.Read(Encoding.UTF8.GetBytes($"{{\"players\":[{string.Join(',', Enumerable.Repeat("{}", 5000))}]}}"), _ => 0));
        Assert.Null(RunEntry.Read(Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("[", 100_000))), _ => 0));
        // Half a character is no text.
        RunEntry.Read(Encoding.UTF8.GetBytes("{\"players\":[{\"character\":\"\\ud800\"}]}"), _ => 0);
    }
}

public sealed class OutcomeTests
{
    [Theory]
    [InlineData(3, 0, 1.0, 0.439, 1.0)] // three of three is no certainty
    [InlineData(0, 3, 0.0, 0.0, 0.561)]
    [InlineData(50, 50, 0.5, 0.404, 0.596)]
    [InlineData(1, 0, 1.0, 0.207, 1.0)]
    public void A_win_rate_says_how_sure_it_is(int wins, int losses, double rate, double low, double high)
    {
        var o = RunStatistics.Of(wins, losses, 7);
        Assert.Equal((rate, low, high, 7), (Math.Round(o.WinRate, 3), Math.Round(o.WinRateLow, 3), Math.Round(o.WinRateHigh, 3), o.Abandoned));
        Assert.False(RunStatistics.Of(0, 0, 7).HasWinRate);
    }
}
