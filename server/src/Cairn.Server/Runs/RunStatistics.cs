using System.Globalization;
using Cairn.Server.Data;
using Cairn.Server.Protocol;
using Cairn.V1;
using Microsoft.EntityFrameworkCore;

namespace Cairn.Server.Runs;

/// <summary>
/// Counts over a user's own runs: win rates, cards, fights (API document, section 11). Which runs count is a search question like any other. Whole runs are
/// counted here, what is in them by the database. Solo and co-op stay apart, as they are different games.
/// </summary>
public sealed class RunStatistics(RunSearch search, RunReader reader, RunDetails details)
{
    /// <summary>In <c>GetInfo</c>'s features.</summary>
    public const string Feature = "statistics";
    private const int MostGroups = 1000;

    private sealed record Played(Guid Run, short Result, bool Coop, bool Known, DateTime Time, string? Character, int Ascension, string Mode, string Version, int Players, int? RunTime, int? Floor)
    {
        public bool Won => Result == (short)RunResult.Victory;
        public bool Lost => Result == (short)RunResult.Defeat;
    }

    public async Task<GetStatisticsResponse> CountAsync(Guid user, GetStatisticsRequest request, CancellationToken cancel)
    {
        var conditions = RunSearch.Conditions(request.Filter, request.Query, request.UtcOffsetMinutes);
        if (!Enum.IsDefined(request.By)) throw CairnError.BadRequest("by is newer than this server.");
        return await search.AskAsync(async db =>
        {
            var rows = RunSearch.Where(db, user, conditions).Where(r => r.Run.Result != null);
            // What the question itself is about is not left out behind its back.
            bool Asked(Condition.WhatOneofCase what) => request.EveryKind || conditions.Any(c => c.WhatCase == what);
            if (!Asked(Condition.WhatOneofCase.Branch)) rows = rows.Where(r => r.Run.BranchTime == null);
            bool modes = request.By == StatisticsBy.Mode || conditions.Any(c => c is { WhatCase: Condition.WhatOneofCase.Mode, Not: false });
            if (!modes && !Asked(Condition.WhatOneofCase.Custom)) rows = rows.Where(r => r.Run.Custom != true);
            if (!Asked(Condition.WhatOneofCase.NotMine)) rows = rows.Where(r => r.Details == null || !r.Details.NotMine);

            var runs = (await rows.Select(r => new { r.Run.RunId, r.Run.Result, r.Run.PlayerCount, r.Run.Characters, r.Run.ListTime, r.Details!.Character, r.Run.Ascension, GameMode = r.Run.Custom == true ? RunSearch.CustomMode : r.Run.GameMode, r.Run.GameVersion, r.Run.RunTimeSeconds, r.Run.Floor }).ToListAsync(cancel))
                .ConvertAll(r => new Played(r.RunId, r.Result!.Value, r.PlayerCount > 1, r.Character != null, r.ListTime, r.Character ?? (r.PlayerCount > 1 ? null : r.Characters?.FirstOrDefault()), r.Ascension ?? 0, r.GameMode ?? "", r.GameVersion ?? "",
                    r.PlayerCount ?? 1, r.RunTimeSeconds, r.Floor));
            var (read, all) = await details.ProgressAsync(db, user, cancel);
            var answer = new GetStatisticsResponse { Runs = runs.Count, KnownRuns = runs.Count(r => r.Known), RunsRead = read, RunsTotal = all };
            var groups = request.By switch
            {
                StatisticsBy.Unspecified or StatisticsBy.All => Whole(runs, _ => ""),
                StatisticsBy.Character => Whole(runs, r => r.Character),
                StatisticsBy.Ascension => Whole(runs, r => r.Ascension.ToString(CultureInfo.InvariantCulture)),
                StatisticsBy.Mode => Whole(runs, r => r.Mode),
                StatisticsBy.GameVersion => Whole(runs, r => r.Version),
                StatisticsBy.Month => Whole(runs, r => r.Time.AddMinutes(request.UtcOffsetMinutes).ToString("yyyy-MM", CultureInfo.InvariantCulture)),
                StatisticsBy.Players => Whole(runs, r => r.Players.ToString(CultureInfo.InvariantCulture)),
                StatisticsBy.Card => await ItemsAsync(db, user, ItemKind.Card, runs, cancel),
                StatisticsBy.Relic => await ItemsAsync(db, user, ItemKind.Relic, runs, cancel),
                StatisticsBy.Potion => await ItemsAsync(db, user, ItemKind.Potion, runs, cancel),
                StatisticsBy.Fight => await FightsAsync(db, user, runs, cancel),
                StatisticsBy.EventChoice => await ChoicesAsync(db, user, ItemKind.Choice, runs, cancel),
                StatisticsBy.RestSite => await ChoicesAsync(db, user, ItemKind.RestSite, runs, cancel),
                StatisticsBy.Teammate => await TeammatesAsync(db, user, rows, cancel),
                _ => throw CairnError.BadRequest("by is newer than this server."),
            };
            answer.Groups.AddRange(groups.OrderByDescending(g => g.Runs.Wins + g.Runs.Losses + g.Runs.Abandoned).ThenByDescending(g => g.Offered).ThenBy(g => g.Name, StringComparer.Ordinal).ThenBy(g => g.Coop).Take(MostGroups));
            return answer;
        }, cancel);
    }

