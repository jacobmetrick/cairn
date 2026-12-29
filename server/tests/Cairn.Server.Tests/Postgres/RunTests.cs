using Cairn.Server.Files;
using Cairn.Server.Runs;
using Cairn.V1;
using Google.Protobuf.WellKnownTypes;
using Google.Rpc;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using static Cairn.V1.RegisterOutcome;
using FileState = Cairn.V1.FileState;

namespace Cairn.Server.Tests.Postgres;

[Trait("Needs", "Postgres")]
public sealed class RunTests
{
    // ---- Registering ----

    [PostgresFact]
    public async Task A_tape_becomes_a_run()
    {
        await using var world = await RunWorld.StartAsync();
        var alice = await world.PlayerAsync("alice");
        byte[] tape = new MadeUp().Tape();
        var added = await alice.TapeAsync(tape, "2025 run.cairn");
        Assert.Equal(Added, added.Outcome);
        Assert.Equal(AlreadyThere, (await alice.TapeAsync(tape)).Outcome);

        var run = await alice.RunAsync(added.RunId);
        Assert.Equal(("SEED1", "CHARACTER.IRONCLAD", RunResult.Victory, 48), (run.Facts.Seed, run.Facts.Characters.Single(), run.Facts.Result, run.Facts.Floor));
        var its = run.Tapes.Single();
        Assert.Equal(("2025 run.cairn", RunWorld.Player.Hash(tape), TapeState.Read, false), (its.FileName, its.File.Sha256, its.State, its.HasSeat));
        Assert.Equal(added.RunId, (await alice.ListAsync()).Single().Run.RunId);
    }

    [PostgresFact]
    public async Task One_bad_file_does_not_stop_the_others()
    {
        await using var world = await RunWorld.StartAsync();
        var alice = await world.PlayerAsync("alice");
        byte[] good = new MadeUp().Tape(), junk = [1, 2, 3], open = new MadeUp { Seed = "OPEN" }.Tape(closed: false);
        byte[] damaged = (byte[])good.Clone();
        damaged[good.Length / 2] ^= 0xFF;
        foreach (byte[] file in new[] { good, junk, open, damaged }) await alice.PutAsync(file);
        var request = new RegisterTapesRequest();
        foreach (var (file, name) in new[] { (junk, "a.cairn"), (open, "b.cairn"), (damaged, "c.cairn"), (good, "../d.cairn"), (new MadeUp { Seed = "NEVER SENT" }.Tape(), "e.cairn"), (good, "f.cairn") })
            request.Tapes.Add(new RegisterTape { Sha256 = RunWorld.Player.Hash(file), FileName = name });
        request.Tapes.Add(new RegisterTape { Sha256 = "nonsense", FileName = "g.cairn" });
        var results = (await alice.Runs.RegisterTapesAsync(request)).Results.Select(r => r.Outcome);
        Assert.Equal([Broken, Unfinished, Broken, BadName, NotSent, Added, NotSent], results);
        Assert.Equal(2L, await world.Database.SqlAsync("select count(*) from upload_problems"));
        Assert.Single(await alice.ListAsync());
    }

    [PostgresFact]
    public async Task A_better_compressed_copy_takes_the_place_of_the_first()
    {
        await using var world = await RunWorld.StartAsync();
        var alice = await world.PlayerAsync("alice");
        byte[] first = new MadeUp().Tape(), better = new MadeUp().Tape(recompressed: true);
        string run = (await alice.TapeAsync(first)).RunId;
        Assert.Equal(FileState.Needed, await alice.StateAsync(better));
        var replaced = await alice.TapeAsync(better);
        Assert.Equal((Replaced, run), (replaced.Outcome, replaced.RunId));
        Assert.Equal(RunWorld.Player.Hash(better), (await alice.RunAsync(run)).Tapes.Single().File.Sha256);
        Assert.Equal(FileState.Registered, await alice.StateAsync(first)); // not worth sending any more
        Assert.Equal(AlreadyThere, (await alice.TapeAsync(first)).Outcome);
        Assert.Equal(Counted(better), await UsedAsync(world, alice)); // the lesser copy no longer counts
    }

