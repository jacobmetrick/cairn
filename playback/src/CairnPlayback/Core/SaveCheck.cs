#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

namespace CairnPlayback.Core
{
    /// <summary>
    /// A save or run history from a tape, checked before the game's own loader sees it (docs/SAFE-TO-OPEN.md section 4). The
    /// game trusts its saves: it runs a loop as often as a number in one says, makes a map grid of the size written there, and
    /// unpacks the map drawings without a limit. So the sizes, the counts the game loops over and the save's basic shape are checked
    /// here; whether this game has the models it names is the game side's question (<c>SaveModels</c>). The bounds are far above what
    /// 564 tapes hold, mods' included (<c>Playback.Check saves</c>). Game-free.
    /// </summary>
    public static class SaveCheck
    {
        public const int MaxValues = 500_000, MaxList = 20_000, MaxPlayers = 16, MaxActs = 100, MaxIdLength = 200, MaxSeed = 100;
        public const int MaxDrawingBytes = 16 << 20;

        /// <summary>Numbers the game loops over or allocates by, wherever they stand in a save.</summary>
        private static readonly Dictionary<string, int> Counts = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["current_upgrade_level"] = 1000, ["max_potion_slot_count"] = 1000, ["base_orb_slot_count"] = 1000,
            ["width"] = 1000, ["height"] = 1000, ["turn_number"] = 100_000,
        };

        /// <summary>Times the game shows as dates or durations; past the calendar's last second it throws.</summary>
        private static readonly HashSet<string> Times = new HashSet<string>(StringComparer.Ordinal) { "start_time", "save_time", "run_time", "win_time" };

        /// <summary>What <see cref="Problem"/> measured, for setting the bounds.</summary>
        public sealed class Measured
        {
            public int Values, LongestList, LongestString, Players, Acts, DrawingBytes, Depth;
            internal int Now;
            public Dictionary<string, long> Counts = new Dictionary<string, long>();
        }

        /// <summary>Why a run save (the game's <c>SerializableRun</c> as JSON) must not be loaded, or null.</summary>
        public static string Problem(string json, Measured measured = null) => Check(json, true, measured);

        /// <summary>The same for a run history entry (the game's <c>RunHistory</c> as JSON): sizes and counts alone.</summary>
        public static string HistoryProblem(string json, Measured measured = null) => Check(json, false, measured);

