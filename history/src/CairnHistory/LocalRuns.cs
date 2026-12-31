using System.Text.Json;
using Cairn.Runs;

namespace CairnHistory;

/// <summary>A run as the list and the filters need it. The details panel reads the whole file again, through the game.</summary>
/// <param name="File">The game's name of it, such as <c>1765400000.run</c>.</param>
/// <param name="Character">The player's own. If it isn't known which seat that is, the first one's, as the game's page has it.</param>
/// <param name="EndedBy">The fight or event that ended the run.</param>
/// <param name="Cards">At the end, as relics and badges. Null, all three: the player's own seat isn't known.</param>
/// <param name="Modifiers">Their IDs. The one that adds a character's cards has that character after a bar: <c>MODIFIER.CHARACTER_CARDS|CHARACTER.REGENT</c>.</param>
/// <param name="DreadStreak">The player's own, before this run. Null: not in the file, or not known whose it is.</param>
internal sealed record LocalRun(string File, RunSummary Summary, string Character, string? EndedBy, int? Cards, int? Relics, int? Badges, IReadOnlyList<string> Modifiers, int? DreadStreak = null)
{
    /// <summary>All of its cards, relics, fights and so on, for searching.</summary>
    public required RunRecord Record { get; init; }
    /// <summary>Known from its tape only, and not at its end.</summary>
    public bool Unfinished { get; init; }
    /// <summary>Of another computer: Cairn Sync has its run file, under this name.</summary>
    public string? Synced { get; init; }
    public long Start => Summary.StartTime;
    public int Players => Summary.Characters.Length;

    /// <summary>The number on the face, as the game's Run History has it: the ascension, and in Dread the streak with this run in it. Empty: none.</summary>
    public string FaceNumber
    {
        get
        {
            int number = Summary.Mode != "dread" ? Summary.Ascension : Summary.Custom || DreadStreak is not { } before ? 0 : Summary.Outcome == RunOutcome.Victory && !Unfinished ? before + 1 : before;
            return number > 0 ? number.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
        }
    }

    /// <returns>Null: no run file, or one that can't be read.</returns>
    /// <param name="mine">The account's IDs, one for each platform. Only compared, never kept.</param>
    public static LocalRun? Of(string file, byte[] json, IReadOnlyCollection<ulong> mine)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 64 });
            if (RunSummary.Read(document.RootElement) is not { } summary) return null;
            var entry = RunEntry.Read(document.RootElement, ids => Array.FindIndex(ids, mine.Contains) is >= 0 and var at ? at : null);
            int? At(ItemKind kind) => entry?.Own == null ? null : entry.Items.Count(i => i.Kind == kind && i.How == ItemHow.AtEnd);
            return new LocalRun(file, summary, entry is { Character.Length: > 0 } ? entry.Character : summary.Characters[0], entry?.EndedBy, At(ItemKind.Card), At(ItemKind.Relic), At(ItemKind.Badge), ModifiersOf(document.RootElement), summary.Characters.Length == 1 || entry?.Own != null ? StreakOf(document.RootElement) : null) { Record = new RunRecord(summary, entry) };
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    private static int? StreakOf(JsonElement run) =>
        run.TryGetProperty("dread_streak", out var streak) && streak.ValueKind == JsonValueKind.Number && streak.TryGetInt32(out int number) && number is >= 0 and < 100_000 ? number : null;

    private static List<string> ModifiersOf(JsonElement run)
    {
        var found = new List<string>();
        foreach (var modifier in Items(run, "modifiers").Take(Plain.MaxItems))
        {
            if (Text(modifier, "id") is not { Length: > 0 } id) continue;
            string? character = modifier.TryGetProperty("props", out var props) ? Items(props, "model_ids").Select(m => Text(m, "value")).FirstOrDefault(v => v?.StartsWith("CHARACTER.", StringComparison.Ordinal) == true) : null;
            found.Add(character == null ? id : id + "|" + character);
        }
        return found;
    }

    private static IEnumerable<JsonElement> Items(JsonElement of, string name) => of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var its) && its.ValueKind == JsonValueKind.Array ? its.EnumerateArray() : [];
    private static string? Text(JsonElement of, string name) => of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var its) && its.ValueKind == JsonValueKind.String ? Plain.Text(its.GetString()) : null;
}

/// <summary>
/// The runs of one profile on this computer. Each file is read once in a launch, as the game never changes one it has written. On a background
/// thread, one <see cref="Update"/> at a time. Game-free.
/// </summary>
internal sealed class LocalRuns(Func<string, byte[]?> read, IReadOnlyCollection<ulong> mine)
{
    private const int AtOnce = 4;
    private readonly Dictionary<string, LocalRun?> _known = new(StringComparer.Ordinal);

    /// <summary>How many files say nothing. They aren't in the list, and it says so.</summary>
    public int Unreadable { get; private set; }

    /// <param name="progress">How many of the new files are read, and of how many.</param>
    /// <returns>All runs there are now, the newest first.</returns>
    public IReadOnlyList<LocalRun> Update(IReadOnlyList<string> names, Action<int, int> progress)
    {
        lock (_known)
        {
            foreach (string gone in _known.Keys.Except(names).ToList()) _known.Remove(gone);
            var fresh = names.Where(n => !_known.ContainsKey(n)).ToList();
            int done = 0;
            // A few at once: a thousand files are 75 MB.
            Parallel.ForEach(fresh, new ParallelOptions { MaxDegreeOfParallelism = AtOnce }, name =>
            {
                // Not read is not the same as unreadable: it is tried again the next time.
                if (read(name) is { } json) { var run = LocalRun.Of(name, json, mine); lock (fresh) _known[name] = run; }
                if (Interlocked.Increment(ref done) is var now && now % 50 == 0) progress(now, fresh.Count);
            });
            Unreadable = names.Count(n => _known.GetValueOrDefault(n) == null);
            return _known.Values.OfType<LocalRun>().OrderByDescending(r => r.Start).ThenBy(r => r.File, StringComparer.Ordinal).ToList();
        }
    }
}
