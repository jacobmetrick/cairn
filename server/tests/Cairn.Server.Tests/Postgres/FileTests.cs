using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Cairn.Server.Files;
using Cairn.V1;
using Microsoft.Extensions.DependencyInjection;

namespace Cairn.Server.Tests.Postgres;

[Trait("Needs", "Postgres")]
public sealed class FileTests
{
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static byte[] Bytes(int size, int seed = 1) { byte[] b = new byte[size]; new Random(seed).NextBytes(b); return b; }

    private static async Task<(int Status, string? Reason)> PutAsync(TestServer server, string token, byte[] bytes, string? hash = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, "/v1/files/" + (hash ?? Hash(bytes))) { Content = new ByteArrayContent(bytes) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var answer = await server.Http.SendAsync(request);
        string text = await answer.Content.ReadAsStringAsync();
        return ((int)answer.StatusCode, text.Length > 0 ? TestServer.Reason(JsonNode.Parse(text)) : null);
    }

    private static async Task<HttpResponseMessage> GetAsync(TestServer server, string token, string hash, Action<HttpRequestMessage>? more = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/v1/files/" + hash);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        more?.Invoke(request);
        return await server.Http.SendAsync(request);
    }

    private static async Task<int> StatusAsync(TestServer server, string token, string hash)
    {
        using var answer = await GetAsync(server, token, hash);
        return (int)answer.StatusCode;
    }

    [PostgresFact]
    public async Task A_file_comes_back_as_it_was_sent()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var server = await TestServer.StartAsync(database);
        string token = await server.TokenAsync(await server.UserAsync("alice"), Right.Runs);
        byte[] bytes = Bytes(3_000_000); // more than other calls may have
        Assert.Equal((204, null), await PutAsync(server, token, bytes));
        Assert.Equal((204, null), await PutAsync(server, token, bytes)); // again is harmless

        using var whole = await GetAsync(server, token, Hash(bytes));
        Assert.Equal(bytes, await whole.Content.ReadAsByteArrayAsync());
        Assert.Equal("attachment", whole.Content.Headers.ContentDisposition!.DispositionType);
        using var part = await GetAsync(server, token, Hash(bytes), r => r.Headers.Range = new RangeHeaderValue(10, 19));
        Assert.Equal(HttpStatusCode.PartialContent, part.StatusCode);
        Assert.Equal(bytes[10..20], await part.Content.ReadAsByteArrayAsync());
        using var known = await GetAsync(server, token, Hash(bytes), r => r.Headers.IfNoneMatch.Add(whole.Headers.ETag!));
        Assert.Equal(HttpStatusCode.NotModified, known.StatusCode);