        private static string Check(string json, bool run, Measured m)
        {
            m ??= new Measured();
            m.Now = 0;
            try
            {
                using var doc = JsonDocument.Parse(json ?? "");
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) return "it is not a JSON object";
                return Walk(root, 0, m) ?? (run ? Run(root, m) : null);
            }
            catch (JsonException e) { return "it is not JSON the game reads (" + TapeText.Plain(e.Message, 120) + ")"; }
            catch (InvalidOperationException) { return "a string in it is not valid text"; }
        }

        private static string Walk(JsonElement e, int depth, Measured m)
        {
            if (++m.Now > MaxValues) return $"it holds more than {MaxValues} values";
            m.Values = Math.Max(m.Values, m.Now);
            m.Depth = Math.Max(m.Depth, depth);
            switch (e.ValueKind)
            {
                case JsonValueKind.Array:
                    int n = e.GetArrayLength();
                    m.LongestList = Math.Max(m.LongestList, n);
                    if (n > MaxList) return $"a list in it has {n} entries";
                    foreach (var item in e.EnumerateArray())
                        if (Walk(item, depth + 1, m) is string bad) return bad;
                    return null;
                case JsonValueKind.Object:
                    foreach (var p in e.EnumerateObject())
                    {
                        if (p.Value.ValueKind == JsonValueKind.Number && Counts.TryGetValue(p.Name, out int most))
                        {
                            if (!p.Value.TryGetInt64(out long v) || v < -1 || v > most) return $"its {p.Name} is {TapeText.Plain(p.Value.GetRawText(), 20)}";
                            if (v > m.Counts.GetValueOrDefault(p.Name)) m.Counts[p.Name] = v;
                        }
                        if (p.Value.ValueKind == JsonValueKind.Number && Times.Contains(p.Name) && (!p.Value.TryGetDouble(out double time) || time < -1 || time > 253402300799d)) return $"its {p.Name} is no time";
                        if (p.NameEquals("map_drawings") && p.Value.ValueKind == JsonValueKind.String && Drawings(p.Value, m) is string d) return d;
                        if (Walk(p.Value, depth + 1, m) is string bad) return bad;
                    }
                    return null;
                case JsonValueKind.String:
                    // Read once, so a broken escape is found here and not by whoever reads the save next.
                    m.LongestString = Math.Max(m.LongestString, e.GetString().Length);
                    return null;
                default: return null;
            }
        }

        /// <summary>The map drawings are base64 of a gzip stream, which the game unpacks whole.</summary>
        private static string Drawings(JsonElement e, Measured m)
        {
            if (!e.TryGetBytesFromBase64(out byte[] packed)) return "its map drawings are not base64";
            try
            {
                using var gzip = new GZipStream(new MemoryStream(packed), CompressionMode.Decompress);
                var buffer = new byte[1 << 16];
                int total = 0, n;
                while ((n = gzip.Read(buffer, 0, buffer.Length)) > 0)
                    if ((total += n) > MaxDrawingBytes) return $"its map drawings unpack to over {MaxDrawingBytes >> 20} MB";
                m.DrawingBytes = Math.Max(m.DrawingBytes, total);
                return null;
            }
            catch (InvalidDataException) { return "its map drawings do not unpack"; }
        }

        private static string Run(JsonElement root, Measured m)
        {
            if (!root.TryGetProperty("players", out var players) || players.ValueKind != JsonValueKind.Array || players.GetArrayLength() == 0) return "it has no players";
            int count = players.GetArrayLength();
            m.Players = Math.Max(m.Players, count);
            if (count > MaxPlayers) return $"it has {count} players";
            var ids = new HashSet<ulong>();
            foreach (var p in players.EnumerateArray())
            {
                if (p.ValueKind != JsonValueKind.Object) return "a player in it is not an object";
                if (!Text(p, "character_id", out _)) return "a player in it has no character";
                if (p.TryGetProperty("net_id", out var id) && (id.ValueKind != JsonValueKind.Number || !id.TryGetUInt64(out ulong net) || !ids.Add(net))) return "its players are not told apart";
                foreach (string list in new[] { "deck", "relics", "potions" })
                    if (p.TryGetProperty(list, out var items) && items.ValueKind is not (JsonValueKind.Array or JsonValueKind.Null)) return $"a player's {list} in it is not a list";
                foreach (string number in new[] { "current_hp", "max_hp", "gold" })
                    if (p.TryGetProperty(number, out var v) && (v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out _))) return $"a player's {number} in it is not a number";
            }
            if (!root.TryGetProperty("acts", out var acts) || acts.ValueKind != JsonValueKind.Array || acts.GetArrayLength() == 0) return "it has no acts";
            int actCount = acts.GetArrayLength();
            m.Acts = Math.Max(m.Acts, actCount);
            if (actCount > MaxActs) return $"it has {actCount} acts";
            int act = 0;
            if (root.TryGetProperty("current_act_index", out var index) && (index.ValueKind != JsonValueKind.Number || !index.TryGetInt32(out act)) || act < 0 || act >= actCount) return "its act is not one of its acts";
            if (!root.TryGetProperty("rng", out var rng) || rng.ValueKind != JsonValueKind.Object || !Text(rng, "seed", out string seed)) return "it has no seed";
            return PlainSeed(seed) ? null : "its seed is not a seed";
        }

        /// <summary>A seed is drawn by the game on labels that read markup: letters (of any script), digits and a few signs.</summary>
        public static bool PlainSeed(string seed) => seed.Length <= MaxSeed && seed.All(c => char.IsLetterOrDigit(c) || c is '_' or '-' or ' ' or '.' or '#' or '+' or ':' or '\'');

        private static bool Text(JsonElement e, string name, out string text)
        {
            text = e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            return text != null;
        }
    }
}
