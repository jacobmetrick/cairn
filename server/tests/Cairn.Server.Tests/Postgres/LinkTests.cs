using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Cairn.Cli;
using Cairn.Server.Accounts;
using Cairn.Server.Files;
using Cairn.Server.Protocol;
using Cairn.Server.Runs;
using Cairn.V1;
using Microsoft.Extensions.DependencyInjection;

namespace Cairn.Server.Tests.Postgres;

/// <summary>Public links: the only thing a stranger gets from the server.</summary>
[Trait("Needs", "Postgres")]
public sealed class LinkTests
{
    private const string Site = "https://cairn.my.org";

    private sealed class LinkWorld(RunWorld runs) : IAsyncDisposable
    {
        public RunWorld Runs => runs;
        public TestServer Server => runs.Server;

        public static async Task<LinkWorld> StartAsync(params (string, string?)[] settings) => new(await RunWorld.StartAsync([("Cairn:PublicUrl", Site), .. settings]));

        /// <summary>A user who may make links too, by a token of their own.</summary>
        public async Task<(RunWorld.Player Player, string Token, Guid User)> PlayerAsync(string name)
        {
            var player = await runs.PlayerAsync(name);
            var user = Guid.Parse((string)(await Server.CallAsync(HttpMethod.Get, "/v1/me", null, player.Token)).Json!["user"]!["userId"]!);
            return (player, await Server.TokenAsync(user, Right.Runs, Right.Purge, Right.Links), user);
        }

        public Task<(int Status, JsonNode? Json)> CreateAsync(string token, string tape, DateTimeOffset? end = null) =>
            Server.CallAsync(HttpMethod.Post, "/v1/links", new JsonObject { ["tapeId"] = tape, ["expireTime"] = end?.ToString("yyyy-MM-ddTHH:mm:ssZ") }.ToJsonString(), token);

        /// <summary>As a stranger: no token, no name.</summary>
        public Task<HttpResponseMessage> OpenAsync(string url, HttpMethod? method = null)
        {
            Assert.StartsWith(Site + "/s/", url);
            return Server.Http.SendAsync(new HttpRequestMessage(method ?? HttpMethod.Get, url[Site.Length..]));
        }

        public async Task<int> StatusAsync(string url)
        {
            using var answer = await OpenAsync(url);
            return (int)answer.StatusCode;
        }

        public ValueTask DisposeAsync() => runs.DisposeAsync();
    }

    private static async Task<(string Run, string Tape)> SendAsync(RunWorld.Player player, byte[] tape, string name = "SEED1_CHARACTER_IRONCLAD_1_1765454400.cairn")
    {
        string run = (await player.TapeAsync(tape, name)).RunId;
        return (run, (await player.RunAsync(run)).Tapes.Single().TapeId);
    }

    [PostgresFact]
    public async Task Anybody_with_the_link_gets_the_tape_until_it_is_withdrawn()
    {
        await using var world = await LinkWorld.StartAsync();
        var (alice, token, _) = await world.PlayerAsync("alice");
        var (_, bobs, _) = await world.PlayerAsync("bob");
        byte[] bytes = new MadeUp().Tape();
        var (run, tape) = await SendAsync(alice, bytes);
        Assert.Equal("links", (string?)(await world.Server.CallAsync(HttpMethod.Get, "/v1/info")).Json!["features"]![0]);

        var (status, json) = await world.CreateAsync(token, tape);
        var link = json!["link"]!;
        string url = (string)link["url"]!, id = (string)link["linkId"]!;
        Assert.Equal((200, run, tape, null), (status, (string?)link["runId"], (string?)link["tapeId"], link["expireTime"]));
        Assert.Matches("^https://cairn\\.my\\.org/s/[A-Za-z0-9_-]{22}/SEED1_CHARACTER_IRONCLAD_1_1765454400\\.cairn$", url);
        Assert.NotEqual(url, (string)(await world.CreateAsync(token, tape)).Json!["link"]!["url"]!);

        using (var answer = await world.OpenAsync(url))
        {
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            Assert.Equal(bytes, await answer.Content.ReadAsByteArrayAsync());
            Assert.Equal(("application/octet-stream", "attachment", "SEED1_CHARACTER_IRONCLAD_1_1765454400.cairn"), (answer.Content.Headers.ContentType!.MediaType, answer.Content.Headers.ContentDisposition!.DispositionType, answer.Content.Headers.ContentDisposition.FileName));
            Assert.True(answer.Headers.CacheControl!.NoStore);
            Assert.Equal("noindex", answer.Headers.GetValues("X-Robots-Tag").Single());
            Assert.DoesNotContain("alice", answer.ToString());
        }
        using (var head = await world.OpenAsync(url, HttpMethod.Head)) Assert.Equal((HttpStatusCode.OK, (long?)bytes.Length), (head.StatusCode, head.Content.Headers.ContentLength));
        Assert.Equal(404, await world.StatusAsync(url[..^1] + "x")); // no tape's name
        Assert.Equal(404, await world.StatusAsync(Regex.Replace(url, "/s/[^/]+", "/s/AAAAAAAAAAAAAAAAAAAAAA")));

        Assert.Empty((await world.Server.CallAsync(HttpMethod.Get, "/v1/links", null, bobs)).Json!["links"]?.AsArray() ?? []);
        Assert.Equal(404, (await world.Server.CallAsync(HttpMethod.Delete, "/v1/links/" + id, null, bobs)).Status);
        Assert.Equal(200, await world.StatusAsync(url));
        Assert.Equal(200, (await world.Server.CallAsync(HttpMethod.Delete, "/v1/links/" + id, null, token)).Status);
        Assert.Equal(404, await world.StatusAsync(url));
        Assert.NotEqual(id, (string)(await world.Server.CallAsync(HttpMethod.Get, "/v1/links", null, token)).Json!["links"]!.AsArray().Single()!["linkId"]!); // the second one
        Assert.DoesNotContain(url.Split('/')[4], world.Server.Log.Text);
    }

