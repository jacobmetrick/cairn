using System.Globalization;

namespace CairnSync;

/// <summary>A run of another computer whose run file is copied here.</summary>
/// <param name="Run">The server's name of it.</param>
/// <param name="Start">Unix seconds.</param>
internal sealed record HistoryCopy(string Run, long Start, string Seed)
{
    /// <summary>What Run History lists it under. The game's own names have no colon. Cairn History looks for the end of it (docs/SYNC-DOOR.md).</summary>
    public string Name => HistoryList.Prefix + Start.ToString(CultureInfo.InvariantCulture) + "_" + Run;
}

/// <summary>The runs of other computers among those that the game's Run History lists. Game-free.</summary>
internal static class HistoryList
{
    public const string Prefix = "cairnsync:";

    /// <param name="names">As the game lists them, the oldest first, with what other mods added: the game's are <c>1765400000.run</c>, and those that Cairn Playback draws from a tape <c>cairn:1765400000_SEED</c>.</param>
    /// <returns>All of them by when they began, and those that are added. A run that is there already isn't added.</returns>
    public static (List<string> Names, List<HistoryCopy> Added) Merge(IReadOnlyList<string> names, IEnumerable<HistoryCopy> copies)
    {
        var there = names.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = copies.Where(c => !there.Contains(Text(c.Start) + ".run") && !there.Contains("cairn:" + Text(c.Start) + "_" + c.Seed)).DistinctBy(c => c.Name).ToList();
        long last = long.MinValue;
        // One without a time stays behind the one before it.
        var timed = names.Select(n => (Time: last = TimeOf(n) ?? last, Name: n)).Concat(added.Select(c => (Time: c.Start, c.Name)));
        return (timed.OrderBy(t => t.Time).Select(t => t.Name).ToList(), added);
    }

    private static string Text(long number) => number.ToString(CultureInfo.InvariantCulture);

    private static long? TimeOf(string name)
    {
        string text = name[(name.IndexOf(':') + 1)..];
        int digits = text.TakeWhile(char.IsAsciiDigit).Count();
        return digits > 0 && long.TryParse(text[..digits], NumberStyles.None, CultureInfo.InvariantCulture, out long time) ? time : null;
    }
}
