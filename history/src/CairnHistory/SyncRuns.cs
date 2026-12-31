using System.Reflection;
using System.Text.Json;
using Cairn.Mods;

namespace CairnHistory;

/// <summary>
/// Cairn Sync, which alone knows the server. Found by name (<c>CairnSync.SyncDoor</c>, its docs/SYNC-DOOR.md), whichever mod loads first, as neither needs the other.
/// </summary>
internal static class SyncWay
{
    public const string ModId = "CairnSync";
    private static Type? _door;

    /// <summary>False: not there, too old to have the door, or not for this version of the game.</summary>
    public static bool IsThere
    {
        get
        {
            _door ??= AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name == ModId).Select(a => a.GetType(ModId + ".SyncDoor", throwOnError: false)).FirstOrDefault(t => t != null);
            return _door?.GetProperty("Version")?.GetValue(null) is int version && version >= 1;
        }
    }

    /// <summary>On any thread, as the next one. Null: the profile isn't connected.</summary>
    public static string? Runs(string profile) => Of<Func<string, string?>>("Runs")(profile);
    public static byte[]? RunFile(string profile, string run) => Of<Func<string, string, byte[]?>>("RunFile")(profile, run);
    public static void Agree(string profile, string taken) => Of<Action<string, string>>("Agree")(profile, taken);
    public static void Look() => Of<Action>("Look")();
    public static void Fetch(string profile, string run, Action<string?> done) => Of<Action<string, string, Action<string?>>>("Fetch")(profile, run, done);
    public static void Link(string profile, string run, string tape, Action<string?, string?> done) => Of<Action<string, string, string, Action<string?, string?>>>("Link")(profile, run, tape, done);
    public static void LinkOf(string profile, string run, string tape, Action<string?, string?> done) => Of<Action<string, string, string, Action<string?, string?>>>("LinkOf")(profile, run, tape, done);
    public static void EndLinks(string profile, string run, string tape, Action<string?> done) => Of<Action<string, string, string, Action<string?>>>("EndLinks")(profile, run, tape, done);
    public static void Listen(Action changed) => Of<Action<Action>>("Listen")(changed);

    private static T Of<T>(string name) where T : Delegate => _door!.GetMethod(name, BindingFlags.Public | BindingFlags.Static)!.CreateDelegate<T>();
}

/// <summary>What the server has of the open profile's user: runs of other computers, and what is known there of those the game has. Made on a background thread, then only read.</summary>
internal sealed class SyncRuns
{
    public static readonly SyncRuns None = new(null, "", [], []);

    /// <summary>What was read in this launch, for each of the game's profiles.</summary>
    private static readonly Dictionary<string, LocalRuns> Known = new(StringComparer.Ordinal);

    private readonly string? _profile;
    private readonly Dictionary<string, SyncedRun> _of = new(StringComparer.Ordinal);

    /// <summary>The runs that the game here has no file of, by their keys.</summary>
    public IReadOnlyDictionary<string, LocalRun> Only { get; }
    public IReadOnlyList<SyncedRun> All { get; }
    /// <summary>The names of all computers that sent tapes.</summary>
    public IReadOnlyList<string> Computers { get; }
    public bool Connected => _profile != null;

    /// <summary>What Cairn Sync said, to know whether it says something else.</summary>
    private readonly string _said;
    public bool IsSame(SyncRuns other) => _profile == other._profile && _said == other._said && Only.Keys.SequenceEqual(other.Only.Keys);

    private SyncRuns(string? profile, string said, IReadOnlyList<SyncedRun> all, Dictionary<string, LocalRun> only)
    {
        (_profile, _said, All, Only) = (profile, said, all, only);
        foreach (var run in all) _of.TryAdd(run.Key, run);
        Computers = all.SelectMany(r => r.Computers).Distinct().Order(StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public SyncedRun? Of(LocalRun run) => _of.GetValueOrDefault(Marks.KeyOf(run));

    /// <summary>On a background thread, one at a time.</summary>
    /// <param name="here">The keys of the runs that the game has.</param>
    public static SyncRuns Load(string profile, IReadOnlySet<string> here, IReadOnlyCollection<ulong> mine)
    {
        if (!SyncWay.IsThere || SyncWay.Runs(profile) is not { } json) return None;
        var all = SyncedRun.Read(json);
        if (!Known.TryGetValue(profile, out var known)) Known[profile] = known = new LocalRuns(run => SyncWay.RunFile(profile, run), mine);
        var only = new Dictionary<string, LocalRun>(StringComparer.Ordinal);
        foreach (var run in known.Update(all.Where(r => r.Copy && !here.Contains(r.Key)).Select(r => r.Run).ToList(), (_, _) => { })) only.TryAdd(Marks.KeyOf(run), run with { File = "sync:" + run.File, Synced = run.File });
        return new SyncRuns(profile, json, all, only);
    }

    /// <summary>The run file of one of <see cref="Only"/>, as the game wrote it. Null: it is none of them, or it is gone.</summary>
    public string? FileOf(LocalRun run) => run.Synced is { } its && _profile != null && SyncWay.RunFile(_profile, its) is { } bytes ? System.Text.Encoding.UTF8.GetString(bytes) : null;

    /// <summary>Takes over the stars and notes that are newer on the server.</summary>
    /// <returns>Whether there were any.</returns>
    public bool TakeMarks(Marks marks)
    {
        if (_profile is not { } profile || marks.Broken) return false;
        var take = SyncedRun.ToTake(All, marks.Of);
        if (take.Count == 0 || !marks.Set(take.DistinctBy(r => r.Key).ToDictionary(r => r.Key, r => r.There))) return false;
        string taken = JsonSerializer.Serialize(take.Select(r => new { run = r.Run, starred = r.There.Star, note = r.There.Note }));
        _ = Task.Run(() => { try { SyncWay.Agree(profile, taken); } catch (Exception e) { ModEntry.LogError($"Cairn Sync was not told of the notes: {e.GetType().Name}"); } });
        return true;
    }

    /// <summary>Something new was said here, or the list was opened: Cairn Sync asks the server.</summary>
    public static void Look() { if (SyncWay.IsThere) SyncWay.Look(); }

    public void Fetch(string run, Action<string?> done) => SyncWay.Fetch(_profile!, run, done);
    public void Link(string run, string tape, Action<string?, string?> done) => SyncWay.Link(_profile!, run, tape, done);
    public void LinkOf(string run, string tape, Action<string?, string?> done) => SyncWay.LinkOf(_profile!, run, tape, done);
    public void EndLinks(string run, string tape, Action<string?> done) => SyncWay.EndLinks(_profile!, run, tape, done);
}