    [PostgresFact]
    public async Task The_games_own_run_file_wins_over_the_mods_in_either_order()
    {
        await using var world = await RunWorld.StartAsync();
        byte[] original = new MadeUp().RunFile(), mods = new MadeUp().RunFile("written by the mod");
        foreach (bool modFirst in new[] { true, false })
        {
            var player = await world.PlayerAsync(modFirst ? "alice" : "bob");
            string run = (await player.TapeAsync(new MadeUp().Tape())).RunId;
            var one = modFirst ? await player.RunFileAsync(mods, RunFileOrigin.Mod) : await player.RunFileAsync(original);
            var two = modFirst ? await player.RunFileAsync(original) : await player.RunFileAsync(mods, RunFileOrigin.Mod);
            Assert.Equal((Added, modFirst ? Replaced : AlreadyThere), (one.Outcome, two.Outcome));
            Assert.Equal((run, run), (one.RunId, two.RunId));
            var file = (await player.RunAsync(run)).RunFile;
            Assert.Equal((RunWorld.Player.Hash(original), RunFileOrigin.Original), (file.File.Sha256, file.Origin));
        }
    }

    [PostgresFact]
    public async Task Tapes_from_a_newer_Recorder_are_kept_and_read_after_an_update()
    {
        await using var world = await RunWorld.StartAsync();
        var alice = await world.PlayerAsync("alice");
        var reading = world.Server.App.Services.GetRequiredService<FileReading>();
        reading.Tape = _ => new Inspected.NotReadYet();
        var newer = await alice.TapeAsync(new MadeUp().Tape());
        Assert.Equal(AddedNotRead, newer.Outcome);
        var unread = await alice.RunAsync(newer.RunId);
        Assert.Null(unread.Facts);
        Assert.Equal(TapeState.NotReadYet, unread.Tapes.Single().State);
        string history = (await alice.RunFileAsync(new MadeUp().RunFile())).RunId;
        Assert.NotEqual(newer.RunId, history);

        (reading.Tape, reading.Version) = (TapeInspector.Inspect, TapeInspector.Version + 1);
        await world.Server.App.Services.GetRequiredService<RunStore>().ReadAgainAsync(default);
        var run = (await alice.ListAsync()).Single().Run; // the two were one run all along
        Assert.Equal((TapeState.Read, "SEED1", 2712), (run.Tapes.Single().State, run.Facts.Seed, run.Facts.RunTimeSeconds));
        Assert.NotNull(run.RunFile);
    }

