#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Cairn.Tape;

namespace Cairn.Mods
{
    /// <summary>
    /// Every read either mod makes of a file outside its own storage (Mega Crit's rule 5, Workshop rule R5: a mod reads
    /// and writes its own <c>ModStorage</c>, and game data through <c>ModHelper</c>). Each is a read the game has no
    /// supported API for (the list and why: <c>src/CLAUDE.md</c>, "Outside reads"), kept as narrow as it can be, and all
    /// of them go through here, so turning them off is one line (<see cref="OutsideFiles.Current"/> =
    /// <see cref="NoOutsideFiles"/>) once rule 5 is enforced. Nothing here writes.
    /// </summary>
    public interface IOutsideFiles
    {
        /// <summary>The first 16 bytes of SHA-256 of a file the game loaded for a mod (its DLL or PCK, or a DLL loaded from
        /// its folder): the mod inventory. Null when it is missing or not inside <paramref name="modFolder"/>.</summary>
        byte[] HashModFile(string modFolder, string path);

        /// <summary>A mod's manifest as text, for its declared config: <c>&lt;id&gt;.json</c> in its folder when there is
        /// one (the name the game's mods use), else the first top-level <c>.json</c> file there (at most 256 KiB, in ordinal
        /// order) that <paramref name="isManifest"/> takes. Null when there is none.</summary>
        string ReadManifest(string modFolder, string modId, Func<string, bool> isManifest);

        /// <summary>A file a mod's declared config names (<c>mod:</c> its folder, <c>user:</c> the game's user data folder),
        /// by a relative path that must stay inside <paramref name="root"/>, at most <paramref name="maxBytes"/>. Null when
        /// it is missing, too big or outside.</summary>
        string ReadDeclaredText(string root, string relativePath, long maxBytes);

        /// <summary>Marks a file the player chose (the game's file dialog, or a path the player put on the game's command
        /// line for a check) as readable by <see cref="ReadPicked"/>, with its <c>.tail</c> sidecar.</summary>
        void Pick(string path);

        /// <summary>The files with <paramref name="extension"/> directly in a folder the player put on the game's command
        /// line, sorted, each picked (<see cref="Pick"/>). Empty when there is no such folder.</summary>
        IReadOnlyList<string> PickFolder(string folder, string extension);

        /// <summary>Whether a picked file (or a picked tape's sidecar) is there.</summary>
        bool PickedExists(string path);

        /// <summary>A picked file's bytes (read shared: a recorder may still be writing it). Throws
        /// <see cref="UnauthorizedAccessException"/> for a file the player did not pick, and <see cref="InvalidDataException"/>, with
        /// nothing read, for one larger than <paramref name="maxBytes"/>.</summary>
        byte[] ReadPicked(string path, long maxBytes);
    }

    /// <summary>Where the mods get their <see cref="IOutsideFiles"/>.</summary>
    public static class OutsideFiles
    {
        /// <summary>Plain file reads today; <see cref="NoOutsideFiles"/> when rule 5 is enforced (then the mod inventory has
        /// no file hashes, declared config no manifest or file entries, and Playback imports nothing from outside).</summary>
        public static IOutsideFiles Current { get; set; } = new PlainOutsideFiles();
    }

    /// <summary><see cref="IOutsideFiles"/> on plain file reads, each kept to the one file it needs.</summary>
    public sealed class PlainOutsideFiles : IOutsideFiles
    {
        public const long MaxManifestBytes = 256 * 1024;
        private readonly HashSet<string> _picked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The full path of <paramref name="path"/> when it is inside <paramref name="root"/>, else null.</summary>
        public static string Inside(string root, string path)
        {
            if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(path)) return null;
            try
            {
                string r = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                string full = Path.GetFullPath(Path.Combine(root, path));
                return full.StartsWith(r, StringComparison.OrdinalIgnoreCase) ? full : null;
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException) { return null; }
        }

        private static byte[] ReadShared(string path, long maxBytes)
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length > maxBytes) throw new InvalidDataException($"the file is {(fs.Length + (1 << 20) - 1) >> 20} MB, more than a tape can be ({maxBytes >> 20} MB)");
            var b = new byte[fs.Length];
            fs.ReadExactly(b);
            return b;
        }

        public byte[] HashModFile(string modFolder, string path)
        {
            string full = Inside(modFolder, path);
            if (full == null || !File.Exists(full)) return null;
            using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
            return SHA256.HashData(stream)[..16];
        }

        public string ReadManifest(string modFolder, string modId, Func<string, bool> isManifest)
        {
            if (string.IsNullOrEmpty(modFolder) || !Directory.Exists(modFolder)) return null;
            string own = Inside(modFolder, modId + ".json");
            if (own != null && File.Exists(own))
                return new FileInfo(own).Length <= MaxManifestBytes && File.ReadAllText(own) is string text && isManifest(text) ? text : null;
            foreach (string f in Directory.EnumerateFiles(modFolder, "*.json", SearchOption.TopDirectoryOnly).OrderBy(f => f, StringComparer.Ordinal))
            {
                if (new FileInfo(f).Length > MaxManifestBytes) continue;
                string text = File.ReadAllText(f);
                if (isManifest(text)) return text;
            }
            return null;
        }

        public string ReadDeclaredText(string root, string relativePath, long maxBytes)
        {
            string full = Inside(root, relativePath);
            if (full == null) return null;
            var info = new FileInfo(full);
            if (!info.Exists || info.Length > maxBytes) return null;
            return File.ReadAllText(full);
        }

        private static string Full(string path)
        {
            try { return Path.GetFullPath(path); }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException) { return null; }
        }

        public void Pick(string path)
        {
            if (Full(path) is string full) lock (_picked) _picked.Add(full);
        }

        public IReadOnlyList<string> PickFolder(string folder, string extension)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return Array.Empty<string>();
            var files = Directory.EnumerateFiles(folder, "*" + extension, SearchOption.TopDirectoryOnly)
                .Where(f => f.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (string f in files) Pick(f);
            return files;
        }

        private bool IsPicked(string full)
        {
            lock (_picked)
                return _picked.Contains(full)
                       || (full.EndsWith(TapeFormat.TailSuffix, StringComparison.OrdinalIgnoreCase) && _picked.Contains(full[..^TapeFormat.TailSuffix.Length]));
        }

        public bool PickedExists(string path) => Full(path) is string full && IsPicked(full) && File.Exists(full);

        public byte[] ReadPicked(string path, long maxBytes)
        {
            string full = Full(path);
            if (full == null || !IsPicked(full)) throw new UnauthorizedAccessException("not a file the player picked; Playback reads no other file outside its storage");
            return ReadShared(full, maxBytes);
        }
    }

    /// <summary><see cref="IOutsideFiles"/> that reads nothing: for when rule 5 is enforced.</summary>
    public sealed class NoOutsideFiles : IOutsideFiles
    {
        public byte[] HashModFile(string modFolder, string path) => null;
        public string ReadManifest(string modFolder, string modId, Func<string, bool> isManifest) => null;
        public string ReadDeclaredText(string root, string relativePath, long maxBytes) => null;
        public void Pick(string path) { }
        public IReadOnlyList<string> PickFolder(string folder, string extension) => Array.Empty<string>();
        public bool PickedExists(string path) => false;
        public byte[] ReadPicked(string path, long maxBytes) => throw new UnauthorizedAccessException("reads outside the mod's storage are off");
    }
}
