using System.Text.Json;
using System.Text.Json.Serialization;

namespace CairnHistory;

/// <summary>What the player says of a run: a star and a note. Never in the game's file or a tape.</summary>
/// <param name="Changed">When, in Unix seconds, to tell which of two computers' is the newer.</param>
/// <param name="Sent">Cairn Sync has it on the server as it is.</param>
internal sealed record RunMark(bool Star = false, string Note = "", long Changed = 0, bool Sent = false)
{
    /// <summary>As many as the server takes.</summary>
    public const int LongestNote = 2000;
    public static readonly RunMark None = new();
    [JsonIgnore] public bool IsEmpty => !Star && Note.Length == 0;
}

/// <summary>All of them, in one small file, by the run's start and seed: the same on every computer, whatever the file is called. Game-free.</summary>
/// <param name="read">The file's text. Null: there is none yet.</param>
/// <param name="write">False: it could not be written.</param>
internal sealed class Marks(Func<string?> read, Func<string, bool> write)
{
    public const string FileName = "marks.json";
    private static readonly JsonSerializerOptions Form = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault };

    private Dictionary<string, RunMark>? _all;
    /// <summary>The file is there and can't be read. It isn't written over: the notes in it may be all there are.</summary>
    private bool _broken;

    public event Action? Changed;
    public bool Broken { get { Load(); return _broken; } }

    public static string KeyOf(LocalRun run) => KeyOf(run.Start, run.Summary.Seed);
    public static string KeyOf(long start, string seed) => $"{start}|{seed}";

    private Dictionary<string, RunMark> Load()
    {
        if (_all != null) return _all;
        try { _all = read() is { } text ? JsonSerializer.Deserialize<Dictionary<string, RunMark>>(text, Form) ?? [] : []; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { (_all, _broken) = ([], true); }
        return _all;
    }

    public RunMark Of(LocalRun run) => Load().GetValueOrDefault(KeyOf(run)) ?? RunMark.None;
    public IReadOnlyDictionary<string, RunMark> All => Load();

    /// <returns>False: it could not be kept.</returns>
    public bool Set(string key, RunMark mark)
    {
        var all = Load();
        if (_broken) return false;
        var before = all.GetValueOrDefault(key);
        // One that was emptied stays until the server knows of it, else the server's old one would come back.
        if (mark.IsEmpty && mark.Sent) all.Remove(key); else all[key] = mark;
        if (write(JsonSerializer.Serialize(all, Form))) { Changed?.Invoke(); return true; }
        if (before == null) all.Remove(key); else all[key] = before;
        return false;
    }
}
