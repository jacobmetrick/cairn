using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Cairn.Mods;

namespace CairnHistory;

/// <summary>The mod's own storage (Workshop rule R5), through <see cref="ModFiles"/> as the other mods'.</summary>
internal static class HistoryStorage
{
    public const string ModId = "CairnHistory";
    public const string ConfigName = "config.json";

    private static IModFiles? _files;

    public static IModFiles Files => _files ??= ModFiles.For(ModId);
}

/// <summary>Settings in <c>config.json</c>.</summary>
internal sealed class HistoryConfig
{
    public static HistoryConfig Current { get; private set; } = new();

    /// <summary>English texts whatever the game's language.</summary>
    [JsonPropertyName("keep_english")] public bool KeepEnglish { get; set; }

    /// <summary>The sections of the filters that the player opened (<see cref="FilterKind"/>). All are closed at first.</summary>
    [JsonPropertyName("open_filters")] public List<string> OpenFilters { get; set; } = [];

    /// <summary>The runs as faces side by side, and not as a list.</summary>
    [JsonPropertyName("grid")] public bool Grid { get; set; }

    /// <summary>A test setting, off by default and not written: run on a game version this build is not for. <see cref="GameGate"/> reads it; here so
    /// that a save keeps it.</summary>
    [JsonPropertyName(GameGate.OverrideKey), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool AllowUntestedGameVersion { get; set; }

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static void Load()
    {
        try
        {
            if (HistoryStorage.Files.ReadText(HistoryStorage.ConfigName) is string json) Current = JsonSerializer.Deserialize<HistoryConfig>(json) ?? new HistoryConfig();
            else HistoryStorage.Files.WriteText(HistoryStorage.ConfigName, JsonSerializer.Serialize(Current, Indented));
        }
        catch (Exception ex) when (IsStorage(ex))
        {
            ModEntry.LogError($"Could not read {HistoryStorage.ConfigName}; using defaults. {ex.GetType().Name}");
            Current = new HistoryConfig();
        }
    }

    /// <summary>Writes <see cref="Current"/>. Keys the file had that this version does not know are kept.</summary>
    public static void Save()
    {
        try
        {
            var node = JsonNode.Parse(JsonSerializer.Serialize(Current)) as JsonObject ?? new();
            if (HistoryStorage.Files.ReadText(HistoryStorage.ConfigName) is string old && JsonNode.Parse(old) is JsonObject before)
                foreach (var (key, value) in before)
                    if (!node.ContainsKey(key)) node[key] = value?.DeepClone();
            HistoryStorage.Files.WriteText(HistoryStorage.ConfigName, node.ToJsonString(Indented));
        }
        catch (Exception ex) when (IsStorage(ex))
        {
            ModEntry.LogError($"Could not write {HistoryStorage.ConfigName}; the setting holds for this launch only. {ex.GetType().Name}");
        }
    }

    // The error's own text can hold a path with the account's number, so only its kind is logged.
    private static bool IsStorage(Exception ex) => ex is IOException or JsonException or UnauthorizedAccessException or ArgumentException or InvalidOperationException;
}
