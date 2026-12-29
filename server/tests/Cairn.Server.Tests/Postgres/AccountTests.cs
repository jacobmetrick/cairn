using System.Text;
using System.Text.Json.Nodes;
using Cairn.Server.Accounts;
using Cairn.Server.Protocol;
using Cairn.V1;
using Google.Rpc;
using Grpc.Core;

namespace Cairn.Server.Tests.Postgres;

[Trait("Needs", "Postgres")]
public sealed class AccountTests
{
    [PostgresFact]
    public async Task A_token_opens_what_its_rights_say_and_nothing_else()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var server = await TestServer.StartAsync(database);
        var alice = await server.UserAsync("alice");
        string runs = await server.TokenAsync(alice, Right.Runs), tokens = await server.TokenAsync(alice, Right.Tokens);

        foreach (var (method, path, body) in new[] { (HttpMethod.Get, "/v1/tokens", null), (HttpMethod.Post, "/v1/tokens", "{}"), (HttpMethod.Delete, $"/v1/tokens/{Guid.NewGuid()}", (string?)null) })
        {
            Assert.Equal((401, "TOKEN_ENDED"), await Answer(null));
            Assert.Equal((401, "TOKEN_ENDED"), await Answer(Tokens.Prefix + "made-up"));
            Assert.Equal((403, "RIGHT_MISSING"), await Answer(runs));
            Assert.NotEqual(403, (await Answer(tokens)).Item1);

            async Task<(int, string?)> Answer(string? token)
            {
                var (status, json) = await server.CallAsync(method, path, body, token);
                return (status, TestServer.Reason(json));
            }
        }
        var (_, refused) = await server.CallAsync(HttpMethod.Get, "/v1/tokens", null, runs);
        Assert.Equal("RIGHT_TOKENS", (string?)refused!["details"]![0]!["metadata"]!["right"]);
    }

    [PostgresFact]
    public async Task The_reason_also_arrives_over_grpc_web()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var server = await TestServer.StartAsync(database);
        using var grpc = server.Grpc();
        var e = await Assert.ThrowsAsync<RpcException>(async () => await new AccountService.AccountServiceClient(grpc.Channel).GetMeAsync(new GetMeRequest()));
        Assert.Equal(StatusCode.Unauthenticated, e.StatusCode);
        Assert.Equal("TOKEN_ENDED", e.GetRpcStatus()!.GetDetail<ErrorInfo>()!.Reason);
    }

    [PostgresFact]
    public async Task A_personal_token_gets_at_most_the_rights_of_the_token_that_makes_it()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var server = await TestServer.StartAsync(database);
        string token = await server.TokenAsync(await server.UserAsync("alice"), Right.Tokens, Right.Runs);

        Assert.Equal(403, (await Create("""["RIGHT_PURGE"]""")).Status);
        Assert.Equal(400, (await Create("""["RIGHT_ADMIN"]""")).Status);
        Assert.Equal(400, (await Create("[]")).Status);
        Assert.Equal(400, (await Create("""["RIGHT_UNSPECIFIED"]""")).Status);
        Assert.Equal(400, (await Create("[77]")).Status);
        Assert.Equal(400, (await server.CallAsync(HttpMethod.Post, "/v1/tokens", """{"name":" ","rights":["RIGHT_RUNS"]}""", token)).Status);

        var (status, made) = await Create("""["RIGHT_RUNS"]""");
        Assert.Equal(200, status);
        string script = (string)made!["token"]!;
        var me = (await server.CallAsync(HttpMethod.Get, "/v1/me", null, script)).Json!;
        Assert.Equal("alice", (string?)me["user"]!["displayName"]);
        Assert.Equal("script", (string?)me["token"]!["name"]);
        Assert.Equal("""["RIGHT_RUNS"]""", me["token"]!["rights"]!.ToJsonString());

        Task<(int Status, JsonNode? Json)> Create(string rights) => server.CallAsync(HttpMethod.Post, "/v1/tokens", $$"""{"name":"script","rights":{{rights}}}""", token);
    }

    [PostgresFact]
    public async Task Revoking_signing_out_and_blocking_work_at_the_next_call()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var server = await TestServer.StartAsync(database);
        var (alice, bob) = (await server.UserAsync("alice"), await server.UserAsync("bob"));
        string main = await server.TokenAsync(alice, Right.Tokens), other = await server.TokenAsync(alice, Right.Runs), third = await server.TokenAsync(alice, Right.Runs), bobs = await server.TokenAsync(bob, Right.Tokens);

        string id = (string)(await server.CallAsync(HttpMethod.Get, "/v1/me", null, other)).Json!["token"]!["tokenId"]!;
        Assert.Equal(404, (await server.CallAsync(HttpMethod.Delete, $"/v1/tokens/{id}", null, bobs)).Status); // not bob's
        Assert.Equal(200, await Me(other));
        Assert.Equal(200, (await server.CallAsync(HttpMethod.Delete, $"/v1/tokens/{id}", null, main)).Status);
        Assert.Equal(401, await Me(other));

        Assert.Equal(200, (await server.CallAsync(HttpMethod.Post, "/v1/me:signOut", "{}", third)).Status);
        Assert.Equal(401, await Me(third));
        Assert.Single((await server.CallAsync(HttpMethod.Get, "/v1/tokens", null, main)).Json!["tokens"]!.AsArray());

        await database.SqlAsync("update users set blocked = true where user_id = $1", alice);
        Assert.Equal(401, await Me(main));
        Assert.Equal(200, await Me(bobs));

        async Task<int> Me(string token) => (await server.CallAsync(HttpMethod.Get, "/v1/me", null, token)).Status;
    }

    [PostgresFact]
    public async Task A_token_ends_after_90_days_without_use_and_admin_rights_by_themselves()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var server = await TestServer.StartAsync(database);
        string token = await server.TokenAsync(await server.UserAsync("alice"), Right.Runs, Right.Admin);
        await database.SqlAsync("update tokens set admin_until = $1", server.Clock.GetUtcNow().UtcDateTime.AddHours(24));
        Assert.Contains("RIGHT_ADMIN", await Rights());

        server.Clock.Now += TimeSpan.FromHours(25);
        Assert.Equal("""["RIGHT_RUNS"]""", await Rights());

        server.Clock.Now += TimeSpan.FromDays(80);
        Assert.Equal("""["RIGHT_RUNS"]""", await Rights()); // used: the 90 days start anew
        server.Clock.Now += TimeSpan.FromDays(80);
        Assert.Equal("""["RIGHT_RUNS"]""", await Rights());
        server.Clock.Now += TimeSpan.FromDays(91);
        Assert.Equal(401, (await server.CallAsync(HttpMethod.Get, "/v1/me", null, token)).Status);

        async Task<string?> Rights() => (await server.CallAsync(HttpMethod.Get, "/v1/me", null, token)).Json?["token"]!["rights"]!.ToJsonString();
    }

    [PostgresFact]
    public async Task A_use_is_written_at_most_once_an_hour()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var server = await TestServer.StartAsync(database);
        string token = await server.TokenAsync(await server.UserAsync("alice"), Right.Runs);
        object? start = await Used();
        server.Clock.Now += TimeSpan.FromMinutes(59);
        await server.CallAsync(HttpMethod.Get, "/v1/me", null, token);
        Assert.Equal(start, await Used());
        server.Clock.Now += TimeSpan.FromMinutes(2);
        await server.CallAsync(HttpMethod.Get, "/v1/me", null, token);
        Assert.NotEqual(start, await Used());

        Task<object?> Used() => database.SqlAsync("select last_used_at from tokens");
    }

    [PostgresFact]
    public async Task No_token_is_in_the_database_or_the_log()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var server = await TestServer.StartAsync(database);
        string token = await server.TokenAsync(await server.UserAsync("alice"), Right.Tokens, Right.Runs);
        string made = (string)(await server.CallAsync(HttpMethod.Post, "/v1/tokens", """{"name":"script","rights":["RIGHT_RUNS"]}""", token)).Json!["token"]!;
        await server.CallAsync(HttpMethod.Get, "/v1/me", null, made);
        await server.CallAsync(HttpMethod.Get, "/v1/me", null, made + "x");
        string rows = (string)(await database.SqlAsync("select string_agg(t::text, ' ') from tokens t"))!;
        foreach (string text in new[] { rows, server.Log.Text })
        {
            Assert.DoesNotContain(made[Tokens.Prefix.Length..], text);
            Assert.DoesNotContain(token[Tokens.Prefix.Length..], text);
        }
        Assert.Contains("/cairn.v1.AccountService/GetMe", server.Log.Text);
    }

    [PostgresFact]
    public async Task An_old_client_is_refused_but_can_ask_what_it_needs()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var server = await TestServer.StartAsync(database, ("Cairn:MinClientVersions:cairn-sync", "1.2.0"));
        string token = await server.TokenAsync(await server.UserAsync("alice"), Right.Runs);
        Assert.Equal((400, "CLIENT_TOO_OLD"), await As("cairn-sync/1.1.9", "/v1/me"));
        Assert.Equal((200, null), await As("cairn-sync/1.1.9", "/v1/info"));
        Assert.Equal((200, null), await As("cairn-sync/1.2.0", "/v1/me"));
        Assert.Equal((200, null), await As("something else", "/v1/me"));

        async Task<(int, string?)> As(string client, string path)
        {
            var (status, json) = await server.CallAsync(HttpMethod.Get, path, null, token, (CallRules.ClientHeader, client));
            return (status, TestServer.Reason(json));
        }
    }

    [PostgresFact]
    public async Task A_stranger_can_not_send_much()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var server = await TestServer.StartAsync(database);
        string big = "{\"name\":\"" + new string('x', 100_000) + "\"}";
        Assert.Equal(401, (await server.CallAsync(HttpMethod.Post, "/v1/tokens", big)).Status);
        Assert.Equal(413, (await server.CallAsync(HttpMethod.Post, "/v1/sign-ins", big)).Status); // needs no token, so asking for one would lead nowhere
        foreach (string path in new[] { "/v1/tokens", "/v1/sign-ins", "/v1/no-such-address" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(big, Encoding.UTF8, "application/json") };
            request.Headers.TransferEncodingChunked = true;
            using var answer = await server.Http.SendAsync(request);
            Assert.Equal(path.EndsWith("address") ? 404 : 413, (int)answer.StatusCode);
        }
    }

    [PostgresFact]
    public async Task A_body_without_a_length_is_stopped_at_the_limit_too()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var server = await TestServer.StartAsync(database, ("Cairn:Limits:MaxCallBytes", "2048"));
        string token = await server.TokenAsync(await server.UserAsync("alice"), Right.Tokens);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/tokens") { Content = new StringContent("{\"name\":\"" + new string('x', 9000) + "\"}", Encoding.UTF8, "application/json") };
        request.Headers.TransferEncodingChunked = true;
        request.Headers.Add("Authorization", "Bearer " + token);
        using var answer = await server.Http.SendAsync(request);
        Assert.Equal(413, (int)answer.StatusCode);
        Assert.Equal("CALL_TOO_BIG", TestServer.Reason(JsonNode.Parse(await answer.Content.ReadAsStringAsync())));
    }
}
