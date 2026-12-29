using System.Text.Json;
using Cairn.V1;

namespace Cairn.Server.Runs;

/// <summary>Reads the game's <c>.run</c> file: JSON, as the game writes it or as the mod writes it again. Player IDs in it are never kept or shown.</summary>
public static class RunFileInspector
{
    public static Inspected Inspect(byte[] file)
    {
        try
        {
            using var document = JsonDocument.Parse(file, new JsonDocumentOptions { MaxDepth = 64 });
            var run = document.RootElement;
            if (run.ValueKind != JsonValueKind.Object) return new Inspected.Broken("This is not a run file.");
            string seed = Plain.Text(Text(run, "seed"), 100);
            long start = Number(run, "start_time") ?? 0;
            string[] characters = Items(run, "players").Take(Plain.MaxItems).Select(p => Plain.Text(Text(p, "character"))).ToArray();
            if (seed.Length == 0 || !Plain.IsTime(start) || characters.Length == 0) return new Inspected.Broken("The file doesn't say which run it is of.");

            string game = Plain.Text(Text(run, "build_id"), 40);
            var (mode, custom) = Mode(run, game);
            return new Inspected.ReadRunFile(new RunFacts
            {
                Seed = seed, StartTime = start, Characters = characters, PlayerCount = characters.Length, Ascension = Plain.Number(Number(run, "ascension")),
                GameMode = mode, Custom = custom, GameVersion = game,
                Acts = Items(run, "acts").Take(Plain.MaxItems).Select(Id).ToArray(),
                Modifiers = Items(run, "modifiers").Take(Plain.MaxItems).Select(Id).ToArray(),
                Result = True(run, "win") ? RunResult.Victory : True(run, "was_abandoned") ? RunResult.Abandoned : RunResult.Defeat,
                Floor = Plain.Number(Items(run, "map_point_history").Sum(act => act.ValueKind == JsonValueKind.Array ? act.GetArrayLength() : 0)),
                RunTimeSeconds = Plain.Number(Number(run, "run_time"), 0, int.MaxValue),
            });
        }
        catch (JsonException) { return new Inspected.Broken("This is not a run file."); }
        catch (Exception e) when (e is not OutOfMemoryException) { return new Inspected.Broken($"The run file can't be read ({e.GetType().Name})."); }
    }

    /// <summary>The mode by its name, or by the number the game gave it.</summary>
    private static (string, bool) Mode(JsonElement run, string game)
    {
        bool custom = True(run, "is_custom_game");
        if (Number(run, "game_mode") is long number) return TapeInspector.Mode(number, custom, game);
        string name = Plain.Text(Text(run, "game_mode"), 40).ToLowerInvariant();
        return name == "custom" ? ("standard", true) : (name.Length == 0 ? "standard" : name, custom);
    }

    private static JsonElement? Get(JsonElement of, string name) => of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var value) ? value : null;
    private static string? Text(JsonElement of, string name) => Get(of, name) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;
    private static bool True(JsonElement of, string name) => Get(of, name) is { ValueKind: JsonValueKind.True };
    private static long? Number(JsonElement of, string name) =>
        Get(of, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetDouble(out double d) && Math.Abs(d) < 1e15 ? (long)d : null;
    private static IEnumerable<JsonElement> Items(JsonElement of, string name) => Get(of, name) is { ValueKind: JsonValueKind.Array } v ? v.EnumerateArray() : [];
    private static string Id(JsonElement item) => Plain.Text(item.ValueKind == JsonValueKind.String ? item.GetString() : Text(item, "id"));
}
