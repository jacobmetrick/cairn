#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using MegaCrit.Sts2.Core.Saves;
#if STS2_0_115_OR_GREATER
using MegaCrit.Sts2.Core.Modding;
#endif

namespace Cairn.Mods
{
    /// <summary>
    /// A mod's storage on the game build it was compiled for (<c>Cairn.Mods.props</c> sets the symbols from
    /// <c>Sts2GameTarget</c>): the game's <c>ModStorage</c> from v0.115 on, plain files in the same folder before. The
    /// only place the two differ; the rest of each mod uses <see cref="IModFiles"/>.
    /// </summary>
    public static class ModFiles
    {
        private static readonly Dictionary<string, IModFiles> Data = new Dictionary<string, IModFiles>(StringComparer.Ordinal);
        private static readonly Dictionary<string, IModFiles> Scratches = new Dictionary<string, IModFiles>(StringComparer.Ordinal);
        private static string _modData;

        /// <summary>Which backend this build uses, for the log.</summary>
#if STS2_0_115_OR_GREATER
        public const string Backend = "the game's ModStorage";
#else
        public const string Backend = "plain files (this game build has no ModStorage)";
#endif

        /// <summary>The account's <c>mod_data</c> folder (OS path; never log it: it holds the account ID). Asked of Godot
        /// once: a write still running when the game exits cannot ask any more.</summary>
        public static string ModDataDir => _modData ??= ProjectSettings.GlobalizePath(UserDataPathProvider.GetAccountScopedBasePath("mod_data"));

        /// <summary>The folder a mod kept its files in before the game's storage folder (<c>mod_data/&lt;ModId&gt;</c>).</summary>
        public static string LegacyDir(string modId) => Path.Combine(ModDataDir, modId);

        public static string LabelFor(string modId) => "mod_data/" + ModFileNames.FolderNameFor(modId) + "/data";

        /// <summary>The mod's own storage (<c>mod_data/&lt;folder&gt;/data</c>).</summary>
        public static IModFiles For(string modId)
        {
            lock (Data)
            {
                if (Data.TryGetValue(modId, out var f)) return f;
#if STS2_0_115_OR_GREATER
                f = new GameModFiles(ModStorage.For(modId), LabelFor(modId));
#else
                f = new PlainModFiles(Path.Combine(ModDataDir, ModFileNames.FolderNameFor(modId), "data"), LabelFor(modId));
#endif
                Data[modId] = f;
                return f;
            }
        }

        /// <summary>The mod's temporary storage (<c>mod_data/&lt;folder&gt;/scratch</c>), emptied at each game start.</summary>
        public static IModFiles ScratchFor(string modId)
        {
            lock (Scratches)
            {
                if (Scratches.TryGetValue(modId, out var f)) return f;
                string label = "mod_data/" + ModFileNames.FolderNameFor(modId) + "/scratch";
#if STS2_0_115_OR_GREATER
                f = new GameModFiles(ModStorage.For(modId).Scratch, label);
#else
                f = new PlainModFiles(Path.Combine(ModDataDir, ModFileNames.FolderNameFor(modId), "scratch"), label, clear: true);
#endif
                Scratches[modId] = f;
                return f;
            }
        }

        /// <summary>
        /// Every other mod's storage, read only (Playback's tape browser looks for <c>tapes/</c> in each). Generic: no
        /// mod is named. From v0.115 on, the storage of each mod in the game's mod list, through <c>ModStorage</c>
        /// (a mod no longer in the list is not seen); before, every folder under <c>mod_data</c> with a <c>data</c>
        /// folder.
        /// </summary>
        public static IEnumerable<IModFiles> Others(string exceptModId)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal) { ModFileNames.FolderNameFor(exceptModId) };
#if STS2_0_115_OR_GREATER
            var mods = new List<string>();
            try
            {
                foreach (var mod in ModManager.Mods)
                    if (mod?.manifest?.id is string id && seen.Add(ModFileNames.FolderNameFor(id))) mods.Add(id);
            }
            catch (Exception e) when (e is InvalidOperationException || e is ArgumentException || e is IndexOutOfRangeException) { }
            foreach (string id in mods)
            {
                IModFiles f = null;
                try { f = new GameModFiles(ModStorage.For(id), LabelFor(id)); }
                catch (ArgumentException) { }
                if (f != null) yield return f;
            }
#else
            if (!Directory.Exists(ModDataDir)) yield break;
            var dirs = new List<string>(Directory.EnumerateDirectories(ModDataDir));
            dirs.Sort(StringComparer.Ordinal);
            foreach (string dir in dirs)
            {
                string name = Path.GetFileName(dir);
                string data = Path.Combine(dir, "data");
                if (!seen.Add(name) || !Directory.Exists(data)) continue;
                yield return new PlainModFiles(data, "mod_data/" + name + "/data", tidy: false);
            }
#endif
        }
    }

#if STS2_0_115_OR_GREATER
    /// <summary><see cref="IModFiles"/> on the game's <c>ModStorage</c> (v0.115 on). A refused or failed call (the game
    /// logs why, to its log and the mod's <c>log.txt</c>) throws here.</summary>
    public sealed class GameModFiles : IModFiles
    {
        private readonly ModStorage _s;
        public GameModFiles(ModStorage storage, string label) { _s = storage; Label = label; }
        public string Label { get; }

        private void Ok(bool done, string what, string name)
        {
            if (!done) throw new IOException($"{Label}: the game's ModStorage refused to {what} '{name}' (its log says why)");
        }

        public byte[] Read(string name) => _s.ReadBytes(name);
        public bool Exists(string name) => _s.Exists(name);
        public void Append(string name, byte[] data) => Ok(_s.AppendBytes(name, data), "append to", name);
        public void Write(string name, byte[] data) => Ok(_s.WriteBytes(name, data), "write", name);
        public void Delete(string name) => Ok(_s.Delete(name), "delete", name);
        public IReadOnlyList<string> List(string folder) => _s.List(folder);
        public void CreateFolder(string folder) => Ok(_s.CreateFolder(folder), "create the folder", folder);
    }
#endif
}
