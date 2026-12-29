#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Cairn.Mods
{
    /// <summary>
    /// Where Cairn Sync keeps the tapes it brought from a server, in its own storage: <c>s/&lt;user&gt;/&lt;tape&gt;.cairn</c>, a folder for each user
    /// (short, as a name may have 72 characters), and <c>synced.json</c>, which says whose folder each of the game's profiles sees. Cairn Sync writes
    /// them; Cairn Playback reads them through <c>ModFiles.SiblingStorage</c>. Game-free.
    /// <code>{"version":1,"profiles":{"modded/profile1":"0a1b2c3d"}}</code>
    /// </summary>
    public static class SyncedTapes
    {
        public const string ModId = "CairnSync", MapName = "synced.json", Root = "s";
        private const int Version = 1;

        /// <summary>A user's folder. From a hash, as the ID comes from a server.</summary>
        public static string FolderOf(string userId) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(userId)), 0, 4).ToLowerInvariant();

        /// <summary>The folder the profile sees in Cairn Sync's storage. Null when it is not connected, or anything is not understood.</summary>
        public static string FolderFor(IModFiles sync, GameProfile profile)
        {
            if (sync == null || profile == null) return null;
            try
            {
                if (!(sync.Read(MapName) is byte[] bytes) || !(JsonNode.Parse(bytes) is JsonObject map) || !(map["version"] is JsonValue v) || !v.TryGetValue(out int version) || version != Version
                    || !(map["profiles"]?[profile.Folder] is JsonValue f) || !f.TryGetValue(out string folder) || folder.Length != 8 || !folder.All(char.IsAsciiHexDigitLower)) return null;
                return Root + "/" + folder;
            }
            catch (Exception e) when (e is JsonException || e is InvalidOperationException || e is ArgumentException || e is IOException || e is UnauthorizedAccessException) { return null; }
        }

        /// <summary>The tapes in it, as names in Cairn Sync's storage.</summary>
        public static List<string> Of(IModFiles sync, GameProfile profile) =>
            FolderFor(sync, profile) is string folder ? sync.List(folder).Where(n => n.EndsWith(TapeProfiles.TapeExtension, StringComparison.Ordinal)).ToList() : new List<string>();

        /// <summary>Writes the map if it says something else now.</summary>
        public static void Map(IModFiles sync, IEnumerable<(GameProfile Profile, string UserId)> connected)
        {
            var profiles = new JsonObject();
            foreach (var (profile, user) in connected.OrderBy(c => c.Profile.Folder, StringComparer.Ordinal)) profiles[profile.Folder] = FolderOf(user);
            byte[] map = Encoding.UTF8.GetBytes(new JsonObject { ["version"] = Version, ["profiles"] = profiles }.ToJsonString());
            if (sync.Read(MapName) is byte[] now && now.AsSpan().SequenceEqual(map)) return;
            sync.Write(MapName, map);
        }
    }
}
