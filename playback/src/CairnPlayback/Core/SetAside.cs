#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace CairnPlayback.Core
{
    /// <summary>
    /// Tapes that could not be read or drawn, set aside (docs/SAFE-TO-OPEN.md section 3): Run History doesn't try them again at each
    /// opening. The file stays where it is; a tape is tried again when it changed (a growing tape) or when
    /// <see cref="Build"/> did (another Playback or game may read it). Game-free; kept as JSON in Playback's storage. <see cref="Why"/> is
    /// also asked in the background, while the tapes are listed.
    /// </summary>
    public sealed class SetAside
    {
        public const string FileName = "aside.json";
        public const int Most = 500;

        private readonly Dictionary<string, string> _why = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>The Playback and game versions the list is for.</summary>
        public string Build { get; }

        public SetAside(string build, string json = null)
        {
            Build = build ?? "";
            if (string.IsNullOrEmpty(json)) return;
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.GetProperty("build").GetString() != Build) return;
                foreach (var p in doc.RootElement.GetProperty("tapes").EnumerateObject().Take(Most)) _why[p.Name] = p.Value.GetString() ?? "";
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException) { _why.Clear(); }
        }

        private static string Key(string location, long size) => location + "|" + size;

        public int Count => _why.Count;

        /// <summary>Why the tape is set aside, or null.</summary>
        public string Why(string location, long size) { lock (_why) return _why.GetValueOrDefault(Key(location, size)); }

        /// <summary>Sets a tape aside; true when it was not yet (the list is to be written).</summary>
        public bool Add(string location, long size, string why)
        {
            string key = Key(location, size);
            lock (_why)
            {
                if (_why.ContainsKey(key) || _why.Count >= Most) return false;
                _why[key] = TapeText.Plain(why);
                return true;
            }
        }

        /// <summary>A tape imported again gets another try.</summary>
        public bool Forget(string location)
        {
            lock (_why)
            {
                var keys = _why.Keys.Where(k => k.StartsWith(location + "|", StringComparison.Ordinal)).ToList();
                foreach (string k in keys) _why.Remove(k);
                return keys.Count > 0;
            }
        }

        public string ToJson() { lock (_why) return JsonSerializer.Serialize(new { build = Build, tapes = _why }); }
    }
}
