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
    /// (a replay reads a copy). In the game: Playback's own storage and the Cairn Recorder's (the game side's
    /// <c>PlaybackStorage.Sources</c>); a folder of tapes on disk is the tools' (<c>tools/Playback.Check</c>).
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

    /// <summary>One row of the tape browser.</summary>
    public sealed class TapeRow
    {
        public string Path, Source, Seed = "", Characters = "", Result = "", Error;
        public bool Own, Coop, InProgress;
        public int Ascension, LastFloor, Players = 1;
        public long Size;
        /// <summary>The game's own run start time (run params key 9, Unix seconds): the name of the run's <c>.run</c> file.</summary>
        public long? StartTime;
        /// <summary>The recording seat's net ID (header key 142), co-op tapes; never shown.</summary>
        public ulong? LocalNetId;
        /// <summary>The run's players, as their net IDs (header key 120's keys) sorted and joined: compared, never shown
        /// (Steam IDs). Null when the tape names them nowhere.</summary>
        public string PlayerSet;
        /// <summary>Header key 141 promises stand-ins (capability 14, format spec 5.14): its net IDs are 1, 2, 3…, not account IDs.</summary>
        public bool IdFree;
        /// <summary>The run's acts (run params key 10), joined: compared, to tell apart two groups of the same seed and characters.</summary>
        public string Acts;
        /// <summary>A branched tape (Take over, format spec 5.11: header key 121): when it was taken over (Unix s), else null.</summary>
        public long? BranchedAt;
        /// <summary>The tape a branch was taken over from (key 121 key 1), and the floor of its last room before the hand-off (0 unknown).</summary>
        public string BranchOf;
        public int BranchFloor;
        /// <summary>Who says they played which part (format spec 5.16), never empty; and the floor each starts on (<see cref="PlayedBy.Floors"/>).</summary>
        public List<PlayedPart> Parts = PlayedParts.Of(null);
        public List<int> PartFloors = new List<int> { 0 };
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
    public static partial class TapeShelf
    {
        public const string Extension = ".cairn";

        /// <param name="aside">Why a tape (its location and size) is not to be tried, or null (<see cref="SetAside"/>).</param>
        /// <param name="failed">Told of a tape that does not read (location, size, why).</param>
        public static List<TapeRow> List(IEnumerable<ITapeSource> sources, Func<string, long, string> aside = null, Action<string, long, string> failed = null)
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
                    var row = Describe(source, f, aside, failed);
                    // The same tape in Playback's storage and where it came from: the first source (Playback's own) wins.
                    if (row.Error == null && !seen.Add((row.FileName.ToLowerInvariant(), row.Size))) continue;
                    rows.Add(row);
                }
            }
            return rows.OrderByDescending(r => r.When).ThenBy(r => r.FileName, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>A tape's row from its header and stored index; a tape in progress has no stored index.</summary>
        public static TapeRow Describe(ITapeSource source, string path, Func<string, long, string> aside = null, Action<string, long, string> failed = null)
        {
            var row = new TapeRow { Path = path, Source = source.Label, Own = source.Own };
            try
            {
                byte[] file = source.Read(path);
                row.Size = file.Length;
                row.When = source.Modified(path) ?? DateTime.MinValue;
                if (aside?.Invoke(path, row.Size) is string why) { row.Error = why; return row; }
                var (header, index) = TapeReader.ReadSummary(file);
                Fill(row, header, index, source.HasTail(path));
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException) { row.Error = e.Message; }
            // Whatever a damaged or made-up tape makes of it: that tape is not listed, the others are.
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                row.Error = TapeText.Plain(e is TapeFormatException or InvalidDataException ? e.Message : $"{e.GetType().Name}: {e.Message}");
                failed?.Invoke(path, row.Size, row.Error);
            }
            return row;
        }

        /// <summary>The row's facts from a header and an index (null for a tape in progress: a closed tape has a stored
        /// index; its tail sidecar stays, empty, so a sidecar alone says nothing).</summary>
        public static void Fill(TapeRow row, CborValue header, TapeIndex index, bool hasTail)
        {
            row.Seed = TapeText.Plain(header.GetText(1), 100);
            var run = header.Get(5);
            if (run?.Get(1) is CborValue chars && chars.IsArray)
                row.Characters = string.Join(" + ", chars.Items.Take(SaveCheck.MaxPlayers).Select(c => CharacterName(TapeText.Plain(c.Text, 80))));
            row.Ascension = (int)(run?.GetInt(2) ?? 0);
            row.Players = (int)(run?.GetInt(6) ?? 1);
            row.Coop = header.Get(Key.HeaderMultiplayer) is CborValue m && m.IsTrue;
            // A re-record's key 9 is the replay's start; key 146 keeps the original's (format spec 5.13), which names its .run;
            // a co-op joiner's tape has the host's start in its claims when the run ended under it (format spec 4).
            if (ReplayedRun.OriginalStartTime(header, index?.Claims) is long gameStart && gameStart > 0) row.StartTime = gameStart;
            row.LocalNetId = header.GetUInt(142);
            row.IdFree = PlayerNumbers.Promised(header);
            if (run?.Get(10) is CborValue acts && acts.IsArray) row.Acts = string.Join(",", acts.Items.Select(a => a.Text ?? ""));
            if (header.Get(120) is CborValue unlocks && unlocks.IsMap && unlocks.Pairs.Count > 0)
                row.PlayerSet = string.Join(",", unlocks.Pairs.Select(p => p.Key.Type == CborType.UInt ? p.Key.U.ToString(CultureInfo.InvariantCulture) : p.Key.Text ?? "").OrderBy(k => k, StringComparer.Ordinal));
            if (header.GetInt(8) is long started && started > 0) row.When = DateTimeOffset.FromUnixTimeSeconds(started).UtcDateTime;
            if (BranchInfo.Of(header) is BranchInfo branch)
            {
                // A time no calendar has would throw wherever it is shown.
                _ = DateTimeOffset.FromUnixTimeSeconds(branch.Unix);
                row.BranchedAt = branch.Unix;
                row.BranchOf = branch.SourceName;
                if (index != null && index.Rooms.Any(r => r.Record < branch.Copied)) row.BranchFloor = (int)index.Rooms.Where(r => r.Record < branch.Copied).Max(r => r.Floor);
            }
            row.Parts = PlayedParts.Of(header);
            row.PartFloors = PlayedBy.Floors(row.Parts, index);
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
