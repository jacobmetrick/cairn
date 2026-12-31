namespace CairnHistory;

internal enum ColumnKey { Character, Date, Result, Ascension, Floor, Mode, Time, EndedBy, Cards, Relics, Badges, Version, Tape }

/// <summary>
/// Which columns the list shows in a width. The least important go first when it gets narrower, and what is left over goes to the columns that
/// can use it. Game-free.
/// </summary>
internal static class ListColumns
{
    /// <summary>In the order they are shown.</summary>
    private static readonly (ColumnKey Key, float Width, int Importance, float Stretch)[] All =
    [
        (ColumnKey.Character, 64, 100, 0),
        (ColumnKey.Tape, 44, 88, 0),
        (ColumnKey.Date, 215, 90, 0.5f),
        (ColumnKey.Result, 130, 95, 0.5f),
        (ColumnKey.EndedBy, 230, 45, 3),
        (ColumnKey.Ascension, 70, 85, 0.3f),
        (ColumnKey.Floor, 80, 60, 0.3f),
        (ColumnKey.Mode, 215, 80, 1),
        (ColumnKey.Time, 110, 70, 0.3f),
        (ColumnKey.Cards, 85, 40, 0.3f),
        (ColumnKey.Relics, 85, 35, 0.3f),
        (ColumnKey.Badges, 90, 30, 0.3f),
        (ColumnKey.Version, 120, 20, 0.3f),
    ];

    /// <param name="tapes">There are tapes, so it is told which runs have one.</param>
    public static IReadOnlyList<(ColumnKey Key, float X, float Width)> For(float width, bool tapes = true)
    {
        var kept = All.Where(c => tapes || c.Key != ColumnKey.Tape).ToList();
        while (kept.Count > 1 && kept.Sum(c => c.Width) > width) kept.Remove(kept.MinBy(c => c.Importance));
        float over = Math.Max(0, width - kept.Sum(c => c.Width)), stretch = kept.Sum(c => c.Stretch), x = 0;
        var placed = new List<(ColumnKey, float, float)>();
        foreach (var c in kept)
        {
            float w = c.Width + (stretch > 0 ? over * c.Stretch / stretch : 0);
            placed.Add((c.Key, x, w));
            x += w;
        }
        return placed;
    }
}
