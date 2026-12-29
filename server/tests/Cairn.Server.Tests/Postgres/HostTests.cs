using System.IO.Compression;
using System.Text.Json.Nodes;
using Cairn.Cli;
using Cairn.V1;
using Grpc.Core;

namespace Cairn.Server.Tests.Postgres;

/// <summary>What admins and the host do: users, the export, and what a backup needs.</summary>
[Trait("Needs", "Postgres")]
public sealed class HostTests
{
    private static async Task<(ServerConnection Server, string Id)> AdminAsync(RunWorld world)
    {
        var id = await world.Server.UserAsync("root");
        string token = await world.Server.TokenAsync(id, Right.Runs, Right.Admin);
        await world.Database.SqlAsync("update users set is_admin = true where display_name = 'root'");
        await world.Database.SqlAsync("update tokens set admin_until = now() + interval '1 day' where user_id = $1", id);
        return (ServerConnection.Open(world.Server.Address, true, token), id.ToString());
    }

    [PostgresFact]
    public async Task An_admin_manages_users_without_seeing_their_runs()
    {
        await using var world = await RunWorld.StartAsync();
        var (alice, bob) = (await world.PlayerAsync("alice"), await world.PlayerAsync("bob"));
        string run = (await alice.TapeAsync(MadeUp.Coop(1).Tape())).RunId;
        await bob.TapeAsync(MadeUp.Coop(2).Tape());
        var (admin, own) = await AdminAsync(world);

        var users = (await admin.Admin.ListUsersAsync(new ListUsersRequest())).Users;
        Assert.Equal(["alice", "bob", "root"], users.Select(u => u.User.DisplayName).Order());
        var her = users.Single(u => u.User.DisplayName == "alice");
        Assert.Equal((1, 1, false, Math.Max(MadeUp.Coop(1).Tape().Length, Files.UserFiles.LeastBytes)), (her.RunCount, her.TokenCount, her.OwnLimit, her.Storage.UsedBytes));
        Assert.Equal(StatusCode.NotFound, (await Assert.ThrowsAsync<RpcException>(async () => await admin.Runs.GetRunAsync(new GetRunRequest { RunId = run }))).StatusCode);
        var paged = await admin.Admin.ListUsersAsync(new ListUsersRequest { PageSize = 2 });
        Assert.Single((await admin.Admin.ListUsersAsync(new ListUsersRequest { PageSize = 2, PageToken = paged.NextPageToken })).Users);

        string id = her.User.UserId;
        Assert.Equal((5000L, true), await LimitAsync(5000));
        Assert.Equal((5L * 1024 * 1024 * 1024, false), await LimitAsync(null));
        async Task<(long, bool)> LimitAsync(long? bytes)
        {
            var request = new SetUserLimitRequest { UserId = id };
            if (bytes is long limit) request.LimitBytes = limit;
            var user = (await admin.Admin.SetUserLimitAsync(request)).User;
            return (user.Storage.LimitBytes, user.OwnLimit);
        }

        await admin.Admin.BlockUserAsync(new BlockUserRequest { UserId = id });
        Assert.Equal(StatusCode.Unauthenticated, (await Assert.ThrowsAsync<RpcException>(() => alice.ListAsync())).StatusCode);
        await admin.Admin.UnblockUserAsync(new UnblockUserRequest { UserId = id });
        Assert.Equal(1, (await admin.Admin.RevokeUserTokensAsync(new RevokeUserTokensRequest { UserId = users.Single(u => u.User.DisplayName == "bob").User.UserId })).RevokedTokens);

        foreach (var no in new Func<Task>[]
        {
            async () => await admin.Admin.BlockUserAsync(new BlockUserRequest { UserId = own }), async () => await admin.Admin.RemoveUserAsync(new RemoveUserRequest { UserId = own, ConfirmDisplayName = "root" }),
            async () => await admin.Admin.RemoveUserAsync(new RemoveUserRequest { UserId = id, ConfirmDisplayName = "alicia" }),
        }) Assert.Equal(StatusCode.InvalidArgument, (await Assert.ThrowsAsync<RpcException>(no)).StatusCode);

        int before = world.Server.StoredFiles().Length;
        await admin.Admin.RemoveUserAsync(new RemoveUserRequest { UserId = id, ConfirmDisplayName = "alice" });
        Assert.Equal(before - 1, world.Server.StoredFiles().Length);
        Assert.Equal(2, (await admin.Admin.ListUsersAsync(new ListUsersRequest())).Users.Count);
        Assert.Equal(1L, await world.Database.SqlAsync("select count(*) from runs")); // bob's
        Assert.DoesNotContain("alice", world.Server.Log.Text);
    }