    [PostgresFact]
    public async Task A_link_stops_with_its_end_the_trash_a_blocked_user_and_the_tape()
    {
        await using var world = await LinkWorld.StartAsync();
        var (alice, token, user) = await world.PlayerAsync("alice");
        var (run, tape) = await SendAsync(alice, new MadeUp().Tape());
        string ends = (string)(await world.CreateAsync(token, tape, world.Server.Clock.Now.AddDays(2))).Json!["link"]!["url"]!;
        string stays = (string)(await world.CreateAsync(token, tape)).Json!["link"]!["url"]!;

        world.Server.Clock.Now += TimeSpan.FromDays(2) - TimeSpan.FromSeconds(1);
        Assert.Equal((200, 200), (await world.StatusAsync(ends), await world.StatusAsync(stays)));
        world.Server.Clock.Now += TimeSpan.FromSeconds(1);
        Assert.Equal((404, 200), (await world.StatusAsync(ends), await world.StatusAsync(stays)));
        Assert.Single((await world.Server.CallAsync(HttpMethod.Get, "/v1/links", null, token)).Json!["links"]!.AsArray());
        world.Server.Clock.Now += TimeSpan.FromDays(2);
        await ((CleanUp)world.Server.App.Services.GetService(typeof(CleanUp))!).RunAsync(default);
        Assert.Equal(1L, await world.Runs.Database.SqlAsync("select count(*) from links"));

        await alice.TrashAsync(run);
        Assert.Equal(404, await world.StatusAsync(stays));
        await alice.RestoreAsync(run);
        Assert.Equal(200, await world.StatusAsync(stays));

        var admins = (Administration)world.Server.App.Services.GetService(typeof(Administration))!;
        await admins.BlockAsync(user.ToString(), true, default);
        Assert.Equal(404, await world.StatusAsync(stays));
        await admins.BlockAsync(user.ToString(), false, default);
        Assert.Equal(200, await world.StatusAsync(stays));

        await world.Server.App.Services.GetRequiredService<RunStore>().PurgeAsync(user, [run], default);
        Assert.Equal(404, await world.StatusAsync(stays));
        Assert.Equal(0L, await world.Runs.Database.SqlAsync("select count(*) from links"));
    }

