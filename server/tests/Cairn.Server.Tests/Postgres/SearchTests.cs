using Cairn.Server.Runs;
using Cairn.V1;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Player = Cairn.Server.Tests.Postgres.RunWorld.Player;
using RunDetails = Cairn.Server.Runs.RunDetails;

namespace Cairn.Server.Tests.Postgres;

/// <summary>Finding runs: by each thing that can be asked for, in order, in pages, and only one's own.</summary>
[Trait("Needs", "Postgres")]
public sealed class SearchTests
{
    private const long Hour = 3600, Day = 24 * Hour;

    /// <summary>Runs that differ in what can be asked for. Their seeds are their names here.</summary>
    private static readonly MadeUp[] Runs =
    [
        new() { Story = true, Seed = "WON", Variant = 1, RunTime = 3000, Ascension = 20, Rooms = [1, 2, 3] },
        new() { Story = true, Seed = "LOST", Variant = 2, Start = MadeUp.Noon + Day, Win = false, Characters = ["CHARACTER.SILENT"], Ascension = 10, RunTime = 1200, Fight = "ENCOUNTER.AXEBOTS" },
        new() { Story = true, Seed = "OLD", Variant = 3, Start = MadeUp.Noon + 2 * Day, Game = "v0.109.1", Schema = 9, Offered = "CARD.BASH_THEM", Ascension = 0 },
        new() { Story = true, Seed = "MODDED", Variant = 4, Start = MadeUp.Noon + 3 * Day, Offered = "CARD.100%_Pure", Ascension = 15 },
        MadeUp.Coop(2, MadeUp.Noon + 4 * Day) with { Story = true, Seed = "COOP", Ascension = 15 },
    ];

    private static Task CatchUpAsync(RunWorld world) => world.Server.App.Services.GetRequiredService<RunDetails>().CatchUpAsync(default);
    private static SearchService.SearchServiceClient Of(RunWorld world, Player player) => Cairn.Cli.ServerConnection.Open(world.Server.Address, true, player.Token).Search;

    /// <summary>The seeds of what was found, in order.</summary>
    private static async Task<string> FindAsync(SearchService.SearchServiceClient search, string query, RunSort sort = RunSort.Date, bool ascending = true, int page = 0)
    {
        var request = new SearchRunsRequest { Query = query, Sort = sort, Ascending = ascending, PageSize = page };
        var found = new List<string>();
        do
        {
            var answer = await search.SearchRunsAsync(request);
            found.AddRange(answer.Runs.Select(r => r.Run.Facts?.Seed ?? "?"));
            request.PageToken = answer.NextPageToken;
        } while (request.PageToken.Length > 0);
        return string.Join(' ', found);
    }

