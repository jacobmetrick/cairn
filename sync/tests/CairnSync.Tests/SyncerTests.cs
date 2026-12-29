using System.Security.Cryptography;
using System.Text;
using Cairn.Client;
using Cairn.Mods;
using Cairn.Server.Tests;
using Xunit;
using static CairnSync.Syncer.Next;

namespace CairnSync.Tests;

public sealed class SyncerTests
{
    private const long Connected = MadeUp.Noon;
    private static readonly GameProfile One = GameProfile.Create(1, modded: true), Two = GameProfile.Create(2, modded: true);

    private readonly MemoryFiles _own = new(), _recorder = new();
    private readonly List<string> _log = [];
    private readonly Servers _servers = new();
    private readonly Connections _connections;
    private readonly Syncer _syncer;

    public SyncerTests()
    {
        _connections = new Connections(_own, _log.Add);
        Connect(One, "alice");
        Connect(Two, "bob");
        _syncer = Start();
    }

    private void Connect(GameProfile profile, string user, long since = Connected) =>
        Assert.True(_connections.Set(profile, new Connection("https://cairn.my.org", "s1", "token-" + user, "u-" + user, user) { Since = since }));

    /// <summary>The mod as a new launch of the game has it.</summary>
    private Syncer Start() => new(_own, () => _recorder, _connections, _servers, _log.Add);

    /// <summary>A tape as the Recorder leaves it, with its note of the profile.</summary>
    private string Tape(long start, GameProfile? profile, bool closed = true, bool recompressed = true, string seed = "SEED")
    {
        string name = $"{seed}_CHARACTER_IRONCLAD_1_{start}.cairn";
        _recorder.All["tapes/" + name] = new MadeUp { Seed = seed, Start = start }.Tape(closed, closed && recompressed); // compressing closes a tape
        TapeProfiles.Note(_recorder, "tapes", name, profile, resumed: false, _log.Add);
        return name;
    }

    private Task<Syncer.Next> Look(Syncer? syncer = null) => (syncer ?? _syncer).LookNowAsync(default);

    [Fact]
    public async Task A_new_tape_goes_to_the_user_of_the_profile_that_played_it()
    {
        string a = Tape(Connected + 100, One), b = Tape(Connected + 200, Two);
        Tape(Connected + 300, GameProfile.Create(3, true)); // not connected
        Tape(Connected + 400, null); // nobody knows whose
        Assert.Equal(Nothing, await Look());
        Assert.Equal([a], _servers.Has("alice"));
        Assert.Equal([b], _servers.Has("bob"));
        Assert.Equal(new SyncState(0, null), _syncer.StateOf(One));
    }

    [Fact]
    public async Task What_was_sent_is_not_even_asked_about_again()
    {
        Tape(Connected + 100, One);
        await Look();
        int calls = _servers.Calls;
        await Look();
        await Look(Start());
        Assert.Equal(calls, _servers.Calls);
    }

    [Fact]
    public async Task A_run_from_before_the_connection_waits_for_the_player()
    {
        Tape(Connected - 100, One);
        Assert.Equal(Nothing, await Look());
        await Look(Start());
        Assert.Empty(_servers.Has("alice"));
        Assert.Equal(0, _servers.Calls);
    }

    [Fact]
    public async Task A_run_that_was_being_played_as_the_profile_was_connected_is_sent_when_it_ends()
    {
        string name = Tape(Connected - 100, One, closed: false);
        await Look();
        Assert.Empty(_servers.Has("alice"));
        var later = Start();
        await Look(later);
        Tape(Connected - 100, One);
        await Look(later);
        Assert.Equal([name], _servers.Has("alice"));
    }

    [Fact]
    public async Task A_tape_waits_once_for_the_Recorder_to_compress_it()
    {
        string name = Tape(Connected + 100, One, recompressed: false);
        Assert.Equal(Soon, await Look());
        Assert.Empty(_servers.Has("alice"));
        Assert.Equal(Nothing, await Look()); // a Recorder that never does
        Assert.Equal([name], _servers.Has("alice"));
    }

    [Fact]
    public async Task Without_a_connection_it_is_kept_and_arrives_later()
    {
        string name = Tape(Connected + 100, One);
        Outbox.Put(_own, One, "1765454500.run", "{}");
        _servers.Fails = new ServerException("", 0, "");
        Assert.Equal(Retry, await Look());
        Assert.Equal(new SyncState(2, "sync.away"), _syncer.StateOf(One));
        _servers.Fails = null;
        Assert.Equal(Nothing, await Look(Start()));
        Assert.Equal(["1765454500.run", name], _servers.Has("alice"));
    }