    [PostgresFact]
    public async Task Only_a_users_own_tapes_without_account_ids_can_be_linked()
    {
        await using var world = await LinkWorld.StartAsync();
        var (alice, token, _) = await world.PlayerAsync("alice");
        var (_, bobs, _) = await world.PlayerAsync("bob");
        var (run, tape) = await SendAsync(alice, new MadeUp().Tape());
        var (_, old) = await SendAsync(alice, new MadeUp { Seed = "OLD", Capabilities = [1, 2, 3, 4, 5, 7] }.Tape(), "old.cairn");
        await alice.RunFileAsync(new MadeUp().RunFile());
        string runFile = (await alice.RunAsync(run)).RunFile.RunFileId;

        await Refused(404, "NOT_FOUND", token, runFile); // it holds account IDs: there is no way to name one
        await Refused(404, "NOT_FOUND", token, run);
        await Refused(404, "NOT_FOUND", bobs, tape);
        await Refused(400, "NOT_SHAREABLE", token, old);
        await Refused(403, "RIGHT_MISSING", alice.Token, tape);
        await Refused(401, "TOKEN_ENDED", "cairn_none", tape);
        await Refused(400, "BAD_REQUEST", token, tape, world.Server.Clock.Now.AddMinutes(-1));
        await alice.TrashAsync(run);
        await Refused(400, "NOT_SHAREABLE", token, tape);
        world.Server.App.Services.GetRequiredService<FileReading>().Tape = _ => new Inspected.NotReadYet();
        var (_, newer) = await SendAsync(alice, new MadeUp { Seed = "NEW" }.Tape(), "new.cairn");
        await Refused(400, "NOT_SHAREABLE", token, newer);

        async Task Refused(int status, string reason, string by, string what, DateTimeOffset? end = null)
        {
            var (got, json) = await world.CreateAsync(by, what, end);
            Assert.Equal((status, reason), (got, TestServer.Reason(json)));
        }
    }

    [PostgresFact]
    public async Task A_tape_that_turns_out_to_hold_account_ids_is_not_given_out()
    {
        await using var world = await LinkWorld.StartAsync();
        var (alice, token, _) = await world.PlayerAsync("alice");
        var (_, tape) = await SendAsync(alice, new MadeUp().Tape());
        string url = (string)(await world.CreateAsync(token, tape)).Json!["link"]!["url"]!;
        await world.Runs.Database.SqlAsync("update tapes set without_account_ids = false"); // as a later reader could find
        Assert.Equal(404, await world.StatusAsync(url));
    }

    [PostgresFact]
    public async Task A_link_gives_the_better_copy_once_there_is_one()
    {
        await using var world = await LinkWorld.StartAsync();
        var (alice, token, _) = await world.PlayerAsync("alice");
        var (_, tape) = await SendAsync(alice, new MadeUp().Tape());
        string url = (string)(await world.CreateAsync(token, tape)).Json!["link"]!["url"]!;
        byte[] better = new MadeUp().Tape(recompressed: true);
        Assert.Equal(RegisterOutcome.Replaced, (await alice.TapeAsync(better)).Outcome);
        using var answer = await world.OpenAsync(url);
        Assert.Equal(better, await answer.Content.ReadAsByteArrayAsync());
    }

    [PostgresFact]
    public async Task A_stranger_who_asks_too_often_has_to_wait()
    {
        await using var world = await LinkWorld.StartAsync();
        var (alice, token, _) = await world.PlayerAsync("alice");
        var (_, tape) = await SendAsync(alice, new MadeUp().Tape());
        string url = (string)(await world.CreateAsync(token, tape)).Json!["link"]!["url"]!;
        int good = 0;
        for (int i = 0; i < 70; i++) if (await world.StatusAsync(i % 2 == 0 ? url : Site + "/s/guess" + i + "/a.cairn") is 200 or 404) good++;
        Assert.Equal(60, good); // guesses count too
        using var answer = await world.OpenAsync(url);
        Assert.Equal((HttpStatusCode.TooManyRequests, "60"), (answer.StatusCode, answer.Headers.GetValues("Retry-After").Single()));
        Assert.Equal(200, (await world.Server.CallAsync(HttpMethod.Get, "/v1/links", null, token)).Status); // users aren't held up by it
    }

