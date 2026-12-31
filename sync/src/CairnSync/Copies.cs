using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Cairn.Client;
using Cairn.Mods;
using Cairn.Tape;

namespace CairnSync;

/// <summary>A run of the user as the server last told of it.</summary>
internal sealed class KnownRun
{
    /// <summary>Unix seconds; for one that was taken over from a tape, when that was. 0 while the server can't read it.</summary>
    public long Start { get; set; }
    public string Seed { get; set; } = "";
    /// <summary>The game's run file on the server: its hash and its name.</summary>
    public string RunFile { get; set; } = "";
    public string RunFileName { get; set; } = "";
    /// <summary>The hash of the run file that is copied here.</summary>
    public string Copy { get; set; } = "";
    /// <summary>Could not be fetched, and is only tried again when the run changes.</summary>
    public bool SkipRunFile { get; set; }
    public bool Starred { get; set; }
    public string Note { get; set; } = "";
    /// <summary>What Cairn History and the server last both said (<see cref="RunMarks.Merge"/>).</summary>
    public bool AgreedStar { get; set; }
    public string AgreedNote { get; set; } = "";
    public List<KnownTape> Tapes { get; set; } = [];
    /// <summary>From before the server was put back from a backup, and not told of since. What is here of it stays.</summary>
    public bool Lost { get; set; }

    [JsonIgnore] public RunMark Mark { get => new(Starred, Note); set => (Starred, Note) = (value.Star, value.Note); }
    [JsonIgnore] public RunMark Agreed { get => new(AgreedStar, AgreedNote); set => (AgreedStar, AgreedNote) = (value.Star, value.Note); }
}

/// <summary>One of its tapes on the server.</summary>
internal sealed class KnownTape
{
    public string Id { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public string Name { get; set; } = "";
    public string Computer { get; set; } = "";
    public int Seat { get; set; }
    public bool Shareable { get; set; }
    /// <summary>The Recorder had it here when the server told of it, so there is no copy.</summary>
    public bool Here { get; set; }
    /// <summary>As <see cref="KnownRun.SkipRunFile"/>.</summary>
    public bool Skip { get; set; }
}

/// <summary>A tape that is copied here.</summary>
internal sealed class CopiedTape
{
    public string Run { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The player asked for it, so it stays also when it isn't one of the newest.</summary>
    public bool Asked { get; set; }
}

/// <summary>
/// What the server has of one user, and the copies here of what other computers sent: tapes (<see cref="SyncedTapes"/>) in <c>s/&lt;user&gt;/</c>, and the game's run files in <c>r/&lt;user&gt;/</c>. <c>s/&lt;user&gt;.json</c>
/// says what they are. Only copies: deleting them here deletes nothing on the server, and the Recorder's own tapes are never touched. One for each user in a launch, on any thread. Game-free.
/// </summary>
internal sealed class Copies
{
    /// <summary>1 had only the tapes.</summary>
    private const int Version = 2;
    /// <summary>With "only the newest": enough for weeks of play, and about 5 MB.</summary>
    public const int Newest = 100;
    private const int SaveEvery = 25, LargestRunFile = 32 * 1024 * 1024;
    /// <summary>Not beside the tapes: Playback lists those, and the game's storage takes seconds to list a folder of a thousand files.</summary>
    private const string RunFiles = "r", RunFileExtension = ".run.br";

    private sealed class Index
    {
        public int Version { get; set; } = Copies.Version;
        public string ServerId { get; set; } = "";
        public long After { get; set; }
        public Dictionary<string, CopiedTape> Tapes { get; set; } = new(StringComparer.Ordinal);
        public Dictionary<string, KnownRun> Runs { get; set; } = new(StringComparer.Ordinal);
    }

    private static readonly JsonSerializerOptions Form = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault };

    private readonly IModFiles _files;
    private readonly string _folder, _runFiles;
    private readonly Index _index;
    private readonly object _lock = new();
    private bool _gone;

    private Copies(IModFiles files, string folder, Index index) => (_files, _folder, _runFiles, _index) = (files, folder, RunFiles + folder[SyncedTapes.Root.Length..], index);

