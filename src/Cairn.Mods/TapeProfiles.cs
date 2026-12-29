#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Cairn.Mods
{
    /// <summary>
    /// Which of the game's profiles each tape was played on: <c>data/tape-profiles.json</c> in the Recorder's storage, outside
    /// <c>tapes/</c>, on this computer only (a profile means nothing elsewhere, so no tape holds it). The Recorder writes it; another
    /// Cairn mod reads it through <c>ModFiles.SiblingStorage</c>. Game-free.
    /// <code>{"version":1,"tapes":{"SEED_CHARACTER_IRONCLAD_1_1765400000.cairn":{"profile":1,"modded":true}}}</code>
    /// It holds a tape's file name, a number and a flag: no account ID, path or profile name.
    /// <para>
    /// Nothing can work an entry out again once the run's <c>.run</c> file is gone, so none is given up lightly: there is no limit on
    /// their number, an entry goes only with its tape, a file that is not understood is put aside and one that cannot be read now, or
    /// is from a newer version, is left as it is.
    /// </para>
    /// </summary>
    public static class TapeProfiles
    {
        public const string FileName = "tape-profiles.json";
        public const int Version = 1;
        public const string TapeExtension = ".cairn";

        private const int MaxAside = 1000;
        private static readonly object Lock = new object();
        private static readonly JsonDocumentOptions Options = new JsonDocumentOptions { MaxDepth = 16 };

        /// <summary>Where a file that is not understood is put.</summary>
        public static string AsideName(int n) => "tape-profiles.unreadable-" + n + ".json";

        // ------------------------------------------------------------------ reading

        /// <summary>Every tape's profile by the tape's file name. No storage, no file, one of a newer version or one that is not
        /// understood gives none, and an odd entry is left out: "not known". Never throws.</summary>
        public static Dictionary<string, GameProfile> LoadAll(IModFiles files)
        {
            var all = new Dictionary<string, GameProfile>(StringComparer.Ordinal);
            if (files == null) return all;
            try
            {
                if (Parse(files.Read(FileName), out var root) != State.Fine) return all;
                foreach (var entry in root["tapes"].AsObject())
                    if (ProfileOf(entry.Value) is GameProfile p) all[entry.Key] = p;
            }
            catch (Exception e) when (IsStorage(e)) { }
            return all;
        }

        /// <summary>One tape's profile, or null: not known.</summary>
        public static GameProfile Of(IModFiles files, string tapeName) =>
            tapeName != null && LoadAll(files).TryGetValue(tapeName, out var p) ? p : null;

        private enum State { Fine, Missing, NotUnderstood, Newer }

        private static State Parse(byte[] bytes, out JsonObject root)
        {
            root = null;
            if (bytes == null) return State.Missing;
            try
            {
                var span = new ReadOnlySpan<byte>(bytes);
                if (span.StartsWith(Encoding.UTF8.Preamble)) span = span.Slice(Encoding.UTF8.Preamble.Length);
                if (!(JsonNode.Parse(span, documentOptions: Options) is JsonObject o)) return State.NotUnderstood;
                if (!(o["version"] is JsonValue v) || !v.TryGetValue(out long version) || version < 1) return State.NotUnderstood;
                if (version > Version) return State.Newer;
                if (!(o["tapes"] is JsonObject tapes)) return State.NotUnderstood;
                _ = tapes.Count; // a name that is there twice throws here
                root = o;
                return State.Fine;
            }
            catch (Exception e) when (e is JsonException || e is ArgumentException || e is InvalidOperationException) { return State.NotUnderstood; }
        }

        private static GameProfile ProfileOf(JsonNode entry)
        {
            try
            {
                return entry is JsonObject o && o["profile"] is JsonValue n && n.TryGetValue(out int number)
                    && o["modded"] is JsonValue m && m.TryGetValue(out bool modded) ? GameProfile.Create(number, modded) : null;
            }
            catch (ArgumentException) { return null; } // a key that is there twice
        }

        // ------------------------------------------------------------------ writing (the Recorder)

        /// <summary>
        /// Notes the profile of a tape that recording has just started on; its file is there already. A new tape gets
        /// <paramref name="profile"/>, or none when that is null (an entry left from an earlier tape of the name goes). A resumed tape
        /// keeps the entry it has and gets one only when it has none. Entries whose tape is gone are dropped with the same write.
        /// Never throws: a failure is logged and leaves the file as it was. True when the file holds what it should.
        /// </summary>
        public static bool Note(IModFiles files, string tapesFolder, string tapeName, GameProfile profile, bool resumed, Action<string> log)
        {
            lock (Lock)
            {
                try
                {
                    byte[] bytes = files.Read(FileName);
                    // The game's storage gives null for a file it could not read, too.
                    if (bytes == null && files.Exists(FileName))
                    {
                        log(FileName + " could not be read now; it is left as it is, and this tape's profile is not noted.");
                        return false;
                    }
                    var state = Parse(bytes, out var root);
                    if (state == State.Newer)
                    {
                        log(FileName + " is from a newer version; it is left as it is, and this tape's profile is not noted.");
                        return false;
                    }
                    var known = state == State.Fine ? root["tapes"].AsObject() : null;
                    if (resumed && (profile == null || (known != null && ProfileOf(known[tapeName]) != null))) return true;
                    if (profile == null && (known == null || !known.ContainsKey(tapeName))) return true;

                    if (state == State.NotUnderstood && !PutAside(files, bytes, log)) return false;
                    if (known == null)
                    {
                        known = new JsonObject();
                        root = new JsonObject { ["version"] = Version, ["tapes"] = known };
                    }
                    if (profile == null) known.Remove(tapeName);
                    else known[tapeName] = new JsonObject { ["profile"] = profile.Number, ["modded"] = profile.Modded };
                    DropGone(files, tapesFolder, tapeName, known);
                    files.Write(FileName, Encoding.UTF8.GetBytes(root.ToJsonString()));
                    return true;
                }
                catch (Exception e) when (IsStorage(e))
                {
                    log("This tape's profile could not be noted in " + FileName + ": " + e.GetType().Name);
                    return false;
                }
            }
        }

        /// <summary>
        /// Drops the entries whose tape is gone. The game's storage lists nothing, or a part, when listing fails, and does not say so. So
        /// the list counts only when the tape just started is in it, and a tape it lacks is asked for by its name too.
        /// </summary>
        private static void DropGone(IModFiles files, string folder, string current, JsonObject known)
        {
            HashSet<string> there;
            try { there = new HashSet<string>(new FolderTapeStorage(files, folder).Names(TapeExtension), StringComparer.OrdinalIgnoreCase); }
            catch (Exception e) when (IsStorage(e)) { return; }
            if (!there.Contains(current)) return;
            var gone = new List<string>();
            try
            {
                foreach (var entry in known)
                    if (!there.Contains(entry.Key) && ModFileNames.Check(folder + "/" + entry.Key) == null && !files.Exists(folder + "/" + entry.Key)) gone.Add(entry.Key);
                if (gone.Count > 0 && !files.Exists(folder + "/" + current)) return;
            }
            catch (Exception e) when (IsStorage(e)) { return; }
            foreach (string name in gone) known.Remove(name);
        }

        /// <summary>Copies a file that is not understood to a free name and reads the copy back. False: the original must stay.</summary>
        private static bool PutAside(IModFiles files, byte[] bytes, Action<string> log)
        {
            for (int n = 1; n <= MaxAside; n++)
            {
                string name = AsideName(n);
                byte[] there = files.Read(name);
                bool same = there != null && there.AsSpan().SequenceEqual(bytes); // put aside before, and then the write failed
                if (!same && (there != null || files.Exists(name))) continue;
                if (!same) files.Write(name, bytes);
                if (!same && !(files.Read(name) is byte[] back && back.AsSpan().SequenceEqual(bytes))) break;
                log(FileName + " was not understood; it is kept as " + name + " and a new one is started.");
                return true;
            }
            log(FileName + " was not understood and could not be put aside; it is left as it is, and this tape's profile is not noted.");
            return false;
        }

        private static bool IsStorage(Exception e) => e is IOException || e is UnauthorizedAccessException;
    }
}
