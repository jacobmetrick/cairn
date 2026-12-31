#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Cairn.Runs;

/// <summary>What a condition asks about. The same things as the server's search (<c>search.proto</c>).</summary>
public enum Asked { Result, Character, AnyCharacter, Mode, Custom, Players, Ascension, Date, GameVersion, Seed, Modifier, RunTime, Floor, Score, Item, EndedBy, Met, HasTape, Branch, NotMine, Computer, Starred, Note }

/// <summary>What a search asks of an item. The numbers are those of the API's <c>ItemHow</c>.</summary>
public enum Had
{
    /// <summary>At the end, or for a rest site what was chosen.</summary>
    Usual = 0,
    AtEnd = 1,
    /// <summary>Offered and taken, or bought.</summary>
    Picked = 2,
    Skipped = 3,
    Bought = 4,
    /// <summary>Or turned into another card.</summary>
    Removed = 5,
    Upgraded = 6,
    Used = 7,
    /// <summary>At any time, however it came.</summary>
    Ever = 8,
}

/// <summary>One thing that is asked of a run, whoever answers: the server in its database, or <see cref="RunQuestion"/> in memory.</summary>
public sealed record RunCondition(Asked What)
{
    /// <summary>To search and statistics, a custom game is a mode of its own, whichever mode it is based on: it says nothing about ordinary runs.</summary>
    public const string CustomMode = "custom";

    /// <summary>Turns it around. What isn't known fits neither a condition nor its opposite.</summary>
    public bool Not { get; init; }
    /// <summary>One of these. For <see cref="Asked.Result"/>: <c>victory</c>, <c>defeat</c>, <c>abandoned</c>.</summary>
    public IReadOnlyList<string> Names { get; init; } = [];
    public bool Yes { get; init; } = true;
    /// <summary>Both ends count, except for <see cref="Asked.Date"/>, in Unix seconds, where the later one doesn't. Null: open.</summary>
    public long? From { get; init; }
    public long? To { get; init; }
    /// <summary>Null: a card, relic or potion, whichever has the name.</summary>
    public ItemKind? Kind { get; init; }
    public Had How { get; init; }
    /// <summary>Cards: upgraded at least this often. Badges: 1 is silver or better, 2 is gold.</summary>
    public int Upgrades { get; init; }
    public string Note { get; init; } = "";

    // ---- How names and kinds are meant, for whoever answers ----

    /// <summary>
    /// The texts that a typed name stands for: as the game writes its IDs, with each of the prefixes if it has no dot, and also as it was typed, as a mod may write
    /// its names in small letters. Spaces are as good as the game's underscores.
    /// </summary>
    /// <param name="lower">For texts that aren't IDs and are in small letters.</param>
    /// <returns>The whole texts, and the beginnings: those with a star at their end, without it.</returns>
    public static (HashSet<string> Exact, HashSet<string> Begins) Spell(IEnumerable<string> names, bool lower, params string[] prefixes)
    {
        var (exact, begins) = (new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
        foreach (string typed in names)
        {
            string name = typed.Trim();
            string spelled = lower ? name.ToLowerInvariant() : name.ToUpperInvariant();
            if (prefixes.Length > 0) spelled = spelled.Replace(' ', '_');
            foreach (string way in new[] { spelled, name })
                foreach (string prefix in prefixes.Length == 0 || way.Contains('.') ? [""] : prefixes)
                    if (way.EndsWith('*')) begins.Add(prefix + way[..^1]);
                    else exact.Add(prefix + way);
        }
        return (exact, begins);
    }

    /// <summary>"0.115.0" is as good as "v0.115.0".</summary>
    public static IEnumerable<string> Versions(IEnumerable<string> typed) => typed.Select(v => v.Length > 0 && char.IsAsciiDigit(v[0]) ? "v" + v : v);

    public static string[] PrefixesOf(ItemKind? kind) => kind switch
    {
        null => ["CARD.", "RELIC.", "POTION.", ""],
        ItemKind.Card => ["CARD."],
        ItemKind.Relic => ["RELIC."],
        ItemKind.Potion => ["POTION."],
        _ => [""],
    };

    public static ItemHow[] HowsOf(Had how, ItemKind? kind) => how switch
    {
        Had.Usual => kind == ItemKind.RestSite ? [ItemHow.Picked, ItemHow.Bought] : [ItemHow.AtEnd],
        Had.AtEnd => [ItemHow.AtEnd],
        Had.Picked => [ItemHow.Picked, ItemHow.Bought],
        Had.Skipped => [ItemHow.Skipped],
        Had.Bought => [ItemHow.Bought],
        Had.Removed => [ItemHow.Removed, ItemHow.Transformed],
        Had.Upgraded => [ItemHow.Upgraded],
        Had.Used => [ItemHow.Used],
        Had.Ever => [ItemHow.AtEnd, ItemHow.Picked, ItemHow.Bought, ItemHow.Gained],
        _ => [],
    };
}
