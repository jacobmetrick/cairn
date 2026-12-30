using Cairn.Server.Runs;
using Cairn.V1;
using Microsoft.Extensions.DependencyInjection;
using Player = Cairn.Server.Tests.Postgres.RunWorld.Player;
using ItemHow = Cairn.Server.Runs.ItemHow;
using ItemKind = Cairn.Server.Runs.ItemKind;
using RunDetails = Cairn.Server.Runs.RunDetails;
using RunFacts = Cairn.Server.Runs.RunFacts;

namespace Cairn.Server.Tests.Postgres;

/// <summary>Statistics against a slow and simple count over the same files.</summary>
[Trait("Needs", "Postgres")]
public sealed class StatisticsTests
{
    private const long Hour = 3600;

    private static SearchService.SearchServiceClient Of(RunWorld world, Player player) => Cairn.Cli.ServerConnection.Open(world.Server.Address, true, player.Token).Search;
    private static Task CatchUpAsync(RunWorld world) => world.Server.App.Services.GetRequiredService<RunDetails>().CatchUpAsync(default);

    private static string Show(Outcomes? o) => o == null ? "-" : $"{o.Wins}/{o.Losses}/{o.Abandoned}";
    private static string Show(StatisticsGroup g) => $"{g.Name} {(g.Coop ? "co-op" : "solo")} {Show(g.Runs)}"
        + (g.HasOffered ? $" offered {g.Offered} picked {g.Picked} skipped {Show(g.Skipped)} end {Show(g.AtEnd)}" : "") + (g.HasUsed ? $" used {g.Used} thrown {g.ThrownAway}" : "")
        + (g.HasTimes ? $" times {g.Times}" : "") + (g.HasTurns ? $" turns {g.Turns:0.000} damage {(g.HasDamageTaken ? g.DamageTaken.ToString("0.000") : "-")} ended {g.RunsEnded}" : "")
        + (g.HasBestStreak ? $" streak {g.BestStreak}/{g.CurrentStreak} floor {(g.HasFloor ? g.Floor.ToString("0.000") : "-")} time {(g.HasRunTimeSeconds ? g.RunTimeSeconds.ToString("0.000") : "-")}" : "");

    /// <summary>One run as the simple count sees it.</summary>
    private sealed record Simple(RunFacts Facts, RunEntry Entry)
    {
        public bool Coop => Facts.PlayerCount > 1;
        public string Result => Facts.Result switch { RunResult.Victory => "w", RunResult.Defeat => "l", _ => "a" };
        public static Simple Read(byte[] file, Func<ulong[], int?> own) => new(((Inspected.ReadRunFile)RunFileInspector.Inspect(file)).Facts, RunEntry.Read(file, own)!);
    }

    private static string Count(IEnumerable<Simple> runs)
    {
        var all = runs.ToList();
        return $"{all.Count(r => r.Result == "w")}/{all.Count(r => r.Result == "l")}/{all.Count(r => r.Result == "a")}";
    }

