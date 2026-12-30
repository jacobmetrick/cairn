using System.Diagnostics;
using Cairn.Server.Data;
using Cairn.Server.Runs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Cairn.Server.Tests.Postgres;

/// <summary>How long things take with many runs. Only with <c>CAIRN_MEASURE</c> set to a number of runs, as it takes a minute or two (<c>.github/workflows/server.yml</c>, by hand).</summary>
[Trait("Needs", "Postgres")]
public sealed class MeasureTests(ITestOutputHelper output)
{
    private static readonly int Runs = int.TryParse(Environment.GetEnvironmentVariable("CAIRN_MEASURE"), out int n) ? n : 0;

    [PostgresFact]
    public async Task Working_out_the_details_of_many_runs()
    {
        if (Runs == 0) return;
        await using var world = await RunWorld.StartAsync();
        var alice = await world.PlayerAsync("alice");
        // As large as a real one: some 220 items and 36 floors.
        byte[] file = MadeUpStory.Large(1).RunFile();
        string first = (await alice.RunFileAsync(file)).RunId;
        var details = world.Server.App.Services.GetRequiredService<RunDetails>();
        await details.CatchUpAsync(default);
        await world.Database.SqlAsync($"""
            with more as (select gen_random_uuid() as id, n from generate_series(1, {Runs}) n)
            insert into runs (run_id, user_id, change_number, seed, start_time, characters, player_count, ascension, game_mode, custom, acts, modifiers, result, list_time, details_by)
            select id, r.user_id, 1000 + n, 'M' || n, r.start_time + n * interval '1 hour', r.characters, 1, n % 21, 'standard', false, r.acts, r.modifiers, 1 + n % 2, r.start_time + n * interval '1 hour', 0 from more, runs r where r.run_id = '{first}'
            """);
        await world.Database.SqlAsync($"""
            update users set change_counter = 1000 + {Runs};
            """);
        // Every run gets the same stored file: only the reading and writing is measured.
        await world.Database.SqlAsync("""
            alter table run_files drop constraint fk_run_files_user_files_user_id_sha256; drop index ix_run_files_user_id_sha256;
            insert into run_files (run_file_id, user_id, run_id, sha256, file_name, origin, not_mine, uploaded_at, read_by) select gen_random_uuid(), r.user_id, r.run_id, f.sha256, f.file_name, 1, false, now(), f.read_by from runs r, run_files f where r.details_by = 0;
            """);
        var watch = Stopwatch.StartNew();
        var work = details.CatchUpAsync(default);
        var uploads = new List<double>();
        while (!work.IsCompleted)
        {
            var one = Stopwatch.StartNew();
            await alice.TapeAsync(new MadeUp { Seed = "LIVE" + uploads.Count, Variant = uploads.Count }.Tape());
            uploads.Add(one.Elapsed.TotalMilliseconds);
            await Task.WhenAny(work, Task.Delay(250));
        }
        int count = await work;
        uploads.Sort();
        output.WriteLine($"{count} runs in {watch.Elapsed.TotalSeconds:0.0} s, {watch.Elapsed.TotalMilliseconds / count:0.0} ms each; {uploads.Count} uploads meanwhile: median {uploads[uploads.Count / 2]:0} ms, slowest {uploads[^1]:0} ms");
        output.WriteLine($"items {await world.Database.SqlAsync("select count(*) from run_items")}, with indexes {await world.Database.SqlAsync("select pg_size_pretty(pg_total_relation_size('run_items'))")}; rooms {await world.Database.SqlAsync("select pg_size_pretty(pg_total_relation_size('run_rooms'))")}");
        Assert.Equal(0L, await world.Database.SqlAsync("select count(*) from runs where details_by = 0"));

        await world.Database.SqlAsync("update run_items set what = 'CARD.RARE' where kind = 1 and how = 1 and number = 1 and abs(hashtext(run_id::text)) % 50 = 0"); // a card of one run in fifty
        var search = Cairn.Cli.ServerConnection.Open(world.Server.Address, true, alice.Token).Search;
        foreach (string query in new[]
        {
            "", "char:ironclad", "asc:15-20 result:win", "card:rare", "-card:rare", "card:strike", "card:nothing", "skipped:left*", "picked:mine_1 -card:rare asc:20 met:slimes", "met:ambush*", "endedby:big_boss", "note:x", "tape:no", "had:mine_1,rare", "seed:m123*",
        })
            foreach (var sort in new[] { V1.RunSort.Date, V1.RunSort.Relics })
            {
                var request = new V1.SearchRunsRequest { Query = query, Sort = sort, PageSize = 50 };
                await search.SearchRunsAsync(request);
                var times = new List<double>();
                V1.SearchRunsResponse? found = null;
                for (int i = 0; i < 5; i++)
                {
                    var one = Stopwatch.StartNew();
                    found = await search.SearchRunsAsync(request);
                    times.Add(one.Elapsed.TotalMilliseconds);
                }
                times.Sort();
                output.WriteLine($"{times[2],6:0} ms  {sort,-6} {query} ({found!.Runs.Count}{(found.NextPageToken.Length > 0 ? "+" : "")})");
            }
        foreach (string query in new[] { "", "asc:20" })
            foreach (var by in Enum.GetValues<V1.StatisticsBy>().Skip(1))
            {
                var request = new V1.GetStatisticsRequest { By = by, Query = query };
                var times = new List<double>();
                for (int i = 0; i < 4; i++)
                {
                    var one = Stopwatch.StartNew();
                    await search.GetStatisticsAsync(request);
                    if (i > 0) times.Add(one.Elapsed.TotalMilliseconds);
                }
                times.Sort();
                output.WriteLine($"{times[1],6:0} ms  statistics by {by} {query}");
            }
    }
}

internal static class MadeUpStory
{
    /// <summary>A run of 48 floors with as many cards and choices as an ordinary one.</summary>
    public static MadeUp Large(int variant) => new() { Story = true, Repeats = 10, Variant = variant, Seed = "LARGE" + variant };
}
