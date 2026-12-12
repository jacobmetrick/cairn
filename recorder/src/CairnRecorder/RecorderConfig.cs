using System.Text.Json;
using System.Text.Json.Serialization;
using Cairn.Tape;
using Godot;
using MegaCrit.Sts2.Core.Saves;

namespace CairnRecorder;

/// <summary>
/// The recorder's own storage (Workshop rule R5; design 3.3): <c>user://{platform}/{userId}/mod_data/CairnRecorder</c>,
/// the folder v0.115's <c>ModStorage.For("CairnRecorder")</c> uses, reached through plain files on v0.114.0, which has
/// no <c>ModStorage</c>. Tapes are in <c>tapes/</c>, the settings in <c>config.json</c>.
/// </summary>
internal static class RecorderStorage
{
    public const string ModId = "CairnRecorder";
    private static string? _root;

    /// <summary>Asked once: a write still running when the game exits cannot ask Godot any more.</summary>
    public static string Root => _root ??= ProjectSettings.GlobalizePath(UserDataPathProvider.GetAccountScopedBasePath("mod_data/" + ModId));

    public static string TapesDir => Path.Combine(Root, "tapes");
    public static string ConfigFile => Path.Combine(Root, "config.json");

    private static FileTapeStorage? _tapes;

    public static ITapeStorage Tapes
    {
        get
        {
            Directory.CreateDirectory(TapesDir);
            return _tapes ??= new FileTapeStorage(TapesDir);
        }
    }

    public static List<string> TapeNames()
    {
        if (!Directory.Exists(TapesDir)) return new List<string>();
        return Directory.GetFiles(TapesDir, "*" + TapeCatalog.Extension).Select(Path.GetFileName).OfType<string>().ToList();
    }
}

/// <summary>Settings in <c>config.json</c> in the recorder's storage. A default file is written on first launch.</summary>
internal sealed class RecorderConfig
{
    public static RecorderConfig Current { get; private set; } = new();

    /// <summary>Master switch.</summary>
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;

    /// <summary>The game's state checksum after each action (record kind 7). Small.</summary>
    [JsonPropertyName("record_checksums")] public bool RecordChecksums { get; set; } = true;

    /// <summary>Also the full combat state with each checksum (spec 5.8). Opt-in; about 200 KB per run compressed.</summary>
    [JsonPropertyName("dump_combat_states")] public bool DumpCombatStates { get; set; }

    /// <summary>
    /// Record runs that do not save. Off by default. Replays (the old Cairn Playback's, in the dual-run env of design
    /// 12.2) are such runs: a test env turns this on to re-record them as <c>.cairn</c>.
    /// </summary>
    [JsonPropertyName("record_unsaved_runs")] public bool RecordUnsavedRuns { get; set; }

    /// <summary>
    /// Test option, off by default (1.7.0): also record runs the new Cairn Playback drives (<see cref="PlaybackLink"/>),
    /// for a replay that is meant as a recording, such as replaying v0.114 tapes on v0.115 to get v0.115 tapes. Off, a
    /// run Playback drives is never recorded, whatever <c>record_unsaved_runs</c> says. The old Playback's replays (design
    /// 12.2 re-records) are not seen as driven, so they follow <c>record_unsaved_runs</c> as before.
    /// </summary>
    [JsonPropertyName("record_replays"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool RecordReplays { get; set; }

    /// <summary>Repack a closed tape at quality 11 (spec 3.4). On by default.</summary>
    [JsonPropertyName("repack")] public bool Repack { get; set; } = true;

    /// <summary>Record the mod-owned parts of each checkpoint's save (registry cap 11). Never reads config files' secrets.</summary>
    [JsonPropertyName("mod_state")] public bool ModState { get; set; } = true;

    /// <summary>Mod IDs whose mod state is not recorded.</summary>
    [JsonPropertyName("mod_state_exclude")] public List<string>? ModStateExclude { get; set; } = new();

    /// <summary>Write a ModState change record (occasion 3) after a save whose mod state changed.</summary>
    [JsonPropertyName("mod_state_changes")] public bool ModStateChanges { get; set; } = true;

    /// <summary>Record every setting the loaded mods register with BaseLib's config registry (the standing exception).</summary>
    [JsonPropertyName("config_scan")] public bool ConfigScan { get; set; } = true;

    /// <summary>
    /// Read back the game's bytes as they are written (an Action's net action, a Choice's result) with the game's
    /// <c>PacketReader</c> and check they write the same bytes again; a failing type gets one Fault record. Off by
    /// default for players; unset, it follows <c>record_unsaved_runs</c>, so the dual-run test envs (which turn that on to
    /// re-record replays) check every one they write. Named <c>check_raw_inputs</c> before 1.8.0.
    /// </summary>
    [JsonPropertyName("check_round_trip"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? CheckRoundTripSetting { get; set; }

    [JsonIgnore] public bool CheckRoundTrip => CheckRoundTripSetting ?? RecordUnsavedRuns;

    public static void Load()
    {
        try
        {
            Directory.CreateDirectory(RecorderStorage.Root);
            if (File.Exists(RecorderStorage.ConfigFile))
                Current = JsonSerializer.Deserialize<RecorderConfig>(File.ReadAllText(RecorderStorage.ConfigFile)) ?? new RecorderConfig();
            else
                File.WriteAllText(RecorderStorage.ConfigFile, JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            ModEntry.LogError($"Could not read {RecorderStorage.ConfigFile}; using defaults. {ex.Message}");
            Current = new RecorderConfig();
        }
    }
}