    // ---- Whole runs ----

    /// <param name="name">Null: the run is in no group, as nobody knows in which.</param>
    private static IEnumerable<StatisticsGroup> Whole(IEnumerable<Played> runs, Func<Played, string?> name) => runs.Select(r => (Name: name(r), Run: r)).Where(r => r.Name != null).GroupBy(r => (r.Name, r.Run.Coop), r => r.Run).Select(g =>
    {
        var finished = g.Where(r => r.Won || r.Lost).OrderBy(r => r.Time).ThenBy(r => r.Run).ToList();
        var group = new StatisticsGroup { Name = g.Key.Name, Coop = g.Key.Coop, Runs = Of(g.Count(r => r.Won), g.Count(r => r.Lost), g.Count(r => r.Result == (short)RunResult.Abandoned)) };
        if (finished.Average(r => r.RunTime) is double time) group.RunTimeSeconds = time;
        if (finished.Average(r => r.Floor) is double floor) group.Floor = floor;
        int best = 0, now = 0;
        foreach (var run in finished) best = Math.Max(best, now = run.Won ? now + 1 : 0);
        (group.BestStreak, group.CurrentStreak) = (best, now);
        return group;
    });

    /// <summary>With the range of the true win rate (Wilson's, 95 %), as three wins of three don't make it 100 %.</summary>
    internal static Outcomes Of(int wins, int losses, int abandoned)
    {
        var outcomes = new Outcomes { Wins = wins, Losses = losses, Abandoned = abandoned };
        double n = wins + losses;
        if (n == 0) return outcomes;
        const double z = 1.959964;
        double rate = wins / n, middle = (rate + z * z / (2 * n)) / (1 + z * z / n), half = z / (1 + z * z / n) * Math.Sqrt(rate * (1 - rate) / n + z * z / (4 * n * n));
        (outcomes.WinRate, outcomes.WinRateLow, outcomes.WinRateHigh) = (rate, wins == 0 ? 0 : Math.Max(0, middle - half), losses == 0 ? 1 : Math.Min(1, middle + half));
        return outcomes;
    }

    private async Task<IEnumerable<StatisticsGroup>> TeammatesAsync(CairnDb db, Guid user, IQueryable<RunSearch.Row> rows, CancellationToken cancel)
    {
        var runs = await rows.Where(r => r.Run.PlayerCount > 1).Select(r => r.Run).ToListAsync(cancel);
        var seats = await reader.OtherSeatsAsync(db, user, runs, cancel);
        // A user counts once in a run, whatever they uploaded of it.
        return runs.SelectMany(r => seats[r.RunId].DistinctBy(s => s.User.UserId).Select(s => (s.User, r.Result))).GroupBy(s => s.User.UserId).Select(g => new StatisticsGroup
        {
            Teammate = g.First().User, Coop = true, Runs = Of(g.Count(r => r.Result == (short)RunResult.Victory), g.Count(r => r.Result == (short)RunResult.Defeat), g.Count(r => r.Result == (short)RunResult.Abandoned)),
        });
    }

    // ---- What is in them ----

    /// <summary>The runs that count, as lists for the database: it has the question already answered then.</summary>
    private static (Guid[] Runs, short[] Results, bool[] Coop) Known(List<Played> runs)
    {
        var known = runs.Where(r => r.Known).ToList();
        return ([.. known.Select(r => r.Run)], [.. known.Select(r => r.Result)], [.. known.Select(r => r.Coop)]);
    }

    private sealed class ItemCount
    {
        public required string What { get; init; }
        public bool Coop { get; init; }
        public int Offered { get; init; }
        public int Picked { get; init; }
        public int Used { get; init; }
        public int Thrown { get; init; }
        public int PickedWon { get; init; }
        public int PickedLost { get; init; }
        public int PickedAbandoned { get; init; }
        public int SkippedWon { get; init; }
        public int SkippedLost { get; init; }
        public int SkippedAbandoned { get; init; }
        public int EndWon { get; init; }
        public int EndLost { get; init; }
        public int EndAbandoned { get; init; }
    }

