#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Cairn.Runs;

/// <summary>Why a search text isn't understood.</summary>
public enum WordsFault { TooLong, NoClosingQuote, NoKey, NoValue, UnknownKey, OneValue, YesOrNo, Result, SamePlus, Number, Date, NoScore }

/// <param name="word">What was typed, made harmless and short.</param>
public sealed class WordsException(WordsFault fault, string word) : Exception(Say(fault, word))
{
    public WordsFault Fault => fault;
    public string Word => word;

    private static string Say(WordsFault fault, string word) => fault == WordsFault.TooLong ? $"A search text may have {RunWords.Longest} characters." : $"\"{word}\" isn't understood. " + fault switch
    {
        WordsFault.NoClosingQuote => "The closing quotation mark is missing.",
        WordsFault.NoKey => "Say what it is, such as card:bash or char:ironclad.",
        WordsFault.NoValue => "After the colon, something is missing.",
        WordsFault.UnknownKey => $"What can stand before the colon: {RunWords.Keys}.",
        WordsFault.OneValue => "Only one value goes there.",
        WordsFault.YesOrNo => "It is yes or no.",
        WordsFault.Result => "It is win, loss or abandoned.",
        WordsFault.SamePlus => "With several cards, all need the same + behind them.",
        WordsFault.Number => "It is a number such as 15, or a range such as 15-20 or 15-.",
        WordsFault.NoScore => "These runs have no score.",
        _ => "It is a date such as 2026, 2026-12 or 2026-12-24, or a range such as 2026-12-01..2026-12-24.",
    };
}

/// <summary>
/// What a person types to find runs: words such as <c>char:ironclad</c> that must all fit. A comma means "or", a minus in front "not", quotes keep words
/// together. The server reads it for cairn-cli and its other clients, and Cairn History in the game, so that a search means the same everywhere.
/// </summary>
public static class RunWords
{
    public const int Longest = 1000;
    public const string Keys = "char, anychar, result, mode, custom, players, asc, date, version, seed, modifier, time, floor, score, card, relic, potion, badge, rest, had, picked, skipped, bought, removed, upgraded, used, endedby, met, tape, branch, mine, computer, star, note";

    /// <param name="offset">The time zone dates are meant in.</param>
    /// <exception cref="WordsException">Something isn't understood.</exception>
    public static List<RunCondition> Read(string text, TimeSpan offset)
    {
        if (text.Length > Longest) throw new WordsException(WordsFault.TooLong, "");
        return Words(text).ConvertAll(word => Read(word, offset));
    }

