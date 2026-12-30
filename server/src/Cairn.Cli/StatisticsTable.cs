using System.Globalization;
using Cairn.V1;

namespace Cairn.Cli;

/// <summary>Statistics as tables for people, or as one for a spreadsheet.</summary>
internal static class StatisticsTable
{
    /// <summary>What can be asked for, and what a line of it is called.</summary>
    public static readonly Dictionary<string, (StatisticsBy By, string Title)> Kinds = new()
    {
        ["characters"] = (StatisticsBy.Character, "Character"), ["ascensions"] = (StatisticsBy.Ascension, "Ascension"), ["modes"] = (StatisticsBy.Mode, "Mode"), ["versions"] = (StatisticsBy.GameVersion, "Game version"),
        ["months"] = (StatisticsBy.Month, "Month"), ["players"] = (StatisticsBy.Players, "Players"), ["cards"] = (StatisticsBy.Card, "Card"), ["relics"] = (StatisticsBy.Relic, "Relic"), ["potions"] = (StatisticsBy.Potion, "Potion"),
        ["fights"] = (StatisticsBy.Fight, "Fight"), ["choices"] = (StatisticsBy.EventChoice, "Choice"), ["rest"] = (StatisticsBy.RestSite, "Rest site"), ["teammates"] = (StatisticsBy.Teammate, "Teammate"),
    };

    /// <summary>Numbers by which a list can be sorted, the largest first. A rate counts by its lower end: three wins of three are not above 60 of 80.</summary>
    public static readonly Dictionary<string, Func<StatisticsGroup, double?>> Sorts = new()
    {
        ["runs"] = g => Count(g.Runs), ["rate"] = g => g.Runs.HasWinRateLow ? g.Runs.WinRateLow : null, ["offered"] = g => g.HasOffered ? g.Offered : null, ["damage"] = g => g.HasDamageTaken ? g.DamageTaken : null,
        ["ended"] = g => g.HasRunsEnded ? g.RunsEnded : null,
    };

    public static int Count(Outcomes? o) => o == null ? 0 : o.Wins + o.Losses + o.Abandoned;

    /// <summary>How many runs a line is about: for a card, those it was taken in, skipped in, or there at the end, whichever is most.</summary>
    public static int Runs(StatisticsGroup g) => Math.Max(Count(g.Runs), Math.Max(Count(g.Skipped), Count(g.AtEnd)));

    public static IEnumerable<StatisticsGroup> Sorted(IEnumerable<StatisticsGroup> groups, string? sort, bool ascending)
    {
        if (sort == null) return ascending ? groups.Reverse() : groups;
        var by = Sorts[sort];
        var known = groups.OrderBy(g => by(g) == null);
        return ascending ? known.ThenBy(by) : known.ThenByDescending(by);
    }

    public static IEnumerable<string> Lines(string title, IReadOnlyList<StatisticsGroup> groups)
    {
        var first = groups[0];
        var columns = new List<(string Head, Func<StatisticsGroup, string> Cell)> { (title, Name) };
        if (first.HasOffered)
        {
            columns.Add(("Offered", g => Number(g.Offered)));
            columns.Add(("Taken", g => g.Offered == 0 ? "" : $"{Number(g.Picked)} ({Percent((double)g.Picked / g.Offered)})"));
            if (first.HasUsed) columns.Add(("Used", g => Number(g.Used)));
            columns.Add(("Won when taken", g => Rate(g.Runs)));
            columns.Add(("Won when skipped", g => Rate(g.Skipped)));
            if (!first.HasUsed) columns.Add(("Won with it at the end", g => Rate(g.AtEnd)));
        }
        else
        {
            if (first.HasTimes) columns.Add((first.HasTurns ? "Met" : "Chosen", g => Number(g.Times)));
            if (first.HasTurns)
            {
                columns.Add(("Damage", g => g.HasDamageTaken ? One(g.DamageTaken) : ""));
                columns.Add(("Turns", g => One(g.Turns)));
                columns.Add(("Ended runs", g => Number(g.RunsEnded)));
            }
            columns.Add(("Runs", g => Number(Count(g.Runs))));
            columns.Add(("Won", g => Rate(g.Runs)));
            if (groups.Any(g => g.Runs.Abandoned > 0)) columns.Add(("Abandoned", g => Number(g.Runs.Abandoned)));
            if (first.HasBestStreak)
            {
                columns.Add(("Best streak", g => Number(g.BestStreak)));
                columns.Add(("Now", g => Number(g.CurrentStreak)));
                columns.Add(("Floor", g => g.HasFloor ? One(g.Floor) : ""));
                columns.Add(("Minutes", g => g.HasRunTimeSeconds ? Number((int)Math.Round(g.RunTimeSeconds / 60)) : ""));
            }
        }
        var rows = groups.Select(g => columns.Select(c => c.Cell(g)).ToArray()).Prepend(columns.Select(c => c.Head).ToArray()).ToList();
        int[] widths = columns.Select((_, i) => rows.Max(r => r[i].Length)).ToArray();
        return rows.Select(r => ("  " + string.Join("  ", r.Select((cell, i) => i == 0 ? cell.PadRight(widths[i]) : cell.PadLeft(widths[i])))).TrimEnd());
    }

