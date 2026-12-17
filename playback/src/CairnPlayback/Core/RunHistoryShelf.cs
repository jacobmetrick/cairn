#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;

namespace CairnPlayback.Core
{
    /// <summary>One run in the game's Run History that has tapes: one entry, whatever number of seats were recorded.</summary>
    public sealed class HistoryRun
    {
        /// <summary>The name the Run History screen lists it under: the game's <c>&lt;start&gt;.run</c> when the run has one,
        /// else <see cref="RunHistoryShelf.Prefix"/> and the start time and seed (never a name the game could write).</summary>
        public string Name;
        public long StartTime;
        public string Seed = "";
        public bool HasRunFile;
        /// <summary>A branched tape's run (Take over): listed by <see cref="SortTime"/>, when it was taken over.</summary>
        public bool Branch;
        public long? SortTime;
        /// <summary>The run's tapes, one per seat recorded here (a single-player run has one).</summary>
        public List<TapeRow> Seats = new List<TapeRow>();

        /// <summary>The seat's tape for the player <paramref name="netId"/> (header key 142), else a tape with no seat
        /// (single player), else the first.</summary>
        public TapeRow SeatFor(ulong? netId) => SeatOf(netId);

        /// <summary>
        /// The seat's tape for <paramref name="pageId"/> on a Run History page (matching stand-in seats by stand-in and
        /// pre-1.23.0 seats by real ID, so mixed runs work per seat), else a tape with no seat, else the first.
        /// </summary>
        public TapeRow SeatForPage(ulong pageId, IEnumerable<ulong> pagePlayers)
        {
            if (!HasRunFile || !Seats.Any(s => s.IdFree)) return SeatOf(pageId);
            var numbers = Cairn.Tape.PlayerNumbers.Assign(pagePlayers);
            bool hasStandIn = numbers.TryGetValue(pageId, out ulong standIn);
            return Seats.FirstOrDefault(s => s.LocalNetId is ulong own && (s.IdFree ? hasStandIn && own == standIn : own == pageId))
                ?? Seats.FirstOrDefault(s => s.LocalNetId == null) ?? Seats.FirstOrDefault();
        }

        /// <summary>True when <paramref name="seat"/> is the tape recorded by <paramref name="pageId"/> on the page.</summary>
        public bool IsSeatFor(TapeRow seat, ulong pageId, IEnumerable<ulong> pagePlayers)
        {
            if (seat == null || seat.LocalNetId is not ulong own) return false;
            return own == TapeIdOf(pageId, pagePlayers, seat);
        }

        /// <summary>
        /// A player of a run's page as its tapes name them. The page of a run with a <c>.run</c> names its players by their real
        /// IDs, and a tape with stand-ins (format spec 5.14) by 1, 2, 3…: the stand-in is worked out from the page's players as
        /// the Recorder works it out from the run's (<see cref="Cairn.Tape.PlayerNumbers.Assign"/>). Else the ID as it is.
        /// </summary>
        public ulong TapeIdOf(ulong pageId, IEnumerable<ulong> pagePlayers, TapeRow seat = null) =>
            HasRunFile && (seat != null ? seat.IdFree : Seats.Any(s => s.IdFree))
            && Cairn.Tape.PlayerNumbers.Assign(pagePlayers).TryGetValue(pageId, out ulong standIn) ? standIn : pageId;

        /// <summary>The page's ID of a player a tape names (<see cref="TapeIdOf"/> the other way).</summary>
        public ulong? PageIdOf(ulong? tapeId, IEnumerable<ulong> pagePlayers, TapeRow seat = null)
        {
            if (tapeId is not ulong id || !HasRunFile || !(seat != null ? seat.IdFree : Seats.Any(s => s.IdFree))) return tapeId;
            foreach (var kv in Cairn.Tape.PlayerNumbers.Assign(pagePlayers)) if (kv.Value == id) return kv.Key;
            return tapeId;
        }

        private TapeRow SeatOf(ulong? netId) =>
            Seats.FirstOrDefault(s => netId != null && s.LocalNetId == netId)
            ?? Seats.FirstOrDefault(s => s.LocalNetId == null) ?? Seats.FirstOrDefault();
    }

