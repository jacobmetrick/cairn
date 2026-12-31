using System.Text;
using Cairn.Client;
using Cairn.Mods;
using Xunit;

namespace CairnSync.Tests;

public sealed class ConnectionTests
{
    private static readonly GameProfile One = GameProfile.Create(1, modded: true), Two = GameProfile.Create(2, modded: true), Plain = GameProfile.Create(1, modded: false);
    private static readonly Connection Alice = new("https://cairn.my.org", "s1", "secret-a", "u1", "Alice"), Bob = Alice with { Token = "secret-b", UserId = "u2", UserName = "Bob" };

    private readonly MemoryFiles _files = new();
    private readonly List<string> _log = [];
    private readonly Servers _servers = new();

    private Connections Open() => new(_files, _log.Add);
    private Connector Connector(Connections connections) => new(connections, _servers, "0.1.0", "Desk PC", _log.Add);

    [Fact]
    public void Each_profile_has_its_own_connection_and_keeps_it()
    {
        var first = Open();
        Assert.True(first.Set(One, Alice));
        Assert.True(first.Set(Two, Bob));
        var again = Open();
        Assert.Equal((Alice, Bob, null), (again.Of(One), again.Of(Two), again.Of(Plain)));
        Assert.Equal(first.ComputerId, again.ComputerId);
        Assert.True(again.Set(One, null));
        Assert.Equal((null, Bob), (Open().Of(One), Open().Of(Two)));
    }

    [Fact]
    public void What_can_not_be_saved_does_not_hold()
    {
        var c = Open();
        c.Set(One, Alice);
        _files.FailsWriting = true;
        Assert.False(c.Set(One, null));
        Assert.Equal(Alice, c.Of(One));
    }

