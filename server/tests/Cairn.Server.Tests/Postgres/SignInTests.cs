using System.Net;
using System.Text.RegularExpressions;
using Cairn.Cli;
using Cairn.Server.Accounts;
using Cairn.V1;
using Google.Rpc;
using Grpc.Core;

namespace Cairn.Server.Tests.Postgres;

/// <summary>A server with a sign-in provider, and people with browsers.</summary>
internal sealed class SignInWorld : IAsyncDisposable
{
    public TestDatabase Database { get; private init; } = null!;
    public TestServer Server { get; private init; } = null!;
    public TestProvider Provider { get; private init; } = null!;

    public static async Task<SignInWorld> StartAsync(bool announcesSignOut = true, params (string, string?)[] settings)
    {
        var provider = await TestProvider.StartAsync(announcesSignOut);
        var database = await TestDatabase.CreateAsync();
        int port = FreePort();
        var server = await TestServer.StartAsync(database, [("urls", $"http://127.0.0.1:{port}"), ("Cairn:PublicUrl", $"http://127.0.0.1:{port}"), ("Cairn:AllowHttp", "true"), ("Cairn:SignIn:Provider", provider.Address), ("Cairn:SignIn:ClientSecret", "secret"),
            ("Cairn:SignIn:LogoutUrl", announcesSignOut ? "" : provider.Address + "/logout?rd={return}"), .. settings]);
        return new SignInWorld { Provider = provider, Database = database, Server = server };
    }

    /// <summary>The address a server is known by must be settled before it starts.</summary>
    private static int FreePort()
    {
        using var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    public Browser BrowserOf(string who) => new(this, who);

    public static StartSignInRequest Ask(string computer = "computer-1", string profile = "modded/profile1", params Right[] rights) => new()
    {
        Client = new V1.Client { Name = "cairn-sync", Version = "1.0.0" }, Computer = new Computer { Id = computer, Name = "Desk <PC>" }, ProfileKey = profile, ProfileLabel = "Modded profile 1", Rights = { rights.Length == 0 ? [Right.Runs] : rights },
    };

    public async Task<StartSignInResponse> BeginAsync(StartSignInRequest? ask = null)
    {
        using var grpc = Server.Grpc();
        return await grpc.SignIn.StartSignInAsync(ask ?? Ask());
    }

    public async Task<PollSignInResponse> PollAsync(StartSignInResponse start)
    {
        using var grpc = Server.Grpc();
        return await grpc.SignIn.PollSignInAsync(new PollSignInRequest { PollSecret = start.PollSecret });
    }

    /// <summary>The whole way: a token for this person.</summary>
    public async Task<PollSignInResponse> SignInAsync(string who, StartSignInRequest? ask = null, bool asAdmin = true)
    {
        var start = await BeginAsync(ask);
        using var browser = BrowserOf(who);
        await browser.OpenAsync(start.SignInUrl);
        await browser.PressAsync("connect", asAdmin);
        return await PollAsync(start);
    }

    public async ValueTask DisposeAsync()
    {
        await Server.DisposeAsync();
        await Database.DisposeAsync();
        await Provider.DisposeAsync();
    }

    public sealed class Browser : IDisposable
    {
        private readonly SignInWorld _world;
        private readonly CookieContainer _cookies = new();
        private readonly HttpClient _http;
        public string Page { get; private set; } = "";
        public HttpResponseMessage Answer { get; private set; } = null!;

        public Browser(SignInWorld world, string who)
        {
            _world = world;
            _http = new HttpClient(new HttpClientHandler { CookieContainer = _cookies });
            Sits(who);
        }

        /// <summary>Who is at the keyboard when the provider asks.</summary>
        public void Sits(string who) => _cookies.Add(new Uri(_world.Provider.Address), new Cookie("who", who));

        public async Task OpenAsync(string address) => await ReadAsync(await _http.GetAsync(address));

        public async Task PressAsync(string button, bool asAdmin = false)
        {
            var form = Regex.Matches(Page, "<input type=\"hidden\" name=\"([^\"]+)\" value=\"([^\"]*)\"").ToDictionary(m => m.Groups[1].Value, m => WebUtility.HtmlDecode(m.Groups[2].Value));
            form["do"] = button;
            if (asAdmin && Page.Contains("id=\"admin\"")) form["admin"] = "yes";
            await PostAsync(form);
        }

        public async Task PostAsync(Dictionary<string, string> form) => await ReadAsync(await _http.PostAsync(_world.Server.Address + "/connect", new FormUrlEncodedContent(form)));

        private async Task ReadAsync(HttpResponseMessage answer) 
        {
            (Answer, Page) = (answer, await answer.Content.ReadAsStringAsync());
            if ((int)answer.StatusCode >= 500) throw new InvalidOperationException($"{answer.RequestMessage!.RequestUri} gave {(int)answer.StatusCode}\n{_world.Server.Log.Text}");
        }
        public int Status => (int)Answer.StatusCode;
        public string Who => WebUtility.HtmlDecode(Regex.Match(Page, "id=\"who\">([^<]*)<").Groups[1].Value);
        public void Dispose() => _http.Dispose();
    }
}

[Trait("Needs", "Postgres")]
public sealed class SignInTests
{
    [PostgresFact]
    public async Task A_person_connects_a_computer_and_it_gets_its_token_once()
    {
        await using var world = await SignInWorld.StartAsync();
        var start = await world.BeginAsync();
        Assert.Matches("^[A-Z]{4}-[A-Z]{4}$", start.UserCode);
        Assert.Equal((world.Server.Address + "/connect?code=" + start.UserCode, world.Server.Address + "/connect"), (start.SignInUrl, start.ShortUrl));
        Assert.Equal(SignInState.Pending, (await world.PollAsync(start)).State);

        using var browser = world.BrowserOf("alice");
        await browser.OpenAsync(start.SignInUrl);
        Assert.Equal("Alice", browser.Who);
        Assert.Contains(start.UserCode, browser.Page);
        Assert.Contains("Desk &lt;PC&gt;", browser.Page); // what a client says is only ever text
        Assert.Contains("Modded profile 1", browser.Page);
        Assert.Equal(SignInState.Pending, (await world.PollAsync(start)).State); // opening it approves nothing

        await browser.PressAsync("connect");
        Assert.Contains("is connected as", browser.Page);
        var done = await world.PollAsync(start);
        Assert.Equal((SignInState.Done, "Alice"), (done.State, done.User.DisplayName));
        Assert.Equal(("cairn-sync", "Desk <PC>", "Modded profile 1"), (done.TokenInfo.Client.Name, done.TokenInfo.Computer.Name, done.TokenInfo.ProfileLabel));
        Assert.Equal([Right.Runs], done.TokenInfo.Rights);
        Assert.Equal(SignInState.Expired, (await world.PollAsync(start)).State);
        Assert.Equal(200, (await world.Server.CallAsync(HttpMethod.Get, "/v1/runs", null, done.Token)).Status);
        await browser.OpenAsync(start.SignInUrl);
        Assert.Equal(404, browser.Status); // the code is used up
        Assert.Equal(0L, await world.Database.SqlAsync("select count(*) from sign_ins"));
        Assert.DoesNotContain(done.Token[6..], world.Server.Log.Text);
        Assert.DoesNotContain(start.PollSecret, world.Server.Log.Text);
    }

