using System.Text.Json;
using System.Text.Json.Serialization;
using Cairn.Mods;

namespace CairnRecorder;

/// <summary>
/// The recorder's own storage (Workshop rule R5; design 3.3; Mega Crit's rule 5 asks mods to move to the game's
/// <c>ModStorage</c>): <c>user://{platform}/{userId}/mod_data/cairnrecorder-7a75b30c05ff7899/data/</c>, the folder
/// <c>ModStorage.For("CairnRecorder")</c> gives this mod, through <see cref="ModFiles"/>: the game's <c>ModStorage</c>
/// on v0.115 and later, plain files in the same folder on v0.114. Tapes are in <c>tapes/</c>, the settings in
/// <c>config.json</c>. Recorders before 1.8.0 kept them in <c>mod_data/CairnRecorder/</c>; <see cref="Migrate"/> moves them.
/// </summary>
internal static class RecorderStorage
{
    public const string ModId = "CairnRecorder";
    public const string TapesFolder = "tapes";
    public const string ConfigName = "config.json";

    private static IModFiles? _files;
    private static FolderTapeStorage? _tapes;

    public static IModFiles Files => _files ??= ModFiles.For(ModId);

    public static FolderTapeStorage Tapes => _tapes ??= new FolderTapeStorage(Files, TapesFolder);

    public static List<string> TapeNames() => Tapes.Names(TapeCatalog.Extension);

    /// <summary>Moves the tapes and settings of Recorders before 1.8.0 (<c>mod_data/CairnRecorder/</c>, this mod's own
    /// old folder) into <see cref="Files"/>, each copy verified before its original goes. At start, before anything is
    /// recorded.</summary>
    public static void Migrate()
    {
        var r = LegacyMigration.Run(ModFiles.LegacyDir(ModId), Files, new[] { TapesFolder }, new[] { ConfigName },
            m => ModEntry.LogError("Moving the old folder's files: " + m), keepNewer: new[] { ConfigName });
        if (r.Moved + r.AlreadyThere + r.Kept > 0)
            ModEntry.Log($"Moved the files of mod_data/{ModId} (Recorder before 1.8.0) to {Files.Label}: {r}.");
    }
}

/// <summary>Settings in <c>config.json</c> in the recorder's storage. A default file is written on first launch.</summary>
internal sealed class RecorderConfig
{
    public static RecorderConfig Current { get; private set; } = new();

    /// <summary>Master switch.</summary>
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;

    /// <summary>
    /// A run Cairn Playback hands to the player (Take over) is recorded as a branched tape (1.15.0, format spec 5.11). Off
    /// by default (1.17.0, the user's choice): what is played after a Take over is recorded only when this is turned on.
    /// </summary>
    [JsonPropertyName("record_take_over")] public bool RecordTakeOver { get; set; }

    /// <summary>
    /// What the player looked at and was offered (1.18.0, format spec 5.12, keys 33 and 34, capability 10): screens,
    /// hovers, inspected cards and relics, emotes, pings; card rewards, reward screens, shops, chests and event options.
    /// On by default (the user's choice, 2026-12-13): about 1-4 KB a run (2-6 % of a tape; docs/MIGRATION-MEASURES.md "Attention"). Cairn Playback shows it
    /// behind its overlay's Attention toggle.
    /// </summary>
    [JsonPropertyName("record_attention")] public bool RecordAttention { get; set; } = true;

    /// <summary>
    /// "Name in my tapes" (1.29.0, format spec 5.16): what the player typed, empty by default and never filled in by the mod. A tape started
    /// from now on holds it (<see cref="NameInTapes"/>); empty, tapes are as before.
    /// </summary>
    [JsonPropertyName("player_name")] public string? PlayerName { get; set; } = "";

    /// <summary>English texts whatever the game's language (1.28.0; the Mods screen offers it where the mod has a translation).</summary>
    [JsonPropertyName("keep_english")] public bool KeepEnglish { get; set; }

    /// <summary>Hovers shorter than this (ms) are passing glances and are not recorded (with <c>record_attention</c>).</summary>
    [JsonPropertyName("min_hover_ms")] public int MinHoverMs { get; set; } = 250;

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

    /// <summary>A test setting, off by default and not written: run on a game version this build is not for. Read by
    /// <see cref="GameGate"/> before this class is; here so that a save keeps it.</summary>
    [JsonPropertyName(GameGate.OverrideKey), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool AllowUntestedGameVersion { get; set; }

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
    /// re-record replays) check every one they write. Named <c>check_raw_inputs</c> before 1.9.0.
    /// </summary>
    [JsonPropertyName("check_round_trip"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? CheckRoundTripSetting { get; set; }

    [JsonIgnore] public bool CheckRoundTrip => CheckRoundTripSetting ?? RecordUnsavedRuns;

    public static void Load()
    {
        try
        {
            var files = RecorderStorage.Files;
            if (files.ReadText(RecorderStorage.ConfigName) is string json)
                Current = JsonSerializer.Deserialize<RecorderConfig>(json) ?? new RecorderConfig();
            else
                files.WriteText(RecorderStorage.ConfigName, JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or ArgumentException)
        {
            ModEntry.LogError($"Could not read {RecorderStorage.ConfigName}; using defaults. {ex.Message}");
            Current = new RecorderConfig();
        }
    }

    /// <summary>Writes <see cref="Current"/> to <c>config.json</c> (a change on the settings page). Keys the file had that
    /// this version does not know are kept.</summary>
    public static void Save()
    {
        try
        {
            var files = RecorderStorage.Files;
            var node = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(Current)) as System.Text.Json.Nodes.JsonObject ?? new();
            if (files.ReadText(RecorderStorage.ConfigName) is string old && System.Text.Json.Nodes.JsonNode.Parse(old) is System.Text.Json.Nodes.JsonObject before)
                foreach (var (key, value) in before)
                    if (!node.ContainsKey(key)) node[key] = value?.DeepClone();
            files.WriteText(RecorderStorage.ConfigName, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            ModEntry.LogError($"Could not write {RecorderStorage.ConfigName}; the setting holds for this launch only. {ex.Message}");
        }
    }
}