    [PostgresFact]
    public async Task Each_filter_finds_what_it_should_and_its_opposite_the_rest()
    {
        await using var world = await RunWorld.StartAsync();
        Player alice = await world.PlayerAsync("alice"), bob = await world.PlayerAsync("bob");
        var ids = new Dictionary<string, string>();
        foreach (var run in Runs) ids[run.Seed] = (await alice.TapeAsync(run.Tape())).RunId;
        await alice.RunFileAsync((MadeUp.Coop(1, MadeUp.Noon + 5 * Day) with { Story = true, Seed = "OPEN", Win = false }).RunFile()); // nobody knows which player she is
        await alice.TapeAsync(new MadeUp { Seed = "PLAIN", Start = MadeUp.Noon + 6 * Day, Variant = 9, Ascension = 3 }.Tape(), notMine: true); // from an older Recorder
        await bob.TapeAsync((Runs[0] with { Variant = 50 }).Tape());
        await alice.TrashAsync((await alice.TapeAsync(new MadeUp { Story = true, Seed = "THROWN", Variant = 10 }.Tape())).RunId);
        await alice.Runs.AnnotateRunAsync(new AnnotateRunRequest { RunId = ids["LOST"], Starred = true, Note = "So close!\nNext time 100%" });
        await CatchUpAsync(world);
        var search = Of(world, alice);

        const string All = "WON LOST OLD MODDED COOP OPEN PLAIN";
        Assert.Equal(All, await FindAsync(search, ""));
        // What is asked, what it finds, and what its opposite finds: together all but those of which it isn't known.
        foreach (var (query, fits, others) in new[]
        {
            ("char:silent", "LOST COOP", "WON OLD MODDED"),
            ("char:Silent,IRONCLAD", "WON LOST OLD MODDED COOP", ""),
            ("char:character.silent", "LOST COOP", "WON OLD MODDED"),
            ("anychar:ironclad", "WON OLD MODDED COOP OPEN PLAIN", "LOST"),
            ("anychar:sil*", "LOST COOP OPEN", "WON OLD MODDED PLAIN"),
            ("result:win", "WON LOST OLD MODDED COOP PLAIN", "OPEN"), // the tape's own account counts for the result, and it claims a victory
            ("mode:standard", All, ""),
            ("custom:yes", "", All),
            ("mode:custom", "", All),
            ("players:2-", "COOP OPEN", "WON LOST OLD MODDED PLAIN"),
            ("asc:10-15", "LOST MODDED COOP", "WON OLD OPEN PLAIN"),
            ("asc:0", "OLD", "WON LOST MODDED COOP OPEN PLAIN"),
            ("date:2025-12-12..2025-12-13", "LOST OLD", "WON MODDED COOP OPEN PLAIN"),
            ("version:v0.109*", "OLD", "WON LOST MODDED COOP OPEN PLAIN"),
            ("version:0.115.0", "WON LOST MODDED COOP OPEN PLAIN", "OLD"),
            ("seed:won,lost", "WON LOST", "OLD MODDED COOP OPEN PLAIN"),
            ("seed:*", All, ""),
            ("modifier:x*", "", All),
            ("time:45", "OPEN", ""), // only the run file says how long it took
            ("score:1000-", "WON LOST OLD MODDED COOP PLAIN", ""),
            ("floor:40-", "WON LOST OLD MODDED COOP PLAIN", "OPEN"),
            ("card:strike", "WON LOST OLD MODDED COOP", ""),
            ("card:mine_1", "WON LOST OLD MODDED", "COOP"),
            ("card:mine_1+", "WON LOST OLD MODDED", "COOP"),
            ("card:mine_1+2", "", "WON LOST OLD MODDED COOP"),
            ("card:sidestep", "OLD", "WON LOST MODDED COOP"), // by today's name
            ("card:left_one", "", "WON LOST OLD MODDED COOP"),
            ("skipped:left_one", "WON LOST COOP", "OLD MODDED"),
            ("skipped:left*", "WON LOST COOP", "OLD MODDED"),
            ("skipped:\"bash them\"", "OLD", "WON LOST MODDED COOP"),
            ("skipped:card.bash_them", "OLD", "WON LOST MODDED COOP"),
            ("skipped:relic.not_taken", "WON LOST OLD MODDED COOP", ""),
            ("skipped:100%_Pure", "MODDED", "WON LOST OLD COOP"), // as it was typed, though not all in capitals
            ("skipped:100%*", "MODDED", "WON LOST OLD COOP"),
            ("skipped:%*", "", "WON LOST OLD MODDED COOP"),
            ("skipped:1__%*", "", "WON LOST OLD MODDED COOP"),
            ("picked:mine_2", "COOP", "WON LOST OLD MODDED"),
            ("picked:scare", "WON LOST MODDED COOP", "OLD"), // bought is picked
            ("bought:mine_1", "", "WON LOST OLD MODDED COOP"),
            ("removed:curse", "WON LOST OLD MODDED COOP", ""),
            ("upgraded:mine_2", "COOP", "WON LOST OLD MODDED"),
            ("used:block_potion", "WON LOST OLD MODDED COOP", ""),
            ("had:mine_2", "COOP", "WON LOST OLD MODDED"),
            ("relic:mine_2", "COOP", "WON LOST OLD MODDED"),
            ("potion:fire_potion", "WON LOST OLD MODDED COOP", ""),
            ("badge:speedy", "WON LOST OLD MODDED COOP", ""),
            ("rest:smith", "WON LOST OLD MODDED COOP", ""),
            ("endedby:big_boss", "LOST OPEN", "WON OLD MODDED COOP"),
            ("met:axebots", "LOST", "WON OLD MODDED COOP OPEN"),
            ("met:ambush", "WON LOST OLD MODDED COOP OPEN", ""),
            ("tape:yes", "WON LOST OLD MODDED COOP PLAIN", "OPEN"),
            ("branch:no", All, ""),
            ("mine:no", "PLAIN", "WON LOST OLD MODDED COOP OPEN"),
            ("star:yes", "LOST", "WON OLD MODDED COOP OPEN PLAIN"),
            ("note:CLOSE", "LOST", "WON OLD MODDED COOP OPEN PLAIN"),
            ("note:100%", "LOST", "WON OLD MODDED COOP OPEN PLAIN"),
            ("note:1__%", "", All),
            ("computer:nowhere", "", All),
        })
        {
            Assert.Equal($"{query} -> {fits}", $"{query} -> {await FindAsync(search, query)}");
            Assert.Equal($"-{query} -> {others}", $"-{query} -> {await FindAsync(search, "-" + query)}");
        }
        Assert.Equal("COOP", await FindAsync(search, "char:silent asc:15 -endedby:big_boss"));
        Assert.Equal("WON", await FindAsync(Of(world, bob), "")); // his own, and nothing of hers

        // A filter and a text together: both must fit.
        var both = await search.SearchRunsAsync(new SearchRunsRequest { Query = "char:silent", Filter = new RunFilter { Conditions = { new Condition { Players = new NumberRange { From = 2 } } } } });
        Assert.Equal("COOP", both.Runs.Single().Run.Facts.Seed);
        Assert.Equal((7, 7), (both.RunsRead, both.RunsTotal));
        Assert.Equal(("CHARACTER.SILENT", "", 4, 1, 1), (both.Runs[0].Details.Character, both.Runs[0].Details.EndedBy, both.Runs[0].Details.Cards, both.Runs[0].Details.Relics, both.Runs[0].Details.Badges));
        var error = await Assert.ThrowsAsync<RpcException>(async () => await search.SearchRunsAsync(new SearchRunsRequest { Query = "card:bash oops" }));
        Assert.Equal(StatusCode.InvalidArgument, error.StatusCode);
        foreach (var odd in new[] { new Condition(), new Condition { Character = new Names() }, new Condition { Ascension = new NumberRange() }, new Condition { Item = new ItemMatch { Any = { "x" }, Kind = (V1.ItemKind)99 } }, new Condition { Seed = new Names { Any = { new string('x', 201) } } } })
            Assert.Equal(StatusCode.InvalidArgument, (await Assert.ThrowsAsync<RpcException>(async () => await search.SearchRunsAsync(new SearchRunsRequest { Filter = new RunFilter { Conditions = { odd } } }))).StatusCode);
    }

