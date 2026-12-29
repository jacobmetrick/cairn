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
    private readonly History _history = new();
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
    private Syncer Start() => new(_own, () => _recorder, _history, _connections, _servers, _log.Add);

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
        Assert.Equal(new SyncState(0, null, Unmatched: 1), _syncer.StateOf(One));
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
        _history.Add(One, Connected + 100);
        _servers.Fails = new ServerException("", 0, "");
        Assert.Equal(Retry, await Look());
        Assert.Equal(new SyncState(2, "sync.away"), _syncer.StateOf(One));
        _servers.Fails = null;
        Assert.Equal(Nothing, await Look(Start()));
        Assert.Equal([$"{Connected + 100}.run", name], _servers.Has("alice"));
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
    public async Task The_games_run_file_is_sent_as_it_is_to_its_profiles_user()
    {
        string a = _history.Add(One, Connected + 100), b = _history.Add(Two, Connected + 200);
        _history.Add(GameProfile.Create(3, true), Connected + 300);
        await Look();
        Assert.Equal([a], _servers.Has("alice"));
        Assert.Equal([b], _servers.Has("bob"));
        Assert.Equal(_history.Read(One, a), _servers.Stored.Single(s => s.Name == a).Bytes);
        int calls = _servers.Calls;
        await Look(Start());
        Assert.Equal(calls, _servers.Calls);
    }

    [Fact]
    public async Task The_run_file_of_a_run_that_began_before_the_connection_is_new_when_it_ends()
    {
        await Look();
        string name = _history.Add(One, Connected - 100);
        _syncer.RunEnded(One, name);
        _servers.Fails = new ServerException("", 0, "");
        await Look();
        _servers.Fails = null;
        await Look(Start()); // remembered over a launch without a server
        Assert.Equal([name], _servers.Has("alice"));
    }

    [Fact]
    public async Task Earlier_runs_are_counted_by_profile_and_sent_only_after_a_yes()
    {
        string old = Tape(Connected - 300, One);
        string oldRun = _history.Add(One, Connected - 300); // the same run
        string runOnly = _history.Add(One, Connected - 200);
        string bobs = Tape(Connected - 100, Two);
        await Look();
        Assert.Equal(new SyncState(0, null, Earlier: 2), _syncer.StateOf(One));
        Assert.Equal(new SyncState(0, null, Earlier: 1), _syncer.StateOf(Two));

        _syncer.Answer(One, true);
        _syncer.Answer(Two, false);
        await Look();
        Assert.Equal(new[] { old, oldRun, runOnly }.Order(StringComparer.Ordinal), _servers.Has("alice"));
        Assert.Empty(_servers.Has("bob"));
        Assert.Equal(new SyncState(0, null, 0, Asked: true), _syncer.StateOf(One));
        Assert.Equal(new SyncState(0, null, 1, Asked: true), _syncer.StateOf(Two));

        var later = Start();
        await Look(later);
        Assert.Equal(new SyncState(0, null, 1, Asked: true), later.StateOf(Two));
        later.Answer(Two, true); // changed their mind
        await Look(later);
        Assert.Equal([bobs], _servers.Has("bob"));
    }

    [Fact]
    public async Task A_tape_without_a_note_goes_by_the_run_file_that_fits_it()
    {
        string a = Tape(Connected + 100, null), b = Tape(Connected + 200, null, seed: "OTHER");
        Tape(Connected + 300, null); // no .run
        Tape(Connected + 400, null); // a .run of another seed
        Tape(Connected + 500, null, closed: false);
        Tape(Connected + 600, null); // in both profiles
        Tape(Connected + 700, null); // of a profile that isn't connected
        _history.Add(One, Connected + 100);
        _history.Add(Two, Connected + 200, "OTHER");
        _history.Add(One, Connected + 400, "ELSE");
        _history.Add(One, Connected + 600);
        _history.Add(Two, Connected + 600);
        _history.Add(GameProfile.Create(3, true), Connected + 700);
        await Look();
        Assert.Equal([a], _servers.Has("alice").Where(n => n.EndsWith(".cairn")));
        Assert.Equal([b], _servers.Has("bob").Where(n => n.EndsWith(".cairn")));
        Assert.Equal(3, _syncer.StateOf(One).Unmatched);
    }

    [Fact]
    public async Task What_fitted_once_is_kept_after_the_run_file_is_gone()
    {
        string name = Tape(Connected - 100, null);
        string run = _history.Add(One, Connected - 100);
        await Look();
        _history.Remove(One, run);
        var later = Start();
        await Look(later);
        Assert.Equal(new SyncState(0, null, Earlier: 1), later.StateOf(One));
        later.Answer(One, true);
        await Look(later);
        Assert.Equal([name], _servers.Has("alice"));
    }

    [Fact]
    public async Task Without_the_Recorder_there_is_nothing_to_do()
    {
        Assert.Equal(Nothing, await new Syncer(_own, () => null, _history, _connections, _servers, _log.Add).LookNowAsync(default));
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

    // ---- Copies of other computers' tapes ----

    private List<string> Copied(GameProfile profile) => SyncedTapes.Of(_own, profile).Select(n => n[(n.LastIndexOf('/') + 1)..]).ToList();

    [Fact]
    public async Task Each_profile_gets_its_own_users_tapes_from_other_computers()
    {
        for (int i = 1; i <= 5; i++) _servers.Other("alice", "a" + i, $"A{i}_CHARACTER_SILENT_1_176545{i}000.cairn", new MadeUp { Seed = "A" + i });
        _servers.Other("bob", "b1", "B_CHARACTER_SILENT_1_1765450000.cairn", new MadeUp { Seed = "B" });
        await Look();
        Assert.Equal(5, Copied(One).Count);
        Assert.Equal(["B_CHARACTER_SILENT_1_1765450000.cairn"], Copied(Two));
        Assert.Empty(Copied(GameProfile.Create(3, true)));
        Assert.Empty(_recorder.All);
        await Look(Start());
        Assert.Equal(6, _servers.Fetched);
        Assert.All(SyncedTapes.Of(_own, One), n => Assert.NotNull(Cairn.Tape.TapeReader.Read(_own.Read(n)!).Index));
    }

    [Fact]
    public async Task Every_profiles_token_is_used_at_a_launch_so_that_none_runs_out()
    {
        _connections.Set(Two, new Connection("https://cairn.my.org", "s1", "token-alice", "u-alice", "alice") { Since = Connected });
        _connections.Set(GameProfile.Create(3, true), new Connection("https://cairn.my.org", "s1", "token-bob", "u-bob", "bob") { Since = Connected });
        await Look();
        Assert.Equal(["token-alice", "token-alice", "token-bob"], _servers.Asked);
    }

    [Fact]
    public async Task What_the_Recorder_has_here_is_not_copied()
    {
        string name = Tape(Connected + 100, One);
        _servers.Other("alice", "mine", name, new MadeUp { Seed = "SEED", Start = Connected + 100 });
        _servers.Other("alice", "namesake", Tape(Connected + 200, One), new MadeUp { Seed = "ANOTHER" });
        await Look();
        Assert.Single(Copied(One));
        Assert.Equal(1, _servers.Fetched);
    }

    [Fact]
    public async Task A_copy_goes_when_the_run_is_deleted_and_comes_back_when_it_is_restored()
    {
        var tape = _servers.Other("alice", "r1", "A_CHARACTER_SILENT_1_1765450000.cairn", new MadeUp());
        _servers.Other("alice", "r2", "B_CHARACTER_SILENT_1_1765460000.cairn", new MadeUp { Seed = "B" });
        await Look();
        _servers.Change("alice", new ServerChange { RunId = "r1", InTrash = true, Tapes = [tape] });
        await Look();
        Assert.Equal(["B_CHARACTER_SILENT_1_1765460000.cairn"], Copied(One));
        _servers.Change("alice", new ServerChange { RunId = "r1", Tapes = [tape] });
        await Look();
        Assert.Equal(2, Copied(One).Count);
        _servers.Change("alice", new ServerChange { RunId = "r1", Purged = true });
        _servers.Change("alice", new ServerChange { RunId = "r2", Purged = true });
        await Look();
        Assert.Empty(Copied(One));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Merged_runs_keep_their_copies(bool purgeFirst)
    {
        var tape = _servers.Other("alice", "r1", "A_CHARACTER_SILENT_1_1765450000.cairn", new MadeUp());
        await Look();
        var gone = new ServerChange { RunId = "r1", Purged = true, MergedInto = "r2" };
        var into = new ServerChange { RunId = "r2", Tapes = [tape] };
        foreach (var c in purgeFirst ? new[] { gone, into } : [into, gone]) _servers.Change("alice", c);
        await Look();
        Assert.Single(Copied(One));
        Assert.Equal(1, _servers.Fetched);
        _servers.Change("alice", new ServerChange { RunId = "r2", Purged = true });
        await Look();
        Assert.Empty(Copied(One));
    }

    [Fact]
    public async Task A_server_put_back_from_a_backup_deletes_no_copy()
    {
        _servers.Other("alice", "r1", "A_CHARACTER_SILENT_1_1765450000.cairn", new MadeUp());
        await Look();
        _servers.Changed.Clear();
        _servers.ServerId = "s2";
        _servers.Other("alice", "r9", "N_CHARACTER_SILENT_1_1765470000.cairn", new MadeUp { Seed = "N" });
        await Look();
        Assert.Equal(2, Copied(One).Count);
    }

    [Fact]
    public async Task A_tape_too_large_to_fetch_does_not_keep_the_others_away()
    {
        _servers.TooLarge.Add(_servers.Other("alice", "r1", "LARGE.cairn", new MadeUp()).Sha256);
        _servers.Other("alice", "r2", "NEXT.cairn", new MadeUp { Seed = "B" });
        await Look();
        Assert.Equal(["NEXT.cairn"], Copied(One));
        await Look();
        Assert.Equal(2, _servers.Fetched);
    }

    [Fact]
    public async Task Names_from_the_server_never_lead_elsewhere()
    {
        _servers.Other("alice", "r1", "../../evil.cairn", new MadeUp());
        _servers.Other("alice", "r2", "CON:x.cairn", new MadeUp { Seed = "B" });
        _servers.Other("alice", "r3", new string('n', 90) + ".cairn", new MadeUp { Seed = "C" });
        _servers.Other("alice", "r4", "SAME.cairn", new MadeUp { Seed = "D" });
        _servers.Other("alice", "r5", "same.cairn", new MadeUp { Seed = "E" });
        await Look();
        Assert.Equal(["SAME.cairn", "taper1.cairn", "taper2.cairn", "taper3.cairn", "taper5.cairn"], Copied(One).Order(StringComparer.Ordinal));
        Assert.All(_own.All.Keys, k => Assert.Null(ModFileNames.Check(k)));
    }

    [Fact]
    public async Task Disconnecting_clears_the_copies_of_a_user_nobody_is_connected_to()
    {
        _servers.Other("alice", "r1", "A_CHARACTER_SILENT_1_1765450000.cairn", new MadeUp());
        var three = GameProfile.Create(3, true);
        Connect(three, "alice");
        await Look();
        Assert.Single(Copied(three));
        _connections.Set(One, null);
        _syncer.Forget("u-alice");
        await Look();
        Assert.Empty(Copied(One));
        Assert.Single(Copied(three));
        _connections.Set(three, null);
        _syncer.Forget("u-alice");
        await Look();
        Assert.DoesNotContain(_own.All.Keys, k => k.StartsWith("s/" + SyncedTapes.FolderOf("u-alice")));
        Connect(One, "alice");
        await Look();
        Assert.Single(Copied(One)); // it was only a copy
    }

    /// <summary>The game's run history in memory.</summary>
    private sealed class History : IRunHistory
    {
        private readonly Dictionary<(GameProfile, string), byte[]> _all = [];

        public string Add(GameProfile profile, long start, string seed = "SEED")
        {
            string name = start + ".run";
            _all[(profile, name)] = new MadeUp { Seed = seed, Start = start }.RunFile();
            return name;
        }

        public void Remove(GameProfile profile, string name) => _all.Remove((profile, name));
        public IReadOnlyList<GameProfile> Profiles { get; } = [One, Two, GameProfile.Create(3, true)];
        public IReadOnlyList<string> Names(GameProfile profile) => _all.Keys.Where(k => k.Item1.Equals(profile)).Select(k => k.Item2).ToList();
        public byte[]? Read(GameProfile profile, string name) => _all.GetValueOrDefault((profile, name));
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
        public IChangesApi Changes(Connection connection) { Asked.Add(connection.Token); return ChangesOf(connection); }
        private List ChangesOf(Connection connection) => new(this, connection.Token["token-".Length..]);

        /// <summary>What each user's other computers did, the n-th change having the number n.</summary>
        public readonly Dictionary<string, List<ServerChange>> Changed = [];
        public readonly Dictionary<string, byte[]> Bytes = [];
        public string ServerId = "s1";
        public readonly HashSet<string> TooLarge = [];
        public int Fetched;
        /// <summary>The tokens that asked for changes.</summary>
        public readonly List<string> Asked = [];

        public ServerTape Other(string user, string run, string name, MadeUp made)
        {
            byte[] bytes = made.Tape(recompressed: true);
            var tape = new ServerTape { TapeId = "tape-" + run, FileName = name, Sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), ContentHash = Convert.ToHexString(Cairn.Tape.TapeReader.ReadSummary(bytes).index.Sha256).ToLowerInvariant() };
            Bytes[tape.Sha256] = bytes;
            Change(user, new ServerChange { RunId = run, Tapes = [tape] });
            return tape;
        }

        public void Change(string user, ServerChange change)
        {
            if (!Changed.TryGetValue(user, out var all)) Changed[user] = all = [];
            all.Add(change);
        }

        private sealed class List(Servers all, string user) : IChangesApi
        {
            public Task<ServerChanges> ListChangesAsync(long after, CancellationToken cancel)
            {
                if (all.Fails != null) throw all.Fails;
                var its = all.Changed.GetValueOrDefault(user) ?? [];
                var page = its.Skip((int)after).Take(2).ToList();
                return Task.FromResult(new ServerChanges { ServerId = all.ServerId, Changes = page, NextAfter = after + page.Count, More = after + page.Count < its.Count });
            }

            public Task<byte[]> GetFileAsync(string sha256, CancellationToken cancel)
            {
                all.Fetched++;
                if (all.TooLarge.Contains(sha256)) throw new ServerException(ServerException.TooLarge, 0, "");
                return all.Bytes.TryGetValue(sha256, out var bytes) ? Task.FromResult(bytes) : throw new ServerException("NOT_FOUND", 404, "");
            }
        }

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