    [PostgresFact]
    public async Task Nothing_but_the_pages_own_button_approves()
    {
        await using var world = await SignInWorld.StartAsync();
        var start = await world.BeginAsync();
        using var browser = world.BrowserOf("alice");
        await browser.OpenAsync(start.SignInUrl);
        await browser.PostAsync(new() { ["code"] = start.UserCode, ["do"] = "connect" }); // another site's form
        Assert.Equal(400, browser.Status);
        using var stranger = world.BrowserOf("bob");
        await stranger.PostAsync(new() { ["code"] = start.UserCode, ["do"] = "connect" });
        Assert.Equal(400, stranger.Status);
        Assert.Equal(SignInState.Pending, (await world.PollAsync(start)).State);

        var headers = browser.Answer.Headers;
        Assert.Contains("frame-ancestors 'none'", headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("no-referrer", headers.GetValues("Referrer-Policy").Single());
        Assert.True(headers.CacheControl!.NoStore);
    }

    [PostgresFact]
    public async Task Cancel_wrong_codes_and_time_are_told()
    {
        await using var world = await SignInWorld.StartAsync();
        var start = await world.BeginAsync();
        using var browser = world.BrowserOf("alice");
        await browser.OpenAsync(world.Server.Address + "/connect"); // typed in: the page asks for the code
        Assert.Contains("name=\"code\"", browser.Page);
        await browser.OpenAsync(world.Server.Address + "/connect?code=" + start.UserCode.ToLowerInvariant().Replace("-", " ")); // as people type
        Assert.Contains("id=\"connect\"", browser.Page);
        await browser.PressAsync("cancel");
        Assert.Equal(SignInState.Refused, (await world.PollAsync(start)).State);
        await browser.OpenAsync(world.Server.Address + "/connect?code=BBBB-BBBB");
        Assert.Equal(404, browser.Status);

        var late = await world.BeginAsync();
        await browser.OpenAsync(late.SignInUrl);
        world.Server.Clock.Now += TimeSpan.FromMinutes(11);
        await browser.PressAsync("connect");
        Assert.Equal(404, browser.Status);
        Assert.Equal(SignInState.Expired, (await world.PollAsync(late)).State);
    }

    [PostgresFact]
    public async Task Use_another_account_works_with_and_without_the_standard_sign_out()
    {
        foreach (bool announced in new[] { true, false })
        {
            await using var world = await SignInWorld.StartAsync(announced);
            var start = await world.BeginAsync();
            using var browser = world.BrowserOf("alice");
            await browser.OpenAsync(start.SignInUrl);
            Assert.Equal("Alice", browser.Who);
            browser.Sits("bob");
            await browser.PressAsync("other");
            Assert.Equal("Bob", browser.Who);
            await browser.PressAsync("connect");
            Assert.Equal("Bob", (await world.PollAsync(start)).User.DisplayName);
        }
    }

    [PostgresFact]
    public async Task Profiles_get_tokens_of_their_own_and_connecting_again_replaces_one()
    {
        await using var world = await SignInWorld.StartAsync();
        var first = await world.SignInAsync("alice");
        var second = await world.SignInAsync("bob", SignInWorld.Ask(profile: "modded/profile2"));
        var again = await world.SignInAsync("alice");
        Assert.Equal(401, await MeAsync(first.Token));
        Assert.Equal((200, 200), (await MeAsync(second.Token), await MeAsync(again.Token)));
        Assert.Equal(first.User.UserId, again.User.UserId); // recognised, not made anew
        Assert.NotEqual(first.User.UserId, second.User.UserId);
        async Task<int> MeAsync(string token) => (await world.Server.CallAsync(HttpMethod.Get, "/v1/me", null, token)).Status;
    }

    [PostgresFact]
    public async Task Admin_rights_come_from_the_provider_and_go_with_it()
    {
        await using var world = await SignInWorld.StartAsync();
        var ask = SignInWorld.Ask(rights: [Right.Runs, Right.Admin]);
        var alice = await world.SignInAsync("alice", ask);
        var bob = await world.SignInAsync("bob", ask);
        Assert.Contains(Right.Admin, alice.TokenInfo.Rights);
        Assert.Equal([Right.Runs], bob.TokenInfo.Rights);
        Assert.Equal((200, 403), (await UsersAsync(alice.Token), await UsersAsync(bob.Token)));
        Assert.Equal([Right.Runs], (await world.SignInAsync("alice", ask, asAdmin: false)).TokenInfo.Rights); // only with the box ticked
        alice = await world.SignInAsync("alice", ask);

        world.Provider.Groups["alice"] = ["cairn-users"];
        await world.SignInAsync("alice", SignInWorld.Ask("computer-2")); // elsewhere, and without asking for it
        Assert.Equal(403, await UsersAsync(alice.Token)); // the older token has lost it too
        async Task<int> UsersAsync(string token) => (await world.Server.CallAsync(HttpMethod.Get, "/v1/admin/users", null, token)).Status;
    }

    [PostgresFact]
    public async Task A_link_from_elsewhere_is_marked_and_ended_sign_ins_give_no_token()
    {
        await using var world = await SignInWorld.StartAsync();
        var start = await world.BeginAsync();
        using var browser = world.BrowserOf("alice");
        await browser.OpenAsync(start.SignInUrl);
        Assert.DoesNotContain("another internet address", browser.Page);
        await world.Database.SqlAsync("update sign_ins set started_from = '203.0.113.7'");
        await browser.OpenAsync(start.SignInUrl);
        Assert.Contains("another internet address", browser.Page);

        await browser.PressAsync("connect"); // approved, and blocked before the client collects it
        var id = (Guid)(await world.Database.SqlAsync("select user_id from users"))!;
        await ((Administration)world.Server.App.Services.GetService(typeof(Administration))!).BlockAsync(id.ToString(), true, default);
        await ((Administration)world.Server.App.Services.GetService(typeof(Administration))!).BlockAsync(id.ToString(), false, default);
        Assert.Equal(SignInState.Expired, (await world.PollAsync(start)).State);
    }

    [PostgresFact]
    public async Task People_who_may_not_use_the_server_stay_out()
    {
        await using var world = await SignInWorld.StartAsync(true, ("Cairn:SignIn:UserValue", "cairn-users"));
        world.Provider.Groups["bob"] = ["something-else"];
        Assert.Equal(SignInState.Refused, (await world.SignInAsync("bob")).State);
        Assert.Equal(0L, await world.Database.SqlAsync("select count(*) from users"));
        Assert.Equal(SignInState.Done, (await world.SignInAsync("alice")).State);
        await world.Database.SqlAsync("update users set blocked = true");
        Assert.Equal(SignInState.Refused, (await world.SignInAsync("alice")).State);
        using var nobody = world.BrowserOf("nobody"); // the provider says no
        await nobody.OpenAsync((await world.BeginAsync()).SignInUrl);
        Assert.Contains("work", nobody.Page);
        Assert.Equal(400, nobody.Status);
    }

    [PostgresFact]
    public async Task Asking_too_often_is_stopped()
    {
        await using var world = await SignInWorld.StartAsync();
        RpcException? stopped = null;
        for (int i = 0; i < 30 && stopped == null; i++)
            try { await world.BeginAsync(); } catch (RpcException e) { stopped = e; }
        Assert.Equal("TOO_MANY_REQUESTS", stopped!.GetRpcStatus()!.GetDetail<ErrorInfo>()!.Reason);
        var (status, _) = await world.Server.CallAsync(HttpMethod.Post, "/v1/sign-ins", "{}");
        Assert.Equal(429, status);
    }

    [PostgresFact]
    public async Task Odd_requests_and_a_server_without_a_provider_are_answered_plainly()
    {
        await using var world = await SignInWorld.StartAsync();
        foreach (var ask in new[] { new StartSignInRequest(), SignInWorld.Ask("x"), SignInWorld.Ask(rights: [(Right)77]), SignInWorld.Ask(rights: [Right.Admin]) })
            Assert.Equal(StatusCode.InvalidArgument, (await Assert.ThrowsAsync<RpcException>(() => world.BeginAsync(ask))).StatusCode);

        await using var database = await TestDatabase.CreateAsync();
        await using var plain = await TestServer.StartAsync(database);
        Assert.Equal("NO_SIGN_IN", TestServer.Reason((await plain.CallAsync(HttpMethod.Post, "/v1/sign-ins", "{}")).Json));
        Assert.Equal(404, (await plain.CallAsync(HttpMethod.Get, "/connect")).Status);
    }

    [PostgresFact]
    public async Task The_tool_signs_in_remembers_it_and_signs_out()
    {
        await using var world = await SignInWorld.StartAsync();
        string folder = Directory.CreateTempSubdirectory("cairn-config-").FullName;
        try
        {
            var environment = new Dictionary<string, string> { ["CAIRN_CONFIG"] = folder };
            Assert.Equal(0, (await RunAsync("login", world.Server.Address, "--admin")).Code);
            Assert.StartsWith("Alice on ", (await RunAsync("me")).Output);
            Assert.Contains("cairn-cli", (await RunAsync("tokens")).Output);
            Assert.Contains("no public links", (await RunAsync("links")).Output); // the sign-in asked for that right too
            string made = (await RunAsync("tokens", "new", "script")).Output.Trim().Split('\n')[^1].Trim();
            Assert.StartsWith(Tokens.Prefix, made);
            var script = new StringWriter();
            Assert.Equal(0, await Commands.RunAsync(["list", "--server", world.Server.Address, "--allow-http"], new Dictionary<string, string> { ["CAIRN_TOKEN"] = made, ["CAIRN_CONFIG"] = folder }, script, script));
            string id = Regex.Match((await RunAsync("tokens")).Output, "([0-9a-f-]{36})  token \"script\"").Groups[1].Value;
            Assert.Equal(0, (await RunAsync("tokens", "revoke", id)).Code);

            Assert.Contains("Alice (admin): 0 runs", (await RunAsync("admin", "users")).Output);
            Assert.Contains("Alice may store 20 GB", (await RunAsync("admin", "limit", "alice", "20G")).Output);
            Assert.Equal(1, (await RunAsync("admin", "block", "Alice")).Code); // not oneself

            Assert.Equal(0, (await RunAsync("logout")).Code);
            Assert.Equal(2, (await RunAsync("me")).Code);
            Assert.DoesNotContain(Tokens.Prefix, File.ReadAllText(Path.Combine(folder, "settings.json")));

            async Task<(int Code, string Output)> RunAsync(params string[] args)
            {
                var text = new StringWriter();
                int code = await Commands.RunAsync([.. args, "--allow-http"], environment, text, text, address =>
                {
                    _ = Task.Run(async () =>
                    {
                        using var browser = world.BrowserOf("alice");
                        await browser.OpenAsync(address);
                        await browser.PressAsync("connect", asAdmin: true);
                    });
                    return true;
                });
                return (code, text.ToString());
            }
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
