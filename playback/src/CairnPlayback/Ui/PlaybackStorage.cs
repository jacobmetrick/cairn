using CairnPlayback.Core;
using Godot;
using MegaCrit.Sts2.Core.Saves;

namespace CairnPlayback;

/// <summary>
/// Playback's own storage for tapes the player imports (Workshop rule R5; design 3.3):
/// <c>user://{platform}/{userId}/mod_data/CairnPlayback/tapes</c>, the folder v0.115's <c>ModStorage.For("CairnPlayback")</c>
/// uses, reached through plain files so v0.114 (no <c>ModStorage</c>) has the same. The browser lists it first; the
/// working copies (<see cref="WorkDir"/>) and the generic <c>mod_data/*/tapes</c> scan are the other sources.
/// </summary>
internal static class PlaybackStorage
{
    public const string ModId = "CairnPlayback";
    private static string? _root;

    public static string Root => _root ??= ProjectSettings.GlobalizePath(UserDataPathProvider.GetAccountScopedBasePath("mod_data/" + ModId));

    /// <summary>Imported tapes.</summary>
    public static string TapesDir => Path.Combine(Root, "tapes");

    /// <summary>The account's <c>mod_data</c>, where every mod's own storage is.</summary>
    public static string ModDataDir => Path.GetDirectoryName(Root.TrimEnd('/', '\\')) ?? Root;

    /// <summary>The browser's sources, Playback's own first (the same tape found twice is listed from the first).</summary>
    public static List<ITapeSource> Sources() => new()
    {
        new FolderTapeSource(TapesDir, "imported", own: true),
        new ModDataTapeSource(ModDataDir, ModId),
        new FolderTapeSource(Path.Combine(WorkDir.Root, "tapes"), "Playback's copies", own: true),
    };

    /// <summary>
    /// Copies a tape (and its <c>.tail</c> sidecar) into the imported tapes, reading the original only; returns the copy.
    /// A file of the same name already there is replaced (a tape in progress keeps its name as it grows).
    /// </summary>
    public static string Import(string source)
    {
        if (!source.EndsWith(TapeShelf.Extension, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"not a {TapeShelf.Extension} tape");
        Directory.CreateDirectory(TapesDir);
        string target = Path.Combine(TapesDir, Path.GetFileName(source));
        if (Path.GetFullPath(source).Equals(Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)) return target;
        Copy(source, target);
        if (File.Exists(source + ".tail")) Copy(source + ".tail", target + ".tail");
        else if (File.Exists(target + ".tail")) File.Delete(target + ".tail");
        return target;
    }

    private static void Copy(string from, string to)
    {
        using var input = new FileStream(from, FileMode.Open, System.IO.FileAccess.Read, FileShare.ReadWrite);
        using var output = new FileStream(to, FileMode.Create, System.IO.FileAccess.Write);
        input.CopyTo(output);
    }
}