    private sealed record Word(bool Not, string Key, List<string> Values, string Whole)
    {
        public WordsException Wrong(WordsFault fault) => new(fault, Plain.Text(Whole, 60));
        public string Only => Values.Count == 1 ? Values[0] : throw Wrong(WordsFault.OneValue);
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
            if (quoted) throw word.Wrong(WordsFault.NoClosingQuote);
            if (key == null) throw word.Wrong(WordsFault.NoKey);
            if (values.Count == 0) throw word.Wrong(WordsFault.NoValue);
            words.Add(word);
        }
    }

    private static RunCondition Read(Word word, TimeSpan offset)
    {
        RunCondition Named(Asked what) => new(what) { Names = word.Values };
        RunCondition YesOrNo(Asked what, bool opposite = false) => new(what) { Yes = Yes(word) != opposite };
        return (word.Key switch
        {
            "char" or "character" => Named(Asked.Character),
            "anychar" => Named(Asked.AnyCharacter),
            "result" => new(Asked.Result) { Names = word.Values.ConvertAll(v => Result(word, v)) },
            "mode" => Named(Asked.Mode),
            "custom" => YesOrNo(Asked.Custom),
            "players" => Numbers(word, Asked.Players),
            "asc" or "ascension" => Numbers(word, Asked.Ascension),
            "date" => Dates(word, offset),
            "version" => Named(Asked.GameVersion),
            "seed" => Named(Asked.Seed),
            "modifier" => Named(Asked.Modifier),
            "time" => Minutes(word),
            "floor" => Numbers(word, Asked.Floor),
            "score" => Numbers(word, Asked.Score),
            "card" => Item(word, ItemKind.Card),
            "relic" => Item(word, ItemKind.Relic),
            "potion" => Item(word, ItemKind.Potion),
            "badge" => Item(word, ItemKind.Badge),
            "rest" => Item(word, ItemKind.RestSite),
            "had" => Item(word, how: Had.Ever),
            "picked" => Item(word, how: Had.Picked),
            "skipped" => Item(word, how: Had.Skipped),
            "bought" => Item(word, how: Had.Bought),
            "removed" => Item(word, how: Had.Removed),
            "upgraded" => Item(word, how: Had.Upgraded),
            "used" => Item(word, how: Had.Used),
            "endedby" or "killedby" => Named(Asked.EndedBy),
            "met" => Named(Asked.Met),
            "tape" => YesOrNo(Asked.HasTape),
            "branch" => YesOrNo(Asked.Branch),
            "mine" => YesOrNo(Asked.NotMine, opposite: true),
            "computer" => Named(Asked.Computer),
            "star" or "starred" => YesOrNo(Asked.Starred),
            "note" => new(Asked.Note) { Note = word.Only },
            _ => throw word.Wrong(WordsFault.UnknownKey),
        }) with { Not = word.Not };
    }

    private static bool Yes(Word word) => word.Only.ToLowerInvariant() switch { "yes" => true, "no" => false, _ => throw word.Wrong(WordsFault.YesOrNo) };

    private static string Result(Word word, string value) => value.ToLowerInvariant() switch
    {
        "win" or "won" or "victory" => "victory",
        "loss" or "lost" or "defeat" => "defeat",
        "abandoned" => "abandoned",
        _ => throw word.Wrong(WordsFault.Result),
    };

    private static RunCondition Item(Word word, ItemKind? kind = null, Had how = Had.Usual)
    {
        var names = new List<string>();
        int? upgrades = null;
        foreach (string value in word.Values)
        {
            int plus = value.LastIndexOf('+'), least = 0;
            // badge:elite+silver is silver or gold.
            if (plus > 0 && kind == ItemKind.Badge && value[(plus + 1)..].ToLowerInvariant() is "bronze" or "silver" or "gold") least = RunItem.LevelOf(value[(plus + 1)..].ToLowerInvariant());
            else if (plus > 0 && (plus == value.Length - 1 || int.TryParse(value[(plus + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out least))) least = plus == value.Length - 1 ? 1 : least;
            else plus = value.Length;
            if (upgrades != null && upgrades != least) throw word.Wrong(WordsFault.SamePlus);
            upgrades = least;
            names.Add(value[..plus]);
        }
        return new(Asked.Item) { Names = names, Kind = kind, How = how, Upgrades = upgrades ?? 0 };
    }

    /// <summary><c>15</c>, <c>15-20</c>, <c>15-</c> or <c>-20</c>.</summary>
    private static RunCondition Numbers(Word word, Asked what)
    {
        string text = word.Only;
        int dash = text.IndexOf('-');
        string from = dash < 0 ? text : text[..dash], to = dash < 0 ? text : text[(dash + 1)..];
        if (from.Length + to.Length == 0) throw word.Wrong(WordsFault.Number);
        return new(what) { From = Number(from), To = Number(to) };

        long? Number(string part) => part.Length == 0 ? null : long.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out long n) && n < int.MaxValue ? n : throw word.Wrong(WordsFault.Number);
    }

    private static RunCondition Minutes(Word word)
    {
        var range = Numbers(word, Asked.RunTime);
        return range with { From = range.From * 60, To = range.To * 60 + 59 };
    }

    /// <summary><c>2026</c>, <c>2026-12</c>, <c>2026-12-24</c>, or two of them with <c>..</c> between, either of which may be missing.</summary>
    private static RunCondition Dates(Word word, TimeSpan offset)
    {
        string text = word.Only;
        int dots = text.IndexOf("..", StringComparison.Ordinal);
        string from = dots < 0 ? text : text[..dots], to = dots < 0 ? text : text[(dots + 2)..];
        if (from.Length + to.Length == 0) throw word.Wrong(WordsFault.Date);
        return new(Asked.Date) { From = from.Length > 0 ? Time(Day(from).First) : null, To = to.Length > 0 ? Time(Day(to).After) : null };

        long Time(DateTime local) => new DateTimeOffset(DateTime.SpecifyKind(local - offset, DateTimeKind.Utc)).ToUnixTimeSeconds();
        (DateTime First, DateTime After) Day(string part)
        {
            foreach (var (format, years, months, days) in new[] { ("yyyy", 1, 0, 0), ("yyyy-MM", 0, 1, 0), ("yyyy-MM-dd", 0, 0, 1) })
                if (DateTime.TryParseExact(part, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day.Year is >= 2000 and <= 2200) return (day, day.AddYears(years).AddMonths(months).AddDays(days));
            throw word.Wrong(WordsFault.Date);
        }
    }
}