    /// <summary>
    /// The tapes in the game's Run History (<c>docs/RUN-HISTORY.md</c>): each run once. A tape's run params key 9 is the
    /// game's own start time, the number the game names a run's <c>.run</c> file by, so a tape whose
    /// <c>&lt;start&gt;.run</c> exists is attached to that entry, and the rest are listed under names of their own,
    /// merged into the game's list by start time. A co-op run's seats (same start time and seed, or re-recorded apart: same seed, characters
    /// and players) are one run.
    /// </summary>
    public static class RunHistoryShelf
    {
        public const string Prefix = "cairn:";
        public const string RunExtension = ".run";

        public static bool IsTapeName(string name) => name != null && name.StartsWith(Prefix, StringComparison.Ordinal);

        /// <summary>The runs of <paramref name="rows"/> (unreadable rows left out), matched with the game's names. A <c>.run</c>
        /// named by a tape's start time is that run's only when its seed is the tape's (<paramref name="seedOfRunFile"/>, asked only
        /// for such a name; null trusts the name): runs re-recorded together can share a start time.</summary>
        public static List<HistoryRun> Runs(IEnumerable<string> gameNames, IEnumerable<TapeRow> rows, Func<string, string> seedOfRunFile = null)
        {
            var names = new HashSet<string>(gameNames ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            var runs = new List<HistoryRun>();
            foreach (var row in rows.Where(r => r.Error == null))
            {
                long start = row.StartTime ?? new DateTimeOffset(DateTime.SpecifyKind(row.When, DateTimeKind.Utc)).ToUnixTimeSeconds();
                // A branched tape (Take over, docs/TAKE-OVER.md section 7) is a run of its own: never its source's .run,
                // never joined with other tapes, listed by when it was taken over.
                if (row.BranchedAt is long taken)
                {
                    string name = Prefix + taken.ToString(CultureInfo.InvariantCulture) + "_" + row.Seed + "_" + System.IO.Path.GetFileNameWithoutExtension(row.FileName);
                    if (runs.Any(r => r.Name == name)) continue; // the same file in two sources: the first wins
                    var branch = new HistoryRun { StartTime = start, Seed = row.Seed, Name = name, Branch = true, SortTime = taken };
                    branch.Seats.Add(row);
                    runs.Add(branch);
                    continue;
                }
                // Without key 9 a tape is a run of its own: the recording's start is not the game's.
                var run = row.StartTime == null ? null : runs.FirstOrDefault(r => !r.Branch && r.StartTime == start && r.Seed == row.Seed && r.Seats.All(s => s.StartTime != null));
                if (run == null)
                {
                    run = new HistoryRun { StartTime = start, Seed = row.Seed };
                    string file = start.ToString(CultureInfo.InvariantCulture) + RunExtension;
                    if (row.StartTime != null && names.Contains(file) && (seedOfRunFile == null || seedOfRunFile(file) == row.Seed) && !runs.Any(r => r.Name == file)) { run.Name = file; run.HasRunFile = true; }
                    else run.Name = Prefix + start.ToString(CultureInfo.InvariantCulture) + "_" + row.Seed + (row.StartTime == null ? "_" + row.FileName : "");
                    runs.Add(run);
                }
                // The same seat twice (a copy in Playback's storage and the Recorder's): the first source wins.
                if (run.Seats.Any(s => s.LocalNetId == row.LocalNetId && s.FileName.Equals(row.FileName, StringComparison.OrdinalIgnoreCase))) continue;
                run.Seats.Add(row);
            }
            runs = JoinCoopRecords(runs);
            // A finished tape before one in progress, then the bigger: the seat shown first is the fullest, and of a seat's
            // several tapes the one its icon picks (SeatFor takes the first).
            foreach (var r in runs) r.Seats = r.Seats.OrderBy(s => s.InProgress).ThenByDescending(s => s.Size).ThenByDescending(s => s.When).ToList();
            return runs;
        }

        /// <summary>
        /// Co-op runs that are one run recorded more than once (the user, 2026-12-13: 0HMKWXD21573's two seats, each
        /// re-recorded twice, were four entries). A re-record's start time (run params key 9) is its replay's, so seats of
        /// one run re-recorded apart have different ones. Co-op runs of the same seed, characters, player count and players
        /// (header key 120's net IDs, when both name them) are one entry; at most one of them may have a <c>.run</c>, which
        /// then names the entry. Single-player runs are never joined: a seed played twice by one player is two runs.
        /// </summary>
        private static List<HistoryRun> JoinCoopRecords(List<HistoryRun> runs)
        {
            var joined = new List<HistoryRun>();
            foreach (var run in runs.OrderByDescending(r => r.HasRunFile).ThenBy(r => r.StartTime))
            {
                var into = IsCoop(run) ? joined.FirstOrDefault(j => IsCoop(j) && SameCoopRun(j, run) && !(j.HasRunFile && run.HasRunFile)) : null;
                if (into == null) { joined.Add(run); continue; }
                foreach (var seat in run.Seats)
                    if (!into.Seats.Any(s => s.FileName.Equals(seat.FileName, StringComparison.OrdinalIgnoreCase) && s.LocalNetId == seat.LocalNetId))
                        into.Seats.Add(seat);
            }
            return runs.Where(joined.Contains).ToList(); // the first pass's order
        }

        private static bool IsCoop(HistoryRun r) => r.Seats.Count > 0 && r.Seats.All(s => s.Coop && s.Players > 1 && s.LocalNetId != null);

        private static bool SameCoopRun(HistoryRun a, HistoryRun b)
        {
            var x = a.Seats[0];
            var y = b.Seats[0];
            if (a.Seed != b.Seed || x.Players != y.Players || x.Characters != y.Characters || x.Ascension != y.Ascension) return false;
            // Stand-ins (1, 2, 3…, format spec 5.14) tell two groups apart less than account IDs did: the acts must match too,
            // when both tapes say.
            if (x.Acts != null && y.Acts != null && x.Acts != y.Acts) return false;
            var setA = a.Seats.Select(s => s.PlayerSet).FirstOrDefault(p => p != null);
            var setB = b.Seats.Select(s => s.PlayerSet).FirstOrDefault(p => p != null);
            return setA == null || setB == null || setA == setB;
        }

        /// <summary>The game's names (oldest first, as the game lists them) with the tape-only runs merged in by start
        /// time; a game name that is not a number keeps its place after the one before it.</summary>
        public static List<string> Merge(IEnumerable<string> gameNames, IEnumerable<HistoryRun> runs)
        {
            var all = new List<(long Time, int Order, string Name)>();
            long last = long.MinValue;
            int order = 0;
            foreach (string n in gameNames)
            {
                string stem = n.EndsWith(RunExtension, StringComparison.OrdinalIgnoreCase) ? n.Substring(0, n.Length - RunExtension.Length) : n;
                if (long.TryParse(stem, NumberStyles.Integer, CultureInfo.InvariantCulture, out long t)) last = t;
                all.Add((last, order++, n));
            }
            foreach (var r in runs.Where(r => !r.HasRunFile)) all.Add((r.SortTime ?? r.StartTime, order++, r.Name));
            return all.OrderBy(x => x.Time).ThenBy(x => x.Order).Select(x => x.Name).ToList();
        }

        /// <summary>The run shown in the screen: by the history's start time and seed.</summary>
        public static HistoryRun Find(IEnumerable<HistoryRun> runs, long startTime, string seed) =>
            runs?.FirstOrDefault(r => !r.Branch && r.StartTime == startTime && r.Seed == seed);

        /// <summary>The run listed under <paramref name="name"/> (a branch shares its source's start time and seed).</summary>
        public static HistoryRun Named(IEnumerable<HistoryRun> runs, string name) =>
            name == null ? null : runs?.FirstOrDefault(r => r.Name == name);
    }

