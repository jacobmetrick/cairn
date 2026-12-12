using System.Text.Json;
using System.Text.Json.Serialization;
using Cairn.Mods;
using Godot;

namespace CairnPlayback;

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

    /// <summary>A test setting, off by default and not written: the top bar's charm logs where it sits and a picture of the
    /// window goes to <c>checks\charm-*.png</c> as it is put in and at each press of the overlay's key, six at most a
    /// launch (0.13.5: in a window the charm was not seen where it sits headless).</summary>
    [JsonPropertyName("debug_capture"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DebugCapture { get; set; }

    /// <summary>Draw the game under a Back's or a seek's cover (0.17.0, <see cref="DrawingOff"/>): false by default, so
    /// the game's scene is not drawn while the cover is up; true keeps drawing on, for a windowed comparison.</summary>
    [JsonPropertyName("draw_under_cover")] public bool DrawUnderCover { get; set; }

    private static PlaybackConfig? _current;

    public static PlaybackConfig Current => _current ??= Load();

    /// <summary>The overlay's key; F8 when the setting names no key.</summary>
    [JsonIgnore] public Key OverlayKeyCode => Enum.TryParse<Key>(OverlayKey, ignoreCase: true, out var k) && k != Key.None ? k : Key.F8;

    public const string FileName = "config.json";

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