    [PostgresFact]
    public async Task Sorts_in_pages_that_neither_repeat_nor_skip_a_run()
    {
        await using var world = await RunWorld.StartAsync();
        var alice = await world.PlayerAsync("alice");
        // Many equal ones, and some without a value.
        for (int i = 0; i < 9; i++) await alice.RunFileAsync((Runs[0] with { Seed = "S" + i, Start = MadeUp.Noon + i * Hour, RunTime = 100 * (i % 3) }).RunFile());
        for (int i = 0; i < 3; i++) await alice.TapeAsync(new MadeUp { Seed = "T" + i, Start = MadeUp.Noon + (20 + i) * Hour, Variant = i }.Tape());
        await CatchUpAsync(world);
        var search = Of(world, alice);
        foreach (var sort in Enum.GetValues<RunSort>())
            foreach (bool ascending in new[] { false, true })
            {
                string whole = await FindAsync(search, "", sort, ascending);
                Assert.Equal(12, whole.Split(' ').Distinct().Count());
                foreach (int size in new[] { 1, 2, 5 }) Assert.Equal(whole, await FindAsync(search, "", sort, ascending, size));
            }
        Assert.StartsWith("T2 T1 T0 S8", await FindAsync(search, "", RunSort.Unspecified, ascending: false));
        string times = await FindAsync(search, "", RunSort.RunTime, ascending: false);
        Assert.Equal("S2 S5 S8", string.Join(' ', times.Split(' ')[..3].Order()));
        Assert.All(new[] { times, await FindAsync(search, "", RunSort.RunTime) }, t => Assert.Equal("T0 T1 T2", string.Join(' ', t.Split(' ')[9..].Order()))); // no time: last, whichever way

        // A token is only good for its own question.
        string token = (await search.SearchRunsAsync(new SearchRunsRequest { PageSize = 2 })).NextPageToken;
        foreach (var other in new[] { new SearchRunsRequest { Query = "asc:20" }, new SearchRunsRequest { Ascending = true }, new SearchRunsRequest { Sort = RunSort.Floor } })
        {
            other.PageToken = token;
            Assert.Equal(StatusCode.InvalidArgument, (await Assert.ThrowsAsync<RpcException>(async () => await search.SearchRunsAsync(other))).StatusCode);
        }
    }