    /// <summary>
    /// A tape-only run's history, the game-free half (the game side makes the game's <c>RunHistory</c> from it, as the
    /// game's own <c>RunHistoryUtilities.CreateRunHistoryEntry</c> does from the run's final save): the save of the tape's
    /// last checkpoint, its <c>map_point_history</c> completed with the floors the tape played after that save, and the
    /// run's end from the index's claims.
    /// </summary>
    public static class TapeHistory
    {
        public enum End { InProgress = -1, Victory = 0, Defeat = 1, Abandoned = 2, Ended = 3 }

        public sealed class Facts
        {
            /// <summary>The run's history entry as the game wrote its <c>.run</c> (RunEnd key 11, Cairn Recorder 1.13.0 on):
            /// the page is this, through the viewing game's <c>RunHistory</c> migrations. Null when the tape has none.</summary>
            public string HistoryJson;
            /// <summary>Else the save the page is built from, as the game builds its entry: the run's final save (RunEnd key 4,
            /// Cairn Recorder 1.12.0 only) or the last checkpoint's.</summary>
            public string SaveJson;
            public End End;
            /// <summary>The record the page came from: the RunEnd's, else the last checkpoint's.</summary>
            public long Checkpoint;
            /// <summary>From a RunEnd record (kind 23, format spec 5.9): the run's end, not a room's entry or a fight's end.</summary>
            public bool FromRunEnd;
            /// <summary>RunEnd key 9 (1.12.0 only): the dread streak the game's entry got (v0.115 on; -1 outside Dread or in a custom run).</summary>
            public int? DreadStreak;
            /// <summary>RunEnd key 10 (1.12.0 only): the platform the game's entry got (<c>PlatformType</c> as a number).</summary>
            public int? Platform;
            /// <summary>Floors added to the save's history from the tape's records (only for a checkpoint's save).</summary>
            public int FloorsAdded;
        }

