using System.Text;
using System.Text.Json;
using Cairn.Mods;

namespace CairnHistory;

/// <summary>
/// The stars and notes, in one small file, by the run's start and seed: the same on every computer, whatever the file is called. Cairn Sync reads the file too (<see cref="RunMarks"/>).
/// Never in the game's files or a tape. Game-free.
/// </summary>
/// <param name="read">The file's text. Null: there is none yet.</param>
/// <param name="write">False: it could not be written.</param>
internal sealed class Marks(Func<string?> read, Func<string, bool> write)
{
    private static readonly JsonSerializerOptions Form = new() { WriteIndented = true, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault };

    private Dictionary<string, RunMark>? _all;
    /// <summary>The file is there and can't be read. It isn't written over: the notes in it may be all there are.</summary>
    private bool _broken;

    public event Action? Changed;
    public bool Broken { get { Load(); return _broken; } }

    public static string KeyOf(LocalRun run) => RunMarks.KeyOf(run.Start, run.Summary.Seed);

    private Dictionary<string, RunMark> Load()
    {
        if (_all != null) return _all;
        try { _all = read() is { } text ? RunMarks.Read(Encoding.UTF8.GetBytes(text)) : []; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { (_all, _broken) = ([], true); }
        return _all;
    }

    public RunMark Of(LocalRun run) => Of(KeyOf(run));
    public RunMark Of(string key) => Load().GetValueOrDefault(key, RunMark.None);
    public int Count => Load().Count;

    /// <returns>False: it could not be kept.</returns>
    public bool Set(string key, RunMark mark) => Set(new Dictionary<string, RunMark> { [key] = mark });

    /// <summary>Several at once, all or none.</summary>
    public bool Set(IReadOnlyDictionary<string, RunMark> marks)
    {
        Load();
        if (_broken) return false;
        var next = new Dictionary<string, RunMark>(_all!, StringComparer.Ordinal);
        foreach (var (key, mark) in marks) if (mark.IsEmpty) next.Remove(key); else next[key] = mark;
        if (!write(JsonSerializer.Serialize(next.ToDictionary(m => m.Key, m => new { star = m.Value.Star, note = m.Value.Note }), Form))) return false;
        _all = next;
        Changed?.Invoke();
        return true;
    }
}
