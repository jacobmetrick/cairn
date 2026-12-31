using System.Globalization;
using System.Text.RegularExpressions;
using Cairn.Client;
using Cairn.Mods;
using Cairn.Tape;

namespace CairnSync;

/// <summary>How syncing stands for one profile, for the settings panel.</summary>
/// <param name="Waiting">Runs that are not sent yet.</param>
/// <param name="Problem">The key of the text that says why, or null.</param>
/// <param name="Earlier">Runs from before the profile was connected that were not sent.</param>
/// <param name="Asked">The player has said whether they are to be sent.</param>
/// <param name="Unmatched">Tapes on this computer that fit no profile, so nobody gets them.</param>
internal sealed record SyncState(int Waiting, string? Problem, int Earlier = 0, bool Asked = false, int Unmatched = 0);

/// <summary>
/// Sends what is new and fetches what other computers sent (<see cref="Copies"/>), for every connected profile and not only the open one: the Recorder's finished tapes, by the profile that played them
/// (<see cref="Owners"/>), and the game's <c>.run</c> files. It looks when it is told to (<see cref="Look"/>), never
/// all the time, on a background thread, and goes on later when the server is away. Game-free.
/// </summary>
/// <param name="own">This mod's storage.</param>
/// <param name="recorder">The Recorder's, read only; null when it isn't installed.</param>
/// <param name="cairnHistory">Cairn History's, for its stars and notes; read only as well.</param>
/// <param name="newest">How many tapes of other computers to copy, or null: all.</param>
internal sealed partial class Syncer(IModFiles own, Func<IModFiles?> recorder, IRunHistory history, Connections connections, IServers servers, Action<string> log, Func<IModFiles?>? cairnHistory = null, Func<int?>? newest = null)
{
    private const string Tapes = "tapes";
    /// <summary>The Recorder compresses a finished tape once more, a moment later. Until then the tape waits this long, once.</summary>
    public static readonly TimeSpan ForTheRecorder = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan[] Retries = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15)];
    /// <summary>Unfinished tapes that are read again after each run. The others are only at the next launch: a player can have hundreds.</summary>
    private const int LatestOpen = 5;

    private readonly SemaphoreSlim _signal = new(0, 1);
    private readonly Dictionary<GameProfile, SyncState> _states = new();
    private readonly Dictionary<string, long> _unfinished = new(StringComparer.Ordinal);
    private readonly HashSet<string> _held = new(StringComparer.Ordinal);
    private volatile bool _all = true;
    private volatile int _afterRun;
    private readonly Owners _owners = new(own, log);
    private readonly HashSet<(GameProfile, string)> _justEnded = new();
    private readonly Dictionary<GameProfile, bool> _answers = new();
    private readonly HashSet<string> _gone = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Copies> _copies = new(StringComparer.Ordinal);

    public event Action? Changed;
    /// <summary>What <see cref="CopiesOf"/> has is another now. On any thread.</summary>
    public event Action? CopiesChanged;

    public SyncState StateOf(GameProfile profile) { lock (_states) return _states.GetValueOrDefault(profile) ?? new SyncState(0, null); }

    /// <summary>Something may be new. From any thread; returns at once.</summary>
    /// <param name="all">Also the unfinished tapes from long ago.</param>
    public void Look(bool all = false)
    {
        if (all) _all = true;
        lock (_signal) if (_signal.CurrentCount == 0) _signal.Release();
    }

    /// <summary>The player says whether a profile's earlier runs are to be sent.</summary>
    public void Answer(GameProfile profile, bool send)
    {
        lock (_answers) _answers[profile] = send;
        Say(profile, StateOf(profile) with { Asked = true });
        Look(all: true);
    }

    /// <summary>A profile was disconnected: the user's copies here go, unless another profile is connected to them.</summary>
    public void Forget(string userId)
    {
        lock (_gone) _gone.Add(userId);
        Look();
    }

    /// <summary>The copies of a user, the same ones for everybody who asks. Null: they can't be used now.</summary>
    public Copies? CopiesOf(string userId)
    {
        lock (_copies)
        {
            if (_copies.TryGetValue(userId, out var its)) return its;
            if (Copies.Open(own, userId) is { } opened) return _copies[userId] = opened;
            return null;
        }
    }

    /// <summary>The player wants a run's tapes here now, though they aren't among the newest.</summary>
    /// <returns>The key of the text that says why not, or null: they are here.</returns>
    public async Task<string?> FetchAsync(Connection connection, string run, CancellationToken cancel)
    {
        try
        {
            if (CopiesOf(connection.UserId) is not { } copies) return "sync.storage";
            bool all = await copies.FetchTapesOfAsync(servers.Changes(connection), run, cancel).ConfigureAwait(false);
            CopiesChanged?.Invoke();
            return all ? null : "fetch.gone";
        }
        catch (ServerException e) { log($"A tape could not be fetched: {(e.Reason.Length > 0 ? e.Reason : "status " + e.Status)}"); return Now(ProblemOf(e)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log($"A tape could not be kept: {e.GetType().Name}"); return "sync.storage"; }
    }

    /// <summary>What is wanted of a tape's public link: the one there is or none, that one or a new one, or none any more.</summary>
    public enum LinkWish { See, Make, End }

    /// <summary>The public link of a tape.</summary>
    /// <param name="name">As <see cref="Copies.Describe"/> gives it.</param>
    /// <returns>The address, or the key of the text that says why there is none. Neither: there is none, as was asked or found.</returns>
    public async Task<(string? Url, string? Problem)> LinkAsync(Connection connection, string run, string name, LinkWish wish, CancellationToken cancel)
    {
        try
        {
            if (CopiesOf(connection.UserId)?.TapeNamed(run, name) is not { } tape) return (null, "link.not_there");
            if (!(await servers.Changes(connection).GetLimitsAsync(cancel).ConfigureAwait(false)).Features.Contains("links")) return (null, "link.none_here");
            var links = servers.Links(connection);
            var its = (await links.ListLinksAsync(cancel).ConfigureAwait(false)).Where(l => l.TapeId == tape).ToList();
            if (wish == LinkWish.End)
            {
                foreach (var link in its) await links.WithdrawLinkAsync(link.LinkId, cancel).ConfigureAwait(false);
                return (null, null);
            }
            if (wish == LinkWish.See && its.Count == 0) return (null, null);
            string url = ((wish == LinkWish.See ? its[0] : its.Find(l => l.ForGood)) ?? await links.CreateLinkAsync(tape, cancel).ConfigureAwait(false)).Url;
            // It goes into the clipboard and to other people, so it is one of this server's addresses or none.
            return Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || servers.AllowHttp && uri.Scheme == Uri.UriSchemeHttp) ? (uri.AbsoluteUri, null) : (null, "now.failed");
        }
        catch (ServerException e)
        {
            log($"No link: {(e.Reason.Length > 0 ? e.Reason : "status " + e.Status)}");
            return (null, e.Reason switch { "RIGHT_MISSING" => "link.sign_in", "NOT_SHAREABLE" => "link.not_shareable", "NOT_FOUND" => "link.not_there", _ => Now(ProblemOf(e)) });
        }
    }

    /// <summary>What the player asked for just now isn't tried again by itself.</summary>
    private static string Now(string problem) => problem switch { "sync.away" => "now.away", "sync.failed" => "now.failed", _ => problem };

    private static string ProblemOf(ServerException e) => e switch
    {
        { Status: 401 } => "sync.ended",
        { Reason: "CLIENT_TOO_OLD" } => "sync.too_old",
        { Status: 0 } => "sync.away",
        _ => "sync.failed",
    };

    /// <summary>A run has just ended: the Recorder closes its tape, and compresses it once more, in the moments after.</summary>
    /// <param name="runFile">The game's name of its <c>.run</c>. It is new even if the run began before the profile was connected.</param>
    public void RunEnded(GameProfile profile, string runFile)
    {
        lock (_justEnded) _justEnded.Add((profile, runFile));
        _afterRun = 3;
        Look();
    }

    /// <summary>Runs until it is cancelled. The first look is after <paramref name="first"/>.</summary>
    public async Task RunAsync(TimeSpan first, CancellationToken cancel)
    {
        TimeSpan wait = first;
        for (int failed = 0; ; )
        {
            bool told = await _signal.WaitAsync(wait, cancel).ConfigureAwait(false);
            if (told) failed = 0;
            if (told && _afterRun == 3) await Task.Delay(TimeSpan.FromSeconds(10), cancel).ConfigureAwait(false);
            Next next;
            try { next = await LookNowAsync(cancel).ConfigureAwait(false); }
            catch (Exception e) when (e is not OperationCanceledException || !cancel.IsCancellationRequested)
            {
                log($"Looking for new runs failed: {e.GetType().Name}");
                next = Next.Retry;
            }
            if (_afterRun > 0 && --_afterRun > 0 && next == Next.Nothing) next = Next.Soon;
            wait = next switch
            {
                Next.Retry => Retries[Math.Min(failed++, Retries.Length - 1)],
                Next.Soon => ForTheRecorder,
                _ => Timeout.InfiniteTimeSpan,
            };
        }
    }

    internal enum Next { Nothing, Soon, Retry }

    /// <summary>One look at every connected profile.</summary>
    internal async Task<Next> LookNowAsync(CancellationToken cancel)
    {
        var connected = connections.All();
        SyncedTapes.Map(own, connected.Select(c => (c.Profile, c.Connection.UserId)));
        List<string> gone;
        lock (_gone) { gone = _gone.Except(connected.Select(c => c.Connection.UserId)).ToList(); _gone.Clear(); }
        foreach (string user in gone)
        {
            lock (_copies) if (_copies.Remove(user, out var its)) its.Close();
            Copies.Clear(own, user);
        }
        if (gone.Count > 0) CopiesChanged?.Invoke();
        if (connected.Count == 0) return Next.Nothing;
        bool all = _all;
        _all = false;
        var tapes = recorder();
        var names = tapes == null ? [] : new FolderTapeStorage(tapes, Tapes).Names(TapeProfiles.TapeExtension);
        var owners = tapes == null ? [] : _owners.Of(names, tapes, Tapes, history, again: all, cancel);
        int unmatched = owners.Count(o => o.Value == null);
        var next = Next.Nothing;
        foreach (var (profile, connection) in connected)
        {
            if (connection.Ended) { Say(profile, StateOf(profile) with { Problem = "sync.ended" }); continue; }
            // A user who has several of this computer's profiles has the runs of all of them here.
            var runs = connected.Where(c => c.Connection.UserId == connection.UserId).SelectMany(c => history.Names(c.Profile)).ToHashSet(StringComparer.Ordinal);
            var its = await SyncAsync(profile, connection, tapes, names.Where(n => profile.Equals(owners.GetValueOrDefault(n))).ToList(), unmatched, runs, all, cancel).ConfigureAwait(false);
            if (its > next) next = its;
        }
        // Those that failed are looked at again as they were.
        if (next == Next.Retry && all) _all = true;
        return next;
    }

    private async Task<Next> SyncAsync(GameProfile profile, Connection connection, IModFiles? tapes, List<string> names, int unmatched, HashSet<string> here, bool all, CancellationToken cancel)
    {
        if (Ledger.Open(own, connection.UserId) is not { } ledger)
        {
            Say(profile, new SyncState(0, "sync.storage"));
            return Next.Nothing;
        }
        ledger.UseServer(connection.ServerId);
        lock (_answers) if (_answers.Remove(profile, out bool answer)) ledger.SendEarlier(profile, answer);
        bool soon = false, earlier = ledger.SendsEarlier(profile) == true;
        var files = new List<LocalFile>();
        var runs = history.Names(profile);
        foreach (string name in runs)
        {
            bool ended;
            lock (_justEnded) ended = _justEnded.Remove((profile, name));
            if (!IsWorth(ledger[FileKind.RunFile, name], earlier)) continue;
            if (IsNew(ledger[FileKind.RunFile, name], ended ? long.MaxValue : Number(name), connection, earlier))
            {
                if (ended) ledger[FileKind.RunFile, name] = Mark.Open;
                files.Add(new LocalFile { Kind = FileKind.RunFile, Name = name, Read = () => history.Read(profile, name) });
            }
            else ledger[FileKind.RunFile, name] = Mark.Earlier;
        }
        foreach (string name in Worth(names, ledger, all, earlier))
        {
            cancel.ThrowIfCancellationRequested();
            switch (Judge(tapes!, name, connection, ledger, earlier))
            {
                case Verdict.Send: files.Add(new LocalFile { Kind = FileKind.Tape, Name = name, Read = () => tapes!.Read(Tapes + "/" + name) }); break;
                case Verdict.Hold: soon = true; break;
            }
        }
        ledger.Save();
        // A tape and its .run are one run.
        int old = names.Where(n => ledger[FileKind.Tape, n] == Mark.Earlier).Concat(runs.Where(n => ledger[FileKind.RunFile, n] == Mark.Earlier)).Select(Number).Distinct().Count();
        SyncState State(int waiting, string? problem) => new(waiting, problem, earlier ? 0 : old, ledger.SendsEarlier(profile) != null, unmatched);
        int left = files.Count, sent = 0;
        Say(profile, State(left, null));
        string? problem = null;
        var next = soon ? Next.Soon : Next.Nothing;
        try
        {
            if (files.Count > 0) await new Uploader(servers.Files(connection)).UploadAsync(files, r =>
            {
                if (MarkOf(r) is not { } mark)
                {
                    if (r.Outcome == UploadOutcome.StorageFull) problem = "sync.full";
                    return;
                }
                ledger[r.File.Kind, r.File.Name] = mark;
                if (r.Outcome == UploadOutcome.Added) sent++;
                if (mark == Mark.Refused) log($"The server can't use a {(r.File.Kind == FileKind.Tape ? "tape" : ".run file")}, so it is not sent again.");
                Say(profile, State(--left, null));
            }, cancel).ConfigureAwait(false);
            // What could not be read, or has no room there, may work later.
            if (left > 0) next = Next.Retry;
            // Also for a second profile of the same user, where nothing is left to do: a token ends after 90 days without use.
            if (CopiesOf(connection.UserId) is not { } copies) problem ??= "sync.storage";
            else
            {
                var server = servers.Changes(connection);
                var (came, went, news) = await copies.UpdateAsync(server, tapes, Tapes, here.Contains, newest?.Invoke(), () => CopiesChanged?.Invoke(), cancel).ConfigureAwait(false);
                if (came + went > 0) log($"{came} file(s) of other computers came, {went} went, for {Connections.KeyOf(profile)}.");
                int marks = await copies.SendMarksAsync(server, cairnHistory?.Invoke(), cancel).ConfigureAwait(false);
                if (marks > 0) log($"Sent the stars and notes of {marks} run(s) of {Connections.KeyOf(profile)}.");
                if (came + went + marks > 0 || news) CopiesChanged?.Invoke();
            }
        }
        catch (ServerException e) when (e.Status == 401)
        {
            connections.MarkEnded(profile, connection.Token);
            problem = "sync.ended";
        }
        catch (ServerException e)
        {
            problem = ProblemOf(e);
            // A newer version comes with the next launch at the earliest.
            if (e.Reason != "CLIENT_TOO_OLD") next = Next.Retry;
            log($"Sending stopped: {(e.Reason.Length > 0 ? e.Reason : "status " + e.Status)}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            problem = "sync.storage";
            next = Next.Retry;
            log($"Copies could not be kept: {e.GetType().Name}");
        }
        finally { ledger.Save(); }
        if (sent > 0) log($"Sent {sent} file(s) of {Connections.KeyOf(profile)}{(left > 0 ? $", {left} wait" : "")}.");
        Say(profile, State(left, problem));
        return next;
    }

    /// <summary>The tapes that have to be read, as nothing is known of them yet or it may have changed.</summary>
    private List<string> Worth(List<string> names, Ledger ledger, bool all, bool earlier)
    {
        var fresh = names.Where(n => IsWorth(ledger[FileKind.Tape, n], earlier)).ToList();
        if (all) return fresh;
        var old = fresh.Where(_unfinished.ContainsKey).OrderByDescending(n => _unfinished[n]).Skip(LatestOpen).ToHashSet(StringComparer.Ordinal);
        return fresh.Where(n => !old.Contains(n)).ToList();
    }

    private static bool IsWorth(Mark mark, bool earlier) => mark is Mark.None or Mark.Open or Mark.Again || (earlier && mark == Mark.Earlier);

    private static bool IsNew(Mark mark, long began, Connection connection, bool earlier) => earlier || began >= connection.Since || mark is Mark.Open or Mark.Again;

    private enum Verdict { Leave, Hold, Send }

    private Verdict Judge(IModFiles tapes, string name, Connection connection, Ledger ledger, bool earlier)
    {
        byte[]? bytes;
        try { bytes = tapes.Read(Tapes + "/" + name); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Verdict.Leave; }
        if (bytes == null) return Verdict.Leave;

        // When its recording began, by this computer's clock as the connection's time is. The name ends with nearly the same.
        long began = Number(name);
        bool finished = true, repacked = true;
        try
        {
            var (header, index) = TapeReader.ReadSummary(bytes);
            began = header.GetInt(8) ?? began;
            (finished, repacked) = (index != null, index?.Repacked ?? false);
        }
        // From a newer Recorder, or damaged: the server decides.
        catch (Exception e) when (e is TapeFormatException or CborException) { }

        bool isNew = IsNew(ledger[FileKind.Tape, name], began, connection, earlier);
        if (!finished)
        {
            _unfinished[name] = began;
            if (!isNew) ledger[FileKind.Tape, name] = Mark.Open;
            return Verdict.Leave;
        }
        _unfinished.Remove(name);
        if (!isNew)
        {
            ledger[FileKind.Tape, name] = Mark.Earlier;
            return Verdict.Leave;
        }
        if (!repacked && _held.Add(name)) return Verdict.Hold;
        _held.Remove(name);
        return Verdict.Send;
    }

    /// <summary>Null: nothing is settled, so it is tried again.</summary>
    private static Mark? MarkOf(UploadResult r) => r.Outcome switch
    {
        UploadOutcome.Added or UploadOutcome.AlreadyThere => Mark.Sent,
        UploadOutcome.InTrash => Mark.Trash,
        UploadOutcome.Purged => Mark.Purged,
        UploadOutcome.Refused => Mark.Refused,
        _ => null,
    };

    private void Say(GameProfile profile, SyncState state)
    {
        lock (_states)
        {
            if (_states.GetValueOrDefault(profile) == state) return;
            _states[profile] = state;
        }
        Changed?.Invoke();
    }

    /// <summary>The start time in a tape's or a <c>.run</c>'s name, or 0.</summary>
    private static long Number(string name) => NamedTime().Match(name) is { Success: true } m ? long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;

    [GeneratedRegex(@"(?:^|_)(\d{9,11})(?:_\d+)?\.(?:cairn|run)$")]
    private static partial Regex NamedTime();
}