    [PostgresFact]
    public async Task Says_on_which_floor_it_was_and_which_tape_can_be_played_from_there()
    {
        await using var world = await RunWorld.StartAsync();
        var alice = await world.PlayerAsync("alice");
        var played = Runs[0] with { Win = false };
        string run = (await alice.RunFileAsync(played.RunFile())).RunId;
        await alice.TapeAsync(played.Tape());
        await alice.TapeAsync((played with { Variant = 77, Rooms = [2] }).Tape()); // another recording that began later
        await CatchUpAsync(world);
        var tapes = (await alice.RunAsync(run)).Tapes.Select(t => t.TapeId).ToArray();
        Assert.Equal(2, tapes.Length);
        var search = Of(world, alice);

        var found = (await search.SearchRunsAsync(new SearchRunsRequest { Query = "picked:mine_1,scare met:slimes endedby:big_boss -card:bash asc:20" })).Runs.Single();
        Assert.Equal(["1 RELIC.MINE_1 1", "2 CARD.MINE_1,ENCOUNTER.SLIMES 2", "3 CARD.SCARE 1", "5 ENCOUNTER.BIG_BOSS 0"], found.Floors.Select(f => $"{f.Floor} {string.Join(',', f.What)} {f.TapeIds.Count}"));
        Assert.Equal(tapes, found.Floors[1].TapeIds); // the fullest first, as the run lists them
        Assert.Empty((await search.SearchRunsAsync(new SearchRunsRequest { Query = "asc:20" })).Runs.Single().Floors); // that is of no floor

        // The same as JSON, as the mod asks.
        using var http = new HttpClient { BaseAddress = new Uri(world.Server.Address), DefaultRequestHeaders = { Authorization = new("Bearer", alice.Token) } };
        var json = await PostAsync("/v1/runs:search", """{"query":"met:slimes","filter":{"conditions":[{"not":true,"item":{"kind":"ITEM_KIND_CARD","any":["bash"]}}]},"sort":"RUN_SORT_FLOOR","somethingNew":1}""");
        Assert.Equal((2, "ENCOUNTER.SLIMES", tapes[0]), (json.GetProperty("runs")[0].GetProperty("floors")[0].GetProperty("floor").GetInt32(), json.GetProperty("runs")[0].GetProperty("floors")[0].GetProperty("what")[0].GetString(), json.GetProperty("runs")[0].GetProperty("floors")[0].GetProperty("tapeIds")[0].GetString()));
        Assert.Equal("hm", (await PostAsync($"/v1/runs/{run}:annotate", """{"note":"hm"}""")).GetProperty("run").GetProperty("note").GetString());

        async Task<System.Text.Json.JsonElement> PostAsync(string address, string body)
        {
            var answer = await http.PostAsync(address, new StringContent(body, System.Text.Encoding.UTF8, "application/json"));
            Assert.True(answer.IsSuccessStatusCode, await answer.Content.ReadAsStringAsync());
            return System.Text.Json.JsonDocument.Parse(await answer.Content.ReadAsStringAsync()).RootElement;
        }
    }

    [PostgresFact]
    public async Task Stars_and_notes_stay_whatever_happens_to_the_files()
    {
        await using var world = await RunWorld.StartAsync();
        Player alice = await world.PlayerAsync("alice"), bob = await world.PlayerAsync("bob");
        var reading = world.Server.App.Services.GetRequiredService<FileReading>();
        reading.Tape = _ => new Inspected.NotReadYet();
        string tape = (await alice.TapeAsync(Runs[0].Tape())).RunId, file = (await alice.RunFileAsync(Runs[0].RunFile())).RunId;
        long before = (await alice.ChangesAsync()).NextAfter;
        var noted = (await alice.Runs.AnnotateRunAsync(new AnnotateRunRequest { RunId = tape, Starred = true, Note = " first\r\nline\u0007\u202E " })).Run;
        Assert.Equal((true, "first\nline"), (noted.Starred, noted.Note));
        Assert.Equal(tape, (await alice.ChangesAsync(before)).Changes.Single().Run.RunId); // her other computers hear of it
        await alice.Runs.AnnotateRunAsync(new AnnotateRunRequest { RunId = file, Note = "second" });
        Assert.False((await alice.RunAsync(file)).Starred);

        // The two turn out to be one run.
        (reading.Tape, reading.Version) = (TapeInspector.Inspect, TapeInspector.Version + 1);
        await world.Server.App.Services.GetRequiredService<RunStore>().ReadAgainAsync(default);
        var run = (await alice.ListAsync()).Single().Run;
        Assert.True(run.Starred);
        Assert.Equal(["first", "line", "", "second"], run.Note.Split('\n').OrderBy(l => l == "second").ThenBy(l => l == "")); // both, one below the other
        await alice.TrashAsync(run.RunId);
        await alice.RestoreAsync(run.RunId);
        Assert.Equal(run.Note, (await alice.RunAsync(run.RunId)).Note);

        Assert.Equal((true, ""), await Set(new AnnotateRunRequest { RunId = run.RunId, Note = "" }));
        Assert.Equal((false, ""), await Set(new AnnotateRunRequest { RunId = run.RunId, Starred = false }));
        Assert.Equal(StatusCode.InvalidArgument, (await Assert.ThrowsAsync<RpcException>(() => Set(new AnnotateRunRequest { RunId = run.RunId, Note = new string('x', 1001) }))).StatusCode);
        Assert.Equal(StatusCode.NotFound, (await Assert.ThrowsAsync<RpcException>(async () => await bob.Runs.AnnotateRunAsync(new AnnotateRunRequest { RunId = run.RunId, Starred = true }))).StatusCode);

        async Task<(bool, string)> Set(AnnotateRunRequest request) => (await alice.Runs.AnnotateRunAsync(request)).Run is var r ? (r.Starred, r.Note) : default;
    }
}
