using Godot;

namespace CairnPlayback;

/// <summary>
/// Playback's own folder in the game's user data (Workshop rule R5: a mod writes only to its own storage):
/// <c>cairn-playback/</c> with <c>tapes/</c> (copies of the tapes it reads; the user's files are only ever read once,
/// to copy them) and <c>checks/</c> (results of <see cref="CheckRun"/>). On v0.115+ this moves to the game's
/// <c>ModStorage</c> (design 3.3); v0.114 has none.
/// </summary>
internal static class WorkDir
{
    public const string Folder = "cairn-playback";

    public static string Root => Path.Combine(OS.GetUserDataDir(), Folder);

    public static string Sub(string name)
    {
        string dir = Path.Combine(Root, name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Copies a tape (and its <c>.tail</c> sidecar, when there is one) into <c>tapes/</c>; returns the copy.</summary>
    public static string CopyTape(string path)
    {
        string full = Path.GetFullPath(path);
        string dir = Sub("tapes");
        string copy = Path.Combine(dir, Path.GetFileName(full));
        if (!string.Equals(Path.GetFullPath(copy), full, StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(full, copy, overwrite: true);
            string tail = full + ".tail";
            if (File.Exists(tail)) File.Copy(tail, copy + ".tail", overwrite: true);
            else if (File.Exists(copy + ".tail")) File.Delete(copy + ".tail");
        }
        return copy;
    }
}