    [PostgresFact]
    public async Task A_broken_file_is_read_once_however_often_it_is_registered()
    {
        await using var world = await RunWorld.StartAsync();
        var alice = await world.PlayerAsync("alice");
        int reads = 0;
        world.Server.App.Services.GetRequiredService<FileReading>().Tape = f => { reads++; return TapeInspector.Inspect(f); };
        await alice.PutAsync([1, 2, 3]);
        var request = new RegisterTapesRequest();
        for (int i = 0; i < 50; i++) request.Tapes.Add(new RegisterTape { Sha256 = RunWorld.Player.Hash([1, 2, 3]), FileName = "a.cairn" });
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => alice.Runs.RegisterTapesAsync(request).ResponseAsync));
        Assert.All(results.SelectMany(r => r.Results), r => Assert.Equal(Broken, r.Outcome));
        Assert.Equal(1, reads);
        Assert.Equal(1L, await world.Database.SqlAsync("select count(*) from upload_problems"));
    }

    // ---- Grouping ----

    [PostgresFact]
    public async Task Seats_of_one_coop_run_find_each_other_and_two_groups_on_one_seed_do_not()
    {
        await using var world = await RunWorld.StartAsync();
        var (alice, bob, carol) = (await world.PlayerAsync("alice"), await world.PlayerAsync("bob"), await world.PlayerAsync("carol"));
        string a = (await alice.TapeAsync(MadeUp.Coop(1).Tape())).RunId;
        string b = (await bob.TapeAsync(MadeUp.Coop(2, MadeUp.Noon + 240).Tape())).RunId; // his clock is 4 minutes ahead
        await carol.TapeAsync(MadeUp.Coop(2, MadeUp.Noon + 8 * 3600).Tape()); // the same seed, that evening
        Assert.NotEqual(a, b);

        var hers = await alice.RunAsync(a);
        Assert.Equal(("bob", 2), (hers.OtherSeats.Single().User.DisplayName, hers.OtherSeats.Single().Seat));
        Assert.Equal("alice", (await bob.RunAsync(b)).OtherSeats.Single().User.DisplayName);
        Assert.Empty((await carol.ListAsync()).Single().Run.OtherSeats);

        // Seeing it is all: neither the run nor its file can be had.
        Assert.Equal(StatusCode.NotFound, (await Assert.ThrowsAsync<RpcException>(() => alice.RunAsync(b))).StatusCode);
        var (status, _) = await world.Server.CallAsync(HttpMethod.Get, "/v1/files/" + (await bob.RunAsync(b)).Tapes.Single().File.Sha256, null, alice.Token);
        Assert.Equal(404, status);

        await bob.TrashAsync(b);
        Assert.Empty((await alice.RunAsync(a)).OtherSeats);
    }

    [PostgresFact]
    public async Task Both_seats_uploaded_by_one_user_are_one_run_and_a_friends_tape_is_not_mine()
    {
        await using var world = await RunWorld.StartAsync();
        var (alice, bob) = (await world.PlayerAsync("alice"), await world.PlayerAsync("bob"));
        string run = (await alice.TapeAsync(MadeUp.Coop(1).Tape())).RunId;
        Assert.Equal(run, (await alice.TapeAsync(MadeUp.Coop(2, MadeUp.Noon + 60).Tape(), notMine: true)).RunId);
        string his = (await bob.TapeAsync(MadeUp.Coop(2, MadeUp.Noon + 60).Tape())).RunId;

        var tapes = (await alice.RunAsync(run)).Tapes;
        Assert.Equal([(1, false), (2, true)], tapes.Select(t => (t.Seat, t.NotMine)).Order());
        Assert.Equal(1, (await bob.RunAsync(his)).OtherSeats.Single().Seat); // not his own seat, which alice only has a copy of

        var mark = await alice.Runs.SetMineAsync(new SetMineRequest { TapeIds = { tapes.Single(t => t.NotMine).TapeId, Guid.NewGuid().ToString(), "x" }, NotMine = false });
        Assert.Equal(2, mark.NotFoundIds.Count);
        Assert.DoesNotContain((await alice.RunAsync(run)).Tapes, t => t.NotMine);
    }

    [PostgresFact]
    public async Task Made_up_seats_do_not_fill_a_teammates_answers()
    {
        await using var world = await RunWorld.StartAsync();
        var (alice, bob) = (await world.PlayerAsync("alice"), await world.PlayerAsync("bob"));
        string run = (await alice.TapeAsync(MadeUp.Coop(1).Tape())).RunId;
        for (int seat = 1; seat <= 6; seat++) await bob.TapeAsync((MadeUp.Coop(1) with { Players = [1, 2, 3, 4, 5, 6], Seat = seat, Variant = 20 + seat }).Tape());
        Assert.Single((await alice.RunAsync(run)).OtherSeats);
        Assert.All((await bob.ListAsync()).Single().Run.Tapes, t => Assert.True(!t.HasSeat || t.Seat <= 2));
    }

    [PostgresFact]
    public async Task A_coop_file_between_two_entries_joins_them()
    {
        await using var world = await RunWorld.StartAsync();
        var alice = await world.PlayerAsync("alice");
        string one = (await alice.TapeAsync(MadeUp.Coop(1).Tape())).RunId;
        string two = (await alice.TapeAsync(MadeUp.Coop(2, MadeUp.Noon + 20 * 60).Tape(), notMine: true)).RunId;
        Assert.NotEqual(one, two);
        long before = (await alice.ChangesAsync()).NextAfter;
        string joined = (await alice.TapeAsync((MadeUp.Coop(1, MadeUp.Noon + 10 * 60) with { Variant = 9 }).Tape())).RunId;
        var run = (await alice.ListAsync()).Single().Run;
        Assert.Equal((joined, 3), (run.RunId, run.Tapes.Count));
        var gone = (await alice.ChangesAsync(before)).Changes.Single(c => c.WhatCase == Change.WhatOneofCase.Purged).Purged;
        Assert.Equal((joined == one ? two : one, joined), (gone.RunId, gone.MergedIntoRunId));
    }

    [PostgresFact]
    public async Task Two_solo_runs_of_one_seed_stay_two_and_reading_all_again_changes_no_group()
    {
        await using var world = await RunWorld.StartAsync();
        var alice = await world.PlayerAsync("alice");
        foreach (int hour in new[] { 0, 2 })
        {
            var played = new MadeUp { Start = MadeUp.Noon + hour * 3600, Variant = hour };
            await alice.TapeAsync(played.Tape());
            await alice.RunFileAsync(played.RunFile());
        }
        await alice.TapeAsync(MadeUp.Coop(1).Tape());
        await alice.RunFileAsync(MadeUp.Coop(1).RunFile());
        string before = await GroupsAsync();
        Assert.Equal(3, (await alice.ListAsync()).Length);

        world.Server.App.Services.GetRequiredService<FileReading>().Version++;
        Assert.Equal(6, await world.Server.App.Services.GetRequiredService<RunStore>().ReadAgainAsync(default));
        Assert.Equal(before, await GroupsAsync());

        async Task<string> GroupsAsync() => string.Join('\n', (await alice.ListAsync()).Select(r => $"{r.Run.RunId} {r.Run.Facts} {r.Run.Tapes.Single().TapeId} {r.Run.RunFile.RunFileId}"));
    }

    // ---- Branches ----

    [PostgresFact]
    public async Task Branches_are_listed_below_their_first_run_in_whatever_order_they_come()
    {
        await using var world = await RunWorld.StartAsync();
        byte[] source = new MadeUp().Tape(), child = new MadeUp().Branch(source, "source.cairn"), grandchild = new MadeUp().Branch(child, "child.cairn", 2);
        var files = new[] { (source, "source.cairn"), (child, "child.cairn"), (grandchild, "grandchild.cairn") };
        foreach (int[] order in new[] { [0, 1, 2], [2, 1, 0], new[] { 1, 0, 2 } })
        {
            var player = await world.PlayerAsync("p" + string.Concat(order));
            foreach (int i in order) Assert.Equal(Added, (await player.TapeAsync(files[i].Item1, files[i].Item2)).Outcome);
            var listed = (await player.ListAsync()).Single();
            Assert.Null(listed.Run.Branch);
            Assert.Equal(["grandchild.cairn", "child.cairn"], listed.Branches.Select(b => b.Tapes.Single().FileName));
            Assert.Equal(listed.Run.RunId, listed.Branches[1].Branch.SourceRunId);
            Assert.Equal(listed.Branches[1].RunId, listed.Branches[0].Branch.SourceRunId);

            await player.TrashAsync(listed.Run.RunId); // the branches stay, on their own
            Assert.Equal(2, (await player.ListAsync()).Length);
            await player.RestoreAsync(listed.Run.RunId);
            Assert.Single(await player.ListAsync());

            long before = (await player.ChangesAsync()).NextAfter;
            await player.PurgeAsync(listed.Run.RunId);
            var left = (await player.ListAsync()).Single(); // the chain keeps together
            Assert.Equal(("child.cairn", "grandchild.cairn", ""), (left.Run.Tapes.Single().FileName, left.Branches.Single().Tapes.Single().FileName, left.Run.Branch.SourceRunId));
            Assert.Contains((await player.ChangesAsync(before)).Changes, c => c.Run?.RunId == left.Run.RunId); // clients hear that its source is gone
        }
    }

    [PostgresFact]
    public async Task A_branch_of_a_tape_that_grew_later_is_found_by_name_and_seed()
    {
        await using var world = await RunWorld.StartAsync();
        var alice = await world.PlayerAsync("alice");
        byte[] source = new MadeUp().Tape();
        await alice.TapeAsync(new MadeUp().Branch(source, "source.cairn", otherHash: new byte[32]), "branch.cairn");
        await alice.TapeAsync(new MadeUp { Seed = "OTHER" }.Tape(), "source.cairn"); // the name alone is not enough
        Assert.Equal(2, (await alice.ListAsync()).Length);
        await alice.TapeAsync(source, "source.cairn");
        Assert.Contains(await alice.ListAsync(), r => r.Run.Facts.Seed == "SEED1" && r.Branches.Count == 1);
    }

    // ---- Lists ----

    [PostgresFact]
    public async Task Pages_stay_right_while_new_runs_arrive()
    {
        await using var world = await RunWorld.StartAsync();
        var alice = await world.PlayerAsync("alice");
        for (int i = 0; i < 7; i++) await alice.TapeAsync(new MadeUp { Seed = "S" + i, Start = MadeUp.Noon + i * 60 }.Tape());
        var seen = new List<string>();
        var request = new ListRunsRequest { PageSize = 3 };
        do
        {
            var page = await alice.Runs.ListRunsAsync(request);
            seen.AddRange(page.Runs.Select(r => r.Run.Facts.Seed));
            request.PageToken = page.NextPageToken;
            await alice.TapeAsync(new MadeUp { Seed = "NEW" + seen.Count, Start = MadeUp.Noon + 90_000 + seen.Count }.Tape());
        } while (request.PageToken.Length > 0);
        Assert.Equal(["S6", "S5", "S4", "S3", "S2", "S1", "S0"], seen);

        foreach (string token in new[] { "nonsense", "!!", (await alice.Runs.ListRunsAsync(new ListRunsRequest { PageSize = 1 })).NextPageToken })
            Assert.Equal(StatusCode.InvalidArgument, (await Assert.ThrowsAsync<RpcException>(async () => await alice.Runs.ListRunsAsync(new ListRunsRequest { Trash = true, PageToken = token }))).StatusCode);
    }

    // ---- Syncing ----

    [PostgresFact]
    public async Task Changes_tell_each_run_once_as_it_is_now()
    {
        await using var world = await RunWorld.StartAsync();
        var alice = await world.PlayerAsync("alice");
        string one = (await alice.TapeAsync(new MadeUp().Tape())).RunId, two = (await alice.TapeAsync(new MadeUp { Seed = "TWO" }.Tape())).RunId;
        await alice.TrashAsync(one);
        await alice.PurgeAsync(two);
        var all = await alice.ChangesAsync();
        Assert.Equal(2, all.Changes.Count);
        Assert.Equal(one, all.Changes[0].Run.RunId);
        Assert.NotNull(all.Changes[0].Run.TrashTime);
        Assert.Equal((two, ""), (all.Changes[1].Purged.RunId, all.Changes[1].Purged.MergedIntoRunId));
        Assert.Equal(world.Server.App.Services.GetRequiredService<ServerIdentity>().Id.ToString(), all.ServerId);
        Assert.Empty((await alice.ChangesAsync(all.NextAfter)).Changes);

        var first = await alice.ChangesAsync(0, 1);
        Assert.Equal((true, all.Changes[0].Number), (first.More, first.NextAfter));
        var e = await Assert.ThrowsAsync<RpcException>(() => alice.ChangesAsync(all.NextAfter + 1));
        Assert.Equal("AFTER_TOO_HIGH", e.GetRpcStatus()!.GetDetail<ErrorInfo>()!.Reason);
    }

    [PostgresFact]
    public async Task A_client_that_reads_during_many_uploads_misses_nothing()
    {
        await using var world = await RunWorld.StartAsync();
        var (alice, bob) = (await world.PlayerAsync("alice"), await world.PlayerAsync("bob"));
        using var done = new CancellationTokenSource();
        var known = new Dictionary<string, int>();
        long after = 0;
        var reader = Task.Run(async () =>
        {
            for (bool last = false; ;)
            {
                var part = await alice.ChangesAsync(after, 5);
                foreach (var change in part.Changes)
                    if (change.Run is { } run) known[run.RunId] = run.OtherSeats.Count; else known.Remove(change.Purged.RunId);
                after = part.NextAfter;
                if (part.More) continue;
                if (last) return;
                last = done.IsCancellationRequested;
            }
        });
        // Alice and bob upload their seats of the same runs at the same moment, over several connections.
        await Task.WhenAll(Enumerable.Range(0, 24).SelectMany(i => new[]
        {
            Task.Run(() => alice.TapeAsync((MadeUp.Coop(1) with { Seed = "C" + i }).Tape())),
            Task.Run(() => bob.TapeAsync((MadeUp.Coop(2, MadeUp.Noon + 30) with { Seed = "C" + i }).Tape())),
        }));
        await done.CancelAsync();
        await reader;
        var now = (await alice.ListAsync()).ToDictionary(r => r.Run.RunId, r => r.Run.OtherSeats.Count);
        Assert.Equal(24, now.Count);
        Assert.All(now.Values, seats => Assert.Equal(1, seats));
        Assert.Equal(now.OrderBy(p => p.Key), known.OrderBy(p => p.Key));
    }

    // ---- The trash, and deleting for good ----

    [PostgresFact]
    public async Task Trash_can_be_taken_back_until_it_is_emptied()
    {
        await using var world = await RunWorld.StartAsync();
        var alice = await world.PlayerAsync("alice");
        byte[] tape = new MadeUp().Tape();
        string run = (await alice.TapeAsync(tape)).RunId, other = (await alice.TapeAsync(new MadeUp { Seed = "TWO" }.Tape())).RunId;
        await alice.TrashAsync(run);
        Assert.Equal(run, (await alice.ListAsync(trash: true)).Single().Run.RunId);
        Assert.Equal((FileState.InTrash, InTrash), (await alice.StateAsync(tape), (await alice.TapeAsync(tape)).Outcome));
        Assert.Equal((InTrash, run), Pair(await alice.RunFileAsync(new MadeUp().RunFile()))); // more of the same run goes there too
        var me = (await world.Server.CallAsync(HttpMethod.Get, "/v1/me", null, alice.Token)).Json!["storage"]!;
        Assert.Equal((Counted(tape) + Counted(new MadeUp().RunFile())).ToString(), (string?)me["trashBytes"]);

        await alice.RestoreAsync(run);
        Assert.Equal(2, (await alice.ListAsync()).Length);

        await alice.TrashAsync(run);
        var seen = Timestamp.FromDateTimeOffset(world.Server.Clock.Now.AddSeconds(1));
        world.Server.Clock.Now += TimeSpan.FromMinutes(5);
        await alice.TrashAsync(other); // after the player looked
        Assert.Equal(1, (await alice.Runs.EmptyTrashAsync(new EmptyTrashRequest { TrashedBefore = seen })).PurgedRuns);
        Assert.Equal(other, (await alice.ListAsync(trash: true)).Single().Run.RunId);
        Assert.Equal(StatusCode.InvalidArgument, (await Assert.ThrowsAsync<RpcException>(async () => await alice.Runs.EmptyTrashAsync(new EmptyTrashRequest()))).StatusCode);
    }

    [PostgresFact]
    public async Task What_was_deleted_for_good_stays_away_until_asked_for()
    {
        await using var world = await RunWorld.StartAsync();
        var (alice, bob) = (await world.PlayerAsync("alice"), await world.PlayerAsync("bob"));
        byte[] tape = new MadeUp().Tape(), better = new MadeUp().Tape(recompressed: true), history = new MadeUp().RunFile(), mods = new MadeUp().RunFile("by the mod");
        string run = (await alice.TapeAsync(tape)).RunId;
        await alice.RunFileAsync(history);
        await bob.TapeAsync(tape);
        int before = world.Server.StoredFiles().Length;
        await alice.PurgeAsync(run);

        Assert.Empty(await alice.ListAsync());
        Assert.Equal(0L, await UsedAsync(world, alice));
        Assert.Equal(before - 1, world.Server.StoredFiles().Length); // the run file's bytes are gone, the tape's are bob's too
        Assert.Single(await bob.ListAsync());
        Assert.Equal(FileState.Purged, await alice.StateAsync(better)); // in any compression
        Assert.Equal((Purged, Purged, Purged), ((await alice.TapeAsync(better)).Outcome, (await alice.RunFileAsync(history)).Outcome, (await alice.RunFileAsync(mods, RunFileOrigin.Mod)).Outcome));
        Assert.Equal(0L, await UsedAsync(world, alice));

        Assert.Equal(Added, (await alice.TapeAsync(tape, again: true)).Outcome);
        Assert.Equal(Purged, (await alice.RunFileAsync(history)).Outcome); // that one was not asked for
        Assert.Equal(AlreadyThere, (await alice.TapeAsync(tape)).Outcome); // and the tape stays without asking again
    }

    [PostgresFact]
    public async Task Nobody_can_change_another_users_runs()
    {
        await using var world = await RunWorld.StartAsync();
        var (alice, bob) = (await world.PlayerAsync("alice"), await world.PlayerAsync("bob"));
        string run = (await alice.TapeAsync(MadeUp.Coop(1).Tape())).RunId;
        await bob.TapeAsync(MadeUp.Coop(2).Tape());
        string tape = (await alice.RunAsync(run)).Tapes.Single().TapeId;
        Assert.Equal(run, (await bob.Runs.TrashRunsAsync(new TrashRunsRequest { RunIds = { run } })).NotFoundIds.Single());
        Assert.Equal(run, (await bob.Runs.PurgeRunsAsync(new PurgeRunsRequest { RunIds = { run } })).NotFoundIds.Single());
        Assert.Equal(tape, (await bob.Runs.SetMineAsync(new SetMineRequest { TapeIds = { tape }, NotMine = true })).NotFoundIds.Single());
        await bob.PurgeAsync((await bob.ListAsync()).Single().Run.RunId);
        var hers = await alice.RunAsync(run);
        Assert.Null(hers.TrashTime);
        Assert.False(hers.Tapes.Single().NotMine);
        Assert.Empty(hers.OtherSeats);
    }

    [PostgresFact]
    public async Task Registered_files_are_not_cleaned_up_and_no_account_id_gets_out()
    {
        await using var world = await RunWorld.StartAsync();
        var (alice, bob) = (await world.PlayerAsync("alice"), await world.PlayerAsync("bob"));
        await alice.TapeAsync(MadeUp.Coop(1).Tape());
        await alice.RunFileAsync(MadeUp.Coop(1).RunFile());
        await bob.TapeAsync((MadeUp.Coop(2) with { Players = [76561190000000003, 76561190000000009] }).Tape());
        world.Server.Clock.Now += TimeSpan.FromDays(3);
        Assert.Equal(0, await world.Server.App.Services.GetRequiredService<CleanUp>().RunAsync(default));
        Assert.Equal(3, world.Server.StoredFiles().Length);
        foreach (var player in new[] { alice, bob })
            foreach (string path in new[] { "/v1/runs", "/v1/changes" })
                Assert.DoesNotContain("7656119", (await world.Server.CallAsync(HttpMethod.Get, path, null, player.Token)).Json!.ToJsonString());
        Assert.DoesNotContain("7656119", world.Server.Log.Text);
        Assert.DoesNotContain("SEED1", world.Server.Log.Text);
    }

    /// <summary>A small file counts as what it takes on the disk.</summary>
    private static long Counted(byte[] file) => Math.Max(file.Length, UserFiles.LeastBytes);

    private static (V1.RegisterOutcome, string) Pair(RegisterResult result) => (result.Outcome, result.RunId);

    private static async Task<long> UsedAsync(RunWorld world, RunWorld.Player player) => long.Parse((string)(await world.Server.CallAsync(HttpMethod.Get, "/v1/me", null, player.Token)).Json!["storage"]!["usedBytes"]!);
}