    private static async Task<IEnumerable<StatisticsGroup>> ItemsAsync(CairnDb db, Guid user, ItemKind kind, List<Played> played, CancellationToken cancel)
    {
        var (runs, results, coop) = Known(played);
        // How: 1 at the end, 2 picked, 3 skipped, 4 bought, 9 used, 10 thrown away. Result: 1 won, 2 lost, 3 abandoned.
        var counts = await db.Database.SqlQuery<ItemCount>($"""
            with r as (select * from unnest({runs}, {results}, {coop}) as r (run_id, result, coop)),
            i as (
                select run_id, what, count(*) filter (where how in (2, 3, 4)) as offered, count(*) filter (where how in (2, 4)) as picked, count(*) filter (where how = 1) as at_end,
                    count(*) filter (where how = 9) as used, count(*) filter (where how = 10) as thrown
                from run_items where user_id = {user} and kind = {(short)kind} and how in (1, 2, 3, 4, 9, 10) group by run_id, what)
            select what, coop, sum(offered)::int as offered, sum(picked)::int as picked, sum(used)::int as used, sum(thrown)::int as thrown,
                (count(*) filter (where picked > 0 and result = 1))::int as picked_won, (count(*) filter (where picked > 0 and result = 2))::int as picked_lost, (count(*) filter (where picked > 0 and result = 3))::int as picked_abandoned,
                (count(*) filter (where picked = 0 and offered > 0 and result = 1))::int as skipped_won, (count(*) filter (where picked = 0 and offered > 0 and result = 2))::int as skipped_lost, (count(*) filter (where picked = 0 and offered > 0 and result = 3))::int as skipped_abandoned,
                (count(*) filter (where at_end > 0 and result = 1))::int as end_won, (count(*) filter (where at_end > 0 and result = 2))::int as end_lost, (count(*) filter (where at_end > 0 and result = 3))::int as end_abandoned
            from i join r using (run_id) group by what, coop order by count(*) filter (where picked > 0) desc, sum(offered) desc, what, coop limit {MostGroups}
            """).ToListAsync(cancel);
        return counts.Select(c =>
        {
            var group = new StatisticsGroup
            {
                Name = c.What, Coop = c.Coop, Offered = c.Offered, Picked = c.Picked, Runs = Of(c.PickedWon, c.PickedLost, c.PickedAbandoned), Skipped = Of(c.SkippedWon, c.SkippedLost, c.SkippedAbandoned), AtEnd = Of(c.EndWon, c.EndLost, c.EndAbandoned),
            };
            if (kind == ItemKind.Potion) (group.Used, group.ThrownAway) = (c.Used, c.Thrown);
            return group;
        });
    }

    private sealed class ChoiceCount
    {
        public required string What { get; init; }
        public bool Coop { get; init; }
        public int Times { get; init; }
        public int Won { get; init; }
        public int Lost { get; init; }
        public int Abandoned { get; init; }
    }

    private static async Task<IEnumerable<StatisticsGroup>> ChoicesAsync(CairnDb db, Guid user, ItemKind kind, List<Played> played, CancellationToken cancel)
    {
        var (runs, results, coop) = Known(played);
        var counts = await db.Database.SqlQuery<ChoiceCount>($"""
            with r as (select * from unnest({runs}, {results}, {coop}) as r (run_id, result, coop)),
            i as (select run_id, what, count(*) as times from run_items where user_id = {user} and kind = {(short)kind} and how = 2 group by run_id, what)
            select what, coop, sum(times)::int as times, (count(*) filter (where result = 1))::int as won, (count(*) filter (where result = 2))::int as lost, (count(*) filter (where result = 3))::int as abandoned
            from i join r using (run_id) group by what, coop order by count(*) desc, what, coop limit {MostGroups}
            """).ToListAsync(cancel);
        return counts.Select(c => new StatisticsGroup { Name = c.What, Coop = c.Coop, Times = c.Times, Runs = Of(c.Won, c.Lost, c.Abandoned) });
    }

    private sealed class FightCount
    {
        public required string What { get; init; }
        public bool Coop { get; init; }
        public int Times { get; init; }
        public double? Damage { get; init; }
        public double Turns { get; init; }
        public int Ended { get; init; }
        public int Won { get; init; }
        public int Lost { get; init; }
        public int Abandoned { get; init; }
    }

    private static async Task<IEnumerable<StatisticsGroup>> FightsAsync(CairnDb db, Guid user, List<Played> played, CancellationToken cancel)
    {
        var (runs, results, coop) = Known(played);
        var counts = await db.Database.SqlQuery<FightCount>($"""
            with r as (select * from unnest({runs}, {results}, {coop}) as r (run_id, result, coop)),
            f as (
                select run_id, what, count(*) as times, sum(turns) as turns, sum(damage_taken) as damage, count(damage_taken) as measured
                from run_rooms where user_id = {user} and what like 'ENCOUNTER.%' group by run_id, what)
            select what, coop, sum(times)::int as times, (sum(damage) / nullif(sum(measured), 0))::float8 as damage, (sum(turns) / sum(times))::float8 as turns, (count(*) filter (where d.ended_by = what))::int as ended,
                (count(*) filter (where result = 1))::int as won, (count(*) filter (where result = 2))::int as lost, (count(*) filter (where result = 3))::int as abandoned
            from f join r using (run_id) join run_details d using (run_id) group by what, coop order by count(*) desc, what, coop limit {MostGroups}
            """).ToListAsync(cancel);
        return counts.Select(c =>
        {
            var group = new StatisticsGroup { Name = c.What, Coop = c.Coop, Times = c.Times, Turns = c.Turns, RunsEnded = c.Ended, Runs = Of(c.Won, c.Lost, c.Abandoned) };
            if (c.Damage is double damage) group.DamageTaken = damage;
            return group;
        });
    }
}
