using System.Globalization;
using System.Text;
using Cairn.Server.Protocol;
using Cairn.V1;
using Google.Protobuf.WellKnownTypes;
using How = Cairn.V1.ItemHow;
using Kind = Cairn.V1.ItemKind;

namespace Cairn.Server.Runs;

/// <summary>
/// What a person types to find runs, made into the conditions of a <see cref="RunFilter"/>: words such as <c>char:ironclad</c> that must all fit. A comma means
/// "or", a minus in front "not", quotes keep words together. Read here and not by the clients, so that all have the same, older mods included.
/// </summary>
internal static class SearchText
{
    public const int Longest = 1000;

    private const string Keys = "char, anychar, result, mode, custom, players, asc, date, version, seed, modifier, time, floor, score, card, relic, potion, badge, rest, had, picked, skipped, bought, removed, upgraded, used, endedby, met, tape, branch, mine, computer, star, note";

    /// <param name="offset">The time zone dates are meant in.</param>
    public static List<Condition> Read(string text, TimeSpan offset)
    {
        if (text.Length > Longest) throw CairnError.BadRequest($"A search text may have {Longest} characters.");
        return Words(text).ConvertAll(word => Read(word, offset));
    }

    private sealed record Word(bool Not, string Key, List<string> Values, string Whole)
    {
        public CairnError Wrong(string hint) => CairnError.BadRequest($"\"{Plain.Text(Whole, 60)}\" isn't understood. {hint}");
        public string Only => Values.Count == 1 ? Values[0] : throw Wrong("Only one value goes there.");
    }

    private static List<Word> Words(string text)
    {
        var words = new List<Word>();
        for (int i = 0; ;)
        {
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            if (i == text.Length) return words;
            int start = i;
            bool quoted = false;
            string? key = null;
            var values = new List<string>();
            var part = new StringBuilder();
            for (; i < text.Length && (quoted || !char.IsWhiteSpace(text[i])); i++)
            {
                char c = text[i];
                if (c == '"') quoted = !quoted;
                else if (!quoted && c == ':' && key == null) { key = part.ToString(); part.Clear(); }
                else if (!quoted && c == ',' && key != null) { values.Add(part.ToString().Trim()); part.Clear(); }
                else part.Append(c);
            }
            values.Add(part.ToString().Trim());
            values.RemoveAll(v => v.Length == 0);
            var word = new Word(key?.StartsWith('-') == true, (key ?? "").TrimStart('-').ToLowerInvariant(), values, text[start..i]);
            if (quoted) throw word.Wrong("The closing quotation mark is missing.");
            if (key == null) throw word.Wrong("Say what it is, such as card:bash or char:ironclad.");
            if (values.Count == 0) throw word.Wrong("After the colon, something is missing.");
            words.Add(word);
        }
    }

    private static Condition Read(Word word, TimeSpan offset)
    {
        var found = word.Key switch
        {
            "char" or "character" => new Condition { Character = Names(word) },
            "anychar" => new Condition { AnyCharacter = Names(word) },
            "result" => new Condition { Result = new RunResults { Any = { word.Values.Select(v => Result(word, v)) } } },
            "mode" => new Condition { Mode = Names(word) },
            "custom" => new Condition { Custom = Yes(word) },
            "players" => new Condition { Players = Numbers(word) },
            "asc" or "ascension" => new Condition { Ascension = Numbers(word) },
            "date" => new Condition { Date = Dates(word, offset) },
            "version" => new Condition { GameVersion = Names(word) },
            "seed" => new Condition { Seed = Names(word) },
            "modifier" => new Condition { Modifier = Names(word) },
            "time" => new Condition { RunTimeSeconds = Minutes(word) },
            "floor" => new Condition { Floor = Numbers(word) },
            "score" => new Condition { Score = Numbers(word) },
            "card" => Item(word, Kind.Card),
            "relic" => Item(word, Kind.Relic),
            "potion" => Item(word, Kind.Potion),
            "badge" => Item(word, Kind.Badge),
            "rest" => Item(word, Kind.RestSite),
            "had" => Item(word, how: How.Ever),
            "picked" => Item(word, how: How.Picked),
            "skipped" => Item(word, how: How.Skipped),
            "bought" => Item(word, how: How.Bought),
            "removed" => Item(word, how: How.Removed),
            "upgraded" => Item(word, how: How.Upgraded),
            "used" => Item(word, how: How.Used),
            "endedby" or "killedby" => new Condition { EndedBy = Names(word) },
            "met" => new Condition { Met = Names(word) },
            "tape" => new Condition { HasTape = Yes(word) },
            "branch" => new Condition { Branch = Yes(word) },
            "mine" => new Condition { NotMine = !Yes(word) },
            "computer" => new Condition { Computer = Names(word) },
            "star" or "starred" => new Condition { Starred = Yes(word) },
            "note" => new Condition { Note = word.Only },
            _ => throw word.Wrong($"What can stand before the colon: {Keys}."),
        };
        found.Not = word.Not;
        return found;
    }

