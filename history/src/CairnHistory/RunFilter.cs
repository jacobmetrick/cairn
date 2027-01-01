using System.Globalization;
using Cairn.Runs;

namespace CairnHistory;

internal enum FilterKind { Character, Result, Mode, Ascension, Players, Date, Modifier, Length, Version, Tape, Computer, Marked }

internal enum RunSort { Date, Time, Floor, Ascension, Cards, Relics, Badges }

/// <summary>
/// What is asked of the runs: any of the values chosen of one kind, and that for every kind something is chosen of. The values that can be chosen are
/// those the runs have, so nothing is offered that finds nothing. Game-free.
/// </summary>
internal sealed class RunFilter
{
    /// <summary>A custom game is a mode of its own, whichever mode it is based on, as in the server's search and statistics.</summary>
    public const string CustomMode = RunCondition.CustomMode;

    /// <summary>Of <see cref="FilterKind.Date"/>, in days. Only one of them at a time.</summary>
    public static readonly string[] Days = ["7", "30", "90", "365"];

    /// <summary>Of <see cref="FilterKind.Length"/>, in minutes: from, and up to before.</summary>
    public static readonly string[] Lengths = ["0-20", "20-40", "40-60", "60-90", "90-"];

    /// <summary>Of <see cref="FilterKind.Marked"/>.</summary>
    public const string Star = "star", Note = "note";
    /// <summary>Of <see cref="FilterKind.Tape"/>.</summary>
    public const string With = "yes", None = "no";
    /// <summary>Of <see cref="FilterKind.Result"/>, beside those the game knows.</summary>
    public const string Unfinished = "unfinished";

    private readonly List<(FilterKind Kind, string Value)> _chosen = [];
    private readonly List<RunPick> _picks = [];

    /// <summary>In the order they were chosen.</summary>
    public IReadOnlyList<(FilterKind Kind, string Value)> Chosen => _chosen;

    public bool Has(FilterKind kind, string value) => _chosen.Contains((kind, value));

    public void Toggle(FilterKind kind, string value)
    {
        if (_chosen.Remove((kind, value))) return;
        if (kind == FilterKind.Date) _chosen.RemoveAll(c => c.Kind == kind);
        _chosen.Add((kind, value));
    }

    /// <summary>Cards, relics, fights and so on that are asked for, in the order they were chosen.</summary>
    public IReadOnlyList<RunPick> Picks => _picks;
    /// <summary>One of <see cref="Picks"/> is enough.</summary>
    public bool AnyPick { get; set; }

    public void Toggle(RunPick pick) { if (!_picks.Remove(pick)) _picks.Add(pick); }

    /// <summary>What was typed (<see cref="RunWords"/>).</summary>
    public string Words { get; private set; } = "";
    /// <summary>What isn't understood of it. Until it is, the words change nothing.</summary>
    public WordsException? WordsFault { get; private set; }
    private IReadOnlyList<RunCondition> _words = [];

    /// <param name="offset">The time zone dates are meant in.</param>
    public void Type(string words, TimeSpan offset)
    {
        (Words, WordsFault, _words) = (words, null, []);
        try
        {
            var read = RunWords.Read(words, offset);
            // The server knows a score from a tape. Here it would fit no run, and nobody would know why.
            if (read.Any(w => w.What == Asked.Score)) throw new WordsException(Cairn.Runs.WordsFault.NoScore, "score");
            _words = read;
        }
        catch (WordsException e) { WordsFault = e; }
    }

    /// <summary>How many things are asked.</summary>
    public int Count => _chosen.Count + _picks.Count + _words.Count;

    public void Clear()
    {
        _chosen.Clear();
        _picks.Clear();
        (AnyPick, Words, WordsFault, _words) = (false, "", null, []);
    }

    /// <summary>The question to ask many runs, made once for all of them.</summary>
    /// <param name="beside">What is known of a run beside its file: its star and note, its tapes.</param>
    public Func<LocalRun, bool> Ask(DateTimeOffset now, Func<LocalRun, RunExtras> beside)
    {
        var kinds = _chosen.GroupBy(c => c.Kind).Select(g => (Kind: g.Key, Values: g.Select(c => c.Value).ToHashSet(StringComparer.Ordinal))).ToList();
        long since = kinds.Find(k => k.Kind == FilterKind.Date).Values?.Select(v => now.AddDays(-int.Parse(v, CultureInfo.InvariantCulture)).ToUnixTimeSeconds()).Min() ?? 0;
        var words = new RunQuestion(_words);
        var picks = _picks.ConvertAll(p => new RunQuestion([p.Asked]));
        return run =>
        {
            foreach (var (kind, values) in kinds)
                if (!(kind == FilterKind.Date ? run.Start >= since : kind == FilterKind.Marked ? Marked(beside(run), values) : kind == FilterKind.Tape ? values.Contains(beside(run).HasTape ? With : None) : kind == FilterKind.Computer ? beside(run).Computers?.Any(values.Contains) == true : ValuesOf(run, kind).Any(values.Contains))) return false;
            if (picks.Count > 0 && !(AnyPick ? picks.Any(p => p.Fits(run.Record)) : picks.All(p => p.Fits(run.Record)))) return false;
            return _words.Count == 0 || words.Fits(run.Record, beside(run));
        };
    }