    public const string Head = "by,name,co_op,runs,wins,losses,abandoned,win_rate,win_rate_low,win_rate_high,offered,taken,skipped_wins,skipped_losses,skipped_win_rate,end_wins,end_losses,end_win_rate,used,thrown_away,times,damage_taken,turns,runs_ended,run_time_seconds,floor,best_streak,current_streak";

    public static string Csv(string by, StatisticsGroup g) => string.Join(',', new object?[]
    {
        by, g.Teammate?.DisplayName ?? g.Name, g.Coop ? "yes" : "no", Count(g.Runs), g.Runs.Wins, g.Runs.Losses, g.Runs.Abandoned, Rounded(g.Runs.HasWinRate, g.Runs.WinRate), Rounded(g.Runs.HasWinRate, g.Runs.WinRateLow), Rounded(g.Runs.HasWinRate, g.Runs.WinRateHigh),
        g.HasOffered ? g.Offered : null, g.HasPicked ? g.Picked : null, g.Skipped?.Wins, g.Skipped?.Losses, Rounded(g.Skipped?.HasWinRate == true, g.Skipped?.WinRate ?? 0), g.AtEnd?.Wins, g.AtEnd?.Losses, Rounded(g.AtEnd?.HasWinRate == true, g.AtEnd?.WinRate ?? 0),
        g.HasUsed ? g.Used : null, g.HasThrownAway ? g.ThrownAway : null, g.HasTimes ? g.Times : null, Rounded(g.HasDamageTaken, g.DamageTaken), Rounded(g.HasTurns, g.Turns), g.HasRunsEnded ? g.RunsEnded : null,
        Rounded(g.HasRunTimeSeconds, g.RunTimeSeconds), Rounded(g.HasFloor, g.Floor), g.HasBestStreak ? g.BestStreak : null, g.HasCurrentStreak ? g.CurrentStreak : null,
    }.Select(Commands.Cell));

    private static string? Rounded(bool there, double value) => there ? Math.Round(value, 4).ToString(CultureInfo.InvariantCulture) : null;

    private static string Name(StatisticsGroup g) => g.Teammate?.DisplayName ?? (g.Name.Length == 0 ? "All" : g.Name.Contains(".options.") || g.Name.EndsWith(".title", StringComparison.Ordinal) ? Choice(g.Name) : g.Name.Any(char.IsAsciiLetterLower) || g.Name.All(c => !char.IsAsciiLetter(c)) ? g.Name : Commands.Name(g.Name));

    /// <summary><c>SLIPPERY_BRIDGE.pages.INITIAL.options.HOLD_ON.title</c> as <c>Slippery Bridge: Hold On</c>.</summary>
    private static string Choice(string key)
    {
        string[] parts = key.Split('.');
        int option = Array.IndexOf(parts, "options") + 1;
        return option > 0 && option < parts.Length ? $"{Commands.Name(parts[0])}: {Commands.Name(parts[option])}" : Commands.Name(parts[0]);
    }

    private static string Number(int n) => n.ToString("N0", CultureInfo.InvariantCulture);
    private static string One(double n) => n.ToString("0.0", CultureInfo.InvariantCulture);
    private static string Percent(double rate) => $"{Math.Round(rate * 100):0}%";
    /// <summary>Such as <c>38% of 21 (21-59)</c>: the range in brackets is where the true rate lies. An empty cell would look like a mistake.</summary>
    private static string Rate(Outcomes? o) => o is not { HasWinRate: true } ? (Count(o) == 0 ? "no runs" : "all abandoned") : $"{Percent(o.WinRate)} of {Number(o.Wins + o.Losses)} ({Math.Round(o.WinRateLow * 100):0}-{Math.Round(o.WinRateHigh * 100):0})";
}