    private static List<string> Expect(StatisticsBy by, List<Simple> runs)
    {
        var lines = new List<string>();
        foreach (var game in runs.GroupBy(r => r.Coop))
        {
            string coop = game.Key ? "co-op" : "solo";
            if (Whole(by) is { } name)
                foreach (var g in game.GroupBy(name))
                {
                    var ended = g.Where(r => r.Result != "a").OrderBy(r => r.Facts.StartTime).ToList();
                    int best = 0, now = 0;
                    foreach (var run in ended) { now = run.Result == "w" ? now + 1 : 0; best = Math.Max(best, now); }
                    lines.Add($"{g.Key} {coop} {Count(g)} streak {best}/{now} floor {(ended.Count == 0 ? "-" : ended.Average(r => (double)r.Facts.Floor!).ToString("0.000"))} time {(ended.Count == 0 ? "-" : ended.Average(r => (double)r.Facts.RunTimeSeconds!).ToString("0.000"))}");
                }
            else if (by == StatisticsBy.Fight)
                foreach (string fight in game.SelectMany(r => r.Entry.Rooms).Select(r => r.What).Where(w => w.StartsWith("ENCOUNTER.", StringComparison.Ordinal)).Distinct())
                {
                    var rooms = game.SelectMany(r => r.Entry.Rooms).Where(r => r.What == fight).ToList();
                    var measured = rooms.Where(r => r.DamageTaken != null).ToList();
                    lines.Add($"{fight} {coop} {Count(game.Where(r => r.Entry.Rooms.Any(m => m.What == fight)))} times {rooms.Count} turns {rooms.Average(r => r.Turns):0.000} damage {(measured.Count == 0 ? "-" : measured.Average(r => r.DamageTaken!.Value).ToString("0.000"))} ended {game.Count(r => r.Entry.EndedBy == fight && r.Entry.Rooms.Any(m => m.What == fight))}");
                }
            else
            {
                var kind = by switch { StatisticsBy.Card => ItemKind.Card, StatisticsBy.Relic => ItemKind.Relic, StatisticsBy.Potion => ItemKind.Potion, StatisticsBy.EventChoice => ItemKind.Choice, _ => ItemKind.RestSite };
                foreach (string what in game.SelectMany(r => r.Entry.Items).Where(i => i.Kind == kind).Select(i => i.What).Distinct())
                {
                    int Times(Simple run, params ItemHow[] hows) => run.Entry.Items.Count(i => i.Kind == kind && i.What == what && hows.Contains(i.How));
                    if (kind is ItemKind.Choice or ItemKind.RestSite)
                    {
                        if (game.Any(r => Times(r, ItemHow.Picked) > 0)) lines.Add($"{what} {coop} {Count(game.Where(r => Times(r, ItemHow.Picked) > 0))} times {game.Sum(r => Times(r, ItemHow.Picked))}");
                        continue;
                    }
                    if (!game.Any(r => Times(r, ItemHow.AtEnd, ItemHow.Picked, ItemHow.Bought, ItemHow.Skipped, ItemHow.Used, ItemHow.ThrownAway) > 0)) continue; // only gained or removed
                    lines.Add($"{what} {coop} {Count(game.Where(r => Times(r, ItemHow.Picked, ItemHow.Bought) > 0))} offered {game.Sum(r => Times(r, ItemHow.Picked, ItemHow.Bought, ItemHow.Skipped))} picked {game.Sum(r => Times(r, ItemHow.Picked, ItemHow.Bought))}"
                        + $" skipped {Count(game.Where(r => Times(r, ItemHow.Skipped) > 0 && Times(r, ItemHow.Picked, ItemHow.Bought) == 0))} end {Count(game.Where(r => Times(r, ItemHow.AtEnd) > 0))}"
                        + (kind == ItemKind.Potion ? $" used {game.Sum(r => Times(r, ItemHow.Used))} thrown {game.Sum(r => Times(r, ItemHow.ThrownAway))}" : ""));
                }
            }
        }
        return lines;

        static Func<Simple, string>? Whole(StatisticsBy by) => by switch
        {
            StatisticsBy.All => _ => "",
            StatisticsBy.Character => r => r.Entry.Character,
            StatisticsBy.Ascension => r => r.Facts.Ascension.ToString(),
            StatisticsBy.Mode => r => r.Facts.GameMode,
            StatisticsBy.GameVersion => r => r.Facts.GameVersion,
            StatisticsBy.Month => r => DateTimeOffset.FromUnixTimeSeconds(r.Facts.StartTime).ToString("yyyy-MM"),
            StatisticsBy.Players => r => r.Facts.PlayerCount.ToString(),
            _ => null,
        };
    }