        /// <summary>
        /// What a tape-only run's page is drawn from: the last live RunEnd's history entry (key 11, exactly the game's
        /// <c>.run</c>), else its final save (key 4, Cairn Recorder 1.12.0), else the last checkpoint's save with the floors
        /// after it added from the records (a tape in progress, or from a Recorder before 1.12.0).
        /// </summary>
        public static Facts Of(PlaybackTape tape, IReadOnlyList<RoomGlyph> rooms, bool useRunEnd = true)
        {
            var claim = tape.Index.Claims?.GetInt(1);
            var runEnd = useRunEnd ? tape.Tape.Records.LastOrDefault(r => r.Kind == Cairn.Tape.Kind.RunEnd && !r.Superseded) : null;
            string history = runEnd == null ? null : Bytes(runEnd.Value, 11);
            string finalSave = runEnd == null || history != null ? null : RunEndSave(runEnd.Value);
            if (history != null || finalSave != null)
            {
                var v = runEnd.Value;
                long? result = claim ?? v.GetInt(1);
                return new Facts
                {
                    HistoryJson = history,
                    SaveJson = finalSave,
                    Checkpoint = runEnd.Number,
                    FromRunEnd = true,
                    End = result is >= 0 and <= 2 ? (End)result : End.Ended,
                    DreadStreak = Int32(v.GetInt(9)),
                    Platform = Int32(v.GetInt(10)),
                };
            }
            var last = tape.Index.Checkpoints.OrderByDescending(c => c.Record).FirstOrDefault()
                ?? throw new System.IO.InvalidDataException("the tape holds no checkpoint");
            var facts = new Facts
            {
                Checkpoint = last.Record,
                End = claim == null ? End.InProgress : claim is >= 0 and <= 2 ? (End)claim : End.Ended,
            };
            facts.SaveJson = Complete(tape.Load(last).SaveJson, rooms, out facts.FloorsAdded, facts.End is End.Defeat or End.Abandoned);
            return facts;
        }

        /// <summary>A RunEnd record's two JSON texts, for <see cref="TapeVet"/>.</summary>
        internal static string FinalSave(Cairn.Tape.CborValue runEnd) => RunEndSave(runEnd);
        internal static string HistoryEntry(Cairn.Tape.CborValue runEnd) => Bytes(runEnd, 11);

        private static string Bytes(Cairn.Tape.CborValue v, ulong key) =>
            v != null && v.IsMap && v.Get(key) is { Type: Cairn.Tape.CborType.Bytes } b ? System.Text.Encoding.UTF8.GetString(b.Bytes) : null;

        /// <summary>A RunEnd's save (keys 3 and 4, as a Checkpoint's), or null when it holds none this Playback reads.</summary>
        private static string RunEndSave(Cairn.Tape.CborValue v)
        {
            if (v == null || !v.IsMap || (v.GetUInt(3) ?? 0) != 0) return null;
            var save = v.Get(4);
            return save != null && save.Type == Cairn.Tape.CborType.Bytes ? System.Text.Encoding.UTF8.GetString(save.Bytes) : null;
        }

        private static int? Int32(long? v) => v is long l && l >= int.MinValue && l <= int.MaxValue ? (int)l : (int?)null;

