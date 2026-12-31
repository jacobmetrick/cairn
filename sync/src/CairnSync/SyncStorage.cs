using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Cairn.Mods;

namespace CairnSync;

/// <summary>The mod's own storage (Workshop rule R5), through <see cref="ModFiles"/> as the Recorder's.</summary>
internal static class SyncStorage
{
    public const string ModId = "CairnSync";
    public const string ConfigName = "config.json";

    private static IModFiles? _files;

    public static IModFiles Files => _files ??= ModFiles.For(ModId);
}

/// <summary>Settings in <c>config.json</c>. Tokens are not among them: players show this file to others when they ask for help.</summary>
internal sealed class SyncConfig
{
    public static SyncConfig Current { get; private set; } = new();

    /// <summary>English texts whatever the game's language.</summary>
    [JsonPropertyName("keep_english")] public bool KeepEnglish { get; set; }

    /// <summary>Copies only the newest tapes of other computers (<see cref="Copies.Newest"/>). The others are fetched when they are played.</summary>
    [JsonPropertyName("only_newest")] public bool OnlyNewest { get; set; }

    /// <summary>A test setting, off by default and not written: also use a server without HTTPS, where everything can be read on the way.</summary>
    [JsonPropertyName("allow_http"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool AllowHttp { get; set; }

    /// <summary>A test setting, off by default and not written: run on a game version this build is not for. <see cref="GameGate"/> reads it; here so
    /// that a save keeps it.</summary>
    [JsonPropertyName(GameGate.OverrideKey), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool AllowUntestedGameVersion { get; set; }

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static void Load()
    {
        try
        {
            if (SyncStorage.Files.ReadText(SyncStorage.ConfigName) is string json) Current = JsonSerializer.Deserialize<SyncConfig>(json) ?? new SyncConfig();
            else SyncStorage.Files.WriteText(SyncStorage.ConfigName, JsonSerializer.Serialize(Current, Indented));
        }
        catch (Exception ex) when (IsStorage(ex))
        {
            ModEntry.LogError($"Could not read {SyncStorage.ConfigName}; using defaults. {ex.GetType().Name}");
            Current = new SyncConfig();
        }
    }

    /// <summary>Writes <see cref="Current"/>. Keys the file had that this version does not know are kept.</summary>
    public static void Save()
    {
        try
        {
            var node = JsonNode.Parse(JsonSerializer.Serialize(Current)) as JsonObject ?? new();
            if (SyncStorage.Files.ReadText(SyncStorage.ConfigName) is string old && JsonNode.Parse(old) is JsonObject before)
                foreach (var (key, value) in before)
                    if (!node.ContainsKey(key)) node[key] = value?.DeepClone();
            SyncStorage.Files.WriteText(SyncStorage.ConfigName, node.ToJsonString(Indented));
        }
        catch (Exception ex) when (IsStorage(ex))
        {
            ModEntry.LogError($"Could not write {SyncStorage.ConfigName}; the setting holds for this launch only. {ex.GetType().Name}");
        }
    }

    // The error's own text can hold a path with the account's number, so only its kind is logged.
    private static bool IsStorage(Exception ex) => ex is IOException or JsonException or UnauthorizedAccessException or ArgumentException or InvalidOperationException;
}
