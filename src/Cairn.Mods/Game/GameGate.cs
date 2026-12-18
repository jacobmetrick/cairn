#nullable disable
using System;
using System.Text.Json;

namespace Cairn.Mods
{
    /// <summary>A game version's line: its major and minor number. A patch release belongs to its line (v0.115.1 is
    /// v0.115). A value, not an enum, so a line nobody listed still compares (docs/design/game-versions.md).</summary>
    public readonly record struct GameLine(int Major, int Minor) : IComparable<GameLine>
    {
        /// <summary>The line of a version as the game or a build names it: <c>v0.115.0</c>, <c>0.115</c>. Null when it is not one.</summary>
        public static GameLine? Parse(string version)
        {
            string[] parts = (version ?? "").Trim().TrimStart('v', 'V').Split('.');
            return parts.Length >= 2 && Number(parts[0], out int major) && Number(parts[1], out int minor)
                ? new GameLine(major, minor) : null;
        }

        private static bool Number(string s, out int n) =>
            int.TryParse(s, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out n);

        public int CompareTo(GameLine other) => Major != other.Major ? Major.CompareTo(other.Major) : Minor.CompareTo(other.Minor);

        public override string ToString() => $"v{Major}.{Minor}";
    }

    /// <summary>
    /// Whether a Cairn mod runs on the game it finds itself in: only on the line it was built for. The manifest's
    /// <c>min_game_version</c> keeps a mod off older games alone; on a newer one every patch may still apply while the
    /// game behaves differently, and a tape recorded there can't be recorded again. <see cref="For"/> (the other half of
    /// this class) reads the running game; this half is game-free (the recorder's unit tests compile it).
    /// </summary>
    public sealed partial class GameGate
    {
        /// <summary>The test setting in each mod's <c>config.json</c> that lets it run on any game. Off by default, on no
        /// settings screen, and not in the file a mod writes.</summary>
        public const string OverrideKey = "allow_untested_game_version";

        public bool Runs { get; }

        /// <summary>For the log: why the mod does not run, or that it runs only by the test setting. Null when it simply runs.</summary>
        public string Message { get; }

        private GameGate(bool runs, string message) { Runs = runs; Message = message; }

        /// <param name="builtFor">The line the mod was built for (<c>Sts2GameTarget</c>).</param>
        /// <param name="running">The running game's version, or null when it can't be read.</param>
        /// <param name="allowUntested">Asked only when the mod would not run: the test setting.</param>
        public static GameGate Check(string builtFor, string running, Func<bool> allowUntested)
        {
            GameLine? built = GameLine.Parse(builtFor), game = GameLine.Parse(running);
            if (built != null && built == game) return new GameGate(true, null);
            string what = game == null || built == null ? "a version this build can't compare itself with"
                : game.Value.CompareTo(built.Value) > 0 ? "a newer version it was not tested on" : "an older version it was not built for";
            string why = $"Built for game {built?.ToString() ?? builtFor ?? "unknown"}, but this game is {running ?? "unknown"}, {what}.";
            return allowUntested()
                ? new GameGate(true, $"{why} Running anyway: {OverrideKey} is on in config.json. Expect faults; this is for testing only.")
                : new GameGate(false, $"{why} Not started: no game code is patched. Install the release for this game version.");
        }

        /// <summary>The test setting in a <c>config.json</c>'s text. False for anything but a plain <c>true</c>.</summary>
        public static bool OverrideIn(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return false;
            try
            {
                using var doc = JsonDocument.Parse(json);
                return doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty(OverrideKey, out var v) && v.ValueKind == JsonValueKind.True;
            }
            catch (JsonException) { return false; }
        }
    }
}
