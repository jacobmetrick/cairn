using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Cairn.Client;

namespace Cairn.Server.Tests;

/// <summary>The mod's side of signing in, against made-up answers.</summary>
public sealed class SignInClientTests
{
    [Theory]
    [InlineData("cairn.my.org", "https://cairn.my.org")]
    [InlineData("  HTTPS://Cairn.My.Org/connect?code=1 ", "https://cairn.my.org")]
    [InlineData("cairn.my.org:8443", "https://cairn.my.org:8443")]
    [InlineData("http://cairn.my.org", null)]
    [InlineData("file:///c:/windows", null)]
    [InlineData("https://user:pass@cairn.my.org", null)]
    [InlineData("not an address", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void An_address_is_kept_in_one_form(string? typed, string? kept) => Assert.Equal(kept, ServerAddress.Parse(typed, allowHttp: false));

    [Fact]
    public void Without_https_only_for_tests() => Assert.Equal("http://localhost:5080", ServerAddress.Parse("http://localhost:5080/", allowHttp: true));

    [Fact]
    public async Task It_shows_the_code_and_waits_until_the_player_is_done()
    {
        var server = new Answers("PENDING", null, "PENDING", "DONE");
        SignInStarted? shown = null;
        var answer = await server.SignIn().RunAsync(new SignInRequest { ClientName = "cairn-sync", ProfileLabel = "Profile 2", ProfileKey = "modded/profile2" }, s => shown = s, default);
        Assert.Equal(SignInOutcome.Done, answer.State);
        Assert.Equal(("the-token", "Alice", "u1"), (answer.Token, answer.UserName, answer.UserId));
        Assert.Equal(("ABCD-EFGH", "https://cairn.my.org/connect"), (shown!.UserCode, shown.ShortUrl));
        Assert.Equal(4, server.Polls); // an answer that didn't come is no end
        var sent = JsonNode.Parse(server.Bodies[0])!;
        Assert.Equal(["RIGHT_RUNS"], sent["rights"]!.AsArray().Select(r => (string)r!));
        Assert.Equal("modded/profile2", (string)sent["profileKey"]!);
    }

    [Theory]
    [InlineData("REFUSED", SignInOutcome.Refused)]
    [InlineData("EXPIRED", SignInOutcome.Expired)]
    public async Task It_ends_when_the_server_says_so(string state, SignInOutcome ends)
    {
        var answer = await new Answers(state).SignIn().RunAsync(new SignInRequest(), _ => { }, default);
        Assert.Equal((ends, ""), (answer.State, answer.Token));
    }

    [Fact]
    public async Task It_gives_up_when_the_code_has_run_out()
    {
        var server = new Answers("PENDING");
        Assert.Equal(SignInOutcome.Expired, (await server.SignIn().RunAsync(new SignInRequest(), _ => { }, default)).State);
        Assert.Equal(600 / 3, server.Polls);
    }

    [Theory]
    [InlineData("steam://run/1")]
    [InlineData("http://cairn.my.org/connect")]
    [InlineData("")]
    public async Task It_never_shows_a_page_that_may_not_be_opened(string page)
    {
        var server = new Answers("DONE") { Page = page };
        await Assert.ThrowsAsync<ServerException>(() => server.SignIn().RunAsync(new SignInRequest(), _ => Assert.Fail("shown"), default));
        Assert.Equal(0, server.Polls);
    }

    [Fact]
    public async Task It_can_be_cancelled()
    {
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new Answers("PENDING").SignIn().RunAsync(new SignInRequest(), _ => cancel.Cancel(), cancel.Token));
    }

    /// <summary>A server that answers the polls one after the other, the last one again and again. Null: no connection.</summary>
    private sealed class Answers(params string?[] states) : HttpMessageHandler
    {
        public int Polls;
        public string Page = "https://cairn.my.org/connect/ABCD-EFGH";
        public readonly List<string> Bodies = [];

        public Cairn.Client.SignIn SignIn() => new(new JsonServerApi(new HttpClient(this) { BaseAddress = new Uri("https://cairn.my.org") }, "", "cairn-sync/0.1.0"), allowHttp: false,
            (_, cancel) => { cancel.ThrowIfCancellationRequested(); return Task.CompletedTask; });

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(cancel));
            JsonObject answer;
            if (request.RequestUri!.AbsolutePath == "/v1/sign-ins")
                answer = new JsonObject { ["userCode"] = "ABCD-EFGH", ["signInUrl"] = Page, ["pollSecret"] = "secret", ["expiresInSeconds"] = 600, ["pollIntervalSeconds"] = 3, ["shortUrl"] = "https://cairn.my.org/connect" };
            else
            {
                Assert.Equal("secret", (string)JsonNode.Parse(Bodies[^1])!["pollSecret"]!);
                if (states[Math.Min(Polls++, states.Length - 1)] is not { } state) throw new HttpRequestException("no network");
                answer = new JsonObject { ["state"] = "SIGN_IN_STATE_" + state };
                if (state == "DONE") (answer["token"], answer["user"]) = ("the-token", new JsonObject { ["userId"] = "u1", ["displayName"] = "Alice" });
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer.ToJsonString(), Encoding.UTF8, "application/json") };
        }
    }
}