    private static bool Marked(RunExtras of, HashSet<string> values) => values.Contains(Star) && of.Starred || values.Contains(Note) && of.Note.Length > 0;

    public bool Fits(LocalRun run, DateTimeOffset now) => Ask(now, _ => RunExtras.None)(run);

    /// <summary>Where on the way what is asked for was: the floors to go to in a tape.</summary>
    public IReadOnlyList<(int Floor, string What)> Floors(LocalRun run) => new RunQuestion([.. _picks.Select(p => p.Asked), .. _words]).Floors(run.Record);

    private static IEnumerable<string> ValuesOf(LocalRun run, FilterKind kind) => kind == FilterKind.Modifier ? run.Modifiers : [ValueOf(run, kind)];

    private static string LengthOf(int seconds) => Lengths.First(l => l.Split('-') is var ends && (ends[1].Length == 0 || seconds < 60 * int.Parse(ends[1], CultureInfo.InvariantCulture)));

    /// <summary>Without the last part: v0.111 is v0.111.0 and v0.111.1.</summary>
    private static string LineOf(string version) => string.Join('.', version.Split('.', '-').Take(2));

    private static string ValueOf(LocalRun run, FilterKind kind) => kind switch
    {
        FilterKind.Character => run.Character,
        FilterKind.Result => run.Unfinished ? Unfinished : run.Summary.Outcome.ToString().ToLowerInvariant(),
        FilterKind.Mode => ModeOf(run),
        FilterKind.Ascension => run.Summary.Ascension.ToString(CultureInfo.InvariantCulture),
        FilterKind.Players => run.Players.ToString(CultureInfo.InvariantCulture),
        FilterKind.Length => LengthOf(run.Summary.RunTimeSeconds),
        FilterKind.Version => LineOf(run.Summary.GameVersion),
        _ => "",
    };

    public static string ModeOf(LocalRun run) => run.Summary.Custom ? CustomMode : run.Summary.Mode;

    /// <summary>The game's own characters in its order. Those of mods come after them, by name.</summary>
    private static readonly string[] Characters = ["CHARACTER.IRONCLAD", "CHARACTER.SILENT", "CHARACTER.REGENT", "CHARACTER.NECROBINDER", "CHARACTER.DEFECT", "CHARACTER.FOOL"];
    public static int PlaceOf(string character) => Array.IndexOf(Characters, character) is >= 0 and var at ? at : Characters.Length;
    private static readonly string[] Results = ["victory", "defeat", "abandoned", Unfinished], Modes = ["standard", "daily", "dread", "blitz", CustomMode];

    /// <summary>The values that can be chosen. None if all runs have the same one, as it would change nothing.</summary>
    public static IReadOnlyList<string> Values(FilterKind kind, IReadOnlyList<LocalRun> runs)
    {
        if (kind == FilterKind.Date) return runs.Count > 0 ? Days : [];
        if (kind is FilterKind.Tape or FilterKind.Computer) return []; // only the screen knows them
        if (kind == FilterKind.Marked) return runs.Count > 0 ? [Star, Note] : [];
        var there = runs.SelectMany(r => ValuesOf(r, kind)).Where(v => v.Length > 0).Distinct().ToList();
        // Most runs have no modifier, so already one of them tells runs apart.
        if (there.Count < (kind == FilterKind.Modifier ? 1 : 2)) return [];
        // The newest first.
        if (kind == FilterKind.Version) return there.OrderByDescending(v => Version.TryParse(v.TrimStart('v'), out var number) ? number : new Version(0, 0)).ThenBy(v => v, StringComparer.Ordinal).ToList();
        int Place(string value) => kind switch
        {
            FilterKind.Character => PlaceOf(value),
            FilterKind.Result => Array.IndexOf(Results, value),
            FilterKind.Length => Array.IndexOf(Lengths, value),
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