    [Theory]
    [InlineData("""{"version":2,"computer":"x","profiles":{}}""")]
    [InlineData(null)]
    public void A_newer_or_unreadable_file_is_left_alone(string? text)
    {
        _files.All[Connections.FileName] = Encoding.UTF8.GetBytes(text ?? "something");
        _files.HidesReads = text == null;
        var c = Open();
        Assert.False(c.Set(One, Alice));
        Assert.Null(c.Of(One));
        Assert.Equal(text ?? "something", Encoding.UTF8.GetString(_files.All[Connections.FileName]));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"version":1,"computer":5,"profiles":3}""")]
    [InlineData("""{"version":1,"computer":"x","profiles":{"modded/profile1":{"server":7}}}""")]
    public void A_damaged_file_means_signing_in_again(string text)
    {
        _files.All[Connections.FileName] = Encoding.UTF8.GetBytes(text);
        var c = Open();
        Assert.Null(c.Of(One));
        Assert.True(c.Set(One, Alice));
        Assert.Equal(Alice, Open().Of(One));
    }

    [Fact]
    public async Task Signing_in_connects_the_profile_it_was_started_for()
    {
        var c = Open();
        var connector = Connector(c);
        var steps = new List<ConnectStep>();
        connector.Changed += () => steps.Add(connector.Step);
        await connector.ConnectAsync(Two, " Cairn.My.Org/connect ");
        Assert.Equal([ConnectStep.Starting, ConnectStep.Waiting, ConnectStep.Idle], steps);
        Assert.Null(connector.Problem);
        Assert.Equal(("https://cairn.my.org", "server-id", "new-token", "Alice"), (c.Of(Two)!.Server, c.Of(Two)!.ServerId, c.Of(Two)!.Token, c.Of(Two)!.UserName));
        Assert.Null(c.Of(One));
        Assert.Equal(("cairn-sync", "Profile 2", "modded/profile2", "Desk PC", c.ComputerId),
            (_servers.Asked!.ClientName, _servers.Asked.ProfileLabel, _servers.Asked.ProfileKey, _servers.Asked.ComputerName, _servers.Asked.ComputerId));
        Assert.DoesNotContain(_log, l => l.Contains("token") || l.Contains("my.org") || l.Contains("Alice"));
    }

    [Fact]
    public async Task Only_who_wants_links_asks_for_that_right()
    {
        _servers.Features = ["links", "search"];
        var c = Open();
        var connector = Connector(c);
        await connector.ConnectAsync(One, "cairn.my.org");
        Assert.Equal((false, null), (_servers.Asked!.Links, c.Of(One)!.Links));
        await connector.ConnectAsync(One, "cairn.my.org", links: true);
        Assert.Equal((true, true), (_servers.Asked.Links, Open().Of(One)!.Links));
        Assert.Equal(["new-token"], _servers.SignedOut); // the first one isn't needed any more
        c.MarkEnded(One, "new-token");
        await connector.ConnectAsync(One, "cairn.my.org");
        Assert.True(c.Of(One)!.Links); // who had it keeps it
        _servers.Features = [];
        await connector.ConnectAsync(Two, "cairn.my.org", links: true);
        Assert.Equal((false, false), (_servers.Asked.Links, c.Of(Two)!.Links));
    }

    [Theory]
    [InlineData("", "connect.bad_address")]
    [InlineData("a b", "connect.bad_address")]
    [InlineData("http://cairn.my.org", "connect.no_https")]
    public async Task A_wrong_address_asks_no_server(string typed, string problem)
    {
        var connector = Connector(Open());
        await connector.ConnectAsync(One, typed);
        Assert.Equal((problem, ConnectStep.Idle, 0), (connector.Problem, connector.Step, _servers.Calls));
    }

    [Theory]
    [InlineData("", 0, "connect.unreachable")]
    [InlineData(ServerException.NotCairn, 0, "connect.not_cairn")]
    [InlineData(ServerException.TooLarge, 0, "connect.not_cairn")]
    [InlineData("", 404, "connect.not_cairn")]
    [InlineData("", 302, "connect.not_cairn")]
    [InlineData("CLIENT_TOO_OLD", 400, "connect.too_old")]
    [InlineData("NO_SIGN_IN", 400, "connect.no_sign_in")]
    [InlineData("TOO_MANY_REQUESTS", 429, "connect.too_often")]
    [InlineData("INTERNAL", 500, "connect.failed")]
    [InlineData("", 502, "connect.failed")]
    public async Task What_went_wrong_is_said(string reason, int status, string problem)
    {
        _servers.Fails = new ServerException(reason, status, "");
        var connector = Connector(Open());
        await connector.ConnectAsync(One, "cairn.my.org");
        Assert.Equal((problem, ConnectStep.Idle), (connector.Problem, connector.Step));
        connector.Forget();
        Assert.Null(connector.Problem);
    }

    [Theory]
    [InlineData(SignInOutcome.Refused, "connect.refused")]
    [InlineData(SignInOutcome.Expired, "connect.expired")]
    public async Task A_sign_in_that_ends_without_a_token_connects_nothing(SignInOutcome end, string problem)
    {
        _servers.Ends = end;
        var c = Open();
        var connector = Connector(c);
        await connector.ConnectAsync(One, "cairn.my.org");
        Assert.Equal((problem, null), (connector.Problem, c.Of(One)));
    }

    [Fact]
    public async Task Cancelling_ends_it_without_a_problem()
    {
        _servers.Ends = SignInOutcome.Pending;
        var c = Open();
        var connector = Connector(c);
        connector.Changed += () => { if (connector.Step == ConnectStep.Waiting) connector.Cancel(); };
        await connector.ConnectAsync(One, "cairn.my.org");
        Assert.Equal((null, ConnectStep.Idle, null), (connector.Problem, connector.Step, c.Of(One)));
    }

    [Fact]
    public async Task Cancelled_as_the_token_came_the_token_is_ended()
    {
        var c = Open();
        var connector = Connector(c);
        _servers.AsTokenIsGiven = connector.Cancel;
        await connector.ConnectAsync(One, "cairn.my.org");
        Assert.Equal((null, null), (connector.Problem, c.Of(One)));
        Assert.Equal(["new-token"], _servers.SignedOut);
    }

    [Fact]
    public async Task A_token_that_can_not_be_kept_is_ended()
    {
        var c = Open();
        _files.FailsWriting = true;
        var connector = Connector(c);
        await connector.ConnectAsync(One, "cairn.my.org");
        Assert.Equal("connect.not_saved", connector.Problem);
        Assert.Equal(["new-token"], _servers.SignedOut);
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "connect.still_listed")]
    public async Task Disconnecting_holds_here_whatever_the_server_does(bool away, string? problem)
    {
        var c = Open();
        c.Set(One, Alice);
        c.Set(Two, Bob);
        _servers.SignOutFails = away;
        var connector = Connector(c);
        await connector.DisconnectAsync(One);
        Assert.Equal((problem, null, Bob), (connector.Problem, Open().Of(One), Open().Of(Two)));
        Assert.Equal(away ? [] : ["secret-a"], _servers.SignedOut);
    }

    [Fact]
    public async Task A_server_that_signs_in_at_another_address_is_not_opened_and_the_address_is_told()
    {
        _servers.SignInUrl = "https://runs.my.org:8443/connect?code=ABCD-EFGH";
        var c = Open();
        var connector = Connector(c);
        bool opened = false;
        connector.Changed += () => opened |= connector.Started != null;
        await connector.ConnectAsync(One, "cairn.my.org");
        Assert.Equal(("connect.other_address", "runs.my.org:8443", null, false), (connector.Problem, connector.ProblemDetail, c.Of(One), opened));
        Assert.DoesNotContain(_log, l => l.Contains("my.org"));
        _servers.SignInUrl = "https://cairn.my.org/connect?code=ABCD-EFGH";
        await connector.ConnectAsync(One, "cairn.my.org");
        Assert.Equal((null, ""), (connector.Problem, connector.ProblemDetail));
    }

    private sealed class Servers : IServers, ISignInApi
    {
        public ServerException? Fails;
        public string SignInUrl = "https://cairn.my.org/connect/x";
        public SignInOutcome Ends = SignInOutcome.Done;
        public bool SignOutFails;
        public Action? AsTokenIsGiven;
        public SignInRequest? Asked;
        public int Calls;
        public readonly List<string> SignedOut = [];

        public bool AllowHttp => false;
        public IServerApi Files(Connection connection) => throw new NotSupportedException();
        public IChangesApi Changes(Connection connection) => throw new NotSupportedException();
        public ISignInApi SignIn(string server) => this;
        public string[] Features = [];
        public ILinksApi Links(Connection connection) => throw new NotSupportedException();
        public Task<ServerLimits> InfoAsync(string server, CancellationToken cancel) { Calls++; return Fails != null ? throw Fails : Task.FromResult(new ServerLimits { ServerId = "server-id", Features = Features }); }
        public Task SignOutAsync(Connection c, CancellationToken cancel) { if (SignOutFails) throw new ServerException("", 0, ""); SignedOut.Add(c.Token); return Task.CompletedTask; }

        public Task<SignInStarted> StartSignInAsync(SignInRequest request, CancellationToken cancel)
        {
            Asked = request;
            return Task.FromResult(new SignInStarted { UserCode = "ABCD-EFGH", SignInUrl = SignInUrl, ShortUrl = "https://cairn.my.org/connect", PollSecret = "p", ExpiresInSeconds = 2, PollIntervalSeconds = 1 });
        }

        public Task<SignInAnswer> PollSignInAsync(string secret, CancellationToken cancel)
        {
            if (Ends == SignInOutcome.Done) AsTokenIsGiven?.Invoke();
            return Task.FromResult(Ends == SignInOutcome.Done ? new SignInAnswer { State = Ends, Token = "new-token", UserId = "u1", UserName = "Alice" } : new SignInAnswer { State = Ends });
        }
    }
}
