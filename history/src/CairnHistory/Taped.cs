using System.Globalization;
using System.Text.Json;

namespace CairnHistory;

/// <summary>A tape of a run, as Cairn Playback lists it.</summary>
/// <param name="Tape">What Playback calls it. Nobody else reads it.</param>
/// <param name="Player">Whose seat it is, as a run file made from it names them.</param>
/// <param name="Own">Imported or downloaded, and not recorded here.</param>
internal sealed record TapeOf(string Tape, ulong? Player, long Size, bool Own);

/// <summary>A run that has tapes.</summary>
/// <param name="Run">The game's file of it, or Playback's own name for one without.</param>
/// <param name="Branch">When it was taken over from another tape, in Unix seconds.</param>
internal sealed record TapedRun(string Run, long Start, string Seed, bool HasRunFile, long? Branch, bool InProgress, IReadOnlyList<TapeOf> Tapes)
{
    /// <summary>What <c>TapeDoor.Runs</c> says. An odd entry is left out. Game-free, as are the others here.</summary>
    public static IReadOnlyList<TapedRun> Read(string json)
    {
        var all = new List<TapedRun>();
        using var document = JsonDocument.Parse(json);
        foreach (var run in document.RootElement.EnumerateArray())
            if (Text(run, "run") is { Length: > 0 } name && Text(run, "seed") is { } seed)
                all.Add(new TapedRun(name, Number(run, "start") ?? 0, seed, True(run, "run_file"), Number(run, "branch"), True(run, "in_progress"),
                    Items(run, "tapes").Where(t => Text(t, "tape") is { Length: > 0 }).Select(t => new TapeOf(Text(t, "tape")!, ulong.TryParse(Text(t, "player"), NumberStyles.None, CultureInfo.InvariantCulture, out ulong player) ? player : null, Number(t, "size") ?? 0, True(t, "own"))).ToList()));
        return all;
    }

    internal static string? Text(JsonElement of, string name) => of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var its) && its.ValueKind == JsonValueKind.String ? its.GetString() : null;
    internal static long? Number(JsonElement of, string name) => of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var its) && its.ValueKind == JsonValueKind.Number && its.TryGetInt64(out long number) ? number : null;
    internal static bool True(JsonElement of, string name) => of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var its) && its.ValueKind == JsonValueKind.True;
    internal static IEnumerable<JsonElement> Items(JsonElement of, string name) => of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var its) && its.ValueKind == JsonValueKind.Array ? its.EnumerateArray() : [];
}

/// <summary>The tape to play for one of a run's players.</summary>
/// <param name="Watch">They have none of their own: this one is played as that player saw it. 0: it is their own.</param>
/// <param name="Why">Why it can't be played, in the player's words. Null: it can.</param>
internal sealed record SeatTape(string Tape, int Watch, string? Why)
{
    public static SeatTape? Read(string? json)
    {
        if (json == null) return null;
        using var document = JsonDocument.Parse(json);
        return TapedRun.Text(document.RootElement, "tape") is { Length: > 0 } tape ? new SeatTape(tape, (int)(TapedRun.Number(document.RootElement, "watch") ?? 0), TapedRun.Text(document.RootElement, "why")) : null;
    }
}

/// <summary>Where on a floor a tape can be played from.</summary>
/// <param name="Points">Playback's name of each, and what the player reads.</param>
/// <param name="Turns">The turns of its fight, each a place of its own from <paramref name="TurnsFrom"/>.</param>
internal sealed record TapeFloor(int Floor, IReadOnlyList<(string Point, string Name)> Points, int Turns, string TurnsFrom)
{
    public static IReadOnlyDictionary<int, TapeFloor> Read(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.EnumerateArray().Select(f => new TapeFloor((int)(TapedRun.Number(f, "floor") ?? 0),
            TapedRun.Items(f, "points").Where(p => TapedRun.Text(p, "point") != null).Select(p => (TapedRun.Text(p, "point")!, TapedRun.Text(p, "name") ?? "?")).ToList(),
            (int)Math.Clamp(TapedRun.Number(f, "turns") ?? 0, 0, 200), TapedRun.Text(f, "turns_from") ?? "Room")).Where(f => f.Floor > 0).DistinctBy(f => f.Floor).ToDictionary(f => f.Floor);
    }
}

/// <summary>What can be known of tapes without Cairn Playback: the Recorder names a file after the run.</summary>
internal static class TapeNames
{
    /// <summary><c>SEED_CHARACTER_IRONCLAD_1_1765400000.cairn</c>, with more after the time in some.</summary>
    public static bool IsOf(string file, string seed, long start) =>
        file.StartsWith(seed + "_", StringComparison.OrdinalIgnoreCase) && file[..^(file.EndsWith(".cairn", StringComparison.OrdinalIgnoreCase) ? 6 : 0)].Split('_').Contains(start.ToString(CultureInfo.InvariantCulture));
}
