#nullable disable
using System;
using System.Linq;
using System.Text.Json;

namespace Cairn.Mods
{
    /// <summary>
    /// Whether a Cairn mod runs on the game it finds itself in: only on the lines it is built
    /// and tested for (<c>CairnGameLines</c> in Cairn.Mods.props). The manifest's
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

        /// <param name="builtFor">The lines the mod is built for, oldest first.</param>
        /// <param name="running">The running game's version, or null when it can't be read.</param>
        /// <param name="allowUntested">Asked only when the mod would not run: the test setting.</param>
        public static GameGate Check(GameLine[] builtFor, string running, Func<bool> allowUntested)
        {
            GameLine? game = GameLine.Parse(running);
            if (game != null && builtFor.Contains(game.Value)) return new GameGate(true, null);
            string what = game == null || builtFor.Length == 0 ? "a version this build can't compare itself with"
                : game.Value.CompareTo(builtFor[^1]) > 0 ? "a newer version it was not tested on"
                : game.Value.CompareTo(builtFor[0]) < 0 ? "an older version it was not built for"
                : "a version it was not built for";
            string why = $"Built for game {Names(builtFor)}, but this game is {running ?? "unknown"}, {what}.";
            return allowUntested()
                ? new GameGate(true, $"{why} Running anyway: {OverrideKey} is on in config.json. Expect faults; this is for testing only.")
                : new GameGate(false, $"{why} Not started: no game code is patched. Install the release for this game version.");
        }

        /// <summary>The lines as a person reads them: <c>v0.111, v0.114 and v0.115</c>.</summary>
        public static string Names(GameLine[] lines) => lines.Length switch
        {
            0 => "unknown",
            1 => lines[0].ToString(),
            _ => string.Join(", ", lines.SkipLast(1).Select(l => l.ToString())) + " and " + lines[^1],
        };

        /// <summary>A build's lines from its text (<c>0.114 0.115</c>), oldest first.</summary>
        public static GameLine[] Lines(string text) => (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(GameLine.Parse).Where(l => l != null).Select(l => l.Value).OrderBy(l => l).ToArray();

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
