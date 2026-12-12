#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Cairn.Tape;

namespace CairnPlayback.Core
{
    /// <summary>
    /// Where the tape browser finds tapes. Each source lists <c>.cairn</c> files; the browser never opens them for writing
    /// (a replay reads a copy). Kept behind this interface so a source can be dropped or swapped when the Workshop's rule
    /// R5 (no reads outside the mod's own storage) is enforced: the scan of other folders goes, the imported tapes stay.
    /// </summary>
    public interface ITapeSource
    {
        /// <summary>Shown in the list (a folder's short name, never a full path: it holds the OS user name).</summary>
        string Label { get; }
        /// <summary>True for Playback's own storage (imports, copies): nothing outside the mod's folder is read.</summary>
        bool Own { get; }
        IEnumerable<string> Files();
        /// <summary>The label of one of its files: by default <see cref="Label"/>.</summary>
        string LabelOf(string file) => Label;
    }

    /// <summary>The <c>.cairn</c> files of one folder.</summary>
    public sealed class FolderTapeSource : ITapeSource
    {
        private readonly string _dir;
        public FolderTapeSource(string dir, string label, bool own) { _dir = dir; Label = label; Own = own; }
        public string Label { get; }
        public bool Own { get; }
        public IEnumerable<string> Files() =>
            Directory.Exists(_dir) ? Directory.EnumerateFiles(_dir, "*" + TapeShelf.Extension) : Enumerable.Empty<string>();
    }

    /// <summary>
    /// Every <c>mod_data/*/tapes/</c> folder of the player's account: where a recorder that keeps its tapes in its own
    /// storage writes them. Generic (no mod is named); the folder of Playback itself is left out (it is a source of its own).
    /// </summary>
    public sealed class ModDataTapeSource : ITapeSource
    {
        private readonly string _modData, _except;
        public ModDataTapeSource(string modDataDir, string exceptModId) { _modData = modDataDir; _except = exceptModId; }
        public string Label => "mod_data/*/tapes";
        /// <summary>The folder name of the mod whose storage holds the file, so two tapes of one name tell apart.</summary>
        public string LabelOf(string file) =>
            System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(file))) ?? Label;
        public bool Own => false;
        public IEnumerable<string> Files()
        {
            if (!Directory.Exists(_modData)) yield break;
            foreach (string mod in Directory.EnumerateDirectories(_modData).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                if (string.Equals(System.IO.Path.GetFileName(mod), _except, StringComparison.OrdinalIgnoreCase)) continue;
                string tapes = System.IO.Path.Combine(mod, "tapes");
                if (!Directory.Exists(tapes)) continue;
                foreach (string f in Directory.EnumerateFiles(tapes, "*" + TapeShelf.Extension)) yield return f;
            }
        }
    }

    /// <summary>One row of the tape browser.</summary>
    public sealed class TapeRow
    {
        public string Path, Source, Seed = "", Characters = "", Result = "", Error;
        public bool Own, Coop, InProgress;
        public int Ascension, LastFloor, Players = 1;
        public long Size;
        /// <summary>When the run's recording started (header key 8), else the file's time; UTC.</summary>
        public DateTime When;

        public string FileName => System.IO.Path.GetFileName(Path);

        /// <summary>The row as the list shows it.</summary>
        public string Line =>
            Error != null
                ? $"{When.ToLocalTime():yyyy-MM-dd HH:mm}   {FileName}   unreadable: {Error}"
                : $"{When.ToLocalTime():yyyy-MM-dd HH:mm}   {Seed}   {Characters}{(Ascension > 0 ? $" A{Ascension}" : "")}"
                  + $"{(Coop ? $", co-op ({Players})" : "")}   {Result}{(LastFloor > 0 ? $", floor {LastFloor}" : "")}   {Size / 1024.0:0} KB   {Source}";
    }

    /// <summary>Builds the browser's list from its sources: each tape described from its header and stored index (the
    /// body is not decoded), the same file found in two places listed once.</summary>
    public static class TapeShelf
    {
        public const string Extension = ".cairn";

        public static List<TapeRow> List(IEnumerable<ITapeSource> sources)
        {
            var rows = new List<TapeRow>();
            var seen = new HashSet<(string, long)>();
            foreach (var source in sources)
            {
                IEnumerable<string> files;
                try { files = source.Files().ToList(); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                foreach (string f in files)
                {
                    long size;
                    try { size = new FileInfo(f).Length; }
                    catch (IOException) { continue; }
                    // The same tape in Playback's storage and where it came from: the first source (Playback's own) wins.
                    if (!seen.Add((System.IO.Path.GetFileName(f).ToLowerInvariant(), size))) continue;
                    rows.Add(Describe(f, source.LabelOf(f), source.Own));
                }
            }
            return rows.OrderByDescending(r => r.When).ThenBy(r => r.FileName, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>A tape's row from its header and stored index; a tape in progress has no stored index.</summary>
        public static TapeRow Describe(string path, string source, bool own)
        {
            var row = new TapeRow { Path = path, Source = source, Own = own };
            try
            {
                var info = new FileInfo(path);
                row.Size = info.Length;
                row.When = info.LastWriteTimeUtc;
                var (header, index) = TapeReader.ReadSummary(File.ReadAllBytes(path));
                Fill(row, header, index, File.Exists(path + ".tail"));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or TapeFormatException or InvalidDataException)
            {
                row.Error = e.Message;
            }
            return row;
        }

        /// <summary>The row's facts from a header and an index (null for a tape in progress: a closed tape has a stored
        /// index; its tail sidecar stays, empty, so a sidecar alone says nothing).</summary>
        public static void Fill(TapeRow row, CborValue header, TapeIndex index, bool hasTail)
        {
            row.Seed = header.GetText(1) ?? "";
            var run = header.Get(5);
            if (run?.Get(1) is CborValue chars && chars.IsArray)
                row.Characters = string.Join(" + ", chars.Items.Select(c => CharacterName(c.Text)));
            row.Ascension = (int)(run?.GetInt(2) ?? 0);
            row.Players = (int)(run?.GetInt(6) ?? 1);
            row.Coop = header.Get(Key.HeaderMultiplayer) is CborValue m && m.IsTrue;
            if (header.GetInt(8) is long started && started > 0) row.When = DateTimeOffset.FromUnixTimeSeconds(started).UtcDateTime;
            row.InProgress = index == null;
            if (index != null)
            {
                row.LastFloor = index.Rooms.Count > 0 ? (int)index.Rooms.Max(r => r.Floor) : index.Checkpoints.Count > 0 ? (int)index.Checkpoints.Max(c => c.Floor) : 0;
                row.Result = Result(index.Claims?.GetInt(1));
            }
            if (row.InProgress) row.Result = "in progress";
        }

        /// <summary>Index claims key 1: 0 victory, 1 defeat, 2 abandoned.</summary>
        public static string Result(long? claim) => claim switch
        {
            0 => "victory",
            1 => "defeat",
            2 => "abandoned",
            _ => "ended",
        };

        /// <summary><c>CHARACTER.THE_FOOL</c> as <c>The Fool</c>.</summary>
        public static string CharacterName(string id)
        {
            if (string.IsNullOrEmpty(id)) return "?";
            string name = id.StartsWith("CHARACTER.", StringComparison.Ordinal) ? id.Substring("CHARACTER.".Length) : id;
            var ti = CultureInfo.InvariantCulture.TextInfo;
            return string.Join(" ", name.Split('_').Where(w => w.Length > 0).Select(w => ti.ToTitleCase(w.ToLowerInvariant())));
        }
    }
}
