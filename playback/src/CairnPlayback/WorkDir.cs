using Cairn.Mods;
using CairnPlayback.Core;

namespace CairnPlayback;

/// <summary>
/// Where a tape is, as one string (a "location"): <c>mod_data/&lt;folder&gt;/data/&lt;name&gt;</c> (or <c>.../scratch/...</c>)
/// for a file in a mod's storage (<see cref="IModFiles"/>, its label then the name), else an OS path (a file the player
/// picked in the import dialog, or a test's <c>--cairn-check</c> argument: <c>OutsideFiles.Current.Pick</c>), which is
/// only ever read, to copy it. A
/// location shows no OS user name or account ID, and <see cref="Path.GetFileName(string)"/> gives the tape's file name.
/// </summary>
internal static class TapeFiles
{
    private static readonly Dictionary<string, IModFiles> Stores = new(StringComparer.Ordinal);

    public static string Locate(IModFiles files, string name)
    {
        lock (Stores) Stores[files.Label] = files;
        return files.Label + "/" + name;
    }

    private static bool TryStore(string location, out IModFiles files, out string name)
    {
        lock (Stores)
            foreach (var (label, f) in Stores)
                if (location.Length > label.Length + 1 && location.StartsWith(label + "/", StringComparison.Ordinal))
                {
                    files = f;
                    name = location[(label.Length + 1)..];
                    return true;
                }
        files = null!;
        name = "";
        return false;
    }

    public static byte[] Read(string location) =>
        TryStore(location, out var f, out string n) ? f.Read(n) ?? throw new FileNotFoundException($"no {n} in {f.Label}") : ReadOutside(location);

    public static byte[]? ReadTail(string location)
    {
        string tail = location + Cairn.Tape.TapeFormat.TailSuffix;
        // A downloaded tape's name can fill the storage's length: no sidecar fits it, and it never has one.
        if (TryStore(tail, out var f, out string n)) return ModFileNames.Check(n) == null ? f.Read(n) : null;
        return OutsideFiles.Current.PickedExists(tail) ? ReadOutside(tail) : null;
    }

    /// <summary>A file outside Playback's storage, read once to copy it: only one the player picked (the game's file
    /// dialog, or the game's command line for a check), through <see cref="OutsideFiles"/>; anything else is refused.</summary>
    private static byte[] ReadOutside(string path) => OutsideFiles.Current.ReadPicked(path, Cairn.Tape.TapeLimits.FileBytes);

    public static PlaybackTape Open(string location)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        // The copy a replay reads is opened again at each Back by load and each seek: the same bytes reuse the opened tape.
        return PlaybackTape.OpenCached(Read(location), ReadTail(location), location, sw);
    }

    /// <summary>
    /// Copies a tape and its <c>.tail</c> sidecar (when there is one; else a stale copy's is deleted) into
    /// <paramref name="folder"/> of <paramref name="to"/>, the tape last, and returns the copy's location. A copy of a
    /// file already there is that file.
    /// </summary>
    /// <param name="vet">Looks at the bytes read before any is written (tape, tail); throws to refuse them.</param>
    public static string CopyInto(string location, IModFiles to, string folder, Action<byte[], byte[]?>? vet = null)
    {
        string name = folder + "/" + Path.GetFileName(location);
        string target = Locate(to, name);
        if (target == location) return target;
        if (ModFileNames.Check(name) is string why) throw new InvalidDataException($"the file name does not fit the game's storage ({why})");
        byte[]? tail = ReadTail(location);
        byte[] tape = Read(location);
        vet?.Invoke(tape, tail);
        if (tail != null) to.Write(name + Cairn.Tape.TapeFormat.TailSuffix, tail);
        else to.Delete(name + Cairn.Tape.TapeFormat.TailSuffix);
        to.Write(name, tape);
        return target;
    }

    /// <summary>The working copy a replay reads (in the scratch storage): the player's tape is never opened again. A tape Cairn Sync brought belongs to
    /// one of the game's profiles, and working copies are listed for all of them, so its copy is kept where none is listed.</summary>
    public static string CopyTape(string location) =>
        location.StartsWith(PlaybackStorage.Scratch.Label + "/", StringComparison.Ordinal) ? location
            : CopyInto(location, PlaybackStorage.Scratch, PlaybackStorage.IsSynced(location) ? PlaybackStorage.SyncedCopies : PlaybackStorage.TapesFolder);
}

/// <summary>A folder of a mod's storage as a tape browser source.</summary>
internal sealed class StoreTapeSource : ITapeSource
{
    private readonly IModFiles _files;
    private readonly string _folder;
    private readonly bool _subfolders;

    public StoreTapeSource(IModFiles files, string folder, string label, bool own, bool subfolders = false) { _files = files; _folder = folder; Label = label; Own = own; _subfolders = subfolders; }
    public string Label { get; }
    public bool Own { get; }

    public IEnumerable<string> Files() =>
        _files.List(_folder).Where(n => (_subfolders || n.IndexOf('/', _folder.Length + 1) < 0) && n.EndsWith(TapeShelf.Extension, StringComparison.OrdinalIgnoreCase))
            .Select(n => TapeFiles.Locate(_files, n)).ToList();

    public byte[] Read(string file) => TapeFiles.Read(file);
    public bool HasTail(string file) => TapeFiles.ReadTail(file) != null;
    public DateTime? Modified(string file) => null;
}

/// <summary>Playback's results and logs (<c>checks/</c>, <c>logs/</c>) in its own storage (<see cref="PlaybackStorage"/>).</summary>
internal static class WorkDir
{
    /// <summary><c>FOLDER/STEM SUFFIX</c>, the stem cut so the name fits the game's 72 characters.</summary>
    public static string Name(string folder, string stem, string suffix)
    {
        int room = ModFileNames.MaxName - folder.Length - 1 - suffix.Length;
        string s = new string(stem.Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' or '.' ? c : '_').ToArray());
        return folder + "/" + (s.Length > room ? s[..room] : s) + suffix;
    }

    /// <summary>Appends a line (and a newline). Throws <see cref="IOException"/> as the storage does.</summary>
    public static void AppendLine(string name, string line) => PlaybackStorage.Files.AppendText(name, line + System.Environment.NewLine);

    public static void Write(string name, string text) => PlaybackStorage.Files.WriteText(name, text);

    /// <summary>The location of a file of Playback's storage, for a log line.</summary>
    public static string Where(string name) => PlaybackStorage.Files.Label + "/" + name;
}