        /// <summary>The save with a <c>map_point_history</c> entry for each floor of <paramref name="rooms"/> past the
        /// history's last (a checkpoint can come before the run's last floor): its point and room types, and each player's
        /// HP and gold as the floor before left them. A run that <paramref name="died"/> (lost, or given up: the game kills
        /// every player first) ends at 0 HP on its last floor, as the game's run end writes it.</summary>
        public static string Complete(string saveJson, IReadOnlyList<RoomGlyph> rooms, out int added, bool died = false)
        {
            added = 0;
            var root = JsonNode.Parse(saveJson) as JsonObject ?? throw new System.IO.InvalidDataException("the checkpoint's save is not a JSON object");
            if (root["map_point_history"] is not JsonArray acts) { acts = new JsonArray(); root["map_point_history"] = acts; }
            int floors = acts.OfType<JsonArray>().Sum(a => a.Count);
            foreach (var g in (rooms ?? Array.Empty<RoomGlyph>()).Where(r => r.Floor > floors).OrderBy(r => r.Floor))
            {
                if (g.Floor != floors + 1) break; // a hole: the screen numbers floors by position
                while (acts.Count <= Math.Max(0, g.Act)) acts.Add(new JsonArray());
                var act = acts[Math.Max(0, g.Act)] as JsonArray;
                var prev = acts.OfType<JsonArray>().LastOrDefault(a => a.Count > 0)?.Last() as JsonObject;
                var stats = new JsonArray();
                if (prev?["player_stats"] is JsonArray ps)
                    foreach (var p in ps.OfType<JsonObject>())
                    {
                        var s = new JsonObject();
                        foreach (string k in new[] { "player_id", "current_hp", "max_hp", "current_gold" })
                            if (p[k] != null) s[k] = p[k].DeepClone();
                        stats.Add(s);
                    }
                var room = new JsonObject { ["room_type"] = string.IsNullOrEmpty(g.RoomType) ? "monster" : g.RoomType, ["turns_taken"] = 0 };
                // The game names a combat room's encounter, an event room's event (its killed-by comes from it).
                string model = !string.IsNullOrEmpty(g.ModelId) ? g.ModelId : g.Encounter;
                if (!string.IsNullOrEmpty(model)) room["model_id"] = model;
                act.Add(new JsonObject
                {
                    ["map_point_type"] = string.IsNullOrEmpty(g.MapPointType) ? room["room_type"].GetValue<string>() : g.MapPointType,
                    ["player_stats"] = stats,
                    ["rooms"] = new JsonArray(room),
                });
                floors++;
                added++;
            }
            // The game fills a floor's stats as the floor ends: the save of a floor under way (a tape that stops there) or of
            // the run's end (after the final boss) has them still empty, and the page read 0/0 and no gold (0.31.5). Such a
            // player takes the save's own HP, max HP and gold, which are theirs as of that save.
            if (acts.OfType<JsonArray>().LastOrDefault(a => a.Count > 0)?.Last() is JsonObject lastFloor && root["players"] is JsonArray savePlayers)
            {
                if (lastFloor["player_stats"] is not JsonArray lastStats) { lastStats = new JsonArray(); lastFloor["player_stats"] = lastStats; }
                foreach (var sp in savePlayers.OfType<JsonObject>())
                {
                    if (sp["net_id"] is not JsonNode id) continue;
                    var stat = lastStats.OfType<JsonObject>().FirstOrDefault(s => s["player_id"]?.ToJsonString() == id.ToJsonString());
                    if (stat == null) { stat = new JsonObject { ["player_id"] = id.DeepClone() }; lastStats.Add(stat); }
                    if ((stat["max_hp"]?.GetValue<int>() ?? 0) > 0) continue;
                    if (sp["current_hp"] != null) stat["current_hp"] = sp["current_hp"]!.DeepClone();
                    if (sp["max_hp"] != null) stat["max_hp"] = sp["max_hp"]!.DeepClone();
                    if (sp["gold"] != null) stat["current_gold"] = sp["gold"]!.DeepClone();
                }
            }
            if (died && acts.OfType<JsonArray>().LastOrDefault(a => a.Count > 0)?.Last() is JsonObject end && end["player_stats"] is JsonArray endStats)
                foreach (var p in endStats.OfType<JsonObject>()) p["current_hp"] = 0;
            // The screen draws one act title per history list: as many acts as the save names.
            if (root["acts"] is JsonArray actModels) while (acts.Count > actModels.Count && acts.Last() is JsonArray { Count: 0 }) acts.RemoveAt(acts.Count - 1);
            return root.ToJsonString();
        }
    }
}
