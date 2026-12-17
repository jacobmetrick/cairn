#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Cairn.Tape;

namespace Cairn.Mods
{
    /// <summary>
    /// A mod's own storage (Workshop rule R5; Mega Crit's rule 5): the files under
    /// <c>user://{platform}/{userId}/mod_data/&lt;folder&gt;/data/</c>, named relative to that folder with <c>/</c>
    /// between subfolders, under the rules of the game's <c>ModStorage</c> (at most 72 characters, no segment starting
    /// with a dot). Two backends: <see cref="PlainModFiles"/> (plain files, for game builds without <c>ModStorage</c>,
    /// v0.114) and the game's <c>ModStorage</c> (v0.115 on, <c>ModFiles.Game.cs</c>). Both keep the same folder, so a
    /// player's files stay put across game builds. Failures throw <see cref="IOException"/>.
    /// </summary>
    public interface IModFiles
    {
        /// <summary>Where the files are, for messages: <c>mod_data/&lt;folder&gt;/data</c> (never a full path, which holds
        /// the OS user name and the account ID).</summary>
        string Label { get; }
        /// <summary>The file's bytes, or null when there is none.</summary>
        byte[] Read(string name);
        bool Exists(string name);
        /// <summary>Appends in place and makes the bytes durable before returning. Not all or nothing: a crash can leave
        /// part of <paramref name="data"/> at the end.</summary>
        void Append(string name, byte[] data);
        /// <summary>Replaces the whole file in one step (a reader sees the old or the new file, never a mix).</summary>
        void Write(string name, byte[] data);
        /// <summary>Deletes the file; nothing to delete is fine.</summary>
        void Delete(string name);
        /// <summary>Every file under <paramref name="folder"/> and its subfolders, as names (starting with
        /// <paramref name="folder"/> and <c>/</c>), sorted ordinally. Empty when there is no such folder.</summary>
        IReadOnlyList<string> List(string folder);
        /// <summary>Makes the subfolder (and its parents) if it is not there.</summary>
        void CreateFolder(string folder);
    }

    public static class ModFileNames
    {
        /// <summary>The game's limit for a name, <c>/</c> included.</summary>
        public const int MaxName = 72;

        /// <summary>
        /// The folder under <c>mod_data</c> that the game's <c>ModStorage</c> gives a mod (its
        /// <c>ModStorageRules.FolderNameFor</c>, v0.115): the id in lower case with anything but a-z, 0-9, <c>-</c> and
        /// <c>_</c> made <c>_</c>, at most 32 characters, then <c>-</c> and the first 8 bytes of the id's SHA-256 in hex.
        /// The same on every OS, so it has no folder-case problem on Linux.
        /// </summary>
        public static string FolderNameFor(string modId)
        {
            var sb = new StringBuilder();
            foreach (char c in modId.ToLowerInvariant())
            {
                if (sb.Length == 32) break;
                bool ok = c == '-' || c == '_' || (c >= '0' && c <= '9') || (c >= 'a' && c <= 'z');
                sb.Append(ok ? c : '_');
            }
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(modId));
            return sb + "-" + Convert.ToHexStringLower(hash, 0, 8);
        }

        /// <summary>Why the game's <c>ModStorage</c> would refuse <paramref name="name"/>, or null when it is fine (a subset
        /// of its rules, enough that a name this accepts is accepted there too for the names the mods make).</summary>
        public static string Check(string name)
        {
            if (string.IsNullOrEmpty(name)) return "the name is empty";
            if (name.Length > MaxName) return $"the name is longer than {MaxName} characters";
            foreach (string seg in name.Split('/'))
            {
                if (seg.Length == 0) return "a segment is empty";
                if (seg[0] == '.') return "a segment starts with a dot";
                if (seg.EndsWith(".", StringComparison.Ordinal) || seg.EndsWith(" ", StringComparison.Ordinal)) return "a segment ends with a dot or a space";
                foreach (char c in seg)
                    if (c < 32 || "<>:\"\\|?*".IndexOf(c) >= 0) return "the name has a character that is not allowed";
            }
            return null;
        }

        /// <summary>The game's temp name for an interrupted write (<c>.&lt;name&gt;.tmp</c>), removed when the storage is
        /// opened.</summary>
        public static string TempNameFor(string fileName) => "." + fileName + ".tmp";

