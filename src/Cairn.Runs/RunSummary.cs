#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace Cairn.Runs;

public enum RunOutcome { Defeat, Victory, Abandoned }

/// <summary>What the game's <c>.run</c> file says about its run as a whole. JSON, as the game writes it or as a mod writes it again. Everything in it may be made up. Players' IDs are never kept.</summary>
public sealed record RunSummary
{
    public required string Seed { get; init; }
    /// <summary>Unix seconds, as the game names the file.</summary>
    public required long StartTime { get; init; }
    /// <summary>The game's model IDs, in the file's order.</summary>
    public required string[] Characters { get; init; }
    public int Ascension { get; init; }
    /// <summary><c>standard</c>, <c>daily</c>, <c>dread</c>, <c>blitz</c>, or <c>mode-9</c> for one that isn't known.</summary>
    public string Mode { get; init; } = "standard";
    /// <summary>A custom game, based on <see cref="Mode"/>.</summary>
    public bool Custom { get; init; }
    public string[] Acts { get; init; } = [];
    public string[] Modifiers { get; init; } = [];
    public RunOutcome Outcome { get; init; }
    public int Floor { get; init; }
    public int RunTimeSeconds { get; init; }
    public string GameVersion { get; init; } = "";

    /// <returns>Null: this is no run file, or it doesn't say which run it is of.</returns>
    /// <exception cref="InvalidOperationException">Text that is no text, such as half a surrogate.</exception>
    public static RunSummary? Read(JsonElement run)
    {
        if (run.ValueKind != JsonValueKind.Object) return null;
        string seed = Plain.Text(Text(run, "seed"), 100);
        long start = Number(run, "start_time") ?? 0;
        string[] characters = Items(run, "players").Take(Plain.MaxItems).Select(p => Plain.Text(Text(p, "character"))).ToArray();
        if (seed.Length == 0 || !Plain.IsTime(start) || characters.Length == 0) return null;
        string game = Plain.Text(Text(run, "build_id"), 40);
        var (mode, custom) = ModeOf(run, game);
        return new RunSummary
        {
            Seed = seed, StartTime = start, Characters = characters, Ascension = Plain.Number(Number(run, "ascension")), Mode = mode, Custom = custom, GameVersion = game,
            Acts = Items(run, "acts").Take(Plain.MaxItems).Select(Id).ToArray(),
            Modifiers = Items(run, "modifiers").Take(Plain.MaxItems).Select(Id).ToArray(),
            Outcome = True(run, "win") ? RunOutcome.Victory : True(run, "was_abandoned") ? RunOutcome.Abandoned : RunOutcome.Defeat,
            Floor = Plain.Number(Items(run, "map_point_history").Sum(act => act.ValueKind == JsonValueKind.Array ? act.GetArrayLength() : 0)),
            RunTimeSeconds = Plain.Number(Number(run, "run_time"), 0, int.MaxValue),
        };
    }

    /// <summary>The mode by its name, or by the number the game gave it.</summary>
    private static (string, bool) ModeOf(JsonElement run, string game)
    {
        bool custom = True(run, "is_custom_game");
        if (Number(run, "game_mode") is long number) return ModeOf(number, custom, game);
        string name = Plain.Text(Text(run, "game_mode"), 40).ToLowerInvariant();
        return name == "custom" ? ("standard", true) : (name.Length == 0 ? "standard" : name, custom);
    }

    /// <summary>The game renumbered its modes in v0.113: 3 was custom before, and is Dread since (format spec 5.15).</summary>
    public static (string Mode, bool Custom) ModeOf(long number, bool custom, string gameVersion) => number switch
    {
        1 => ("standard", custom),
        2 => ("daily", custom),
        3 when Before113(gameVersion) => ("standard", true),
        3 => ("dread", custom),
        4 => ("blitz", custom),
        _ => ($"mode-{Plain.Number(number, 0, 999).ToString(CultureInfo.InvariantCulture)}", custom),
    };

    private static bool Before113(string version) => Version.TryParse(version.TrimStart('v').Split('-')[0], out var v) && v < new Version(0, 113);

    private static JsonElement? Get(JsonElement of, string name) => of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var value) ? value : null;
    private static string? Text(JsonElement of, string name) => Get(of, name) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;
    private static bool True(JsonElement of, string name) => Get(of, name) is { ValueKind: JsonValueKind.True };
    private static long? Number(JsonElement of, string name) => Get(of, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetDouble(out double d) && Math.Abs(d) < 1e15 ? (long)d : null;
    private static IEnumerable<JsonElement> Items(JsonElement of, string name) => Get(of, name) is { ValueKind: JsonValueKind.Array } v ? v.EnumerateArray() : [];
    private static string Id(JsonElement item) => Plain.Text(item.ValueKind == JsonValueKind.String ? item.GetString() : Text(item, "id"));
}
