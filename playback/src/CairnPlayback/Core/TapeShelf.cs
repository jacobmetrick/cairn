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
        /// <summary>The tapes' locations (an OS path, or a place in a mod's storage: the game side's <c>TapeFiles</c>).</summary>
        IEnumerable<string> Files();
        byte[] Read(string file);
        bool HasTail(string file);
        /// <summary>The file's last write (UTC), when the source can tell; a tape's header usually says when it started.</summary>
        DateTime? Modified(string file);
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
        public byte[] Read(string file) => File.ReadAllBytes(file);
        public bool HasTail(string file) => File.Exists(file + ".tail");
        public DateTime? Modified(string file) => File.GetLastWriteTimeUtc(file);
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
                    var row = Describe(source, f);
                    // The same tape in Playback's storage and where it came from: the first source (Playback's own) wins.
                    if (row.Error == null && !seen.Add((row.FileName.ToLowerInvariant(), row.Size))) continue;
                    rows.Add(row);
                }
            }
            return rows.OrderByDescending(r => r.When).ThenBy(r => r.FileName, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>A tape's row from its header and stored index; a tape in progress has no stored index.</summary>
        public static TapeRow Describe(string path, string source, bool own) =>
            Describe(new FolderTapeSource(System.IO.Path.GetDirectoryName(path), source, own), path);

        public static TapeRow Describe(ITapeSource source, string path)
        {
            var row = new TapeRow { Path = path, Source = source.Label, Own = source.Own };
            try
            {
                byte[] file = source.Read(path);
                row.Size = file.Length;
                row.When = source.Modified(path) ?? DateTime.MinValue;
                var (header, index) = TapeReader.ReadSummary(file);
                Fill(row, header, index, source.HasTail(path));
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
