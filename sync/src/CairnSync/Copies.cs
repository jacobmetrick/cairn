using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cairn.Client;
using Cairn.Mods;
using Cairn.Tape;

namespace CairnSync;

/// <summary>
/// The tapes of one user that other computers sent, copied here (<see cref="SyncedTapes"/>), and <c>s/&lt;user&gt;.json</c>, which says what they are.
/// Only copies: deleting them here deletes nothing on the server, and the Recorder's own tapes are never touched. Game-free.
/// <code>{"version":1,"server_id":"…","after":12,"tapes":{"&lt;tape ID&gt;":{"run":"&lt;run ID&gt;","name":"SEED_CHARACTER_IRONCLAD_1_1765400000.cairn"}}}</code>
/// </summary>
internal sealed class Copies
{
    private const int Version = 1;
    private readonly IModFiles _files;
    private readonly string _folder, _index;
    private readonly JsonObject _root, _tapes;

    private Copies(IModFiles files, string folder, JsonObject root)
    {
        (_files, _folder, _index, _root) = (files, folder, folder + ".json", root);
        if (root["tapes"] is JsonObject t && t.Count >= 0) _tapes = t;
        else root["tapes"] = _tapes = new JsonObject();
    }

    /// <summary>Null: the index is from a newer version or can't be read now, so nothing may be changed.</summary>
    public static Copies? Open(IModFiles files, string userId)
    {
        string folder = SyncedTapes.Root + "/" + SyncedTapes.FolderOf(userId);
        try
        {
            byte[]? bytes = files.Read(folder + ".json");
            if (bytes == null) { if (files.Exists(folder + ".json")) return null; }
            else if (JsonNode.Parse(bytes) is JsonObject o && o["version"] is JsonValue v && v.TryGetValue(out int version))
                return version > Version ? null : new Copies(files, folder, o);
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        return new Copies(files, folder, new JsonObject { ["version"] = Version, ["server_id"] = "", ["after"] = 0L });
    }

    /// <summary>Brings the copies up to date. Throws <see cref="ServerException"/> and what the storage throws; what was done until then stays done.</summary>
    /// <param name="recorder">The Recorder's storage: what it has is not copied.</param>
    /// <returns>How many tapes came and went.</returns>
    public async Task<(int Came, int Went)> UpdateAsync(IChangesApi server, IModFiles? recorder, string recorderFolder, CancellationToken cancel)
    {
        int came = 0, went = 0;
        while (true)
        {
            long after = _root["after"] is JsonValue a && a.TryGetValue(out long n) ? n : 0;
            var page = await server.ListChangesAsync(after, cancel).ConfigureAwait(false);
            if (page.ServerId != Text(_root["server_id"]))
            {
                // Its numbers mean nothing for this server. The copies stay: they may be all that is left of runs it lost.
                bool first = Text(_root["server_id"]).Length == 0;
                (_root["server_id"], _root["after"]) = (page.ServerId, 0L);
                if (!first || after != 0) continue;
            }
            foreach (var change in page.Changes)
            {
                cancel.ThrowIfCancellationRequested();
                if (change.RunId.Length == 0) continue;
                if (change.Purged && change.MergedInto.Length > 0) { foreach (var t in Its(change.RunId)) t.Entry["run"] = change.MergedInto; continue; }
                var wanted = change.Purged || change.InTrash ? [] : change.Tapes.Where(t => t.TapeId.Length > 0 && t.Sha256.Length == 64).ToList();
                foreach (var (id, _) in Its(change.RunId).Where(t => wanted.All(w => w.TapeId != t.Id))) { Remove(id); went++; }
                foreach (var tape in wanted)
                {
                    if (_tapes[tape.TapeId] is JsonObject known) { known["run"] = change.RunId; continue; }
                    if (RecorderHas(recorder, recorderFolder, tape)) continue;
                    byte[] bytes;
                    try { bytes = await server.GetFileAsync(tape.Sha256, cancel).ConfigureAwait(false); }
                    // Deleted or replaced since the list was made: that is a later change.
                    catch (ServerException e) when (e.Status == 404) { continue; }
                    // It would be as large the next time, and must not keep the others from coming.
                    catch (ServerException e) when (e.Reason == ServerException.TooLarge) { continue; }
                    string name = NameFor(tape);
                    _files.Write(_folder + "/" + name, bytes);
                    _tapes[tape.TapeId] = new JsonObject { ["run"] = change.RunId, ["name"] = name };
                    came++;
                }
            }
            bool goesOn = page.More && page.NextAfter > after;
            _root["after"] = page.NextAfter;
            Save();
            if (!goesOn) return (came, went);
        }
    }

    /// <summary>Deletes all of a user's copies here, for a user no profile is connected to any more.</summary>
    public static void Clear(IModFiles files, string userId)
    {
        string folder = SyncedTapes.Root + "/" + SyncedTapes.FolderOf(userId);
        files.Delete(folder + ".json"); // first: without it, what is left over is fetched again
        foreach (string name in files.List(folder)) files.Delete(name);
    }

    private List<(string Id, JsonObject Entry)> Its(string run) => _tapes.Where(t => t.Value is JsonObject o && Text(o["run"]) == run).Select(t => (t.Key, (JsonObject)t.Value!)).ToList();

    private void Remove(string id)
    {
        string name = Text(_tapes[id]?["name"]);
        if (IsName(name)) _files.Delete(_folder + "/" + name);
        _tapes.Remove(id);
    }

    /// <summary>The name it has on the computer that recorded it, if that can be one here and no other tape has it; else its ID.</summary>
    private string NameFor(ServerTape tape) =>
        IsName(tape.FileName) && ModFileNames.Check(_folder + "/" + tape.FileName) == null // a file the index doesn't know is left from a crash
            && !_tapes.Any(t => string.Equals(Text(t.Value?["name"]), tape.FileName, StringComparison.OrdinalIgnoreCase))
            ? tape.FileName : new string(tape.TapeId.Where(char.IsAsciiLetterOrDigit).Take(40).ToArray()) + TapeProfiles.TapeExtension;

    private static bool IsName(string name) => name.Length > TapeProfiles.TapeExtension.Length && name.EndsWith(TapeProfiles.TapeExtension, StringComparison.Ordinal) && name.IndexOfAny(['/', '\\']) < 0;

    /// <summary>The same recording under the same name, however it is compressed.</summary>
    private static bool RecorderHas(IModFiles? recorder, string folder, ServerTape tape)
    {
        if (recorder == null || !IsName(tape.FileName) || ModFileNames.Check(folder + "/" + tape.FileName) != null) return false;
        try { return recorder.Read(folder + "/" + tape.FileName) is { } bytes && TapeReader.ReadSummary(bytes).index?.Sha256 is { } hash && string.Equals(Convert.ToHexString(hash), tape.ContentHash, StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is TapeFormatException or CborException or IOException or UnauthorizedAccessException) { return false; }
    }

    private void Save() => _files.Write(_index, Encoding.UTF8.GetBytes(_root.ToJsonString()));
    private static string Text(JsonNode? value) => value is JsonValue v && v.TryGetValue(out string? s) ? s : "";
}
