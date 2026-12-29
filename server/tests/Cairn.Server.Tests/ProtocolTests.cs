using Cairn.Cli;
using Cairn.Server.Accounts;
using Cairn.V1;
using Grpc.AspNetCore.Server;
using Microsoft.AspNetCore.Builder;

namespace Cairn.Server.Tests;

public sealed class ProtocolTests
{
    private static readonly Dictionary<string, string> None = new() { ["CAIRN_CONFIG"] = Path.GetTempPath() }; // not the settings of whoever runs this

    [Fact]
    public async Task Info_reads_the_same_as_json_and_over_grpc_web()
    {
        await using var server = await TestServer.StartAsync(("Cairn:DisplayName", "Home"), ("Cairn:MinClientVersions:cairn-sync", "1.2.0"));
        var (status, json) = await server.CallAsync(HttpMethod.Get, "/v1/info");
        using var grpc = server.Grpc();
        var info = await new InfoService.InfoServiceClient(grpc.Channel).GetInfoAsync(new GetInfoRequest());

        Assert.Equal(200, status);
        Assert.Equal("Home", (string?)json!["displayName"]);
        Assert.Equal("8388608", (string?)json["limits"]!["maxFileBytes"]); // int64 is text
        Assert.Equal("1.2.0", (string?)json["minClientVersions"]!["cairn-sync"]);
        Assert.Equal((string?)json["serverId"], info.ServerId);
        Assert.Equal(CairnServer.Version, info.ServerVersion);
    }

    [Fact]
    public async Task Every_call_says_what_it_needs()
    {
        await using var server = await TestServer.StartAsync();
        var calls = ((Microsoft.AspNetCore.Routing.IEndpointRouteBuilder)server.App).DataSources.SelectMany(s => s.Endpoints).Where(e => e.Metadata.GetMetadata<GrpcMethodMetadata>() != null).ToList();
        Assert.NotEmpty(calls);
        // A written method has the attribute; one that only exists in the .proto answers "not written yet" and does nothing.
        Assert.All(calls.Where(c => c.Metadata.GetMetadata<GrpcMethodMetadata>()!.ServiceType.GetMethod(c.Metadata.GetMetadata<GrpcMethodMetadata>()!.Method.Name)!.DeclaringType!.Namespace == typeof(CairnServer).Namespace + ".Services"),
            c => Assert.Equal(1, c.Metadata.Count(m => m is NeedsNothingAttribute or NeedsTokenAttribute or NeedsRightAttribute)));
    }

    [Fact]
    public async Task An_unknown_address_is_404()
    {
        await using var server = await TestServer.StartAsync();
        Assert.Equal(404, (await server.CallAsync(HttpMethod.Get, "/v1/nothing")).Status);
    }

    [Fact]
    public async Task A_call_past_the_size_limit_is_413_with_a_reason()
    {
        await using var server = await TestServer.StartAsync(("Cairn:Limits:MaxCallBytes", "2048"));
        var (status, json) = await server.CallAsync(HttpMethod.Post, "/v1/sign-ins", "{\"x\":\"" + new string('x', 5000) + "\"}");
        Assert.Equal(413, status);
        Assert.Equal("CALL_TOO_BIG", TestServer.Reason(json));
    }

    [Fact]
    public async Task The_server_refuses_to_start_with_wrong_settings()
    {
        await Assert.ThrowsAnyAsync<Exception>(() => TestServer.StartAsync(("Cairn:Limits:MaxPageSize", "0")));
        await Assert.ThrowsAnyAsync<Exception>(() => TestServer.StartAsync(
            ("Cairn:PublicUrl", "https://cairn.my.org"), ("Cairn:SignIn:Provider", "https://auth.my.org"), ("Cairn:SignIn:ClientSecret", "secret"),
            ("Cairn:SignIn:LogoutUrl", "http://auth.my.org/logout?rd={return}")));
    }

    [Fact]
    public async Task An_oversized_anonymous_call_gets_413_even_below_max_call_bytes()
    {
        await using var server = await TestServer.StartAsync();
        var (status, json) = await server.CallAsync(HttpMethod.Post, "/v1/sign-ins", "{\"x\":\"" + new string('x', 20_000) + "\"}");
        Assert.Equal(413, status);
        Assert.Equal("CALL_TOO_BIG", TestServer.Reason(json));
    }

    [Fact]
    public void Request_limits_evict_expired_windows_and_bound_memory()
    {
        var clock = new TestClock();
        using var limits = new Cairn.Server.Protocol.RequestLimits(clock);
        for (int i = 0; i < 20; i++) Assert.True(limits.Allow("start", "198.51.100.1"));
        Assert.False(limits.Allow("start", "198.51.100.1"));
        clock.Now += TimeSpan.FromSeconds(Cairn.Server.Protocol.RequestLimits.Seconds);
        Assert.True(limits.Allow("start", "198.51.100.2"));
        Assert.Equal(1, limits.TrackedEntries);
    }

    [Fact]
    public void Default_trusted_proxies_are_loopback_only()
    {
        var options = new CairnOptions();
        Assert.Equal(["127.0.0.0/8", "::1/128"], options.TrustedProxies);
    }

    [Fact]
    public async Task The_tool_shows_the_server()
    {
        await using var server = await TestServer.StartAsync(("Cairn:DisplayName", "Home"));
        var (output, error) = (new StringWriter(), new StringWriter());
        Assert.Equal(0, await Commands.RunAsync(["info", "--server", server.Address, "--allow-http"], None, output, error));
        Assert.StartsWith($"Home, version {CairnServer.Version}", output.ToString());
        Assert.Equal(2, await Commands.RunAsync(["info", "--server", server.Address], None, output, error));
        Assert.Contains("no HTTPS", error.ToString());
    }

    [Fact]
    public async Task The_tool_says_when_nobody_answers()
    {
        var error = new StringWriter();
        Assert.Equal(1, await Commands.RunAsync(["info", "--allow-http"], new Dictionary<string, string>(None) { ["CAIRN_SERVER"] = "http://127.0.0.1:9" }, new StringWriter(), error));
        Assert.Contains("can't be reached", error.ToString());
    }
}
