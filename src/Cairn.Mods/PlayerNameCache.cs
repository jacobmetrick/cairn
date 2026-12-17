#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Cairn.Mods
{
    /// <summary>
    /// Local-only cache of co-op player display names keyed by run (<c>seed|startTime</c>) and stand-in player number
    /// (<c>1, 2, 3...</c>). Stored in the Recorder's own <c>data/names.json</c> (outside <c>tapes/</c>, never inside a
    /// <c>.cairn</c> tape, never uploaded or shared, and never holding Steam IDs or account IDs).
    /// <para>
    /// Lets Playback show real names locally before a run finishes (when no <c>.run</c> exists yet), for branched tapes,
    /// when a <c>.run</c> was deleted, or when Steam is offline / does not resolve a non-friend teammate's name.
    /// </para>
    /// </summary>
    public static class PlayerNameCache
    {
        public const string FileName = "names.json";
        public const int MaxRuns = 500;
        public const int MaxNameLength = 32;
        public const int MaxFileBytes = 1024 * 1024;

        private const ulong AccountIdFrom = 1UL << 32;
        private const ulong SteamFirst = 76561197960265728UL;
        private const ulong SteamEnd = SteamFirst + (1UL << 32);
        private static readonly Regex Digits = new Regex(@"[0-9]{10,20}", RegexOptions.Compiled);

        public static string RunKey(string seed, long startTime) =>
            string.IsNullOrEmpty(seed) || startTime <= 0
                ? null
                : seed + "|" + startTime.ToString(CultureInfo.InvariantCulture);

        /// <summary>
        /// Sanitizes a player display name for plain-text storage/display (strips control, line-break and bidi/format
        /// characters; trims; caps at <see cref="MaxNameLength"/>). Returns null if empty, if it equals the player's
        /// numeric <paramref name="realId"/>, if it parses as an account ID (&gt;= 2^32), or if it embeds a SteamID64.
        /// </summary>
        public static string CleanName(string raw, ulong realId = 0)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var sb = new StringBuilder(Math.Min(raw.Length, MaxNameLength));
            foreach (char c in raw)
            {
                if (sb.Length >= MaxNameLength) break;
                if (c < 0x20 || c == 0x7F) continue;
                var cat = CharUnicodeInfo.GetUnicodeCategory(c);
                if (cat == UnicodeCategory.Control || cat == UnicodeCategory.Format || cat == UnicodeCategory.Surrogate
                    || cat == UnicodeCategory.LineSeparator || cat == UnicodeCategory.ParagraphSeparator)
                    continue;
                sb.Append(c);
            }
            string s = sb.ToString().Trim();
            if (s.Length == 0) return null;
            if (realId > 0 && string.Equals(s, realId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))
                return null;
            if (ulong.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out ulong num) && num >= AccountIdFrom)
                return null;
            foreach (Match m in Digits.Matches(s))
                if (ulong.TryParse(m.Value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong v) && v >= SteamFirst && v < SteamEnd)
                    return null;
            return s;
        }

        /// <summary>Reads all cached runs from <paramref name="files"/> (or an empty map when missing/unreadable).</summary>
        public static Dictionary<string, Dictionary<ulong, string>> LoadAll(IModFiles files)
        {
            var result = new Dictionary<string, Dictionary<ulong, string>>(StringComparer.Ordinal);
            if (files == null) return result;
            try
            {
                if (!files.Exists(FileName)) return result;
                byte[] bytes = files.Read(FileName);
                if (bytes == null || bytes.Length == 0 || bytes.Length > MaxFileBytes) return result;
                var root = JsonNode.Parse(bytes, documentOptions: new JsonDocumentOptions { MaxDepth = 16 }) as JsonObject;
                if (root?["runs"] is not JsonObject runs) return result;
                foreach (var entry in runs)
                {
                    if (entry.Value is not JsonObject rec || rec["names"] is not JsonObject namesObj) continue;
                    var map = new Dictionary<ulong, string>();
                    foreach (var kv in namesObj)
                    {
                        if (!ulong.TryParse(kv.Key, NumberStyles.None, CultureInfo.InvariantCulture, out ulong standIn) || standIn == 0 || standIn >= AccountIdFrom)
                            continue;
                        if (kv.Value is JsonValue val && val.TryGetValue<string>(out string text))
                        {
                            string clean = CleanName(text);
                            if (clean != null) map[standIn] = clean;
                        }
                    }
                    if (map.Count > 0) result[entry.Key] = map;
                }
            }
            catch (Exception e) when (e is IOException || e is JsonException || e is ArgumentException || e is InvalidOperationException) { }
            return result;
        }

        /// <summary>Looks up the cached stand-in -&gt; name map for one run, or null.</summary>
        public static Dictionary<ulong, string> Lookup(IModFiles files, string seed, long startTime)
        {
            string key = RunKey(seed, startTime);
            if (key == null) return null;
            var all = LoadAll(files);
            return all.TryGetValue(key, out var map) ? map : null;
        }

        /// <summary>
        /// Merges <paramref name="standInNames"/> into <c>names.json</c> for <paramref name="seed"/>/<paramref name="startTime"/>,
        /// sanitizing every name, rejecting raw account IDs, and pruning oldest runs past <see cref="MaxRuns"/>.
        /// Never throws on storage failure; returns false when nothing was written.
        /// </summary>
        public static bool Save(IModFiles files, string seed, long startTime, IReadOnlyDictionary<ulong, string> standInNames, long? nowUnix = null)
        {
            string key = RunKey(seed, startTime);
            if (files == null || key == null || standInNames == null || standInNames.Count == 0) return false;

            var cleanNew = new Dictionary<ulong, string>();
            foreach (var kv in standInNames)
            {
                if (kv.Key == 0 || kv.Key >= AccountIdFrom) continue;
                string clean = CleanName(kv.Value);
                if (clean != null) cleanNew[kv.Key] = clean;
            }
            if (cleanNew.Count == 0) return false;

            long now = nowUnix ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var entries = new Dictionary<string, (long Updated, Dictionary<ulong, string> Names)>(StringComparer.Ordinal);
            try
            {
                if (files.Exists(FileName))
                {
                    byte[] existing = files.Read(FileName);
                    if (existing != null && existing.Length > 0 && existing.Length <= MaxFileBytes)
                    {
                        var root = JsonNode.Parse(existing, documentOptions: new JsonDocumentOptions { MaxDepth = 16 }) as JsonObject;
                        if (root?["runs"] is JsonObject runs)
                        {
                            foreach (var e in runs)
                            {
                                if (e.Value is not JsonObject rec || rec["names"] is not JsonObject namesObj) continue;
                                long updated = rec["updated"] is JsonValue uv && uv.TryGetValue<long>(out long u) ? u : 0;
                                var map = new Dictionary<ulong, string>();
                                foreach (var kv in namesObj)
                                {
                                    if (!ulong.TryParse(kv.Key, NumberStyles.None, CultureInfo.InvariantCulture, out ulong standIn) || standIn == 0 || standIn >= AccountIdFrom)
                                        continue;
                                    if (kv.Value is JsonValue v && v.TryGetValue<string>(out string text))
                                    {
                                        string c = CleanName(text);
                                        if (c != null) map[standIn] = c;
                                    }
                                }
                                if (map.Count > 0) entries[e.Key] = (updated, map);
                            }
                        }
                    }
                }
            }
            catch (Exception e) when (e is IOException || e is JsonException || e is ArgumentException || e is InvalidOperationException) { }

            if (!entries.TryGetValue(key, out var cur))
                cur = (now, new Dictionary<ulong, string>());
            bool changed = !entries.ContainsKey(key);
            foreach (var kv in cleanNew)
            {
                if (!cur.Names.TryGetValue(kv.Key, out string prev) || !string.Equals(prev, kv.Value, StringComparison.Ordinal))
                {
                    cur.Names[kv.Key] = kv.Value;
                    changed = true;
                }
            }
            if (!changed) return false;
            entries[key] = (now, cur.Names);

            // Prune oldest runs if over cap.
            if (entries.Count > MaxRuns)
            {
                foreach (var drop in entries.OrderBy(e => e.Value.Updated).ThenBy(e => e.Key, StringComparer.Ordinal).Take(entries.Count - MaxRuns).Select(e => e.Key).ToList())
                    entries.Remove(drop);
            }

            var runsOut = new JsonObject();
            foreach (var e in entries.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                var namesOut = new JsonObject();
                foreach (var kv in e.Value.Names.OrderBy(p => p.Key))
                    namesOut[kv.Key.ToString(CultureInfo.InvariantCulture)] = kv.Value;
                runsOut[e.Key] = new JsonObject
                {
                    ["updated"] = e.Value.Updated,
                    ["names"] = namesOut,
                };
            }
            var doc = new JsonObject
            {
                ["version"] = 1,
                ["runs"] = runsOut,
            };
            byte[] encoded = Encoding.UTF8.GetBytes(doc.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
            try
            {
                files.Write(FileName, encoded);
                return true;
            }
            catch (IOException) { return false; }
        }
    }
}