    /// <summary>Null: the index is from a newer version or can't be read now, so nothing may be changed.</summary>
    public static Copies? Open(IModFiles files, string userId)
    {
        string folder = SyncedTapes.Root + "/" + SyncedTapes.FolderOf(userId);
        try
        {
            byte[]? bytes = files.Read(folder + ".json");
            if (bytes == null) { if (files.Exists(folder + ".json")) return null; }
            else if (JsonNode.Parse(bytes) is JsonObject o && o["version"] is JsonValue v && v.TryGetValue(out int version))
            {
                if (version > Version) return null;
                if (o.Deserialize<Index>(Form) is { } index)
                {
                    // Version 1 didn't keep what the server said, so it is asked for everything once more.
                    if (version < Version) (index.Version, index.After) = (Version, 0);
                    // Written as null by hand, or by something else.
                    index.Tapes = new((index.Tapes ?? []).Where(t => t.Value is { Run: not null, Name: not null }), StringComparer.Ordinal);
                    index.Runs = new((index.Runs ?? []).Where(r => r.Value is { Seed: not null, RunFile: not null, RunFileName: not null, Copy: not null, Note: not null, AgreedNote: not null, Tapes: not null }), StringComparer.Ordinal);
                    return new Copies(files, folder, index);
                }
            }
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        return new Copies(files, folder, new Index());
    }

    // ---- From the server ----

    /// <summary>Brings the copies up to date. Throws <see cref="ServerException"/> and what the storage throws; what was done until then stays done.</summary>
    /// <param name="recorder">The Recorder's storage: what it has is not copied.</param>
    /// <param name="gameHas">Whether the game has a run file of that name, so that there is nothing to copy.</param>
    /// <param name="newest">Copies only so many tapes, and those the player asked for. Null: all.</param>
    /// <param name="some">Called now and then while many arrive.</param>
    /// <returns>How many tapes and run files came and went, and whether the server told of anything new.</returns>
    public async Task<(int Came, int Went, bool News)> UpdateAsync(IChangesApi server, IModFiles? recorder, string recorderFolder, Func<string, bool> gameHas, int? newest, Action some, CancellationToken cancel)
    {
        int went = 0;
        bool news = false;
        while (true)
        {
            long after;
            lock (_lock) after = _index.After;
            var page = await server.ListChangesAsync(after, cancel).ConfigureAwait(false);
            // Reading the Recorder's tapes takes a moment, so not under the lock.
            HashSet<string> here;
            HashSet<string> copied;
            lock (_lock) copied = _index.Tapes.Keys.ToHashSet(StringComparer.Ordinal);
            here = page.Changes.Where(c => !c.Purged && !c.InTrash).SelectMany(c => c.Tapes).Where(t => !copied.Contains(t.TapeId) && RecorderHas(recorder, recorderFolder, t)).Select(t => t.TapeId).ToHashSet(StringComparer.Ordinal);
            lock (_lock)
            {
                if (page.ServerId != _index.ServerId)
                {
                    // Its numbers mean nothing for this server. The copies stay: they may be all that is left of runs it lost.
                    bool first = _index.ServerId.Length == 0;
                    (_index.ServerId, _index.After) = (page.ServerId, 0);
                    // Its stars and notes are older too: what the player said since then is told again.
                    foreach (var run in _index.Runs.Values) (run.Lost, run.Agreed) = (true, RunMark.None);
                    if (!first || after != 0) continue;
                }
                foreach (var change in page.Changes.Where(c => c.RunId.Length > 0)) { went += Take(change, here); news = true; }
                bool goesOn = page.More && page.NextAfter > after;
                bool same = page.Changes.Count == 0 && _index.After == page.NextAfter;
                _index.After = page.NextAfter;
                if (!same) Save();
                if (!goesOn) break;
            }
            some();
        }
        var (came, dropped) = await FetchAsync(server, gameHas, newest, some, cancel).ConfigureAwait(false);
        return (came, went + dropped, news);
    }

    /// <summary>One run as it is now, or one that is gone.</summary>
    /// <returns>How many tapes went.</returns>
    private int Take(ServerChange change, HashSet<string> here)
    {
        int went = 0;
        var before = _index.Runs.GetValueOrDefault(change.RunId);
        var its = _index.Tapes.Where(t => t.Value.Run == change.RunId).ToList();
        if (change.Purged || change.InTrash)
        {
            if (before?.Copy.Length > 0) _files.Delete(RunFileOf(change.RunId));
            _index.Runs.Remove(change.RunId);
            // Its tapes are another run's now.
            if (change.Purged && change.MergedInto.Length > 0) { foreach (var (_, tape) in its) tape.Run = change.MergedInto; return 0; }
        }
        var wanted = change.Purged || change.InTrash ? [] : change.Tapes.Where(t => t.TapeId.Length > 0 && t.Sha256.Length == 64).ToList();
        foreach (var (id, _) in its.Where(t => wanted.All(w => w.TapeId != t.Key))) { Remove(id); went++; }
        if (change.Purged || change.InTrash) return went;
        foreach (var tape in wanted) if (_index.Tapes.TryGetValue(tape.TapeId, out var copy)) copy.Run = change.RunId;
        _index.Runs[change.RunId] = new KnownRun
        {
            Start = change.Start, Seed = change.Seed, RunFile = change.RunFileSha256.Length == 64 ? change.RunFileSha256 : "", RunFileName = change.RunFileName, Copy = before?.Copy ?? "",
            Starred = change.Starred, Note = change.Note, Agreed = before?.Agreed ?? RunMark.None,
            Tapes = wanted.ConvertAll(t => new KnownTape
            {
                Id = t.TapeId, Sha256 = t.Sha256, Name = t.FileName, Computer = t.Computer, Seat = t.Seat, Shareable = t.Shareable,
                Here = here.Contains(t.TapeId) || before?.Tapes.Find(b => b.Id == t.TapeId)?.Here == true,
            }),
        };
        return went;
    }

    /// <summary>Fetches what should be here, the newest first and the small run files before the tapes, and drops what needn't.</summary>
    private async Task<(int Came, int Went)> FetchAsync(IChangesApi server, Func<string, bool> gameHas, int? newest, Action some, CancellationToken cancel)
    {
        List<(string Id, string Sha256)> runFiles;
        List<string> tapes;
        int came = 0, went = 0;
        // The game names a file after the run's start, whatever it was called where it was sent from.
        bool InGame(KnownRun run) => gameHas(run.RunFileName) || gameHas(run.Start.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".run");
        lock (_lock)
        {
            var runs = _index.Runs.Where(r => !r.Value.Lost).OrderByDescending(r => r.Value.Start).ThenBy(r => r.Key, StringComparer.Ordinal).ToList();
            foreach (var (id, run) in runs.Where(r => r.Value.Copy.Length > 0 && InGame(r.Value))) { _files.Delete(RunFileOf(id)); run.Copy = ""; went++; }
            runFiles = runs.Where(r => r.Value is { RunFile.Length: > 0, SkipRunFile: false } && r.Value.Copy != r.Value.RunFile && !InGame(r.Value)).Select(r => (r.Key, r.Value.RunFile)).ToList();
            var all = runs.SelectMany(r => r.Value.Tapes).Where(t => !t.Here).ToList();
            // A run without a run file, such as one that was taken over from a tape, could not be shown at all without its tape.
            var alone = runs.Where(r => r.Value.RunFile.Length == 0).SelectMany(r => r.Value.Tapes);
            var wanted = (newest is int most ? all.Take(most).Concat(alone) : all).Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
            // Only what the server said it has just now is dropped.
            foreach (var tape in all.Where(t => !wanted.Contains(t.Id) && _index.Tapes.TryGetValue(t.Id, out var copy) && !copy.Asked)) { Remove(tape.Id); went++; }
            tapes = all.Where(t => wanted.Contains(t.Id) && !t.Skip && !_index.Tapes.ContainsKey(t.Id)).Select(t => t.Id).ToList();
            if (went > 0) Save();
        }
        try
        {
            foreach (var (id, sha256) in runFiles)
            {
                cancel.ThrowIfCancellationRequested();
                byte[]? packed = await GetAsync(server, sha256, cancel).ConfigureAwait(false) is { } json ? Pack(json) : null;
                lock (_lock)
                {
                    if (_gone) return (came, went);
                    if (_index.Runs.GetValueOrDefault(id) is not { } run || run.RunFile != sha256) continue;
                    if (packed == null) { run.SkipRunFile = true; continue; }
                    _files.Write(RunFileOf(id), packed);
                    run.Copy = sha256;
                }
                if (++came % SaveEvery == 0) { lock (_lock) Save(); some(); }
            }
            foreach (string id in tapes)
            {
                cancel.ThrowIfCancellationRequested();
                if (await FetchTapeAsync(server, id, asked: false, cancel).ConfigureAwait(false) && ++came % SaveEvery == 0) { lock (_lock) Save(); some(); }
            }
        }
        finally { lock (_lock) Save(); }
        return (came, went);
    }

    /// <summary>Null: it was deleted or replaced since the server told of it, which is a later change, or it is too large. It would be as large the next time, and must not keep the others from coming.</summary>
    private static async Task<byte[]?> GetAsync(IChangesApi server, string sha256, CancellationToken cancel)
    {
        try { return await server.GetFileAsync(sha256, cancel).ConfigureAwait(false); }
        catch (ServerException e) when (e.Status == 404 || e.Reason == ServerException.TooLarge) { return null; }
    }

    /// <returns>False: it didn't come.</returns>
    private async Task<bool> FetchTapeAsync(IChangesApi server, string id, bool asked, CancellationToken cancel)
    {
        string sha256;
        lock (_lock)
        {
            if (Tape(id) is not { } known) return false;
            if (_index.Tapes.TryGetValue(id, out var copy)) { copy.Asked |= asked; return true; }
            sha256 = known.Sha256;
        }
        byte[]? bytes = await GetAsync(server, sha256, cancel).ConfigureAwait(false);
        lock (_lock)
        {
            if (_gone || Tape(id) is not { } known) return false;
            if (bytes == null) { known.Skip = true; return false; }
            if (_index.Tapes.ContainsKey(id)) return true; // both ways to here at once
            string name = NameFor(known);
            _files.Write(_folder + "/" + name, bytes);
            _index.Tapes[id] = new CopiedTape { Run = _index.Runs.First(r => r.Value.Tapes.Contains(known)).Key, Name = name, Asked = asked };
            return true;
        }
    }

    private KnownTape? Tape(string id) => _index.Runs.Values.SelectMany(r => r.Tapes).FirstOrDefault(t => t.Id == id);

    /// <summary>The player wants a run's tapes here. Throws <see cref="ServerException"/> and what the storage throws.</summary>
    /// <returns>False: at least one could not be had.</returns>
    public async Task<bool> FetchTapesOfAsync(IChangesApi server, string run, CancellationToken cancel)
    {
        List<string> ids;
        lock (_lock) ids = _index.Runs.GetValueOrDefault(run)?.Tapes.Where(t => !t.Here).Select(t => t.Id).ToList() ?? [];
        bool all = ids.Count > 0;
        try { foreach (string id in ids) all &= await FetchTapeAsync(server, id, asked: true, cancel).ConfigureAwait(false); }
        finally { lock (_lock) Save(); }
        return all;
    }

    // ---- Stars and notes ----

    /// <summary>Sends the stars and notes that are new here. What is new on the server Cairn History takes itself, as only it writes its file.</summary>
    /// <returns>How many went.</returns>
    public async Task<int> SendMarksAsync(IChangesApi server, IModFiles? history, CancellationToken cancel)
    {
        if (RunMarks.Read(history, out bool there) is not { } marks) return 0;
        var send = new List<(string Run, RunMark Here, RunMark To)>();
        lock (_lock)
        {
            bool changed = false;
            foreach (var (id, run) in _index.Runs.Where(r => r.Value is { Lost: false, Seed.Length: > 0 }))
            {
                // Without the file nothing was taken back: it is a new installation, which gets everything from the server.
                if (!there) { changed |= run.Agreed != RunMark.None; run.Agreed = RunMark.None; continue; }
                var here = marks.GetValueOrDefault(RunMarks.KeyOf(run.Start, run.Seed), RunMark.None);
                if (here == run.Mark) { changed |= run.Agreed != here; run.Agreed = here; continue; }
                var to = RunMarks.Merge(here, run.Agreed, run.Mark);
                if (to != run.Mark) send.Add((id, here, to));
            }
            if (changed) Save();
        }
        if (send.Count == 0 || !(await server.GetLimitsAsync(cancel).ConfigureAwait(false)).Features.Contains("search")) return 0;
        int sent = 0;
        try
        {
            foreach (var (id, here, to) in send)
            {
                (bool Starred, string Note) now;
                try { now = await server.AnnotateAsync(id, to.Star, to.Note, cancel).ConfigureAwait(false); }
                // The run is gone, or the server doesn't take this note.
                catch (ServerException e) when (e.Status is 400 or 404 && e.Reason != "CLIENT_TOO_OLD") { continue; }
                lock (_lock)
                    if (_index.Runs.GetValueOrDefault(id) is { } run)
                    {
                        run.Mark = new RunMark(now.Starred, now.Note);
                        // If the server has more than was here, Cairn History still has to take that.
                        run.Agreed = here;
                        if (run.Mark == to && to == here) run.Agreed = to;
                    }
                sent++;
            }
        }
        finally { if (sent > 0) lock (_lock) Save(); }
        return sent;
    }

    /// <summary>Cairn History took these from the server.</summary>
    public void Agree(IEnumerable<(string Run, RunMark Mark)> taken)
    {
        lock (_lock)
        {
            bool changed = false;
            foreach (var (id, mark) in taken)
                if (_index.Runs.GetValueOrDefault(id) is { } run && run.Mark == mark && run.Agreed != mark) { run.Agreed = mark; changed = true; }
            if (changed) Save();
        }
    }

    // ---- For the game's Run History (InRunHistory) and Cairn History ----

    /// <summary>The runs whose run file is copied here.</summary>
    public List<HistoryCopy> InHistory() { lock (_lock) return _index.Runs.Where(r => r.Value.Copy.Length > 0).Select(r => new HistoryCopy(r.Key, r.Value.Start, r.Value.Seed)).ToList(); }

    /// <summary>All runs of the server, as <see cref="SyncDoor.Runs"/> gives them out.</summary>
    public JsonArray Describe()
    {
        lock (_lock)
            return new JsonArray(_index.Runs.Select(r => (JsonNode)new JsonObject
            {
                ["run"] = r.Key, ["start"] = r.Value.Start, ["seed"] = r.Value.Seed, ["copy"] = r.Value.Copy.Length > 0, ["starred"] = r.Value.Starred, ["note"] = r.Value.Note,
                ["agreed_starred"] = r.Value.AgreedStar, ["agreed_note"] = r.Value.AgreedNote, ["on_server"] = !r.Value.Lost,
                ["tapes"] = new JsonArray(r.Value.Tapes.Select(t => (JsonNode)new JsonObject
                {
                    ["name"] = _index.Tapes.GetValueOrDefault(t.Id)?.Name ?? t.Name, ["here"] = t.Here || _index.Tapes.ContainsKey(t.Id), ["computer"] = t.Computer, ["seat"] = t.Seat, ["shareable"] = t.Shareable,
                }).ToArray()),
            }).ToArray());
    }

    public bool Knows(string run) { lock (_lock) return _index.Runs.ContainsKey(run); }

    /// <summary>The ID of a run's tape, by the name <see cref="Describe"/> gave it.</summary>
    public string? TapeNamed(string run, string name)
    {
        lock (_lock) return _index.Runs.GetValueOrDefault(run)?.Tapes.Find(t => (_index.Tapes.GetValueOrDefault(t.Id)?.Name ?? t.Name) == name)?.Id;
    }

    /// <summary>The game's run file that is copied here. Null: there is none, or it can't be read.</summary>
    public byte[]? RunFile(string run)
    {
        lock (_lock) if (_index.Runs.GetValueOrDefault(run) is not { Copy.Length: > 0 }) return null;
        try { return _files.Read(RunFileOf(run)) is { } packed ? Unpack(packed) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException) { return null; }
    }

    private static byte[] Pack(byte[] json)
    {
        using var packed = new MemoryStream();
        using (var brotli = new BrotliStream(packed, CompressionLevel.Optimal)) brotli.Write(json);
        return packed.ToArray();
    }

    private static byte[] Unpack(byte[] packed)
    {
        using var brotli = new BrotliStream(new MemoryStream(packed), CompressionMode.Decompress);
        using var json = new MemoryStream();
        byte[] buffer = new byte[16 * 1024];
        for (int read; (read = brotli.Read(buffer)) > 0;)
        {
            if (json.Length + read > LargestRunFile) throw new InvalidDataException("too large");
            json.Write(buffer, 0, read);
        }
        return json.ToArray();
    }

    // ---- The files ----

    /// <summary>Deletes all of a user's copies here, for a user no profile is connected to any more. Whatever still arrives is not kept.</summary>
    public void Close() { lock (_lock) _gone = true; }

    /// <summary>The same, for one that isn't open.</summary>
    public static void Clear(IModFiles files, string userId)
    {
        string user = "/" + SyncedTapes.FolderOf(userId);
        files.Delete(SyncedTapes.Root + user + ".json"); // first: without it, what is left over is fetched again
        foreach (string name in files.List(SyncedTapes.Root + user).Concat(files.List(RunFiles + user)).ToList()) files.Delete(name);
    }

    private void Remove(string id)
    {
        if (_index.Tapes.GetValueOrDefault(id) is { } tape && IsName(tape.Name)) _files.Delete(_folder + "/" + tape.Name);
        _index.Tapes.Remove(id);
    }

    /// <summary>The name it has on the computer that recorded it, if that can be one here and no other tape has it; else its ID.</summary>
    private string NameFor(KnownTape tape) =>
        IsName(tape.Name) && ModFileNames.Check(_folder + "/" + tape.Name) == null // a file the index doesn't know is left from a crash
            && !_index.Tapes.Values.Any(t => string.Equals(t.Name, tape.Name, StringComparison.OrdinalIgnoreCase))
            ? tape.Name : Letters(tape.Id) + TapeProfiles.TapeExtension;

    private string RunFileOf(string run) => _runFiles + "/" + Letters(run) + RunFileExtension;

    /// <summary>An ID comes from the server, so it is never a part of a file's name as it is.</summary>
    private static string Letters(string id) => new(id.Where(char.IsAsciiLetterOrDigit).Take(40).ToArray());

    private static bool IsName(string name) => name.Length > TapeProfiles.TapeExtension.Length && name.EndsWith(TapeProfiles.TapeExtension, StringComparison.Ordinal) && name.IndexOfAny(['/', '\\']) < 0;

    /// <summary>The same recording under the same name, however it is compressed.</summary>
    private static bool RecorderHas(IModFiles? recorder, string folder, ServerTape tape)
    {
        if (recorder == null || !IsName(tape.FileName) || ModFileNames.Check(folder + "/" + tape.FileName) != null) return false;
        try { return recorder.Read(folder + "/" + tape.FileName) is { } bytes && TapeReader.ReadSummary(bytes).index?.Sha256 is { } hash && string.Equals(Convert.ToHexString(hash), tape.ContentHash, StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is TapeFormatException or CborException or IOException or UnauthorizedAccessException) { return false; }
    }

    private void Save() { if (!_gone) _files.Write(_folder + ".json", JsonSerializer.SerializeToUtf8Bytes(_index, Form)); }
}