    [PostgresFact]
    public async Task Problems_show_refused_files_and_tapes_not_read_yet()
    {
        await using var world = await RunWorld.StartAsync();
        var alice = await world.PlayerAsync("alice");
        await alice.TapeAsync([1, 2, 3]);
        byte[] newer = new MadeUp().Tape();
        newer[5] = 9; // the format's major version
        await alice.TapeAsync(newer);
        var (admin, _) = await AdminAsync(world);
        Assert.Equal(["ADDED_NOT_READ", "BROKEN"], (await admin.Admin.ListUploadProblemsAsync(new ListUploadProblemsRequest())).Problems.Select(p => p.Reason).Order());
    }

    [PostgresFact]
    public async Task An_export_holds_everything_of_one_user_and_nothing_else()
    {
        await using var world = await RunWorld.StartAsync();
        var (alice, bob) = (await world.PlayerAsync("alice"), await world.PlayerAsync("bob"));
        byte[] one = new MadeUp().Tape(), two = new MadeUp { Seed = "TWO" }.Tape(), three = new MadeUp { Seed = "THREE" }.Tape();
        await alice.TapeAsync(one);
        await alice.TapeAsync(two); // the same name on another computer
        await alice.RunFileAsync(new MadeUp().RunFile());
        await alice.TrashAsync((await alice.TapeAsync(three, "old.cairn")).RunId);
        await bob.TapeAsync(new MadeUp { Seed = "BOBS" }.Tape());

        string folder = Directory.CreateTempSubdirectory("cairn-export-").FullName;
        try
        {
            string file = Path.Combine(folder, "all.zip");
            var text = new StringWriter();
            int code = await Commands.RunAsync(["export", file, "--allow-http"], new Dictionary<string, string> { ["CAIRN_SERVER"] = world.Server.Address, ["CAIRN_TOKEN"] = alice.Token, ["CAIRN_CONFIG"] = folder }, text, text);
            Assert.True(code == 0, text + world.Server.Log.Text);
            string hosts = Path.Combine(folder, "host.zip");
            Assert.Equal(0, await HostCommands.RunAsync(["export", "alice", hosts], world.Server.App.Services, text));
            foreach (string path in new[] { file, hosts })
            {
                using var zip = ZipFile.OpenRead(path);
                Assert.Equal(["history/1.run", "runs.json", "tapes/a (2).cairn", "tapes/a.cairn", "trash/tapes/old.cairn"], zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
                using var old = zip.GetEntry("trash/tapes/old.cairn")!.Open();
                var bytes = new MemoryStream();
                await old.CopyToAsync(bytes);
                Assert.Equal(three, bytes.ToArray());
                Assert.Equal(3, JsonNode.Parse(new StreamReader(zip.GetEntry("runs.json")!.Open()).ReadToEnd())!.AsArray().Count);
            }
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [PostgresFact]
    public async Task Pausing_the_clean_up_keeps_deleted_files_for_the_backup()
    {
        await using var world = await RunWorld.StartAsync();
        var alice = await world.PlayerAsync("alice");
        string run = (await alice.TapeAsync(new MadeUp().Tape())).RunId;
        await HostAsync("pause-cleanup");
        await alice.PurgeAsync(run);
        Assert.Single(world.Server.StoredFiles()); // the dump may still name it
        await HostAsync("resume-cleanup");
        Assert.Equal(1, await ((Files.CleanUp)world.Server.App.Services.GetService(typeof(Files.CleanUp))!).RunAsync(default));

        object? id = await world.Database.SqlAsync("select server_id from server_state");
        await HostAsync("restored");
        Assert.NotEqual(id, await world.Database.SqlAsync("select server_id from server_state"));
        Assert.Equal(StatusCode.Unauthenticated, (await Assert.ThrowsAsync<RpcException>(() => alice.ListAsync())).StatusCode); // a token ended since the backup must not come back
        Assert.Equal(2, await HostCommands.RunAsync(["restroed"], world.Server.App.Services, new StringWriter()));
        Assert.Null(await HostCommands.RunAsync([], world.Server.App.Services, new StringWriter()));

        async Task HostAsync(params string[] args) => Assert.Equal(0, await HostCommands.RunAsync(args, world.Server.App.Services, new StringWriter()));
    }
}
