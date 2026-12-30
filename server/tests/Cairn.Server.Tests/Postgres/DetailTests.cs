using Cairn.Server.Runs;
using Cairn.V1;
using Microsoft.Extensions.DependencyInjection;
using Player = Cairn.Server.Tests.Postgres.RunWorld.Player;
using RunDetails = Cairn.Server.Runs.RunDetails;

namespace Cairn.Server.Tests.Postgres;

/// <summary>What search and statistics are fed from: worked out from the files in the background, and never anybody's news.</summary>
[Trait("Needs", "Postgres")]
public sealed class DetailTests
{
    private static MadeUp Solo(int variant = 0) => new() { Story = true, Seed = "SOLO" + variant, Variant = variant };
    /// <summary>A co-op run of the accounts 76561190000000000 and …1, listed the other way round in its run file.</summary>
    private static MadeUp Coop(int hour, int seat = 1) => MadeUp.Coop(seat, MadeUp.Noon + hour * 3600) with { Story = true, Turned = true, Seed = "COOP" + hour, Variant = hour * 10 + seat };

    private static T Get<T>(RunWorld world) where T : notnull => world.Server.App.Services.GetRequiredService<T>();
    private static Task CatchUpAsync(RunWorld world) => Get<RunDetails>(world).CatchUpAsync(default);

    /// <summary>For each run, by its seed: how the seat is known, the user's character and how many items and rooms.</summary>
    private static async Task<string> ShowAsync(RunWorld world)
    {
        await CatchUpAsync(world);
        return (string)(await world.Database.SqlAsync("""
            select coalesce(string_agg(format('%s:%s:%s:%s/%s', r.seed, d.seat_from, right(coalesce(d.character, '-'), 6), (select count(*) from run_items i where i.run_id = r.run_id), (select count(*) from run_rooms m where m.run_id = r.run_id)), ' ' order by r.seed, r.run_id), '')
            from runs r left join run_details d on d.run_id = r.run_id
            """))!;
    }

    private const string Known = "3:NCLAD:18/6", Tape = "2:NCLAD:18/6", Open = "0:-:0/6";
    private static string Line(string seed, string what) => seed + ":" + what.Replace("NCLAD", "ONCLAD");

