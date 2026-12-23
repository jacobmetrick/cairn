using System.Text.Json;
using System.Text.Json.Serialization;
using Cairn.Mods;
using Godot;

namespace CairnPlayback;

/// <summary>Visual skins for the replay overlay panel.</summary>
internal enum OverlaySkin
{
    /// <summary>The default skin, styled after Slay the Spire 2's hover tooltips.</summary>
    SlayTheSpire2,
    /// <summary>80s/90s VHS deck faceplate with a neon-green mini-VFD counter and tactile keys.</summary>
    Vhs,
}

internal static class OverlaySkinInfo
{
    public static string DisplayName(this OverlaySkin skin) => skin switch
    {
        OverlaySkin.Vhs => "VHS",
        _ => "Slay the Spire 2",
    };

    public static string ToConfigValue(this OverlaySkin skin) => skin switch
    {
        OverlaySkin.Vhs => "vhs",
        _ => "sts2",
    };

    public static OverlaySkin Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return OverlaySkin.Vhs;
        return value.Trim().ToLowerInvariant() switch
        {
            "sts2" or "slay the spire 2" or "slay_the_spire_2" or "tooltip" => OverlaySkin.SlayTheSpire2,
            _ => OverlaySkin.Vhs,
        };
    }
}

/// <summary>
/// Playback's settings for a person replaying from the game (0.13.3): <c>config.json</c> in Playback's own storage
/// (<see cref="PlaybackStorage.Files"/>, rule R5; the game's <c>ModStorage</c> on v0.115), written with the defaults the first time so it can be found and
/// edited. The game's own key rebinding lists only the game's actions (<c>NInputManager.remappable*Inputs</c>, fixed
/// lists), so the overlay's key is set here.
/// </summary>
internal sealed class PlaybackConfig
{
    /// <summary>The key that hides and shows the overlay, as Godot names it (<c>F8</c>, <c>Insert</c>, <c>P</c>). F8 by
    /// default: the game binds F2 to its feedback screen and F1, F3 to F7, F9 and F10 to debug keys, F11 to its console.</summary>
    [JsonPropertyName("overlay_key")] public string OverlayKey { get; set; } = "F8";

    /// <summary>The overlay panel's visual skin: <c>"vhs"</c> ("VHS", default) or <c>"sts2"</c> ("Slay the Spire 2").</summary>
    [JsonPropertyName("overlay_skin")] public string OverlaySkinName { get; set; } = "vhs";

    /// <summary>A test setting, off by default and not written: the top bar's charm logs where it sits and a picture of the
    /// window goes to <c>checks\charm-*.png</c> as it is put in and at each press of the overlay's key, six at most a
    /// launch (0.13.5: in a window the charm was not seen where it sits headless).</summary>
    [JsonPropertyName("debug_capture"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DebugCapture { get; set; }

    /// <summary>A test setting, off by default and not written: run on a game version this build is not for. Read by
    /// <see cref="Cairn.Mods.GameGate"/> before this class is; here so that a save keeps it.</summary>
    [JsonPropertyName(Cairn.Mods.GameGate.OverrideKey), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AllowUntestedGameVersion { get; set; }

    /// <summary>Draw the game under a Back's or a seek's cover (0.17.0, <see cref="DrawingOff"/>): false by default, so
    /// the game's scene is not drawn while the cover is up; true keeps drawing on, for a windowed comparison.</summary>
    [JsonPropertyName("draw_under_cover")] public bool DrawUnderCover { get; set; }

    /// <summary>English texts whatever the game's language (0.52.0; the Mods screen offers it where the mod has a translation).</summary>
    [JsonPropertyName("keep_english")] public bool KeepEnglish { get; set; }

    /// <summary>Shortcut mode (0.54.0, <see cref="ReplayShortcuts"/>): the arrow keys and Space, or a controller's sticks, control a replay.</summary>
    [JsonPropertyName("shortcut_mode")] public bool ShortcutMode { get; set; }

    /// <summary>With shortcut mode on: no overlay and no tape icon in a replay (<see cref="ReplayOverlay.NeverShown"/>).</summary>
    [JsonPropertyName("never_show_overlay")] public bool NeverShowOverlay { get; set; }

    private static PlaybackConfig? _current;

    public static PlaybackConfig Current => _current ??= Load();

    /// <summary>Raised whenever <see cref="SetSkin"/> changes the active overlay skin.</summary>
    public static event Action<OverlaySkin>? SkinChanged;

    /// <summary>The overlay's active skin, parsed from <see cref="OverlaySkinName"/>.</summary>
    [JsonIgnore] public OverlaySkin Skin => OverlaySkinInfo.Parse(OverlaySkinName);

    /// <summary>The overlay's key; F8 when the setting names no key.</summary>
    [JsonIgnore] public Key OverlayKeyCode => Enum.TryParse<Key>(OverlayKey, ignoreCase: true, out var k) && k != Key.None ? k : Key.F8;

    public const string FileName = "config.json";

    public static void SetSkin(OverlaySkin skin)
    {
        var current = Current;
        string want = skin.ToConfigValue();
        bool changed = !string.Equals(current.OverlaySkinName, want, StringComparison.OrdinalIgnoreCase);
        current.OverlaySkinName = want;
        Save();
        if (changed)
        {
            ModEntry.Log($"overlay skin: {skin.DisplayName()}");
            SkinChanged?.Invoke(skin);
        }
    }

    public static void SetShortcutMode(bool on)
    {
        Current.ShortcutMode = on;
        Save();
        ModEntry.Log($"shortcut mode: {(on ? "on" : "off")}");
    }

    public static void SetNeverShowOverlay(bool on)
    {
        Current.NeverShowOverlay = on;
        Save();
        ModEntry.Log($"never show the overlay: {(on ? "on" : "off")}");
    }

    public static void Save()
    {
        try
        {
            PlaybackStorage.Files.WriteText(FileName, JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            ModEntry.LogError("config.json: could not save: " + ex.Message);
        }
    }

    private static PlaybackConfig Load()
    {
        try
        {
            var files = PlaybackStorage.Files;
            if (files.Exists(FileName))
                return JsonSerializer.Deserialize<PlaybackConfig>(files.ReadText(FileName)) ?? new PlaybackConfig();
            var config = new PlaybackConfig();
            files.WriteText(FileName, JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true }));
            return config;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            ModEntry.LogError("config.json: " + ex.Message + "; the defaults are used.");
            return new PlaybackConfig();
        }
    }
}
