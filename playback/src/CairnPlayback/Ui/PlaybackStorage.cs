using Cairn.Mods;
using CairnPlayback.Core;

namespace CairnPlayback;

/// <summary>
/// Playback's own storage (Workshop rule R5; design 3.3; Mega Crit's rule 5 asks mods to move to the game's
/// <c>ModStorage</c>), through <see cref="ModFiles"/>: the game's <c>ModStorage</c> on v0.115 and later, plain files in
/// the same folders on v0.114. <c>mod_data/cairnplayback-8a6aec4b9f503a61/data/</c> holds <c>tapes/</c> (imported
/// tapes), <c>checks/</c> (the checks' results) and <c>logs/</c> (each replay's log); its <c>scratch/</c>, emptied at
/// each game start, holds <c>tapes/</c>, the working copies a replay reads (<see cref="TapeFiles"/>). Playback before
/// 0.14.0 kept imports in <c>mod_data/CairnPlayback/tapes</c> (<see cref="Migrate"/> moves them) and the rest in
/// <c>user://cairn-playback/</c> (left alone: the old world's Playback uses that folder too).
/// </summary>
internal static class PlaybackStorage
{
    public const string ModId = "CairnPlayback";
    public const string TapesFolder = "tapes";

    private static IModFiles? _files, _scratch;

    public static IModFiles Files => _files ??= ModFiles.For(ModId);
    public static IModFiles Scratch => _scratch ??= ModFiles.ScratchFor(ModId);

    /// <summary>The imported tapes' folder as an OS path, only for the browser's Copy path (the player's clipboard).</summary>
    public static string TapesDirForPlayer =>
        Path.Combine(ModFiles.ModDataDir, ModFileNames.FolderNameFor(ModId), "data", TapesFolder);

    /// <summary>The browser's sources, Playback's own first (the same tape found twice is listed from the first).</summary>
    public static List<ITapeSource> Sources()
    {
        var list = new List<ITapeSource> { new StoreTapeSource(Files, TapesFolder, "imported", own: true) };
        foreach (var other in ModFiles.Others(ModId)) list.Add(new StoreTapeSource(other, TapesFolder, other.Label.Split('/')[1] + "/tapes", own: false));
        list.Add(new StoreTapeSource(Scratch, TapesFolder, "Playback's copies", own: true));
        return list;
    }

    /// <summary>Moves the imports and <c>config.json</c> (0.13.3) of Playback before 0.14.0
    /// (<c>mod_data/CairnPlayback/</c>, this mod's own old folder) into <see cref="Files"/>, each copy verified before
    /// its original goes; a <c>config.json</c> already there wins.</summary>
    public static void Migrate()
    {
        var r = LegacyMigration.Run(ModFiles.LegacyDir(ModId), Files, new[] { TapesFolder }, new[] { PlaybackConfig.FileName },
            m => ModEntry.LogError("Moving the old folder's files: " + m), keepNewer: new[] { PlaybackConfig.FileName });
        if (r.Moved + r.AlreadyThere + r.Kept > 0) ModEntry.Log($"Moved the files of mod_data/{ModId} to {Files.Label}: {r}.");
    }

    /// <summary>
    /// Copies a tape (and its <c>.tail</c> sidecar) into the imported tapes, reading the original only; returns the
    /// copy's location. A file of the same name already there is replaced (a tape in progress keeps its name as it grows).
    /// </summary>
    public static string Import(string source)
    {
        if (!source.EndsWith(TapeShelf.Extension, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"not a {TapeShelf.Extension} tape");
        return TapeFiles.CopyInto(source, Files, TapesFolder);
    }
}