    private static Names Names(Word word) => new() { Any = { word.Values } };

    private static bool Yes(Word word) => word.Only.ToLowerInvariant() switch { "yes" => true, "no" => false, _ => throw word.Wrong("It is yes or no.") };

    private static RunResult Result(Word word, string value) => value.ToLowerInvariant() switch
    {
        "win" or "won" or "victory" => RunResult.Victory,
        "loss" or "lost" or "defeat" => RunResult.Defeat,
        "abandoned" => RunResult.Abandoned,
        _ => throw word.Wrong("It is win, loss or abandoned."),
    };

    private static Condition Item(Word word, Kind kind = Kind.Unspecified, How how = How.Unspecified)
    {
        var match = new ItemMatch { Kind = kind, How = how };
        int? upgrades = null;
        foreach (string value in word.Values)
        {
            int plus = value.LastIndexOf('+'), least = 0;
            if (plus > 0 && (plus == value.Length - 1 || int.TryParse(value[(plus + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out least))) least = plus == value.Length - 1 ? 1 : least;
            else plus = value.Length;
            if (upgrades != null && upgrades != least) throw word.Wrong("With several cards, all need the same + behind them.");
            upgrades = least;
            match.Any.Add(value[..plus]);
        }
        match.Upgrades = upgrades ?? 0;
        return new Condition { Item = match };
    }

    /// <summary><c>15</c>, <c>15-20</c>, <c>15-</c> or <c>-20</c>.</summary>
    private static NumberRange Numbers(Word word)
    {
        string text = word.Only;
        int dash = text.IndexOf('-');
        var range = new NumberRange();
        string from = dash < 0 ? text : text[..dash], to = dash < 0 ? text : text[(dash + 1)..];
        if (from.Length + to.Length == 0) throw Wrong();
        if (from.Length > 0) range.From = Number(from);
        if (to.Length > 0) range.To = Number(to);
        return range;

        long Number(string part) => long.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out long n) && n < int.MaxValue ? n : throw Wrong();
        CairnError Wrong() => word.Wrong("It is a number such as 15, or a range such as 15-20 or 15-.");
    }

    private static NumberRange Minutes(Word word)
    {
        var range = Numbers(word);
        if (range.HasFrom) range.From *= 60;
        if (range.HasTo) range.To = range.To * 60 + 59;
        return range;
    }

    /// <summary><c>2026</c>, <c>2026-12</c>, <c>2026-12-24</c>, or two of them with <c>..</c> between, either of which may be missing.</summary>
    private static TimeRange Dates(Word word, TimeSpan offset)
    {
        string text = word.Only;
        int dots = text.IndexOf("..", StringComparison.Ordinal);
        string from = dots < 0 ? text : text[..dots], to = dots < 0 ? text : text[(dots + 2)..];
        if (from.Length + to.Length == 0) throw Wrong();
        var range = new TimeRange();
        if (from.Length > 0) range.From = Time(Day(from).First);
        if (to.Length > 0) range.Before = Time(Day(to).After);
        return range;

        Timestamp Time(DateTime local) => Timestamp.FromDateTime(DateTime.SpecifyKind(local - offset, DateTimeKind.Utc));
        CairnError Wrong() => word.Wrong("It is a date such as 2026, 2026-12 or 2026-12-24, or a range such as 2026-12-01..2026-12-24.");
        (DateTime First, DateTime After) Day(string part)
        {
            foreach (var (format, years, months, days) in new[] { ("yyyy", 1, 0, 0), ("yyyy-MM", 0, 1, 0), ("yyyy-MM-dd", 0, 0, 1) })
                if (DateTime.TryParseExact(part, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day.Year is >= 2000 and <= 2200) return (day, day.AddYears(years).AddMonths(months).AddDays(days));
            throw Wrong();
        }
    }
}
