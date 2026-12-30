using System.Buffers.Text;
using System.Data;
using System.Globalization;
using System.Linq.Expressions;
using System.Security.Cryptography;
using System.Text;
using Cairn.Server.Data;
using Cairn.Server.Protocol;
using Cairn.V1;
using Google.Protobuf;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Cairn.Server.Runs;

/// <summary>
/// Finds a user's runs by a filter (API document, section 10). A question is data, never a piece of SQL: each condition becomes an expression that EF Core
/// translates with its values as parameters. It is limited in size and time, as a caller may ask for anything.
/// </summary>
public sealed class RunSearch(IDbContextFactory<CairnDb> databases, RunReader reader, RunDetails details, CairnOptions options)
{
    /// <summary>In <c>GetInfo</c>'s features.</summary>
    public const string Feature = "search";

    private const int MostConditions = 50, MostNames = 50, LongestName = 200;

    /// <summary>A run beside its details, as far as there are any.</summary>
    internal sealed class Row
    {
        public required RunRow Run { get; init; }
        public RunDetailRow? Details { get; init; }
    }

    public async Task<SearchRunsResponse> SearchAsync(Guid user, SearchRunsRequest request, CancellationToken cancel)
    {
        var conditions = Conditions(request.Filter, request.Query, request.UtcOffsetMinutes);
        byte[] question = Question(conditions, request);
        return await AskAsync(async db =>
        {
            int size = reader.Page(request.PageSize);
            var page = await PageAsync(Where(db, user, conditions), request, question, size + 1, cancel);
            string next = page.Count > size ? PageToken(request, page[size - 1], question) : "";
            if (page.Count > size) page.RemoveAt(size);

            var shown = await reader.ShowAsync(db, user, page.ConvertAll(r => r.Run), cancel);
            var floors = await FloorsAsync(db, user, conditions, page, cancel);
            var (read, all) = await details.ProgressAsync(db, user, cancel);
            var answer = new SearchRunsResponse { NextPageToken = next, RunsRead = read, RunsTotal = all };
            foreach (var row in page) answer.Runs.Add(new FoundRun { Run = shown[row.Run.RunId], Details = Details(row.Details), Floors = { floors[row.Run.RunId] } });
            return answer;
        }, cancel);
    }