    private static async Task CompareAsync(RunWorld world, Player player, List<Simple> runs)
    {
        var search = Of(world, player);
        foreach (var by in Enum.GetValues<StatisticsBy>().Except([StatisticsBy.Unspecified, StatisticsBy.Teammate]))
        {
            // By mode, custom games count too: a test of their own.
            var answer = await search.GetStatisticsAsync(new GetStatisticsRequest { By = by, Query = by == StatisticsBy.Mode ? "custom:no" : "" });
            Assert.Equal((runs.Count, runs.Count), (answer.Runs, answer.KnownRuns));
            Assert.Equal(Expect(by, runs).Order(StringComparer.Ordinal), answer.Groups.Select(Show).Order(StringComparer.Ordinal));
        }
    }

    [PostgresFact]
    public async Task Counts_the_same_as_a_slow_and_simple_count()
    {
        await using var world = await RunWorld.StartAsync();
        var alice = await world.PlayerAsync("alice");
        var random = new Random(8);
        var runs = new List<Simple>();
        for (int i = 0; i < 40; i++)
        {
            bool coop = i % 4 == 3;
            var run = (coop ? MadeUp.Coop(1 + i / 4 % 2, MadeUp.Noon + i * 40 * Hour) with { Turned = i % 8 == 3 } : new MadeUp { Start = MadeUp.Noon + i * 40 * Hour, Characters = [random.Next(2) == 0 ? "CHARACTER.IRONCLAD" : "CHARACTER.SILENT"] }) with
            {
                Story = true, Seed = "R" + i, Variant = i, Ascension = random.Next(3) * 10, Win = random.Next(3) == 0, Repeats = 1 + random.Next(3), RunTime = random.Next(500, 5000), Offered = "CARD.C" + random.Next(4), TakesOffered = random.Next(2) == 0,
                Fight = "ENCOUNTER.F" + random.Next(3), Game = random.Next(2) == 0 ? "v0.115.0" : "v0.114.0",
            };
            if (!run.Win && random.Next(4) == 0) run = run with { GivenUp = true };
            byte[] file = run.RunFile();
            await alice.RunFileAsync(file);
            if (coop) await alice.TapeAsync(run.Tape()); // says which seat is hers
            runs.Add(Simple.Read(file, _ => run.Seat - 1));
        }
        // None of these count unless they are asked for.
        byte[] source = new MadeUp { Story = true, Seed = "SOURCE", Variant = 90 }.Tape();
        await alice.TapeAsync(new MadeUp { Story = true, Seed = "SOURCE" }.Branch(source, "source.cairn"));
        await alice.TapeAsync(new MadeUp { Story = true, Seed = "FRIENDS", Variant = 91 }.Tape(), notMine: true);
        await alice.TapeAsync(new MadeUp { Story = true, Seed = "CUSTOM", Variant = 92, Game = "v0.111.1", Mode = 3 }.Tape());
        await alice.TrashAsync((await alice.TapeAsync(new MadeUp { Story = true, Seed = "THROWN", Variant = 93 }.Tape())).RunId);
        await CatchUpAsync(world);
        await CompareAsync(world, alice, runs);

        var search = Of(world, alice);
        async Task<int> RunsAsync(string query, bool every = false) => (await search.GetStatisticsAsync(new GetStatisticsRequest { Query = query, EveryKind = every })).Runs;
        Assert.Equal((40, 43), (await RunsAsync(""), await RunsAsync("", every: true)));
        Assert.Equal((1, 1, 1), (await RunsAsync("branch:yes"), await RunsAsync("custom:yes"), await RunsAsync("mine:no")));
        Assert.Equal(runs.Count(r => r.Facts.Ascension == 20), await RunsAsync("asc:20"));
        // A custom game is a mode of its own, and nobody has to know that it is left out elsewhere.
        Assert.Equal((1, 41, 40, 40), (await RunsAsync("mode:custom"), await RunsAsync("mode:custom,standard"), await RunsAsync("mode:standard"), await RunsAsync("-mode:daily")));
        async Task<string[]> GroupsAsync(StatisticsBy by, string query) => (await search.GetStatisticsAsync(new GetStatisticsRequest { By = by, Query = query })).Groups.Select(g => $"{g.Name} {(g.Coop ? "co-op" : "solo")} {g.Runs.Wins + g.Runs.Losses + g.Runs.Abandoned}").Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["custom solo 1", "standard co-op 10", "standard solo 30"], await GroupsAsync(StatisticsBy.Mode, ""));
        Assert.Equal(["standard co-op 10", "standard solo 30"], await GroupsAsync(StatisticsBy.Mode, "-mode:custom"));
        Assert.Equal(runs.GroupBy(r => (r.Facts.Ascension, r.Coop)).Select(g => $"{g.Key.Ascension} {(g.Key.Coop ? "co-op" : "solo")} {g.Count()}").Order(StringComparer.Ordinal), await GroupsAsync(StatisticsBy.Ascension, "mode:standard"));
        Assert.Single(await GroupsAsync(StatisticsBy.Ascension, "mode:custom"));
        var month = await search.GetStatisticsAsync(new GetStatisticsRequest { Query = "seed:r0", By = StatisticsBy.Month, UtcOffsetMinutes = 60 * 14 });
        Assert.Equal("2025-12", month.Groups.Single().Name);
    }

    /// <summary>On real files: <c>CAIRN_RUN_FILES</c> names a folder of <c>.run</c> files. Nothing of them is shown.</summary>
    [PostgresFact]
    public async Task Counts_real_runs_the_same()
    {
        if (Environment.GetEnvironmentVariable("CAIRN_RUN_FILES") is not { Length: > 0 } folder) return;
        await using var world = await RunWorld.StartAsync();
        var alice = await world.PlayerAsync("alice");
        var runs = new Dictionary<string, Simple>();
        foreach (string path in Directory.GetFiles(folder, "*.run"))
        {
            byte[] file = File.ReadAllBytes(path);
            if (Simple.Read(file, _ => null) is not { Coop: false } run || run.Facts.Custom || !runs.TryAdd(run.Facts.Seed + run.Facts.StartTime, run)) continue;
            Assert.Equal(RegisterOutcome.Added, (await alice.RunFileAsync(file)).Outcome);
        }
        await CatchUpAsync(world);
        await CompareAsync(world, alice, runs.Values.ToList());
    }

    [PostgresFact]
    public async Task Teammates_are_those_who_uploaded_the_same_runs()
    {
        await using var world = await RunWorld.StartAsync();
        Player alice = await world.PlayerAsync("alice"), bob = await world.PlayerAsync("bob"), eve = await world.PlayerAsync("eve");
        for (int i = 0; i < 3; i++)
        {
            await alice.RunFileAsync((MadeUp.Coop(1, MadeUp.Noon + i * 9 * Hour) with { Seed = "T" + i }).RunFile(win: i > 0));
            await alice.TapeAsync((MadeUp.Coop(1, MadeUp.Noon + i * 9 * Hour) with { Seed = "T" + i, Variant = i }).Tape());
            if (i < 2) await bob.TapeAsync((MadeUp.Coop(2, MadeUp.Noon + i * 9 * Hour) with { Seed = "T" + i, Variant = 10 + i }).Tape());
        }
        await eve.TapeAsync(new MadeUp { Seed = "T0", Variant = 20 }.Tape());
        await CatchUpAsync(world);
        var with = (await Of(world, alice).GetStatisticsAsync(new GetStatisticsRequest { By = StatisticsBy.Teammate })).Groups.Single();
        Assert.Equal(("bob", "1/1/0"), (with.Teammate.DisplayName, Show(with.Runs)));
        Assert.Empty((await Of(world, eve).GetStatisticsAsync(new GetStatisticsRequest { By = StatisticsBy.Teammate })).Groups);
        Assert.Equal(1, (await Of(world, eve).GetStatisticsAsync(new GetStatisticsRequest())).Runs); // hers alone
    }
}
