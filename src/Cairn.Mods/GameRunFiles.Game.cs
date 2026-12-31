#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using MegaCrit.Sts2.Core.Exceptions;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;

namespace Cairn.Mods
{
    /// <summary>
    /// The game's run history through the game's own store, as the files are and for each of its profiles, on any thread. The game gives a mod only
    /// the open profile's, and those read and written again.
    /// </summary>
    public class GameRunFiles
    {
        /// <summary>The game has three.</summary>
        private const int Count = 3;

        private static ISaveStore Store => (ISaveStore)AccessTools.Field(typeof(SaveManager), "_saveStore").GetValue(SaveManager.Instance)!;

        public IReadOnlyList<GameProfile> Profiles => Enumerable.Range(1, Count).Select(n => GameProfile.FromFolder(UserDataPathProvider.GetProfileDir(n))).Where(p => p != null).ToList()!;

        /// <summary>Empty also for a profile of the set (with or without mods) that isn't in use now.</summary>
        public IReadOnlyList<string> Names(GameProfile profile) => FolderOf(profile) is { } folder && Store.DirectoryExists(folder)
            ? Store.GetFilesInDirectory(folder).Where(n => n.EndsWith(".run", StringComparison.Ordinal)).ToList() : new List<string>();

        public byte[]? Read(GameProfile profile, string name)
        {
            if (FolderOf(profile) is not { } folder) return null;
            try { return Store.ReadFile(folder + "/" + name) is { } text ? new UTF8Encoding(false).GetBytes(text) : null; }
            catch (SaveException) { return null; }
        }

        private static string? FolderOf(GameProfile profile) =>
            UserDataPathProvider.GetProfileDir(profile.Number) == profile.Folder ? RunHistorySaveManager.GetHistoryPath(profile.Number) : null;
    }
}