    [PostgresFact]
    public async Task Details_follow_a_runs_files_and_go_with_it()
    {
        await using var world = await RunWorld.StartAsync();
        var alice = await world.PlayerAsync("alice");
        string old = (await alice.TapeAsync((Solo() with { Story = false }).Tape())).RunId; // from an older Recorder: no account of the run in it
        Assert.Equal("SOLO0:1:-:0/0", await ShowAsync(world));
        await alice.RunFileAsync(Solo().RunFile("by the mod"), RunFileOrigin.Mod);
        Assert.Equal("SOLO0:1:ONCLAD:18/6", await ShowAsync(world));
        Assert.Equal(RegisterOutcome.Replaced, (await alice.RunFileAsync(Encoding("CARD.LEFT_ONE", "CARD.STRIKE"))).Outcome);
        Assert.Equal("SOLO0:1:ONCLAD:18/6", await ShowAsync(world));
        Assert.Equal(0L, await world.Database.SqlAsync("select count(*) from run_items where what = 'CARD.LEFT_ONE'")); // the game's own file now

        // The same from a tape alone.
        await alice.TapeAsync(Solo(1).Tape());
        Assert.Equal("SOLO0:1:ONCLAD:18/6 SOLO1:1:ONCLAD:18/6", await ShowAsync(world));
        Assert.Equal((4, 1, 1), ((int)(await world.Database.SqlAsync("select cards from run_details limit 1"))!, (int)(await world.Database.SqlAsync("select relics from run_details limit 1"))!, (int)(await world.Database.SqlAsync("select badges from run_details limit 1"))!));

        await alice.PurgeAsync(old);
        Assert.Equal("SOLO1:1:ONCLAD:18/6", await ShowAsync(world));
        Assert.Equal(18L, await world.Database.SqlAsync("select count(*) from run_items"));

        static byte[] Encoding(string from, string to) => System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(Solo().RunFile()).Replace(from, to));
    }

    [PostgresFact]
    public async Task Working_out_details_is_no_news_and_can_be_done_again()
    {
        await using var world = await RunWorld.StartAsync();
        Player alice = await world.PlayerAsync("alice"), bob = await world.PlayerAsync("bob");
        await alice.TapeAsync(Coop(0).Tape());
        await bob.TapeAsync(Coop(0, 2).Tape());
        for (int i = 0; i < 3; i++) await alice.RunFileAsync(Solo(i).RunFile());
        string before = await ShowAsync(world);
        long number = (await alice.ChangesAsync()).NextAfter, bobs = (await bob.ChangesAsync()).NextAfter;

        Get<RunDetails>(world).Version++; // an update that reads more
        await using (var db = await Get<Microsoft.EntityFrameworkCore.IDbContextFactory<Data.CairnDb>>(world).CreateDbContextAsync())
        {
            var user = (Guid)(await world.Database.SqlAsync("select user_id from users where display_name = 'alice'"))!;
            Assert.Equal((0, 4), await Get<RunDetails>(world).ProgressAsync(db, user, default));
            Assert.Equal(before, await ShowAsync(world));
            Assert.Equal((4, 4), await Get<RunDetails>(world).ProgressAsync(db, user, default));
        }
        // And one that reads the files themselves again: what the API shows stays the same, so nobody hears of it.
        Get<FileReading>(world).Version++;
        Assert.Equal(5, await Get<RunStore>(world).ReadAgainAsync(default));
        Assert.Equal(before, await ShowAsync(world));
        Assert.Equal((number, bobs), ((await alice.ChangesAsync()).NextAfter, (await bob.ChangesAsync()).NextAfter));

        // If it learns something, exactly those who see it hear of it.
        var reading = Get<FileReading>(world);
        var inspect = reading.RunFile;
        reading.RunFile = f => inspect(f) is Inspected.ReadRunFile { Facts.Seed: "SOLO1" } read ? read with { Facts = read.Facts with { Floor = 7 } } : inspect(f);
        reading.Version++;
        await Get<RunStore>(world).ReadAgainAsync(default);
        var news = await alice.ChangesAsync(number);
        Assert.Equal(("SOLO1", 7), (news.Changes.Single().Run.Facts.Seed, news.Changes.Single().Run.Facts.Floor));
        Assert.Empty((await bob.ChangesAsync(bobs)).Changes);
    }

    [PostgresFact]
    public async Task One_bad_file_does_not_stop_the_others()
    {
        await using var world = await RunWorld.StartAsync();
        var alice = await world.PlayerAsync("alice");
        for (int i = 0; i < 4; i++) await alice.TapeAsync(Solo(i).Tape());
        await CatchUpAsync(world);
        var reading = Get<FileReading>(world);
        int calls = 0;
        reading.Tape = f => ++calls == 2 ? throw new InvalidOperationException("something nobody thought of") : TapeInspector.Inspect(f);
        reading.Version++;
        Assert.Equal(3, await Get<RunStore>(world).ReadAgainAsync(default));
        Assert.Equal(1, await Get<RunStore>(world).ReadAgainAsync(default)); // the next start
    }

    [PostgresFact]
    public async Task A_coop_run_file_finds_its_player_through_another_run_in_whatever_order_they_come()
    {
        await using var world = await RunWorld.StartAsync();
        var alice = await world.PlayerAsync("alice");
        await alice.RunFileAsync(Coop(0).RunFile());
        Assert.Equal(Line("COOP0", Open), await ShowAsync(world)); // it could be either
        await alice.TapeAsync(Coop(1).Tape());
        Assert.Equal($"{Line("COOP0", Open)} {Line("COOP1", Tape)}", await ShowAsync(world)); // stand-ins name nobody
        string teaches = (await alice.RunFileAsync(Coop(1).RunFile())).RunId;
        string all = $"{Line("COOP0", Known)} {Line("COOP1", Tape)}";
        Assert.Equal(all, await ShowAsync(world));
        await alice.RunFileAsync(Coop(2).RunFile());
        Assert.Equal($"{all} {Line("COOP2", Known)}", await ShowAsync(world));

        // Not hers after all: what it taught is forgotten.
        var run = await alice.RunAsync(teaches);
        foreach (bool runFile in new[] { false, true })
        {
            var mark = runFile ? new SetMineRequest { RunFileIds = { run.RunFile.RunFileId } } : new SetMineRequest { TapeIds = { run.Tapes.Single().TapeId } };
            foreach (bool notMine in new[] { true, false })
            {
                mark.NotMine = notMine;
                await alice.Runs.SetMineAsync(mark);
                string shown = await ShowAsync(world);
                Assert.StartsWith(Line("COOP0", notMine ? Open : Known), shown);
                Assert.EndsWith(Line("COOP2", notMine ? Open : Known), shown);
            }
        }
        await alice.TrashAsync(teaches);
        Assert.StartsWith(Line("COOP0", Open), await ShowAsync(world));
        await alice.RestoreAsync(teaches);
        Assert.StartsWith(Line("COOP0", Known), await ShowAsync(world));
        await alice.PurgeAsync(teaches);
        Assert.Equal($"{Line("COOP0", Open)} {Line("COOP2", Open)}", await ShowAsync(world));
    }

    [PostgresFact]
    public async Task A_user_may_have_two_accounts_but_not_two_seats()
    {
        await using var world = await RunWorld.StartAsync();
        var alice = await world.PlayerAsync("alice");
        ulong first = 76561190000000000, other = 76561190000000077;
        await alice.TapeAsync(Coop(1).Tape());
        await alice.RunFileAsync(Coop(1).RunFile());
        // A tape from before stand-ins names its player itself: her second account, in the other seat.
        await alice.TapeAsync((Coop(2, 2) with { Players = [first + 5, other], Capabilities = [1, 2, 3, 4, 5, 7] }).Tape());
        await CatchUpAsync(world);
        await alice.RunFileAsync((Coop(3) with { Accounts = [first, first + 9] }).RunFile());
        await alice.RunFileAsync((Coop(4) with { Accounts = [first + 9, other] }).RunFile());
        await alice.RunFileAsync((Coop(5) with { Accounts = [first, other] }).RunFile()); // both hers: nobody can say
        string shown = await ShowAsync(world);
        Assert.Contains(Line("COOP3", Known), shown);
        Assert.Contains("COOP4:3:SILENT:18/6", shown);
        Assert.Contains(Line("COOP5", Open), shown);

        // No account ID is anywhere in the database, whichever way it is written.
        foreach (string id in new[] { first.ToString(), other.ToString() })
            foreach (string table in new[] { "run_files", "tapes", "run_details", "run_items", "runs" })
                Assert.Equal(0L, await world.Database.SqlAsync($"select count(*) from {table} t where t::text like '%{id}%'"));
    }

    [PostgresFact]
    public async Task Two_entries_that_become_one_keep_one_set_of_details()
    {
        await using var world = await RunWorld.StartAsync();
        var alice = await world.PlayerAsync("alice");
        var reading = Get<FileReading>(world);
        reading.Tape = _ => new Inspected.NotReadYet();
        await alice.TapeAsync(Solo().Tape());
        await alice.RunFileAsync(Solo().RunFile());
        Assert.Equal(2L, await world.Database.SqlAsync("select count(*) from runs"));
        await CatchUpAsync(world);
        (reading.Tape, reading.Version) = (TapeInspector.Inspect, TapeInspector.Version + 1);
        await Get<RunStore>(world).ReadAgainAsync(default);
        Assert.Equal("SOLO0:1:ONCLAD:18/6", await ShowAsync(world));
        Assert.Equal(18L, await world.Database.SqlAsync("select count(*) from run_items"));
    }
}