        var me = (await server.CallAsync(HttpMethod.Get, "/v1/me", null, token)).Json!;
        Assert.Equal("3000000", (string?)me["storage"]!["usedBytes"]);
        Assert.Single(server.StoredFiles());
    }

    [PostgresFact]
    public async Task An_answer_that_needs_no_bytes_arrives_whole()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var server = await TestServer.StartAsync(database, ("Cairn:Limits:DefaultUserBytes", "8000000"));
        string token = await server.TokenAsync(await server.UserAsync("alice"), Right.Runs);
        byte[] there = Bytes(7_000_000), more = Bytes(7_500_000, 2);
        await PutAsync(server, token, there);
        for (int i = 0; i < 15; i++)
        {
            Assert.Equal((204, null), await PutAsync(server, token, there));
            Assert.Equal((507, "STORAGE_FULL"), await PutAsync(server, token, more));
        }
    }

    [PostgresFact]
    public async Task Nobody_learns_what_others_have()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var server = await TestServer.StartAsync(database);
        string alice = await server.TokenAsync(await server.UserAsync("alice"), Right.Runs), bob = await server.TokenAsync(await server.UserAsync("bob"), Right.Runs);
        byte[] bytes = Bytes(5000);
        await PutAsync(server, alice, bytes);
        Assert.Equal(404, await StatusAsync(server, bob, Hash(bytes)));
        Assert.Equal((400, "WRONG_HASH"), await PutAsync(server, bob, Bytes(10), Hash(bytes))); // knowing the hash is not having the file
        Assert.Equal(404, await StatusAsync(server, bob, Hash(bytes)));
        Assert.Equal((204, null), await PutAsync(server, bob, bytes));
        Assert.Equal(200, await StatusAsync(server, bob, Hash(bytes)));
        Assert.Single(server.StoredFiles());
    }

    [PostgresFact]
    public async Task Wrong_uploads_are_refused_and_leave_nothing()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var server = await TestServer.StartAsync(database, ("Cairn:Limits:MaxFileBytes", "100000"));
        var user = await server.UserAsync("alice");
        string token = await server.TokenAsync(user, Right.Runs), other = await server.TokenAsync(user, Right.Tokens);
        // Every time: the answer must not get lost because the server hangs up on what is still being sent.
        foreach (int size in Enumerable.Repeat(new[] { 100_001, 400_000 }, 20).SelectMany(s => s)) Assert.Equal((413, "FILE_TOO_BIG"), await PutAsync(server, token, Bytes(size)));
        Assert.Equal((400, "BAD_REQUEST"), await PutAsync(server, token, Bytes(10), Hash(Bytes(10)).ToUpperInvariant()));
        Assert.Equal((403, "RIGHT_MISSING"), await PutAsync(server, other, Bytes(10)));
        Assert.Equal((401, "TOKEN_ENDED"), await PutAsync(server, "nothing", Bytes(10)));

        using (var request = new HttpRequestMessage(HttpMethod.Put, "/v1/files/" + Hash(Bytes(10))) { Content = new ByteArrayContent(Bytes(10)) })
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.TransferEncodingChunked = true;
            using var answer = await server.Http.SendAsync(request);
            Assert.Equal(411, (int)answer.StatusCode);
        }

        // The client goes away in the middle.
        using (var client = new TcpClient())
        {
            var address = new Uri(server.Address);
            await client.ConnectAsync(address.Host, address.Port);
            await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"PUT /v1/files/{Hash(Bytes(5000))} HTTP/1.1\r\nHost: x\r\nAuthorization: Bearer {token}\r\nContent-Length: 5000\r\n\r\nonly this"));
            await Task.Delay(300);
        }
        for (int i = 0; i < 50 && server.IncomingFiles().Length > 0; i++) await Task.Delay(100);
        Assert.Empty(server.IncomingFiles());
        Assert.Empty(server.StoredFiles());
        Assert.Equal(0L, await database.SqlAsync("select count(*) from user_files"));
        Assert.DoesNotMatch("(?m)^(Error|Critical): ", server.Log.Text);
    }

    [PostgresFact]
    public async Task Uploads_at_the_same_time_can_not_pass_the_limit_together()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var server = await TestServer.StartAsync(database, ("Cairn:Limits:DefaultUserBytes", "50000"));
        string token = await server.TokenAsync(await server.UserAsync("alice"), Right.Runs);
        var results = await Task.WhenAll(Enumerable.Range(1, 12).Select(i => PutAsync(server, token, Bytes(10_000, i))));
        Assert.Equal(5, results.Count(r => r.Status == 204));
        Assert.All(results.Where(r => r.Status != 204), r => Assert.Equal((507, "STORAGE_FULL"), r));
        Assert.Equal(5, server.StoredFiles().Length);

        int kept = Array.FindIndex(results, r => r.Status == 204) + 1;
        Assert.Equal((204, null), await PutAsync(server, token, Bytes(10_000, kept))); // one it has, though storage is full
        await database.SqlAsync("update users set limit_bytes = 70000");
        int missing = Array.FindIndex(results, r => r.Status != 204) + 1;
        Assert.Equal((204, null), await PutAsync(server, token, Bytes(10_000, missing))); // and more once there is room
    }

    [PostgresFact]
    public async Task Tiny_files_count_as_what_they_take_on_the_disk()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var server = await TestServer.StartAsync(database, ("Cairn:Limits:DefaultUserBytes", "10000"));
        string token = await server.TokenAsync(await server.UserAsync("alice"), Right.Runs);
        foreach (var (file, status) in new[] { (1, 204), (2, 204), (3, 507) }) Assert.Equal(status, (await PutAsync(server, token, Bytes(4, file))).Status);
    }

    [PostgresFact]
    public async Task The_same_file_sent_many_times_at_once_is_there_once()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var server = await TestServer.StartAsync(database);
        string[] tokens = [await server.TokenAsync(await server.UserAsync("alice"), Right.Runs), await server.TokenAsync(await server.UserAsync("bob"), Right.Runs)];
        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(i => PutAsync(server, tokens[i % 2], Bytes(200_000))));
        Assert.All(results, r => Assert.Equal((204, null), r));
        Assert.Single(server.StoredFiles());
        Assert.Equal(2L, await database.SqlAsync("select count(*) from user_files"));
    }

    [PostgresFact]
    public async Task A_file_nobody_registers_is_deleted_after_a_day()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var server = await TestServer.StartAsync(database);
        string alice = await server.TokenAsync(await server.UserAsync("alice"), Right.Runs), bob = await server.TokenAsync(await server.UserAsync("bob"), Right.Runs);
        var cleanUp = server.App.Services.GetRequiredService<CleanUp>();
        await PutAsync(server, alice, Bytes(1000));
        await PutAsync(server, alice, Bytes(2000));

        server.Clock.Now += TimeSpan.FromHours(20);
        await PutAsync(server, alice, Bytes(2000)); // sent again: its day starts anew
        await PutAsync(server, bob, Bytes(1000)); // now bob's too
        Assert.Equal(0, await cleanUp.RunAsync(default));

        server.Clock.Now += TimeSpan.FromHours(5);
        await cleanUp.RunAsync(default);
        Assert.Equal(404, await StatusAsync(server, alice, Hash(Bytes(1000))));
        Assert.Equal(200, await StatusAsync(server, bob, Hash(Bytes(1000)))); // the bytes stay for him
        Assert.Equal(200, await StatusAsync(server, alice, Hash(Bytes(2000))));

        server.Clock.Now += TimeSpan.FromHours(25);
        await database.SqlAsync("update server_state set cleanup_paused_until = $1", server.Clock.Now.UtcDateTime.AddHours(1));
        Assert.Equal(0, await cleanUp.RunAsync(default)); // a backup is being made
        Assert.Equal(2, server.StoredFiles().Length);
        server.Clock.Now += TimeSpan.FromHours(2);
        Assert.Equal(2, await cleanUp.RunAsync(default));
        Assert.Empty(server.StoredFiles());
        Assert.Equal(0L, await database.SqlAsync("select count(*) from files"));
    }

    [PostgresFact]
    public async Task Bytes_the_database_does_not_know_are_deleted()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var server = await TestServer.StartAsync(database);
        var store = server.App.Services.GetRequiredService<IFileStore>();
        using (var file = await store.ReceiveAsync(new MemoryStream(Bytes(10)), default)) store.Keep(file);
        var cleanUp = server.App.Services.GetRequiredService<CleanUp>();
        Assert.Equal(0, await cleanUp.RunAsync(default)); // perhaps an upload that is just ending
        server.Clock.Now += TimeSpan.FromDays(2);
        Assert.Equal(1, await cleanUp.RunAsync(default));
        Assert.Empty(server.StoredFiles());
    }

    [PostgresFact]
    public async Task The_clean_up_never_takes_a_file_that_is_just_being_sent()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var server = await TestServer.StartAsync(database);
        string token = await server.TokenAsync(await server.UserAsync("alice"), Right.Runs);
        var cleanUp = server.App.Services.GetRequiredService<CleanUp>();
        byte[] bytes = Bytes(20_000);
        for (int i = 0; i < 25; i++)
        {
            await PutAsync(server, token, bytes);
            await database.SqlAsync("delete from user_files"); // nobody has it: the clean-up wants it, and the upload brings it back
            var put = PutAsync(server, token, bytes);
            await Task.WhenAll(put, cleanUp.RunAsync(default));
            Assert.Equal((204, null), await put);
            Assert.Equal(200, await StatusAsync(server, token, Hash(bytes)));
        }
    }
}
