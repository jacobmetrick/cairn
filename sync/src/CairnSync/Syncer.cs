using System.Globalization;
using System.Text.RegularExpressions;
using Cairn.Client;
using Cairn.Mods;
using Cairn.Tape;

namespace CairnSync;

/// <summary>How syncing stands for one profile, for the settings panel.</summary>
/// <param name="Waiting">Runs that are not sent yet.</param>
/// <param name="Problem">The key of the text that says why, or null.</param>
internal sealed record SyncState(int Waiting, string? Problem);

/// <summary>
/// Sends what is new, for every connected profile and not only the open one: the Recorder's finished tapes, by the profile that played them
/// (<see cref="TapeProfiles"/>), and the game's <c>.run</c> files from the <see cref="Outbox"/>. It looks when it is told to (<see cref="Look"/>), never
/// all the time, on a background thread, and goes on later when the server is away. Game-free.
/// </summary>
/// <param name="own">This mod's storage.</param>
/// <param name="recorder">The Recorder's, read only; null when it isn't installed.</param>
internal sealed partial class Syncer(IModFiles own, Func<IModFiles?> recorder, Connections connections, IServers servers, Action<string> log)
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

    public event Action? Changed;

    public SyncState StateOf(GameProfile profile) { lock (_states) return _states.GetValueOrDefault(profile) ?? new SyncState(0, null); }

    /// <summary>Something may be new. From any thread; returns at once.</summary>
    /// <param name="all">Also the unfinished tapes from long ago.</param>
    public void Look(bool all = false)
    {
        if (all) _all = true;
        lock (_signal) if (_signal.CurrentCount == 0) _signal.Release();
    }

    /// <summary>A run has just ended: the Recorder closes its tape, and compresses it once more, in the moments after.</summary>
    public void RunEnded()
    {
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
        bool all = _all;
        _all = false;
        var tapes = recorder();
        var names = tapes == null ? [] : new FolderTapeStorage(tapes, Tapes).Names(TapeProfiles.TapeExtension);
        var played = TapeProfiles.LoadAll(tapes);
        var next = Next.Nothing;
        foreach (var (profile, connection) in connections.All())
        {
            if (connection.Ended) { Say(profile, new SyncState(StateOf(profile).Waiting, "sync.ended")); continue; }
            var its = await SyncAsync(profile, connection, tapes, names.Where(n => profile.Equals(played.GetValueOrDefault(n))).ToList(), all, cancel).ConfigureAwait(false);
            if (its > next) next = its;
        }
        // Those that failed are looked at again as they were.
        if (next == Next.Retry && all) _all = true;
        return next;
    }

    private async Task<Next> SyncAsync(GameProfile profile, Connection connection, IModFiles? tapes, List<string> names, bool all, CancellationToken cancel)
    {
        if (Ledger.Open(own, connection.UserId) is not { } ledger)
        {
            Say(profile, new SyncState(0, "sync.storage"));
            return Next.Nothing;
        }
        ledger.UseServer(connection.ServerId);
        bool soon = false;
        var files = Outbox.Of(own, profile);
        foreach (string name in Worth(names, ledger, all))
        {
            cancel.ThrowIfCancellationRequested();
            switch (Judge(tapes!, name, connection, ledger))
            {
                case Verdict.Send: files.Add(new LocalFile { Kind = FileKind.Tape, Name = name, Read = () => tapes!.Read(Tapes + "/" + name) }); break;
                case Verdict.Hold: soon = true; break;
            }
        }
        ledger.Save();
        if (files.Count == 0)
        {
            Say(profile, new SyncState(0, null));
            return soon ? Next.Soon : Next.Nothing;
        }

        int left = files.Count, sent = 0;
        Say(profile, new SyncState(left, null));
        string? problem = null;
        var next = soon ? Next.Soon : Next.Nothing;
        try
        {
            await new Uploader(servers.Files(connection)).UploadAsync(files, r =>
            {
                if (Mark(r) is not { } mark)
                {
                    if (r.Outcome == UploadOutcome.StorageFull) problem = "sync.full";
                    return;
                }
                if (r.File.Kind == FileKind.Tape) ledger[r.File.Name] = mark;
                else Outbox.Remove(own, profile, r.File.Name);
                if (r.Outcome == UploadOutcome.Added) sent++;
                if (mark == TapeMark.Refused) log($"The server can't use a {(r.File.Kind == FileKind.Tape ? "tape" : ".run file")}, so it is not sent again.");
                left--;
            }, cancel).ConfigureAwait(false);
            // What could not be read, or has no room there, may work later.
            if (left > 0) next = Next.Retry;
        }
        catch (ServerException e) when (e.Status == 401)
        {
            connections.MarkEnded(profile, connection.Token);
            problem = "sync.ended";
        }
        catch (ServerException e)
        {
            problem = e.Reason == "CLIENT_TOO_OLD" ? "sync.too_old" : e.Status == 0 ? "sync.away" : "sync.failed";
            // A newer version comes with the next launch at the earliest.
            if (e.Reason != "CLIENT_TOO_OLD") next = Next.Retry;
            log($"Sending stopped: {(e.Reason.Length > 0 ? e.Reason : "status " + e.Status)}");
        }
        finally { ledger.Save(); }
        if (sent > 0) log($"Sent {sent} file(s) of {Connections.KeyOf(profile)}{(left > 0 ? $", {left} wait" : "")}.");
        Say(profile, new SyncState(left, problem));
        return next;
    }

    /// <summary>The tapes that have to be read, as nothing is known of them yet or it may have changed.</summary>
    private List<string> Worth(List<string> names, Ledger ledger, bool all)
    {
        var fresh = names.Where(n => ledger[n] is TapeMark.None or TapeMark.Open or TapeMark.Again).ToList();
        if (all) return fresh;
        var old = fresh.Where(_unfinished.ContainsKey).OrderByDescending(n => _unfinished[n]).Skip(LatestOpen).ToHashSet(StringComparer.Ordinal);
        return fresh.Where(n => !old.Contains(n)).ToList();
    }

    private enum Verdict { Leave, Hold, Send }

    private Verdict Judge(IModFiles tapes, string name, Connection connection, Ledger ledger)
    {
        byte[]? bytes;
        try { bytes = tapes.Read(Tapes + "/" + name); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Verdict.Leave; }
        if (bytes == null) return Verdict.Leave;

        // When its recording began, by this computer's clock as the connection's time is. The name ends with nearly the same.
        long began = NamedTime().Match(name) is { Success: true } m ? long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        bool finished = true, repacked = true;
        try
        {
            var (header, index) = TapeReader.ReadSummary(bytes);
            began = header.GetInt(8) ?? began;
            (finished, repacked) = (index != null, index?.Repacked ?? false);
        }
        // From a newer Recorder, or damaged: the server decides.
        catch (Exception e) when (e is TapeFormatException or CborException) { }

        bool isNew = began >= connection.Since || ledger[name] is TapeMark.Open or TapeMark.Again;
        if (!finished)
        {
            _unfinished[name] = began;
            if (!isNew) ledger[name] = TapeMark.Open;
            return Verdict.Leave;
        }
        _unfinished.Remove(name);
        if (!isNew)
        {
            ledger[name] = TapeMark.Earlier;
            return Verdict.Leave;
        }
        if (!repacked && _held.Add(name)) return Verdict.Hold;
        _held.Remove(name);
        return Verdict.Send;
    }

    /// <summary>Null: nothing is settled, so it is tried again.</summary>
    private static TapeMark? Mark(UploadResult r) => r.Outcome switch
    {
        UploadOutcome.Added or UploadOutcome.AlreadyThere => TapeMark.Sent,
        UploadOutcome.InTrash => TapeMark.Trash,
        UploadOutcome.Purged => TapeMark.Purged,
        UploadOutcome.Refused => TapeMark.Refused,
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

    [GeneratedRegex(@"_(\d{9,11})(?:_\d+)?\.cairn$")]
    private static partial Regex NamedTime();
}
