#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace Cairn.Runs;

/// <summary>
/// A run as a search in memory needs it, small enough for thousands of them: a run has hundreds of items, but all runs together only a few thousand names.
/// </summary>
public sealed class RunRecord
{
    public readonly record struct Item(int What, short Floor, ItemKind Kind, ItemHow How, short Upgrade);
    public readonly record struct Room(int What, short Floor);

    public RunSummary Summary { get; }
    /// <summary>The player's own. Null: it isn't known which seat that is, and then there are no items either.</summary>
    public string? Character { get; }
    /// <summary>The fight or event that ended the run.</summary>
    public string? EndedBy { get; }
    public Item[] Items { get; }
    public Room[] Rooms { get; }

    /// <param name="entry">Null: the run's file could not be read further than its summary.</param>
    public RunRecord(RunSummary summary, RunEntry? entry)
    {
        Summary = summary;
        Character = entry?.Own == null || entry.Character.Length == 0 ? null : entry.Character;
        EndedBy = entry?.EndedBy;
        Items = entry?.Items.Select(i => new Item(NameTable.IdOf(i.What), Floor(i.Floor), i.Kind, i.How, (short)i.Upgrade)).ToArray() ?? [];
        Rooms = entry?.Rooms.Where(r => r.What.Length > 0).Select(r => new Room(NameTable.IdOf(r.What), Floor(r.Floor))).ToArray() ?? [];
    }

    private RunRecord(RunSummary summary, RunRecord of) => (Summary, Character, EndedBy, Items, Rooms) = (summary, of.Character, of.EndedBy, of.Items, of.Rooms);

    /// <summary>The same run with another summary.</summary>
    public RunRecord With(RunSummary summary) => new(summary, this);

    private static short Floor(int? floor) => (short)Math.Clamp(floor ?? 0, 0, short.MaxValue);
}

/// <summary>What is known of a run beside its file.</summary>
/// <param name="Computers">The names of those that a tape of it came from.</param>
public sealed record RunExtras(bool Starred = false, string Note = "", bool HasTape = false, IReadOnlyList<string>? Computers = null, bool Branch = false, bool NotMine = false)
{
    public static readonly RunExtras None = new();
}

/// <summary>Every name of a card, relic or whatever, once, with a number.</summary>
public static class NameTable
{
    private static readonly ConcurrentDictionary<string, int> Ids = new(StringComparer.Ordinal);
    private static readonly List<string> Names = [];

    public static int IdOf(string name)
    {
        if (Ids.TryGetValue(name, out int id)) return id;
        lock (Names)
        {
            if (Ids.TryGetValue(name, out id)) return id;
            Names.Add(name);
            return Ids[name] = Names.Count - 1;
        }
    }

    public static string NameOf(int id) { lock (Names) return Names[id]; }
}

/// <summary>
/// Whether runs fit some conditions, in memory: the same answers as the server's search in its database (<c>RunSearch</c>), and a test asks both the same.
/// For one thread.
/// </summary>
public sealed class RunQuestion
{
    /// <summary>What isn't known fits neither a condition nor its opposite: null.</summary>
    private readonly List<(RunCondition Asked, Func<RunRecord, RunExtras, bool?> Fits)> _all;

    public RunQuestion(IEnumerable<RunCondition> conditions) => _all = conditions.Select(c => (c, Of(c))).ToList();

    public bool Fits(RunRecord run, RunExtras? extras = null)
    {
        foreach (var (asked, fits) in _all)
            if (fits(run, extras ?? RunExtras.None) is not { } yes || yes == asked.Not) return false;
        return true;
    }

    /// <summary>Where on the way it fits: the card was taken there, the fight was met there. Lowest first. Empty if it asks for nothing of the kind.</summary>
    public IReadOnlyList<(int Floor, string What)> Floors(RunRecord run)
    {
        var found = new HashSet<(int, string)>();
        foreach (var (asked, _) in _all.Where(a => !a.Asked.Not))
        {
            if (asked.What == Asked.Item) { var (named, hows) = (Named(asked.Names, false, RunCondition.PrefixesOf(asked.Kind)), RunCondition.HowsOf(asked.How, asked.Kind)); foreach (var i in run.Items) if (i.Floor > 0 && IsItem(i, asked, named, hows)) found.Add((i.Floor, NameTable.NameOf(i.What))); }
            else if (asked.What == Asked.Met) { var named = Named(asked.Names, false, "ENCOUNTER.", "EVENT."); foreach (var r in run.Rooms) if (named(r.What)) found.Add((r.Floor, NameTable.NameOf(r.What))); }
            else if (asked.What == Asked.EndedBy && run.Rooms.Length > 0) found.Add((run.Rooms.Max(r => r.Floor), run.EndedBy ?? ""));
        }
        return found.OrderBy(f => f.Item1).ThenBy(f => f.Item2, StringComparer.Ordinal).ToList();
    }

