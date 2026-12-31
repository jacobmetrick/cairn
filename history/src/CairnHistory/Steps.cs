namespace CairnHistory;

internal enum Way { Left, Up, Right, Down }

/// <summary>Where something is on the screen.</summary>
internal readonly record struct Place(float Left, float Top, float Right, float Bottom);

/// <summary>Where a step with the arrow keys or a controller leads among things that lie together. Game-free.</summary>
internal static class Steps
{
    /// <summary>So much they may lie over each other, and so much may the tops of one line differ.</summary>
    private const float Slack = 2, Line = 12;

    /// <summary>Beside: the next one in the same line. Above and below: the nearest one in the next line.</summary>
    /// <returns>Its number. Null: there is none on that side.</returns>
    public static int? Next(Place from, IReadOnlyList<Place> others, Way way)
    {
        float Gap(Place p) => way switch { Way.Left => from.Left - p.Right, Way.Right => p.Left - from.Right, Way.Up => from.Top - p.Bottom, _ => p.Top - from.Bottom };
        bool beside = way is Way.Left or Way.Right;
        var fit = Enumerable.Range(0, others.Count).Where(i => Gap(others[i]) >= -Slack && (!beside || others[i].Top < from.Bottom - Slack && others[i].Bottom > from.Top + Slack)).ToList();
        if (fit.Count == 0) return null;
        if (beside) return fit.MinBy(i => Gap(others[i]));
        float nearest = fit.Min(i => Gap(others[i]));
        // From something wide, such as a section's title, to the first one and not to the one below its middle.
        float Off(Place p) => from.Right - from.Left > 2 * (p.Right - p.Left) ? Math.Abs(p.Left - from.Left) : Math.Abs(p.Left + p.Right - from.Left - from.Right) / 2;
        return fit.Where(i => Gap(others[i]) <= nearest + Line).MinBy(i => Off(others[i]));
    }
}

/// <summary>A direction is held: how many lines that is, faster and faster. Game-free.</summary>
/// <param name="share">Of the full speed, for lines that are higher than a row of the list.</param>
internal sealed class Holding(float share)
{
    /// <summary>In seconds, and lines in a second.</summary>
    private const float Before = 0.35f, First = 8, Faster = 20, Most = 90;
    private float _held;
    private int _done;

    /// <returns>How many lines are due since the last time.</returns>
    public int After(float seconds)
    {
        _held += seconds;
        float t = _held - Before, rising = (Most - First) / Faster;
        if (t <= 0) return 0;
        float lines = t < rising ? First * t + Faster * t * t / 2 : First * rising + Faster * rising * rising / 2 + Most * (t - rising);
        int due = 1 + (int)(lines * share), now = due - _done;
        _done = due;
        return now;
    }
}