    [PostgresFact]
    public async Task A_user_has_a_limit_of_links_also_with_many_calls_at_once()
    {
        await using var world = await LinkWorld.StartAsync();
        var (alice, token, user) = await world.PlayerAsync("alice");
        var (_, tape) = await SendAsync(alice, new MadeUp().Tape());
        await world.Runs.Database.SqlAsync("insert into links (link_id, user_id, tape_id, token) select gen_random_uuid(), $1, $2, 't' || n from generate_series(1, $3) n", user, Guid.Parse(tape), Links.MostPerUser - 2);
        var made = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => world.CreateAsync(token, tape)));
        Assert.Equal((2, 4), (made.Count(m => m.Status == 200), made.Count(m => TestServer.Reason(m.Json) == "NOT_SHAREABLE")));
    }

    [PostgresFact]
    public async Task The_host_can_switch_links_off_and_a_restored_backup_ends_them()
    {
        await using var world = await LinkWorld.StartAsync();
        var (alice, token, _) = await world.PlayerAsync("alice");
        var (_, tape) = await SendAsync(alice, new MadeUp().Tape());
        string url = (string)(await world.CreateAsync(token, tape)).Json!["link"]!["url"]!;
        await using (var off = await TestServer.StartAsync(world.Runs.Database, ("Cairn:PublicUrl", Site), ("Cairn:PublicLinks", "false")))
        {
            Assert.Equal("[\"search\",\"statistics\"]", (await off.CallAsync(HttpMethod.Get, "/v1/info")).Json!["features"]?.ToJsonString());
            Assert.Equal(404, (await off.CallAsync(HttpMethod.Get, url[Site.Length..])).Status);
            Assert.Equal("NOT_SHAREABLE", TestServer.Reason((await off.CallAsync(HttpMethod.Post, "/v1/links", new JsonObject { ["tapeId"] = tape }.ToJsonString(), token)).Json));
            Assert.Single((await off.CallAsync(HttpMethod.Get, "/v1/links", null, token)).Json!["links"]!.AsArray()); // to see and withdraw them
        }
        Assert.Equal(200, await world.StatusAsync(url));
        Assert.Equal(0, await HostCommands.RunAsync(["restored"], world.Server.App.Services, new StringWriter()));
        Assert.Equal(404, await world.StatusAsync(url));
    }

    [PostgresFact]
    public async Task The_tool_shares_lists_and_withdraws()
    {
        await using var world = await LinkWorld.StartAsync();
        var (alice, token, _) = await world.PlayerAsync("alice");
        byte[] bytes = new MadeUp().Tape();
        var (run, _) = await SendAsync(alice, bytes);
        var (coop, _) = await SendAsync(alice, MadeUp.Coop(1).Tape(), "coop.cairn");
        string only = (await alice.RunFileAsync(new MadeUp { Seed = "ONLY" }.RunFile())).RunId;

        Assert.Contains("no public links", (await RunAsync("links")).Output);
        var shared = await RunAsync("share", run);
        string url = shared.Output.Split('\n')[0].Trim(), id = Regex.Match(shared.Output, "unshare ([0-9a-f-]{36})").Groups[1].Value;
        Assert.Equal(0, shared.Code);
        Assert.DoesNotContain("teammates", shared.Output);
        using (var answer = await world.OpenAsync(url)) Assert.Equal(bytes, await answer.Content.ReadAsByteArrayAsync());
        var other = await RunAsync("share", coop, "--days", "7");
        Assert.Contains("teammates", other.Output);
        Assert.Contains("until 20", other.Output);

        string list = (await RunAsync("links")).Output;
        Assert.Equal(2, list.Trim().Split('\n').Length);
        Assert.Matches(id + "  " + Regex.Escape(url) + "  made .*, no end", list);
        Assert.Equal(0, (await RunAsync("unshare", id)).Code);
        Assert.Equal(404, await world.StatusAsync(url));
        Assert.Equal(1, (await RunAsync("unshare", id)).Code);
        string second = other.Output.Split('\n')[0].Trim();
        Assert.Equal(0, (await RunAsync("unshare", second)).Code); // by its address
        Assert.Equal(404, await world.StatusAsync(second));

        Assert.Contains("holds Steam IDs", (await RunAsync("share", only)).Output);
        Assert.Contains("NOT_FOUND", (await RunAsync("share", Guid.NewGuid().ToString())).Output);
        Assert.Equal(2, (await RunAsync("share", run, "--days", "0")).Code);
        Assert.Contains("Sign in again", (await RunAsync(alice.Token, "share", run)).Output); // a sign-in from before links

        // Two recordings of one run: the tool doesn't choose.
        await alice.TapeAsync(new MadeUp { Variant = 5 }.Tape(), "again.cairn");
        var choose = await RunAsync("share", run);
        Assert.Equal(2, choose.Code);
        Assert.Equal(0, (await RunAsync("share", Regex.Match(choose.Output, "([0-9a-f-]{36})  again").Groups[1].Value)).Code);

        Task<(int Code, string Output)> RunAsync(params string[] args) => args[0].StartsWith(Tokens.Prefix, StringComparison.Ordinal) ? ToolAsync(args[0], args[1..]) : ToolAsync(token, args);
        async Task<(int Code, string Output)> ToolAsync(string with, string[] args)
        {
            var text = new StringWriter();
            int code = await Commands.RunAsync([.. args, "--allow-http"], new Dictionary<string, string> { ["CAIRN_SERVER"] = world.Server.Address, ["CAIRN_TOKEN"] = with, ["CAIRN_CONFIG"] = Path.GetTempPath() }, text, text);
            return (code, text.ToString());
        }
    }
}
