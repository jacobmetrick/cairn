using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cairn.Mods;
using Cairn.Tape;

namespace CairnSync;

/// <summary>The game's own <c>.run</c> files, read only.</summary>
internal interface IRunHistory
{
    /// <summary>The game's profiles, connected or not.</summary>
    IReadOnlyList<GameProfile> Profiles { get; }
    /// <summary>Such as <c>1765400000.run</c>: the run's start time.</summary>
    IReadOnlyList<string> Names(GameProfile profile);
    byte[]? Read(GameProfile profile, string name);
}

/// <summary>
/// Which profile played a tape: as the Recorder noted it (<see cref="TapeProfiles"/>), and for tapes from before it did so, the one profile that has
/// a <c>.run</c> of the same start and seed. What was found that way is kept in <c>matched.json</c>, as the player can delete the <c>.run</c>.
/// Game-free.
/// </summary>
internal sealed class Owners(IModFiles own, Action<string> log)
{
    public const string FileName = "matched.json";
    private readonly Dictionary<string, GameProfile?> _found = new(StringComparer.Ordinal);
    private bool _loaded;

    /// <param name="again">Look again for those that fitted no profile.</param>
    /// <returns>By the tape's name. Null: finished, and of no profile. Unfinished ones that nobody noted are left out.</returns>
    public Dictionary<string, GameProfile?> Of(IReadOnlyList<string> tapes, IModFiles recorder, string folder, IRunHistory history, bool again, CancellationToken cancel)
    {
        Load();
        var noted = TapeProfiles.LoadAll(recorder);
        var owners = new Dictionary<string, GameProfile?>(StringComparer.Ordinal);
        List<(GameProfile Profile, HashSet<string> Names)>? runs = null;
        bool changed = false;
        foreach (string tape in tapes)
        {
            cancel.ThrowIfCancellationRequested();
            if (noted.TryGetValue(tape, out var profile)) { owners[tape] = profile; continue; }
            if (_found.TryGetValue(tape, out var found) && (found != null || !again)) { owners[tape] = found; continue; }
            runs ??= history.Profiles.Select(p => (p, history.Names(p).ToHashSet(StringComparer.Ordinal))).ToList();
            if (!Match(tape, recorder, folder, history, runs, out var match)) continue;
            owners[tape] = _found[tape] = match;
            changed |= match != null;
        }
        if (changed) Save();
        return owners;
    }

    /// <summary>False: not finished, or not readable now.</summary>
    private static bool Match(string tape, IModFiles recorder, string folder, IRunHistory history, List<(GameProfile Profile, HashSet<string> Names)> runs, out GameProfile? match)
    {
        match = null;
        long start;
        string seed;
        try
        {
            if (recorder.Read(folder + "/" + tape) is not { } bytes) return false;
            var (header, index) = TapeReader.ReadSummary(bytes);
            if (index == null) return false;
            start = ReplayedRun.OriginalStartTime(header, index.Claims);
            if (start <= 0) start = header.GetInt(8) ?? 0;
            seed = header.GetText(1) ?? "";
        }
        catch (Exception e) when (e is TapeFormatException or CborException) { return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        string name = start.ToString(CultureInfo.InvariantCulture) + ".run";
        var fits = runs.Where(r => r.Names.Contains(name) && SeedOf(history.Read(r.Profile, name)) == seed).Select(r => r.Profile).ToList();
        // In two profiles, as one was copied from the other: nobody can say whose it is.
        if (fits.Count == 1) match = fits[0];
        return true;
    }

    private static string? SeedOf(byte[]? run)
    {
        if (run == null) return null;
        try
        {
            using var json = JsonDocument.Parse(run);
            return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("seed", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    private void Load()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            if (own.Read(FileName) is { } bytes && JsonNode.Parse(bytes)?["tapes"] is JsonObject tapes)
                foreach (var (tape, key) in tapes)
                    if (key is JsonValue v && v.TryGetValue(out string? s) && GameProfile.FromFolder(s) is { } p) _found[tape] = p;
        }
        // It can be found out again.
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException) { }
    }

    private void Save()
    {
        var tapes = new JsonObject();
        foreach (var (tape, profile) in _found) if (profile != null) tapes[tape] = Connections.KeyOf(profile);
        try { own.Write(FileName, Encoding.UTF8.GetBytes(new JsonObject { ["version"] = 1, ["tapes"] = tapes }.ToJsonString())); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log($"{FileName} could not be written: {e.GetType().Name}"); }
    }
}
