using Cairn.Mods;
using CairnPlayback.Core;

namespace CairnPlayback;

/// <summary>
/// Playback's own storage (Workshop rule R5; design 3.3; Mega Crit's rule 5 asks mods to move to the game's
/// <c>ModStorage</c>), through <see cref="ModFiles"/>: the game's <c>ModStorage</c> on v0.115 and later, plain files in
/// the same folders on v0.114. <c>mod_data/cairnplayback-8a6aec4b9f503a61/data/</c> holds <c>tapes/</c> (imported
/// tapes), <c>shared/DATE/</c> (tapes downloaded from a link that day, 0.58.0), <c>checks/</c> (the checks' results) and <c>logs/</c> (each replay's log); its <c>scratch/</c>, emptied at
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

    /// <summary>
    /// Which Cairn mod holds <paramref name="seat"/>, its OS folder path (for clipboard copy on v0.114 — never log it),
    /// and its folder inside that mod's storage (<c>data/tapes</c> or <c>scratch/tapes</c>).
    /// </summary>
    public static (string ModId, string FolderPath, string SubPath) LocationOf(TapeRow seat)
    {
        if (string.Equals(seat.Source, "imported", StringComparison.Ordinal))
            return (ModId, TapesDirForPlayer, "data/" + TapesFolder);
        if (string.Equals(seat.Source, Downloaded, StringComparison.Ordinal))
        {
            string folder = seat.Path[(Files.Label.Length + 1)..seat.Path.LastIndexOf('/')];
            return (ModId, Path.Combine(ModFiles.ModDataDir, ModFileNames.FolderNameFor(ModId), "data", folder.Replace('/', Path.DirectorySeparatorChar)), "data/" + folder);
        }
        if (string.Equals(seat.Source, "Playback's copies", StringComparison.Ordinal))
            return (ModId, Path.Combine(ModFiles.ModDataDir, ModFileNames.FolderNameFor(ModId), "scratch", TapesFolder), "scratch/" + TapesFolder);
        if (string.Equals(seat.Source, Synced, StringComparison.Ordinal))
        {
            string folder = seat.Path[(ModFiles.LabelFor(SyncedTapes.ModId).Length + 1)..seat.Path.LastIndexOf('/')];
            return (SyncedTapes.ModId, Path.Combine(ModFiles.ModDataDir, ModFileNames.FolderNameFor(SyncedTapes.ModId), "data", folder.Replace('/', Path.DirectorySeparatorChar)), "data/" + folder);
        }
        return (RecorderModId, Path.Combine(ModFiles.ModDataDir, ModFileNames.FolderNameFor(RecorderModId), "data", TapesFolder), "data/" + TapesFolder);
    }

    /// <summary>The Cairn Recorder, whose tapes the browser lists: Cairn's own other mod, which opens its storage in its
    /// initializer (<see cref="ModFiles.SiblingStorage"/>).</summary>
    public const string RecorderModId = "CairnRecorder";

    /// <summary>
    /// The browser's sources, Playback's own first (the same tape found twice is listed from the first): the imports, the downloaded ones, the
    /// Recorder's tapes when the Recorder is loaded, those Cairn Sync brought for the open profile, and the working copies. No other mod's storage is listed: on v0.115
    /// the game's <c>ModStorage.For</c> of a mod that has not opened its storage yet makes it, which empties its
    /// <c>scratch/</c>, and the game has no call that reads a mod's storage, or tells whether it is open, without that.
    /// Tapes anywhere else come in by Import (the game's file dialog).
    /// </summary>
    public static List<ITapeSource> Sources()
    {
        var list = new List<ITapeSource>
        {
            new StoreTapeSource(Files, TapesFolder, "imported", own: true),
            new StoreTapeSource(Files, TapeLink.SharedFolder, Downloaded, own: true, subfolders: true),
        };
        if (ModFiles.SiblingStorage(RecorderModId) is { } recorder)
            list.Add(new StoreTapeSource(recorder, TapesFolder, recorder.Label.Split('/')[1] + "/tapes", own: false));
        // Tapes from the player's other computers: only those of the user the open profile is connected as, since several people can share this one.
        // Asked at every listing, as the profile can change in the main menu.
        if (ModFiles.SiblingStorage(SyncedTapes.ModId) is { } sync && SyncedTapes.FolderFor(sync, OpenProfile.Now(ModEntry.LogError)) is { } synced)
            list.Add(new StoreTapeSource(sync, synced, Synced, own: false));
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
    /// The whole tape is looked at first (<see cref="TapeVet"/>, docs/SAFE-TO-OPEN.md): one that can't be read, or holds a save the
    /// game must not load, is refused with nothing written.
    /// </summary>
    public static string Import(string source)
    {
        if (!source.EndsWith(TapeShelf.Extension, StringComparison.OrdinalIgnoreCase))
            throw Texts.Of("history.not_a_tape", TapeShelf.Extension).On(new InvalidDataException($"not a {TapeShelf.Extension} tape"));
        string copy = TapeFiles.CopyInto(source, Files, TapesFolder, (tape, tail) => TapeVet.Require(tape, tail, source));
        if (Aside.Forget(copy)) WriteAside();
        return copy;
    }

    private const string Downloaded = "downloaded", Synced = "synced";

    /// <summary>The working copies of tapes Cairn Sync brought, which <see cref="Sources"/> leaves out. No longer than <see cref="TapesFolder"/>, as a name may
    /// have 72 characters.</summary>
    public const string SyncedCopies = "sync";

    /// <summary>Whether the tape at this location is one Cairn Sync brought.</summary>
    public static bool IsSynced(string location) => location.StartsWith(ModFiles.LabelFor(SyncedTapes.ModId) + "/", StringComparison.Ordinal);

    /// <summary>The names of the tapes the player brought in, by Import or a link.</summary>
    public static List<string> Kept() => new[] { TapesFolder, TapeLink.SharedFolder }.SelectMany(f => Files.List(f)).Where(n => n.EndsWith(TapeShelf.Extension, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>Keeps a tape downloaded from <paramref name="link"/> in today's folder of the downloaded ones, looked at first as an import is;
    /// returns its location. It never replaces a file (<see cref="TapeLink.FileName"/>), and a tape imported or downloaded before
    /// under that name stays the one file it is. A name is taken in all their folders: the working copies share one.</summary>
    public static string Keep(Uri link, byte[] tape)
    {
        TapeVet.Require(tape, null, "a downloaded tape");
        var kept = Kept();
        string? Of(string file) => kept.FirstOrDefault(n => Path.GetFileName(n).Equals(file, StringComparison.OrdinalIgnoreCase));
        string file = TapeLink.FileName(link, tape, n => Of(n) is { } there ? Files.Read(there) : null);
        string name = Of(file) ?? TapeLink.FolderOf(DateTime.Now) + "/" + file;
        if (ModFileNames.Check(name) is string why) throw new InvalidDataException($"the file name does not fit the game's storage ({why})");
        if (!Files.Exists(name)) Files.Write(name, tape);
        string copy = TapeFiles.Locate(Files, name);
        if (Aside.Forget(copy)) WriteAside();
        return copy;
    }

    private static SetAside? _aside;

    /// <summary>The tapes Run History does not try again (<see cref="SetAside"/>).</summary>
    public static SetAside Aside
    {
        get
        {
            if (_aside != null) return _aside;
            string? json = null;
            try { json = Files.Read(SetAside.FileName) is { Length: < 1 << 20 } b ? System.Text.Encoding.UTF8.GetString(b) : null; }
            catch (IOException) { }
            return _aside = new SetAside($"{ModEntry.BuildLabel} on {GameBuild.RunningVersion}", json);
        }
    }

    /// <summary>Sets a tape aside and says so in the log, once.</summary>
    public static void PutAside(string location, long size, string why)
    {
        if (!Aside.Add(location, size, why)) return;
        ModEntry.LogError($"{Path.GetFileName(location)} is set aside, not tried again until it or Playback changes: {TapeText.Plain(why)}");
        WriteAside();
    }

    private static void WriteAside()
    {
        try { Files.WriteText(SetAside.FileName, Aside.ToJson()); }
        catch (IOException ex) { ModEntry.LogError($"{SetAside.FileName} not written: {ex.Message}"); }
    }
}
