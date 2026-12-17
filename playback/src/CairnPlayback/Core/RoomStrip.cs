#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace CairnPlayback.Core
{
    /// <summary>One floor of the overlay's floor strip: what the game's run-history screen draws for it.</summary>
    public sealed class RoomGlyph
    {
        public int Floor, Act;
        /// <summary>The save's names, as written (<c>monster</c>, <c>unknown</c>, <c>rest_site</c>, …).</summary>
        public string MapPointType = "", RoomType = "", ModelId;
        /// <summary>A combat room's encounter from the tape's records (CombatStart key 8), for a run's history entry, which
        /// names it as the room's <c>model_id</c> (the game's killed-by); <see cref="ModelId"/> keeps only a boss's, for the
        /// strip.</summary>
        public string Encounter;
        /// <summary>The room checkpoint a seek to this floor loads; null when the tape has none (a floor played before a
        /// tape that starts mid-run, or in a gap): shown, not selectable.</summary>
        public long? Checkpoint;

        public bool Seekable => Checkpoint != null;

        /// <summary>The floor's fight's CombatStart and CombatEnd Boundary records (the live ones), when it has a fight.</summary>
        public long? FightStart, FightEnd;

        /// <summary>The reward screen after the fight has a decision on the tape (a reward claimed or a card picked before
        /// the room's exit): only then is it a point to go to. An event's fight's end always is (0.20.0): the event goes on
        /// from there, its page after the fight when the fight gives nothing.</summary>
        public bool RewardsDecided;

        /// <summary>A fight inside a room that is not a combat room (an event's fight): its start is a point of its own.</summary>
        public bool FightInRoom => FightStart != null && RoomType is not ("monster" or "elite" or "boss");

        /// <summary>For a tooltip and an accessible name: <c>Floor 12: elite</c>, <c>Floor 6: unknown (event)</c>.</summary>
        public string Describe()
        {
            string what = MapPointType.Replace('_', ' ');
            if (RoomType.Length > 0 && RoomType != MapPointType) what += $" ({RoomType.Replace('_', ' ')})";
            if (!string.IsNullOrEmpty(ModelId)) what += ": " + Pretty(ModelId);
            return $"Floor {Floor}: {what}" + (Seekable ? "" : " (not on this tape)");
        }

        private static string Pretty(string id)
        {
            int dot = id.IndexOf('.');
            string name = dot >= 0 ? id.Substring(dot + 1) : id;
            return string.Join(" ", name.Split('_').Where(w => w.Length > 0).Select(w => char.ToUpperInvariant(w[0]) + w.Substring(1).ToLowerInvariant()));
        }
    }

    /// <summary>
    /// The run's rooms in floor order, for the overlay's floor strip: read from the <c>map_point_history</c> of the tape's
    /// latest room checkpoint's save (the save holds every floor played so far, per act), each floor matched with the room
    /// checkpoint a seek to it loads (<see cref="PlaybackTape.FindRoom"/>).
    /// </summary>
    public static class RoomStrip
    {
        public static List<RoomGlyph> Of(PlaybackTape tape)
        {
            var last = tape.RoomCheckpoints.OrderByDescending(c => c.Record).FirstOrDefault();
            var glyphs = last == null ? new List<RoomGlyph>() : FromSaveJson(tape.Load(last).SaveJson);
            var floors = new HashSet<int>(tape.Floors);
            foreach (var g in glyphs)
                if (floors.Contains(g.Floor)) g.Checkpoint = tape.FindRoom(g.Floor)?.Record;
            // A room checkpoint's save is made before the move into its room (registry 3.9 key 2), so the latest one's
            // history lacks the last floor: that floor (and any other the history lacks) from the tape's own records.
            var known = glyphs.Select(g => g.Floor).ToHashSet();
            var boundaries = tape.Tape.Records.Where(r => !r.Superseded && r.Kind == Cairn.Tape.Kind.Boundary).ToLookup(r => r.Value.GetInt(5));
            foreach (int f in floors.Where(f => !known.Contains(f)))
            {
                var g = FromRecords(tape, f, boundaries[f]);
                g.Act = g.Act >= 0 ? g.Act : glyphs.LastOrDefault(x => x.Floor < f)?.Act ?? 0;
                g.Checkpoint = tape.FindRoom(f)?.Record;
                glyphs.Add(g);
            }
            Fights(tape, glyphs);
            return glyphs.OrderBy(g => g.Floor).ToList();
        }

        /// <summary>Each floor's fight start and end from the tape's live boundaries (key 5 the floor, key 2 the type).</summary>
        public static void Fights(PlaybackTape tape, IReadOnlyList<RoomGlyph> glyphs)
        {
            var byFloor = glyphs.GroupBy(g => g.Floor).ToDictionary(g => g.Key, g => g.First());
            RoomGlyph afterFight = null;
            foreach (var r in tape.Tape.Records.Where(r => !r.Superseded))
            {
                if (r.Kind is Cairn.Tape.Kind.RewardClaim or Cairn.Tape.Kind.Choice && afterFight != null) { afterFight.RewardsDecided = true; afterFight = null; }
                if (r.Kind != Cairn.Tape.Kind.Boundary) continue;
                ulong type = r.Value.GetUInt(2) ?? 99;
                if (type is 1 or 2) afterFight = null; // a room's entry or exit: the reward screen is over
                if (r.Value.GetInt(5) is not long floor || !byFloor.TryGetValue((int)floor, out var g)) continue;
                if (type == 4) g.FightStart = (long)r.Number;
                else if (type == 5)
                {
                    g.FightEnd = (long)r.Number;
                    afterFight = g;
                    // An event's fight (0.20.0): its end is a point of its own, the event going on from the fight's end
                    // (a reward screen, or the event's page after it), as its checkpoint (point 2) loads inside the event.
                    if (g.FightInRoom) g.RewardsDecided = true;
                }
            }
        }

        /// <summary>
        /// A floor's glyph from its room-enter Boundary (room class, key 7; act, key 6; event, key 10) and the fight's
        /// combat-start Boundary after it (encounter, key 8): a boss or an elite by the encounter's ID, as the game names
        /// them (<c>…_BOSS</c>, <c>…_ELITE</c>).
        /// </summary>
        public static RoomGlyph FromRecords(PlaybackTape tape, int floor, IEnumerable<Cairn.Tape.TapeRecord> boundaries)
        {
            var g = new RoomGlyph { Floor = floor, Act = -1 };
            var entry = tape.Index.Rooms.FirstOrDefault(r => r.Floor == floor);
            if (entry == null) return g;
            string room = entry.Room ?? "";
            string encounter = null, evt = null;
            // The floor's boundaries (key 5): a loaded fight's combat start comes before its room entry.
            foreach (var r in boundaries)
            {
                ulong type = r.Value.GetUInt(2) ?? 99;
                if (type == 1)
                {
                    evt ??= r.Value.GetText(10);
                    if (r.Value.GetInt(6) is >= 0 and < SaveCheck.MaxActs and long act) g.Act = (int)act;
                }
                if (type == 4) encounter ??= r.Value.GetText(8);
            }
            switch (room)
            {
                case "CombatRoom":
                    g.RoomType = encounter?.EndsWith("_BOSS", StringComparison.Ordinal) == true ? "boss"
                        : encounter?.EndsWith("_ELITE", StringComparison.Ordinal) == true ? "elite" : "monster";
                    g.MapPointType = g.RoomType;
                    g.Encounter = encounter;
                    if (g.RoomType == "boss") g.ModelId = encounter;
                    break;
                case "EventRoom": g.RoomType = "event"; g.MapPointType = "unknown"; g.ModelId = evt; break;
                case "RestSiteRoom": g.RoomType = g.MapPointType = "rest_site"; break;
                case "MerchantRoom": g.RoomType = g.MapPointType = "shop"; break;
                case "TreasureRoom": g.RoomType = g.MapPointType = "treasure"; break;
            }
            return g;
        }

        /// <summary>The floors of a save's <c>map_point_history</c> (a list per act of <c>{map_point_type, rooms: [{room_type,
        /// model_id}]}</c>), numbered from 1 across acts.</summary>
        public static List<RoomGlyph> FromSaveJson(string json)
        {
            var list = new List<RoomGlyph>();
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("map_point_history", out var acts) || acts.ValueKind != JsonValueKind.Array) return list;
            int floor = 0, act = 0;
            foreach (var actList in acts.EnumerateArray())
            {
                if (actList.ValueKind == JsonValueKind.Array)
                    foreach (var point in actList.EnumerateArray())
                    {
                        var g = new RoomGlyph { Floor = ++floor, Act = act };
                        if (point.TryGetProperty("map_point_type", out var mpt) && mpt.ValueKind == JsonValueKind.String) g.MapPointType = mpt.GetString();
                        if (point.TryGetProperty("rooms", out var rooms) && rooms.ValueKind == JsonValueKind.Array && rooms.GetArrayLength() > 0)
                        {
                            var room = rooms[0];
                            if (room.TryGetProperty("room_type", out var rt) && rt.ValueKind == JsonValueKind.String) g.RoomType = rt.GetString();
                            if (room.TryGetProperty("model_id", out var mid) && mid.ValueKind == JsonValueKind.String) g.ModelId = mid.GetString();
                        }
                        list.Add(g);
                    }
                act++;
            }
            return list;
        }

        /// <summary>The strip's index of the glyph for <paramref name="floor"/>, else of the nearest floor below it.</summary>
        public static int IndexOf(IReadOnlyList<RoomGlyph> glyphs, int floor)
        {
            int best = -1;
            for (int i = 0; i < glyphs.Count; i++) if (glyphs[i].Floor <= floor) best = i;
            return best;
        }
    }

    /// <summary>The overlay's speed control: a slider position 0..1 to 0.25..16 decisions a second, on a log scale.</summary>
    public static class SpeedScale
    {
        public const double Min = 0.25, Max = 16;
        public static double FromSlider(double v) => Min * Math.Pow(Max / Min, Math.Clamp(v, 0, 1));
        public static double ToSlider(double speed) => Math.Log(Math.Clamp(speed, Min, Max) / Min) / Math.Log(Max / Min);
    }
}