    private static bool IsItem(RunRecord.Item item, RunCondition asked, Func<int, bool> named, ItemHow[] hows) =>
        (asked.Kind == null || item.Kind == asked.Kind) && item.Upgrade >= asked.Upgrades && Array.IndexOf(hows, item.How) >= 0 && named(item.What);

    private static Func<RunRecord, RunExtras, bool?> Of(RunCondition asked)
    {
        switch (asked.What)
        {
            case Asked.Result:
                var results = asked.Names.Select(n => n.ToLowerInvariant()).ToHashSet();
                return (r, _) => results.Contains(r.Summary.Outcome.ToString().ToLowerInvariant());
            case Asked.Character: { var of = Text(asked.Names, false, "CHARACTER."); return (r, _) => r.Character == null ? null : of(r.Character); }
            case Asked.AnyCharacter: { var of = Text(asked.Names, false, "CHARACTER."); return (r, _) => r.Summary.Characters.Any(of); }
            case Asked.Mode: { var of = Text(asked.Names, true); return (r, _) => of(r.Summary.Custom ? RunCondition.CustomMode : r.Summary.Mode); }
            case Asked.Custom: return (r, _) => r.Summary.Custom == asked.Yes;
            case Asked.Players: return (r, _) => Between(r.Summary.Characters.Length);
            case Asked.Ascension: return (r, _) => Between(r.Summary.Ascension);
            case Asked.Date: return (r, _) => (asked.From == null || r.Summary.StartTime >= asked.From) && (asked.To == null || r.Summary.StartTime < asked.To);
            case Asked.GameVersion: { var of = Text(RunCondition.Versions(asked.Names), true); return (r, _) => of(r.Summary.GameVersion); }
            case Asked.Seed: { var of = Text(asked.Names, false); return (r, _) => of(r.Summary.Seed); }
            case Asked.Modifier: { var of = Text(asked.Names, false, "MODIFIER."); return (r, _) => r.Summary.Modifiers.Any(of); }
            case Asked.RunTime: return (r, _) => Between(r.Summary.RunTimeSeconds);
            case Asked.Floor: return (r, _) => Between(r.Summary.Floor);
            case Asked.Item:
            {
                var (named, hows) = (Named(asked.Names, false, RunCondition.PrefixesOf(asked.Kind)), RunCondition.HowsOf(asked.How, asked.Kind));
                return (r, _) =>
                {
                    if (r.Character == null) return null;
                    foreach (var item in r.Items) if (IsItem(item, asked, named, hows)) return true;
                    return false;
                };
            }
            case Asked.EndedBy: { var of = Text(asked.Names, false, "ENCOUNTER.", "EVENT."); return (r, _) => r.Rooms.Length == 0 ? null : r.EndedBy != null && of(r.EndedBy); }
            case Asked.Met: { var named = Named(asked.Names, false, "ENCOUNTER.", "EVENT."); return (r, _) => r.Rooms.Length == 0 ? null : r.Rooms.Any(m => named(m.What)); }
            case Asked.HasTape: return (_, x) => x.HasTape == asked.Yes;
            case Asked.Branch: return (_, x) => x.Branch == asked.Yes;
            case Asked.NotMine: return (_, x) => x.NotMine == asked.Yes;
            case Asked.Computer: return (_, x) => x.Computers?.Any(c => asked.Names.Any(n => n.EndsWith('*') ? c.StartsWith(n[..^1], StringComparison.OrdinalIgnoreCase) : c.Equals(n, StringComparison.OrdinalIgnoreCase))) == true;
            case Asked.Starred: return (_, x) => x.Starred == asked.Yes;
            case Asked.Note: return (_, x) => x.Note.Contains(asked.Note, StringComparison.OrdinalIgnoreCase);
            default: return (_, _) => null; // a score isn't in the game's file
        }

        bool Between(long value) => (asked.From == null || value >= asked.From) && (asked.To == null || value <= asked.To);
    }

    private static Func<string, bool> Text(IEnumerable<string> names, bool lower, params string[] prefixes)
    {
        var (exact, begins) = RunCondition.Spell(names, lower, prefixes);
        return begins.Count == 0 ? exact.Contains : text => exact.Contains(text) || begins.Any(b => text.StartsWith(b, StringComparison.Ordinal));
    }

    /// <summary>The same by a name's number, each looked at only once.</summary>
    private static Func<int, bool> Named(IEnumerable<string> names, bool lower, params string[] prefixes)
    {
        var of = Text(names, lower, prefixes);
        var known = new List<bool?>();
        return id =>
        {
            while (known.Count <= id) known.Add(null);
            return known[id] ??= of(NameTable.NameOf(id));
        };
    }
}