    /// <summary>Asks the database with one view of it for all questions, and gives up on one that takes too long.</summary>
    internal async Task<T> AskAsync<T>(Func<CairnDb, Task<T>> ask, CancellationToken cancel)
    {
        await using var db = await databases.CreateDbContextAsync(cancel);
        try
        {
            await using var view = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancel);
            // For this transaction only. More memory than usual keeps large counts off the disk.
            await db.Database.ExecuteSqlAsync($"select set_config('statement_timeout', {$"{options.Limits.MostSearchSeconds}s"}, true), set_config('work_mem', '64MB', true)", cancel);
            return await ask(db);
        }
        catch (Exception e) when (!cancel.IsCancellationRequested && (e as PostgresException ?? e.InnerException as PostgresException)?.SqlState == PostgresErrorCodes.QueryCanceled) { throw CairnError.TooSlow(); }
    }

    private static V1.RunDetails? Details(RunDetailRow? row)
    {
        if (row == null) return null;
        var details = new V1.RunDetails { Character = row.Character ?? "", EndedBy = row.EndedBy ?? "" };
        if (row.Cards is int cards) details.Cards = cards;
        if (row.Relics is int relics) details.Relics = relics;
        if (row.Badges is int badges) details.Badges = badges;
        return details;
    }

    // ---- The question ----

    /// <summary>All that a filter and a text ask for together, checked.</summary>
    internal static List<Condition> Conditions(RunFilter? filter, string query, int offsetMinutes)
    {
        if (Math.Abs(offsetMinutes) > 24 * 60) throw CairnError.BadRequest("utc_offset_minutes is no time zone.");
        List<Condition> all = [.. filter?.Conditions ?? [], .. SearchText.Read(query, TimeSpan.FromMinutes(offsetMinutes))];
        if (all.Count > MostConditions) throw CairnError.BadRequest($"At most {MostConditions} conditions in one search.");
        return all;
    }

    /// <summary>To search and statistics, a custom game is a mode of its own, whichever mode it is based on: it says nothing about ordinary runs.</summary>
    internal const string CustomMode = "custom";

    internal static IQueryable<Row> Where(CairnDb db, Guid user, IEnumerable<Condition> conditions)
    {
        var rows = from r in db.Runs
                   where r.UserId == user && r.TrashedAt == null
                   join d in db.RunDetails on r.RunId equals d.RunId into all
                   from d in all.DefaultIfEmpty()
                   select new Row { Run = r, Details = d };
        foreach (var condition in conditions)
        {
            // What isn't known fits neither a condition nor its opposite.
            if (Needs(db, user, condition) is { } needed) rows = rows.Where(needed);
            var fits = Fits(db, user, condition);
            rows = rows.Where(condition.Not ? Expression.Lambda<Func<Row, bool>>(Expression.Not(fits.Body), fits.Parameters) : fits);
        }
        return rows;
    }

    private static Expression<Func<Row, bool>>? Needs(CairnDb db, Guid user, Condition condition) => condition.WhatCase switch
    {
        Condition.WhatOneofCase.Character or Condition.WhatOneofCase.Item => r => r.Details!.Character != null,
        Condition.WhatOneofCase.EndedBy or Condition.WhatOneofCase.Met => r => db.RunRooms.Any(m => m.UserId == user && m.RunId == r.Run.RunId),
        Condition.WhatOneofCase.NotMine => r => r.Details != null,
        Condition.WhatOneofCase.Result => r => r.Run.Result != null,
        Condition.WhatOneofCase.AnyCharacter or Condition.WhatOneofCase.Mode or Condition.WhatOneofCase.Custom or Condition.WhatOneofCase.Players or Condition.WhatOneofCase.Ascension
            or Condition.WhatOneofCase.GameVersion or Condition.WhatOneofCase.Seed or Condition.WhatOneofCase.Modifier => r => r.Run.Seed != null,
        Condition.WhatOneofCase.RunTimeSeconds => r => r.Run.RunTimeSeconds != null,
        Condition.WhatOneofCase.Floor => r => r.Run.Floor != null,
        Condition.WhatOneofCase.Score => r => r.Run.Score != null,
        _ => null,
    };

    private static Expression<Func<Row, bool>> Fits(CairnDb db, Guid user, Condition condition)
    {
        switch (condition.WhatCase)
        {
            case Condition.WhatOneofCase.Result:
                short[] results = Some(condition.Result.Any).Select(r => (short)r).ToArray();
                return r => results.Contains(r.Run.Result!.Value);
            case Condition.WhatOneofCase.Character: return Is(r => r.Details!.Character!, condition.Character, "CHARACTER.");
            case Condition.WhatOneofCase.AnyCharacter: return AnyIs(r => r.Run.Characters!, condition.AnyCharacter, "CHARACTER.");
            case Condition.WhatOneofCase.Mode: return Is(r => r.Run.Custom == true ? CustomMode : r.Run.GameMode!, condition.Mode, lower: true);
            case Condition.WhatOneofCase.Custom: bool custom = condition.Custom; return r => r.Run.Custom == custom;
            case Condition.WhatOneofCase.Players: return Between(r => r.Run.PlayerCount, condition.Players);
            case Condition.WhatOneofCase.Ascension: return Between(r => r.Run.Ascension, condition.Ascension);
            case Condition.WhatOneofCase.Date:
                var (from, before) = (Moment(condition.Date.From, DateTime.MinValue), Moment(condition.Date.Before, DateTime.MaxValue));
                return r => r.Run.ListTime >= from && r.Run.ListTime < before;
            case Condition.WhatOneofCase.GameVersion:
                // "0.115.0" is as good as "v0.115.0".
                return Is(r => r.Run.GameVersion!, new Names { Any = { Some(condition.GameVersion.Any).Select(v => v.Length > 0 && char.IsAsciiDigit(v[0]) ? "v" + v : v) } }, lower: true);
            case Condition.WhatOneofCase.Seed: return Is(r => r.Run.Seed!, condition.Seed);
            case Condition.WhatOneofCase.Modifier: return AnyIs(r => r.Run.Modifiers!, condition.Modifier, "MODIFIER.");
            case Condition.WhatOneofCase.RunTimeSeconds: return Between(r => r.Run.RunTimeSeconds, condition.RunTimeSeconds);
            case Condition.WhatOneofCase.Floor: return Between(r => r.Run.Floor, condition.Floor);
            case Condition.WhatOneofCase.Score: return Between(r => r.Run.Score, condition.Score);
            case Condition.WhatOneofCase.Item:
                var items = Items(db, user, condition.Item);
                return r => items.Any(i => i.RunId == r.Run.RunId);
            case Condition.WhatOneofCase.EndedBy: return Is(r => r.Details!.EndedBy!, condition.EndedBy, "ENCOUNTER.", "EVENT.");
            case Condition.WhatOneofCase.Met:
                var rooms = Rooms(db, user, condition.Met);
                return r => rooms.Any(m => m.RunId == r.Run.RunId);
            case Condition.WhatOneofCase.HasTape: bool tape = condition.HasTape; return r => db.Tapes.Any(t => t.UserId == user && t.RunId == r.Run.RunId) == tape;
            case Condition.WhatOneofCase.Branch: bool branch = condition.Branch; return r => (r.Run.BranchTime != null) == branch;
            case Condition.WhatOneofCase.NotMine: bool notMine = condition.NotMine; return r => r.Details!.NotMine == notMine;
            case Condition.WhatOneofCase.Computer:
                var computers = db.Computers.Where(c => c.UserId == user);
                string[] names = Some(condition.Computer.Any).Select(n => Pattern(n)).ToArray(), ids = [.. condition.Computer.Any];
                return r => db.Tapes.Any(t => t.UserId == user && t.RunId == r.Run.RunId && computers.Any(c => c.ComputerId == t.ComputerId && (ids.Contains(c.ComputerId) || names.Any(n => EF.Functions.ILike(c.Name, n, "\\")))));
            case Condition.WhatOneofCase.Starred: bool starred = condition.Starred; return r => r.Run.Starred == starred;
            case Condition.WhatOneofCase.Note:
                string part = "%" + Escape(Short(condition.Note)) + "%";
                return r => EF.Functions.ILike(r.Run.Note, part, "\\");
            default: throw CairnError.BadRequest("A condition is empty, or newer than this server.");
        }
    }

    private static readonly Dictionary<V1.ItemHow, short[]> Hows = new()
    {
        [V1.ItemHow.AtEnd] = [(short)ItemHow.AtEnd],
        [V1.ItemHow.Picked] = [(short)ItemHow.Picked, (short)ItemHow.Bought],
        [V1.ItemHow.Skipped] = [(short)ItemHow.Skipped],
        [V1.ItemHow.Bought] = [(short)ItemHow.Bought],
        [V1.ItemHow.Removed] = [(short)ItemHow.Removed, (short)ItemHow.Transformed],
        [V1.ItemHow.Upgraded] = [(short)ItemHow.Upgraded],
        [V1.ItemHow.Used] = [(short)ItemHow.Used],
        [V1.ItemHow.Ever] = [(short)ItemHow.AtEnd, (short)ItemHow.Picked, (short)ItemHow.Bought, (short)ItemHow.Gained],
    };

    private static IQueryable<RunItemRow> Items(CairnDb db, Guid user, ItemMatch match)
    {
        var how = match.How != V1.ItemHow.Unspecified ? match.How : match.Kind == V1.ItemKind.RestSite ? V1.ItemHow.Picked : V1.ItemHow.AtEnd;
        if (!Hows.TryGetValue(how, out short[]? hows)) throw CairnError.BadRequest("item.how is newer than this server.");
        (ItemKind kind, string[] prefixes) = match.Kind switch
        {
            V1.ItemKind.Unspecified => (default(ItemKind), new[] { "CARD.", "RELIC.", "POTION.", "" }),
            V1.ItemKind.Card => (ItemKind.Card, ["CARD."]),
            V1.ItemKind.Relic => (ItemKind.Relic, ["RELIC."]),
            V1.ItemKind.Potion => (ItemKind.Potion, ["POTION."]),
            V1.ItemKind.Badge => (ItemKind.Badge, [""]),
            V1.ItemKind.RestSite => (ItemKind.RestSite, [""]),
            _ => throw CairnError.BadRequest("item.kind is newer than this server."),
        };
        var items = db.RunItems.Where(i => i.UserId == user && hows.Contains(i.How));
        short number = (short)kind;
        if (number != 0) items = items.Where(i => i.Kind == number);
        if (match.Upgrades is int upgrades and > 0) items = items.Where(i => i.Upgrade >= upgrades);
        return items.Where(OneOf<RunItemRow>(i => i.What, new Names { Any = { match.Any } }, false, prefixes));
    }

    private static IQueryable<RunRoomRow> Rooms(CairnDb db, Guid user, Names names) => db.RunRooms.Where(m => m.UserId == user).Where(OneOf<RunRoomRow>(m => m.What, names, false, "ENCOUNTER.", "EVENT."));

    // ---- Names ----

    private static IReadOnlyList<T> Some<T>(IReadOnlyList<T> values) =>
        values.Count == 0 ? throw CairnError.BadRequest("A condition names nothing to look for.") : values.Count > MostNames ? throw CairnError.BadRequest($"At most {MostNames} names in one condition.") : values;

    private static string Short(string text) => text.Length > LongestName ? throw CairnError.BadRequest($"A name to look for may have {LongestName} characters.") : text;

    private static string Escape(string text) => text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    /// <summary>A star at the end stands for anything. All other signs stand for themselves.</summary>
    private static string Pattern(string name) => Short(name) is [.. var begin, '*'] ? Escape(begin) + "%" : Escape(name);

    private static Expression<Func<Row, bool>> Is(Expression<Func<Row, string>> of, Names names, params string[] prefixes) => OneOf(of, names, false, prefixes);
    private static Expression<Func<Row, bool>> Is(Expression<Func<Row, string>> of, Names names, bool lower) => OneOf(of, names, lower);

    /// <summary>
    /// Whether a text is one of the names. A name without a dot gets each of <paramref name="prefixes"/>, as the game writes <c>RELIC.BURNING_BLOOD</c>; one with a
    /// dot is taken as it is. Spaces are as good as the game's underscores.
    /// </summary>
    private static Expression<Func<T, bool>> OneOf<T>(Expression<Func<T, string>> of, Names names, bool lower, params string[] prefixes)
    {
        var (exact, begins) = Spell(names, lower, prefixes);
        Expression body = Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [typeof(string)], Value(exact), of.Body);
        foreach (string begin in begins)
            body = Expression.OrElse(body, Expression.Call(typeof(DbFunctionsExtensions), nameof(DbFunctionsExtensions.Like), null, Expression.Constant(EF.Functions), of.Body, Value(begin), Expression.Constant("\\")));
        return Expression.Lambda<Func<T, bool>>(body, of.Parameters);
    }

    /// <summary>The same for a list of texts, of which one is enough.</summary>
    private static Expression<Func<Row, bool>> AnyIs(Expression<Func<Row, string[]>> of, Names names, string prefix)
    {
        var one = OneOf<string>(t => t, names, false, prefix);
        return Expression.Lambda<Func<Row, bool>>(Expression.Call(typeof(Enumerable), nameof(Enumerable.Any), [typeof(string)], of.Body, one), of.Parameters);
    }

    private static (string[] Exact, string[] Begins) Spell(Names names, bool lower, string[] prefixes)
    {
        var (exact, begins) = (new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
        foreach (string typed in Some(names.Any))
        {
            string name = Short(typed).Trim();
            if (name.Length == 0) throw CairnError.BadRequest("A condition names nothing to look for.");
            string spelled = lower ? name.ToLowerInvariant() : name.ToUpperInvariant();
            if (prefixes.Length > 0) spelled = spelled.Replace(' ', '_');
            // As it was typed too: a mod may write its names in small letters.
            foreach (string way in new[] { spelled, name })
                foreach (string prefix in prefixes.Length == 0 || way.Contains('.') ? [""] : prefixes)
                    if (way.EndsWith('*')) begins.Add(Pattern(prefix + way));
                    else exact.Add(prefix + way);
        }
        return ([.. exact], [.. begins]);
    }

    /// <summary>A value as EF Core wants it to make a parameter of it instead of text in the SQL.</summary>
    private static Expression Value<T>(T value) => Expression.Field(Expression.Constant(new Holder<T> { Held = value }), nameof(Holder<T>.Held));
    private sealed class Holder<T> { public required T Held; }

    private static Expression<Func<Row, bool>> Between<T>(Expression<Func<Row, T?>> of, NumberRange range) where T : struct
    {
        if (!range.HasFrom && !range.HasTo) throw CairnError.BadRequest("A range needs at least one end.");
        var value = Expression.Convert(of.Body, typeof(long?));
        Expression from = Expression.GreaterThanOrEqual(value, Value<long?>(range.HasFrom ? range.From : long.MinValue)), to = Expression.LessThanOrEqual(value, Value<long?>(range.HasTo ? range.To : long.MaxValue));
        return Expression.Lambda<Func<Row, bool>>(range.HasFrom && range.HasTo ? Expression.AndAlso(from, to) : range.HasFrom ? from : to, of.Parameters);
    }

    private static DateTime Moment(Google.Protobuf.WellKnownTypes.Timestamp? time, DateTime none)
    {
        // Postgres knows fewer times than .NET. No run is of before or after these.
        if (time == null) return DateTime.SpecifyKind(none == DateTime.MinValue ? new DateTime(1970, 1, 1) : new DateTime(3000, 1, 1), DateTimeKind.Utc);
        try { return time.ToDateTime(); }
        catch (InvalidOperationException) { throw CairnError.BadRequest("That is no time."); }
    }

    // ---- Sorting, in pages ----

    private static Expression<Func<Row, long?>>? Number(RunSort sort) => sort switch
    {
        RunSort.Unspecified or RunSort.Date => null,
        RunSort.RunTime => r => r.Run.RunTimeSeconds,
        RunSort.Floor => r => r.Run.Floor,
        RunSort.Score => r => r.Run.Score,
        RunSort.Cards => r => r.Details!.Cards,
        RunSort.Relics => r => r.Details!.Relics,
        RunSort.Badges => r => r.Details!.Badges,
        _ => throw CairnError.BadRequest("sort is newer than this server."),
    };

    /// <summary>Runs without a value come last, and equal ones go by their ID, so that no page repeats or skips one.</summary>
    private static async Task<List<Row>> PageAsync(IQueryable<Row> rows, SearchRunsRequest request, byte[] question, int size, CancellationToken cancel)
    {
        var after = ReadToken(request.PageToken, question);
        bool up = request.Ascending;
        if (Number(request.Sort) is not { } number)
        {
            if (after is var (ticks, id))
            {
                var time = new DateTime(Math.Clamp(ticks ?? 0, 0, DateTime.MaxValue.Ticks), DateTimeKind.Utc);
                rows = up ? rows.Where(r => r.Run.ListTime > time || (r.Run.ListTime == time && r.Run.RunId > id)) : rows.Where(r => r.Run.ListTime < time || (r.Run.ListTime == time && r.Run.RunId < id));
            }
            return await (up ? rows.OrderBy(r => r.Run.ListTime).ThenBy(r => r.Run.RunId) : rows.OrderByDescending(r => r.Run.ListTime).ThenByDescending(r => r.Run.RunId)).Take(size).ToListAsync(cancel);
        }
        var row = number.Parameters[0];
        var none = Expression.Lambda<Func<Row, bool>>(Expression.Equal(number.Body, Expression.Constant(null, typeof(long?))), row);
        if (after is var (last, run))
        {
            Expression<Func<Row, bool>> beyond = up ? r => r.Run.RunId > run : r => r.Run.RunId < run;
            var further = new Swap(beyond.Parameters[0], row).Visit(beyond.Body);
            Expression rest = none.Body;
            if (last == null) rest = Expression.AndAlso(rest, further);
            else
            {
                var than = Value<long?>(last);
                rest = Expression.OrElse(rest, Expression.OrElse(up ? Expression.GreaterThan(number.Body, than) : Expression.LessThan(number.Body, than), Expression.AndAlso(Expression.Equal(number.Body, than), further)));
            }
            rows = rows.Where(Expression.Lambda<Func<Row, bool>>(rest, row));
        }
        var sorted = rows.OrderBy(none);
        return await (up ? sorted.ThenBy(number).ThenBy(r => r.Run.RunId) : sorted.ThenByDescending(number).ThenByDescending(r => r.Run.RunId)).Take(size).ToListAsync(cancel);
    }

    private sealed class Swap(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : node;
    }

    /// <summary>Stands for all that decides which runs come and in what order. A page token only fits the question it came from.</summary>
    private static byte[] Question(IEnumerable<Condition> conditions, SearchRunsRequest request) =>
        SHA256.HashData(new SearchRunsRequest { Filter = new RunFilter { Conditions = { conditions } }, Sort = request.Sort, Ascending = request.Ascending }.ToByteArray())[..8];

    private static string PageToken(SearchRunsRequest request, Row last, byte[] question)
    {
        long? value = Number(request.Sort) is { } number ? number.Compile()(new Row { Run = last.Run, Details = last.Details ?? new RunDetailRow() }) : last.Run.ListTime.Ticks;
        return Base64Url.EncodeToString(Encoding.UTF8.GetBytes($"{Convert.ToHexString(question)}|{value?.ToString(CultureInfo.InvariantCulture)}|{last.Run.RunId}"));
    }

    private static (long? Value, Guid Run)? ReadToken(string token, byte[] question)
    {
        if (token.Length == 0) return null;
        try
        {
            string[] parts = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(token)).Split('|');
            if (parts.Length == 3 && parts[0] == Convert.ToHexString(question) && Guid.TryParse(parts[2], out var run))
            {
                if (parts[1].Length == 0) return (null, run);
                if (long.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long value)) return (value, run);
            }
        }
        catch (FormatException) { }
        throw CairnError.BadRequest("This page token doesn't belong to this search.");
    }

    // ---- Where on the way ----

    /// <summary>The floors that fit what was asked for, and which tapes can be played from there.</summary>
    private static async Task<ILookup<Guid, FoundFloor>> FloorsAsync(CairnDb db, Guid user, IEnumerable<Condition> conditions, List<Row> page, CancellationToken cancel)
    {
        var ids = page.ConvertAll(r => r.Run.RunId);
        var found = new List<(Guid Run, int Floor, string What)>();
        foreach (var condition in conditions.Where(c => !c.Not))
        {
            if (condition.WhatCase == Condition.WhatOneofCase.Item)
                found.AddRange((await Items(db, user, condition.Item).Where(i => ids.Contains(i.RunId) && i.Floor != null).Select(i => new { i.RunId, i.Floor, i.What }).Distinct().ToListAsync(cancel)).Select(i => (i.RunId, i.Floor!.Value, i.What)));
            else if (condition.WhatCase == Condition.WhatOneofCase.Met)
                found.AddRange((await Rooms(db, user, condition.Met).Where(m => ids.Contains(m.RunId)).Select(m => new { m.RunId, m.Floor, m.What }).Distinct().ToListAsync(cancel)).Select(m => (m.RunId, m.Floor, m.What)));
            else if (condition.WhatCase == Condition.WhatOneofCase.EndedBy) // the last floor
                found.AddRange((await db.RunRooms.Where(m => m.UserId == user && ids.Contains(m.RunId)).GroupBy(m => m.RunId).Select(g => new { Run = g.Key, Floor = g.Max(m => m.Floor) }).ToListAsync(cancel))
                    .Select(m => (m.Run, m.Floor, page.Find(r => r.Run.RunId == m.Run)!.Details?.EndedBy ?? "")));
        }
        if (found.Count == 0) return found.ToLookup(f => f.Run, _ => new FoundFloor());
        var tapes = (await db.Tapes.Where(t => t.UserId == user && ids.Contains(t.RunId)).Select(t => new { t.RunId, t.TapeId, t.Floors, Size = db.Files.Where(f => f.Sha256 == t.Sha256).Select(f => f.SizeBytes).Single() }).ToListAsync(cancel)).ToLookup(t => t.RunId);
        return found.Distinct().GroupBy(f => (f.Run, f.Floor)).OrderBy(g => g.Key.Floor).ToLookup(g => g.Key.Run, g => new FoundFloor
        {
            Floor = g.Key.Floor, What = { g.Select(f => f.What).Order(StringComparer.Ordinal) },
            TapeIds = { tapes[g.Key.Run].Where(t => t.Floors.Contains(g.Key.Floor)).OrderByDescending(t => t.Size).ThenBy(t => t.TapeId).Select(t => t.TapeId.ToString()) },
        });
    }
}