    [Fact]
    public async Task One_profiles_trouble_does_not_stop_the_other()
    {
        Tape(Connected + 100, One);
        string b = Tape(Connected + 200, Two);
        _servers.Ended.Add("alice");
        Assert.Equal(Nothing, await Look()); // asking again with that token would never help
        Assert.Equal([b], _servers.Has("bob"));
        Assert.True(_connections.Of(One)!.Ended);
        Assert.Equal("sync.ended", _syncer.StateOf(One).Problem);

        int calls = _servers.Calls;
        await Look();
        Assert.Equal(calls, _servers.Calls);
    }

    [Theory]
    [InlineData("CLIENT_TOO_OLD", 400, "sync.too_old", false)]
    [InlineData("INTERNAL", 500, "sync.failed", true)]
    [InlineData("TOO_MANY_REQUESTS", 429, "sync.failed", true)]
    public async Task What_stops_it_is_said(string reason, int status, string problem, bool again)
    {
        Tape(Connected + 100, One);
        _servers.Fails = new ServerException(reason, status, "");
        Assert.Equal(again ? Retry : Nothing, await Look());
        Assert.Equal(new SyncState(1, problem), _syncer.StateOf(One));
        Assert.False(_connections.Of(One)!.Ended);
    }

    [Fact]
    public async Task A_full_storage_keeps_the_rest_here()
    {
        Tape(Connected + 100, One);
        _servers.Full = true;
        Assert.Equal(Retry, await Look());
        Assert.Equal(new SyncState(1, "sync.full"), _syncer.StateOf(One));
        _servers.Full = false;
        await Look();
        Assert.Single(_servers.Has("alice"));
        Assert.Equal(new SyncState(0, null), _syncer.StateOf(One));
    }

    [Theory]
    [InlineData(FileState.Purged)]
    [InlineData(FileState.InTrash)]
    public async Task What_the_player_deleted_there_stays_deleted(FileState state)
    {
        Tape(Connected + 100, One);
        _servers.Says = state;
        Assert.Equal(Nothing, await Look());
        int calls = _servers.Calls;
        await Look(Start());
        Assert.Equal(calls, _servers.Calls);
        Assert.Empty(_servers.Has("alice"));
    }

    [Fact]
    public async Task What_the_server_refuses_is_not_sent_for_ever()
    {
        Tape(Connected + 100, One);
        _servers.Answers = RegisterOutcome.Broken;
        Assert.Equal(Nothing, await Look());
        int calls = _servers.Calls;
        await Look();
        Assert.Equal(calls, _servers.Calls);
    }

    [Fact]
    public async Task A_server_put_back_from_a_backup_gets_everything_offered_again()
    {
        string name = Tape(Connected + 100, One);
        Tape(Connected - 100, One, seed: "OLD");
        await Look();
        _servers.Stored.Clear();
        // The restore ended every token, so the player signs in again and learns the server's new ID.
        _connections.Set(One, _connections.Of(One)! with { ServerId = "s2", Token = "token-alice" });
        await Look(Start());
        Assert.Equal([name], _servers.Has("alice"));
    }

    [Fact]
    public async Task The_games_run_file_goes_by_its_profile_and_leaves_the_outbox()
    {
        Assert.True(Outbox.Put(_own, One, "1765454500.run", "{\"a\":1}"));
        Assert.True(Outbox.Put(_own, Two, "1765454600.run", "{}"));
        Assert.False(Outbox.Put(_own, One, "../x.run", "{}"));
        Assert.False(Outbox.Put(_own, One, "1765454500.save", "{}"));
        await Look();
        Assert.Equal(["1765454500.run"], _servers.Has("alice"));
        Assert.Equal(["1765454600.run"], _servers.Has("bob"));
        Assert.Equal("{\"a\":1}", Encoding.UTF8.GetString(_servers.Stored.Single(s => s.Name == "1765454500.run").Bytes));
        Assert.Empty(_own.List("outbox"));
    }

    [Fact]
    public async Task Without_the_Recorder_there_is_nothing_to_do()
    {
        Assert.Equal(Nothing, await new Syncer(_own, () => null, _connections, _servers, _log.Add).LookNowAsync(default));
        Assert.Equal(0, _servers.Calls);
    }

