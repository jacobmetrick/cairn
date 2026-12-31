using Cairn.Server.Protocol;
using Cairn.V1;
using Google.Protobuf.WellKnownTypes;

namespace Cairn.Server.Runs;

/// <summary>What a person types to find runs (<see cref="RunWords"/>, shared with Cairn History), as the API's conditions. Read here and not by the clients, so that all have the same, older ones included.</summary>
internal static class SearchText
{
    /// <param name="offset">The time zone dates are meant in.</param>
    public static List<Condition> Read(string text, TimeSpan offset)
    {
        try { return RunWords.Read(text, offset).ConvertAll(Of); }
        catch (WordsException e) { throw CairnError.BadRequest(e.Message); }
    }

    private static Condition Of(RunCondition asked)
    {
        var names = new Names { Any = { asked.Names } };
        var range = new NumberRange();
        if (asked.From is long from) range.From = from;
        if (asked.To is long to) range.To = to;
        var condition = asked.What switch
        {
            Asked.Result => new Condition { Result = new RunResults { Any = { asked.Names.Select(n => n switch { "victory" => RunResult.Victory, "defeat" => RunResult.Defeat, _ => RunResult.Abandoned }) } } },
            Asked.Character => new() { Character = names },
            Asked.AnyCharacter => new() { AnyCharacter = names },
            Asked.Mode => new() { Mode = names },
            Asked.Custom => new() { Custom = asked.Yes },
            Asked.Players => new() { Players = range },
            Asked.Ascension => new() { Ascension = range },
            Asked.Date => new() { Date = new TimeRange { From = Time(asked.From), Before = Time(asked.To) } },
            Asked.GameVersion => new() { GameVersion = names },
            Asked.Seed => new() { Seed = names },
            Asked.Modifier => new() { Modifier = names },
            Asked.RunTime => new() { RunTimeSeconds = range },
            Asked.Floor => new() { Floor = range },
            Asked.Score => new() { Score = range },
            Asked.Item => new() { Item = new ItemMatch { Kind = KindOf(asked.Kind), How = (V1.ItemHow)asked.How, Any = { asked.Names }, Upgrades = asked.Upgrades } },
            Asked.EndedBy => new() { EndedBy = names },
            Asked.Met => new() { Met = names },
            Asked.HasTape => new() { HasTape = asked.Yes },
            Asked.Branch => new() { Branch = asked.Yes },
            Asked.NotMine => new() { NotMine = asked.Yes },
            Asked.Computer => new() { Computer = names },
            Asked.Starred => new() { Starred = asked.Yes },
            Asked.Note => new Condition { Note = asked.Note },
            _ => throw new InvalidOperationException($"No condition for {asked.What}."),
        };
        condition.Not = asked.Not;
        return condition;
    }

    private static Timestamp? Time(long? unix) => unix is long seconds ? Timestamp.FromDateTimeOffset(DateTimeOffset.FromUnixTimeSeconds(seconds)) : null;

    private static V1.ItemKind KindOf(ItemKind? kind) => kind switch
    {
        null => V1.ItemKind.Unspecified,
        ItemKind.Card => V1.ItemKind.Card,
        ItemKind.Relic => V1.ItemKind.Relic,
        ItemKind.Potion => V1.ItemKind.Potion,
        ItemKind.Badge => V1.ItemKind.Badge,
        _ => V1.ItemKind.RestSite,
    };
}