        public static bool IsTempName(string fileName) =>
            fileName.Length > 5 && fileName.StartsWith(".", StringComparison.Ordinal) && fileName.EndsWith(".tmp", StringComparison.Ordinal);
    }

    /// <summary>
    /// <see cref="IModFiles"/> on plain files in one folder, with <c>ModStorage</c>'s names, writes and temp files: for
    /// game builds without <c>ModStorage</c> (v0.114), and for tests and tools.
    /// </summary>
    public sealed class PlainModFiles : IModFiles
    {
        private readonly string _dir;
        private readonly object _lock = new object();

        /// <param name="dir">The data folder (OS path).</param>
        /// <param name="label">For messages.</param>
        /// <param name="clear">Empty the folder first (the game's scratch storage, cleared at each start).</param>
        /// <param name="tidy">Delete the temp files an interrupted write left (as the game does when a mod's storage is
        /// opened). False for another mod's storage, which is only read.</param>
        public PlainModFiles(string dir, string label, bool clear = false, bool tidy = true)
        {
            _dir = Path.GetFullPath(dir);
            Label = label;
            try
            {
                if (clear && Directory.Exists(_dir)) Directory.Delete(_dir, true);
                else if (tidy && Directory.Exists(_dir))
                    foreach (string f in Directory.EnumerateFiles(_dir, ".*.tmp", SearchOption.AllDirectories))
                        if (ModFileNames.IsTempName(Path.GetFileName(f))) File.Delete(f);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { /* as the game: logged nowhere, harmless */ }
        }

        public string Label { get; }

        private string PathOf(string name)
        {
            string why = ModFileNames.Check(name);
            if (why != null) throw new IOException($"{Label}: refused '{name}': {why}");
            return Path.Combine(_dir, name.Replace('/', Path.DirectorySeparatorChar));
        }

        public byte[] Read(string name)
        {
            string p = PathOf(name);
            if (!File.Exists(p)) return null;
            using var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var b = new byte[fs.Length];
            fs.ReadExactly(b);
            return b;
        }

        public bool Exists(string name) => File.Exists(PathOf(name));

        public void Append(string name, byte[] data)
        {
            string p = PathOf(name);
            lock (_lock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(p));
                using var fs = new FileStream(p, FileMode.Append, FileAccess.Write, FileShare.Read);
                fs.Write(data, 0, data.Length);
                fs.Flush(true);
            }
        }

        public void Write(string name, byte[] data)
        {
            string p = PathOf(name);
            string tmp = Path.Combine(Path.GetDirectoryName(p), ModFileNames.TempNameFor(Path.GetFileName(p)));
            lock (_lock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(p));
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    fs.Write(data, 0, data.Length);
                    fs.Flush(true);
                }
                File.Move(tmp, p, true);
            }
        }

        public void Delete(string name)
        {
            string p = PathOf(name);
            lock (_lock)
            {
                if (!Directory.Exists(Path.GetDirectoryName(p))) return;
                File.Delete(p);
                File.Delete(Path.Combine(Path.GetDirectoryName(p), ModFileNames.TempNameFor(Path.GetFileName(p))));
            }
        }

        public void CreateFolder(string folder) => Directory.CreateDirectory(PathOf(folder));

        public IReadOnlyList<string> List(string folder)
        {
            string dir = PathOf(folder);
            var names = new List<string>();
            if (!Directory.Exists(dir)) return names;
            foreach (string f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                if (ModFileNames.IsTempName(Path.GetFileName(f))) continue;
                string name = folder + "/" + Path.GetRelativePath(dir, f).Replace(Path.DirectorySeparatorChar, '/');
                if (ModFileNames.Check(name) == null) names.Add(name);
            }
            names.Sort(StringComparer.Ordinal);
            return names;
        }
    }

    /// <summary>Another mod's <see cref="IModFiles"/> that only reads: a write, append, delete or new folder throws.</summary>
    public sealed class ReadOnlyModFiles : IModFiles
    {
        private readonly IModFiles _files;
        public ReadOnlyModFiles(IModFiles files) { _files = files; }
        public string Label => _files.Label;
        public byte[] Read(string name) => _files.Read(name);
        public bool Exists(string name) => _files.Exists(name);
        public IReadOnlyList<string> List(string folder) => _files.List(folder);
        private IOException Refused(string name) => new IOException($"{Label}: another mod's storage is only read ('{name}')");
        public void Append(string name, byte[] data) => throw Refused(name);
        public void Write(string name, byte[] data) => throw Refused(name);
        public void Delete(string name) => throw Refused(name);
        public void CreateFolder(string folder) => throw Refused(folder);
    }

    /// <summary>A folder of an <see cref="IModFiles"/> as the tape writer's storage: tape names are file names in it.</summary>
    public sealed class FolderTapeStorage : ITapeStorage
    {
        private readonly IModFiles _files;
        public string Folder { get; }

        public FolderTapeStorage(IModFiles files, string folder) { _files = files; Folder = folder; }

        public string NameOf(string fileName) => Folder + "/" + fileName;
        public byte[] Read(string name) => _files.Read(NameOf(name));
        public void Append(string name, byte[] data) => _files.Append(NameOf(name), data);
        public void WriteAtomic(string name, byte[] data) => _files.Write(NameOf(name), data);
        public void Delete(string name) => _files.Delete(NameOf(name));

        /// <summary>The file names directly in the folder that end in <paramref name="extension"/>.</summary>
        public List<string> Names(string extension) =>
            _files.List(Folder).Select(n => n.Substring(Folder.Length + 1))
                .Where(n => n.IndexOf('/') < 0 && n.EndsWith(extension, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    public static class ModFilesExtensions
    {
        public static string ReadText(this IModFiles files, string name)
        {
            byte[] b = files.Read(name);
            if (b == null) return null;
            var span = b.AsSpan();
            if (span.StartsWith(Encoding.UTF8.Preamble)) span = span.Slice(Encoding.UTF8.Preamble.Length);
            return Encoding.UTF8.GetString(span);
        }

        public static void WriteText(this IModFiles files, string name, string text) => files.Write(name, Encoding.UTF8.GetBytes(text ?? ""));
        public static void AppendText(this IModFiles files, string name, string text) => files.Append(name, Encoding.UTF8.GetBytes(text ?? ""));
    }

    /// <summary>
    /// Moves a mod's files from where it kept them before it used the game's storage folder (<c>mod_data/&lt;ModId&gt;/</c>,
    /// the id as written) into its <see cref="IModFiles"/>. Only the mod's own old folder is read. A file is copied
    /// with a whole-file write, read back and compared, and only then is the original deleted; a crash at any point
    /// leaves the original or a verified copy, and the next start goes on. A copy already there with the same bytes
    /// counts as verified; one with other bytes is left alone, and so is the original (logged).
    /// </summary>
    public static class LegacyMigration
    {
        public sealed class Result
        {
            public int Moved, AlreadyThere, Kept;
            public override string ToString() => $"{Moved} moved, {AlreadyThere} already there, {Kept} kept in the old folder";
        }

        /// <param name="legacyDir">The old folder (OS path).</param>
        /// <param name="folders">Its subfolders whose files (top level only) move into the same subfolder.</param>
        /// <param name="files">Its top-level files that move to the same name.</param>
        /// <param name="keepNewer">For these files, a copy already there with other bytes wins and the original is
        /// deleted (settings the mod rewrites itself).</param>
        public static Result Run(string legacyDir, IModFiles to, IEnumerable<string> folders, IEnumerable<string> files,
            Action<string> log, ICollection<string> keepNewer = null)
        {
            var r = new Result();
            if (!Directory.Exists(legacyDir)) return r;
            foreach (string folder in folders)
            {
                string dir = Path.Combine(legacyDir, folder);
                if (!Directory.Exists(dir)) continue;
                foreach (string f in Directory.GetFiles(dir).OrderBy(f => f, StringComparer.Ordinal))
                {
                    string fileName = Path.GetFileName(f);
                    if (fileName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
                    MoveOne(f, folder + "/" + fileName, to, r, log, false);
                }
                TryDeleteEmpty(dir);
            }
            foreach (string file in files)
            {
                string f = Path.Combine(legacyDir, file);
                if (File.Exists(f)) MoveOne(f, file, to, r, log, keepNewer != null && keepNewer.Contains(file));
            }
            TryDeleteEmpty(legacyDir);
            return r;
        }

        private static void MoveOne(string path, string name, IModFiles to, Result r, Action<string> log, bool keepNewer)
        {
            try
            {
                if (ModFileNames.Check(name) is string why) { r.Kept++; log($"moving {name}: not a name the game's storage takes ({why}); kept in the old folder"); return; }
                byte[] data = File.ReadAllBytes(path);
                byte[] there = to.Read(name);
                if (there != null && !there.AsSpan().SequenceEqual(data) && !keepNewer)
                {
                    r.Kept++;
                    log($"moving {name}: {to.Label} already has a different file of that name; both kept");
                    return;
                }
                if (there == null)
                {
                    to.Write(name, data);
                    byte[] back = to.Read(name);
                    if (back == null || !back.AsSpan().SequenceEqual(data))
                    {
                        r.Kept++;
                        log($"moving {name}: the copy did not read back the same; the original is kept");
                        return;
                    }
                    r.Moved++;
                }
                else r.AlreadyThere++;
                File.Delete(path);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                r.Kept++;
                log($"moving {name} failed, the original is kept: {e.GetType().Name}: {e.Message}");
            }
        }

        private static void TryDeleteEmpty(string dir)
        {
            try { if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { /* left for the player */ }
        }
    }
}
