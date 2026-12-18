#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Godot;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Saves;

namespace Cairn.Mods
{
    /// <summary>
    /// A mod's storage on the game it runs in (<see cref="GameHas.ModStorage"/>): the game's <c>ModStorage</c> from v0.115 on, plain files in the same folder before. The
    /// only place the two differ; the rest of each mod uses <see cref="IModFiles"/>.
    /// </summary>
    public static class ModFiles
    {
        private static readonly Dictionary<string, IModFiles> Data = new Dictionary<string, IModFiles>(StringComparer.Ordinal);
        private static readonly Dictionary<string, IModFiles> Scratches = new Dictionary<string, IModFiles>(StringComparer.Ordinal);
        private static string _modData;

        /// <summary>Which backend is used, for the log.</summary>
        public static string Backend => GameHas.ModStorage ? "the game's ModStorage" : "plain files (this game version has no ModStorage)";
        public static bool CanShowFolder => GameHas.ModStorage;

        /// <summary>
        /// Opens a Cairn mod's storage folder in the OS file manager through the game's <c>ModStorage.ShowFolder</c>
        /// (v0.115 and later; starts no program of our own). Returns false on older builds or if the mod is not loaded.
        /// Only call for Cairn's own mods (<c>CairnPlayback</c>, <c>CairnRecorder</c>).
        /// </summary>
        public static bool TryShowFolder(string modId)
        {
            return GameHas.ModStorage && IsLoaded(modId) && GameModFiles.ShowFolder(modId);
        }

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
                f = GameHas.ModStorage
                    ? GameModFiles.Open(modId, LabelFor(modId))
                    : new PlainModFiles(Path.Combine(ModDataDir, ModFileNames.FolderNameFor(modId), "data"), LabelFor(modId));
                Data[modId] = f;
                return f;
            }
        }

        /// <summary>
        /// Reads one file from the mod's own storage without creating or tidying anything on builds without
        /// <c>ModStorage</c>. On v0.115+, uses <see cref="For"/> (the game has no call to read a mod's
        /// <c>ModStorage</c> without opening it).
        /// </summary>
        public static string ReadOwnTextIfPresent(string modId, string name)
        {
            if (GameHas.ModStorage) return For(modId).ReadText(name);
            string data = Path.Combine(ModDataDir, ModFileNames.FolderNameFor(modId), "data");
            return Directory.Exists(data) ? new PlainModFiles(data, LabelFor(modId), tidy: false).ReadText(name) : null;
        }

        /// <summary>The mod's temporary storage (<c>mod_data/&lt;folder&gt;/scratch</c>), emptied at each game start.</summary>
        public static IModFiles ScratchFor(string modId)
        {
            lock (Scratches)
            {
                if (Scratches.TryGetValue(modId, out var f)) return f;
                string label = "mod_data/" + ModFileNames.FolderNameFor(modId) + "/scratch";
                f = GameHas.ModStorage
                    ? GameModFiles.OpenScratch(modId, label)
                    : new PlainModFiles(Path.Combine(ModDataDir, ModFileNames.FolderNameFor(modId), "scratch"), label, clear: true);
                Scratches[modId] = f;
                return f;
            }
        }

        /// <summary>
        /// Another Cairn mod's storage, read only (Playback's tape browser lists the Recorder's tapes), or null when that
        /// mod is not loaded (or, before v0.115, has no folder yet). Only for a mod that opens its own storage in its
        /// initializer, as Cairn's mods do: from v0.115 on <c>ModStorage.For</c> then hands back the object that mod made,
        /// so nothing is created and nothing changes. Never call it for any other mod: the first <c>ModStorage.For</c> of a
        /// mod in a launch empties that mod's <c>scratch/</c> and removes its temp files, and the game has no call that
        /// reads a mod's storage without making it (nor one that says whether it is made). So no other mod's storage is
        /// read, on either game build.
        /// </summary>
        public static IModFiles SiblingStorage(string modId)
        {
            if (!IsLoaded(modId)) return null;
            if (GameHas.ModStorage)
            {
                try { return new ReadOnlyModFiles(GameModFiles.Open(modId, LabelFor(modId))); }
                catch (ArgumentException) { return null; }
            }
            string data = Path.Combine(ModDataDir, ModFileNames.FolderNameFor(modId), "data");
            return Directory.Exists(data) ? new ReadOnlyModFiles(new PlainModFiles(data, LabelFor(modId), tidy: false)) : null;
        }

        /// <summary>Whether the game loaded a mod of this id (its mod list, <c>ModManager.GetLoadedMods</c>).</summary>
        public static bool IsLoaded(string modId)
        {
            try
            {
                foreach (var mod in ModManager.GetLoadedMods())
                    if (string.Equals(mod?.manifest?.id, modId, StringComparison.Ordinal)) return true;
            }
            catch (Exception e) when (e is InvalidOperationException || e is ArgumentException || e is IndexOutOfRangeException) { }
            return false;
        }
    }

    /// <summary><see cref="IModFiles"/> on the game's <c>ModStorage</c>. A refused or failed call (the game
    /// logs why, to its log and the mod's <c>log.txt</c>) throws here.</summary>
    [GameNeeds(nameof(GameHas.ModStorage))]
    public sealed class GameModFiles : IModFiles
    {
        private readonly ModStorage _s;
        private GameModFiles(ModStorage storage, string label) { _s = storage; Label = label; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static IModFiles Open(string modId, string label) => new GameModFiles(ModStorage.For(modId), label);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static IModFiles OpenScratch(string modId, string label) => new GameModFiles(ModStorage.For(modId).Scratch, label);

        /// <summary>Opens a mod's folder in the OS file manager; false when the game has no storage for that mod.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool ShowFolder(string modId)
        {
            try { ModStorage.For(modId).ShowFolder(); return true; }
            catch (ArgumentException) { return false; }
        }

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
}