    [Fact]
    public async Task When_its_own_record_can_not_be_read_nothing_is_sent()
    {
        Tape(Connected + 100, One);
        await Look();
        string record = _own.List("sent").Single(n => Encoding.UTF8.GetString(_own.All[n]).Contains("SEED"));
        _own.All[record] = Encoding.UTF8.GetBytes("""{"version":2}""");
        Tape(Connected + 200, One);
        await Look();
        Assert.Single(_servers.Has("alice"));
        Assert.Equal("sync.storage", _syncer.StateOf(One).Problem);
        Assert.Equal("""{"version":2}""", Encoding.UTF8.GetString(_own.All[record]));
    }

    [Fact]
    public async Task A_player_with_many_unfinished_tapes_is_not_slowed_after_every_run()
    {
        for (int i = 0; i < 40; i++) Tape(Connected - 1000 + i, One, closed: false, seed: "OLD" + i);
        await Look();
        _recorder.Reads = 0;
        await Look();
        Assert.InRange(_recorder.Reads, 1, 10);
    }

    [Fact]
    public async Task The_log_names_no_run_user_or_server()
    {
        Tape(Connected + 100, One);
        await Look();
        _servers.Fails = new ServerException("INTERNAL", 500, "alice at cairn.my.org");
        Tape(Connected + 200, One);
        await Look();
        Assert.NotEmpty(_log);
        Assert.DoesNotContain(_log, l => l.Contains("alice") || l.Contains("SEED") || l.Contains("my.org") || l.Contains("token"));
    }

    /// <summary>A server that keeps each user's files apart, by the token.</summary>
    private sealed class Servers : IServers
    {
        public readonly List<(string User, string Name, byte[] Bytes)> Stored = [];
        public readonly HashSet<string> Ended = [];
        public ServerException? Fails;
        public FileState? Says;
        public RegisterOutcome Answers = RegisterOutcome.Added;
        public bool Full;
        public int Calls;

        public string[] Has(string user) => Stored.Where(s => s.User == user).Select(s => s.Name).Order(StringComparer.Ordinal).ToArray();

        public bool AllowHttp => false;
        public ISignInApi SignIn(string server) => throw new NotSupportedException();
        public Task<string> ServerIdAsync(string server, CancellationToken cancel) => throw new NotSupportedException();
        public Task SignOutAsync(Connection connection, CancellationToken cancel) => throw new NotSupportedException();
        public IServerApi Files(Connection connection) => new Api(this, connection.Token["token-".Length..]);

        private sealed class Api(Servers all, string user) : IServerApi
        {
            private readonly Dictionary<string, byte[]> _sent = [];

            private void Call()
            {
                all.Calls++;
                if (all.Fails != null) throw all.Fails;
                if (all.Ended.Contains(user)) throw new ServerException("TOKEN_ENDED", 401, "");
            }

            public Task<ServerLimits> GetLimitsAsync(CancellationToken cancel) { Call(); return Task.FromResult(new ServerLimits { ServerId = "s1", MaxFileBytes = 1 << 20, MaxCheckItems = 10, MaxRegisterItems = 10 }); }
            public Task<IReadOnlyList<FileState>> CheckFilesAsync(IReadOnlyList<LocalFile> files, CancellationToken cancel) { Call(); return Task.FromResult<IReadOnlyList<FileState>>(files.Select(_ => all.Says ?? FileState.Needed).ToList()); }

            public Task PutFileAsync(string sha256, byte[] bytes, CancellationToken cancel)
            {
                Call();
                if (all.Full) throw new ServerException("STORAGE_FULL", 507, "");
                Assert.Equal(sha256, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
                _sent[sha256] = bytes;
                return Task.CompletedTask;
            }

            public Task<IReadOnlyList<RegisterResult>> RegisterAsync(FileKind kind, IReadOnlyList<LocalFile> files, CancellationToken cancel)
            {
                Call();
                if (all.Answers == RegisterOutcome.Added) all.Stored.AddRange(files.Select(f => (user, f.Name, _sent[f.Sha256])));
                return Task.FromResult<IReadOnlyList<RegisterResult>>(files.Select(_ => new RegisterResult { Outcome = all.Answers }).ToList());
            }
        }
    }
}
