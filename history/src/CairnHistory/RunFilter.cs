using System.Globalization;
using Cairn.Runs;

namespace CairnHistory;

internal enum FilterKind { Character, Result, Mode, Ascension, Players, Date, Modifier }

internal enum RunSort { Date, Time, Floor, Ascension, Cards, Relics, Badges }

/// <summary>
/// What is asked of the runs: any of the values chosen of one kind, and that for every kind something is chosen of. The values that can be chosen are
/// those the runs have, so nothing is offered that finds nothing. Game-free.
/// </summary>
internal sealed class RunFilter
{
    /// <summary>A custom game is a mode of its own, whichever mode it is based on, as in the server's search and statistics.</summary>
    public const string CustomMode = "custom";

    /// <summary>Of <see cref="FilterKind.Date"/>, in days. Only one of them at a time.</summary>
    public static readonly string[] Days = ["7", "30", "90", "365"];

    private readonly List<(FilterKind Kind, string Value)> _chosen = [];

    /// <summary>In the order they were chosen.</summary>
    public IReadOnlyList<(FilterKind Kind, string Value)> Chosen => _chosen;

    public bool Has(FilterKind kind, string value) => _chosen.Contains((kind, value));

    public void Toggle(FilterKind kind, string value)
    {
        if (_chosen.Remove((kind, value))) return;
        if (kind == FilterKind.Date) _chosen.RemoveAll(c => c.Kind == kind);
        _chosen.Add((kind, value));
    }

    public void Clear() => _chosen.Clear();

    public bool Fits(LocalRun run, DateTimeOffset now)
    {
        foreach (var kind in _chosen.GroupBy(c => c.Kind))
            if (!kind.Any(c => kind.Key == FilterKind.Date ? run.Start >= now.AddDays(-int.Parse(c.Value, CultureInfo.InvariantCulture)).ToUnixTimeSeconds() : ValuesOf(run, kind.Key).Contains(c.Value))) return false;
        return true;
    }

    private static IEnumerable<string> ValuesOf(LocalRun run, FilterKind kind) => kind == FilterKind.Modifier ? run.Summary.Modifiers.Where(m => m.Length > 0) : [ValueOf(run, kind)];

    private static string ValueOf(LocalRun run, FilterKind kind) => kind switch
    {
        FilterKind.Character => run.Character,
        FilterKind.Result => run.Summary.Outcome.ToString().ToLowerInvariant(),
        FilterKind.Mode => ModeOf(run),
        FilterKind.Ascension => run.Summary.Ascension.ToString(CultureInfo.InvariantCulture),
        FilterKind.Players => run.Players.ToString(CultureInfo.InvariantCulture),
        _ => "",
    };

    public static string ModeOf(LocalRun run) => run.Summary.Custom ? CustomMode : run.Summary.Mode;

    /// <summary>The game's own characters in its order. Those of mods come after them, by name.</summary>
    private static readonly string[] Characters = ["CHARACTER.IRONCLAD", "CHARACTER.SILENT", "CHARACTER.REGENT", "CHARACTER.NECROBINDER", "CHARACTER.DEFECT", "CHARACTER.FOOL"];
    private static readonly string[] Results = ["victory", "defeat", "abandoned"], Modes = ["standard", "daily", "dread", "blitz", CustomMode];

    /// <summary>The values that can be chosen. None if all runs have the same one, as it would change nothing.</summary>
    public static IReadOnlyList<string> Values(FilterKind kind, IReadOnlyList<LocalRun> runs)
    {
        if (kind == FilterKind.Date) return runs.Count > 0 ? Days : [];
        var there = runs.SelectMany(r => ValuesOf(r, kind)).Distinct().ToList();
        // Most runs have no modifier, so already one of them tells runs apart.
        if (there.Count < (kind == FilterKind.Modifier ? 1 : 2)) return [];
        int Place(string value) => kind switch
        {
            FilterKind.Character => Array.IndexOf(Characters, value) is >= 0 and var at ? at : Characters.Length,
            FilterKind.Result => Array.IndexOf(Results, value),
            FilterKind.Mode => Array.IndexOf(Modes, value) is >= 0 and var place ? place : Modes.Length,
            FilterKind.Ascension or FilterKind.Players => int.Parse(value, CultureInfo.InvariantCulture),
            _ => 0,
        };
        return there.OrderBy(Place).ThenBy(v => v, StringComparer.Ordinal).ToList();
    }

    /// <summary>Runs with the same value stay in the order of their dates, the newest first. Those without one come last, either way.</summary>
    public static IReadOnlyList<LocalRun> Sorted(IEnumerable<LocalRun> runs, RunSort sort, bool ascending)
    {
        Func<LocalRun, long?> by = sort switch
        {
            RunSort.Time => r => r.Summary.RunTimeSeconds,
            RunSort.Floor => r => r.Summary.Floor,
            RunSort.Ascension => r => r.Summary.Ascension,
            RunSort.Cards => r => r.Cards,
            RunSort.Relics => r => r.Relics,
            RunSort.Badges => r => r.Badges,
            _ => r => r.Start,
        };
        var known = runs.OrderBy(r => by(r) == null);
        return (ascending ? known.ThenBy(by) : known.ThenByDescending(by)).ThenByDescending(r => r.Start).ThenBy(r => r.File, StringComparer.Ordinal).ToList();
    }
}
