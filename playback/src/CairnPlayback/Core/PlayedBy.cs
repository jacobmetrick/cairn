#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using Cairn.Tape;

namespace CairnPlayback.Core
{
    /// <summary>
    /// Who says they played a tape (format spec 5.16, docs/design/player-name.md), as sentences. The names are what players typed for themselves, so
    /// each sentence says so. <see cref="PlayedParts"/> has made them plain.
    /// </summary>
    public static class PlayedBy
    {
        /// <summary>More parts than this are not all told (a branch of a branch of a branch …): the first and the last ones are.</summary>
        private const int MostTold = 4;

        /// <summary>The floor each part of a tape starts on: that of the last room entered before it, 0 for the first and where it is not known.</summary>
        public static List<int> Floors(IReadOnlyList<PlayedPart> parts, TapeIndex index) =>
            parts.Select(p => p.First == 0 || index == null ? 0 : index.Rooms.Where(r => r.Record < p.First).Select(r => (int)r.Floor).DefaultIfEmpty(0).Max()).ToList();

        /// <summary>
        /// A run's page: in single player who played it, and for a branch who played on from where; in co-op what each recording player calls
        /// themself. Null when none of the tapes has a name.
        /// </summary>
        /// <param name="slotOf">A co-op seat's player number on the page, 0 when it has none.</param>
        public static UiText Page(TapeRow shown, IReadOnlyList<TapeRow> seats, Func<TapeRow, int> slotOf)
        {
            var said = new List<UiText>();
            if (!shown.Coop)
            {
                if (shown.Parts[0].Name is string name) said.Add(Texts.Of("player.played_by", name));
            }
            else
            {
                foreach (var (slot, name) in seats.Select(s => (Slot: slotOf(s), s.Parts[0].Name)).Where(s => s.Slot > 0 && s.Name != null)
                             .GroupBy(s => s.Slot).Select(g => g.First()).OrderBy(s => s.Slot))
                    said.Add(Texts.Of("player.calls_themself", slot, name));
            }
            if (shown.Parts.Any(p => p.Name != null))
                for (int i = 1; i < shown.Parts.Count; i++)
                {
                    int hidden = shown.Parts.Count - MostTold;
                    if (hidden > 0 && i <= hidden)
                    {
                        if (i == 1) said.Add(Texts.Of("player.more_between", hidden));
                        continue;
                    }
                    said.Add(From(shown.Parts[i].Name, shown.PartFloors[i]));
                }
            return said.Count == 0 ? null : UiText.Sentences(said);
        }

        private static UiText From(string name, int floor) =>
            name != null ? floor > 0 ? Texts.Of("player.played_from", floor, name) : Texts.Of("player.played_on", name)
            : floor > 0 ? Texts.Of("player.played_from_unnamed", floor) : Texts.Of("player.played_on_unnamed");

        /// <summary>The replay at <paramref name="record"/>: whose play that is. Null when the tape has no name at all.</summary>
        /// <param name="recordingPlayer">The recording player's number in co-op, 0 in single player.</param>
        public static UiText At(IReadOnlyList<PlayedPart> parts, long record, int recordingPlayer)
        {
            if (parts.All(p => p.Name == null)) return null;
            string name = PlayedParts.NameAt(parts, record);
            if (name == null) return Texts.Of("player.played_by_unnamed");
            return recordingPlayer > 0 && (parts.Count == 1 || record < parts[1].First)
                ? Texts.Of("player.calls_themself", recordingPlayer, name) : Texts.Of("player.played_by", name);
        }

        /// <summary>
        /// The names co-op seats are labelled with where the viewer's own computer knows none: each player's from their own tape. One that another
        /// player goes by too, or that reads as a player's number, gets the number beside it.
        /// </summary>
        /// <param name="typed">Player number to the name typed for that player's own tape.</param>
        /// <param name="known">Player number to the name this computer knows the player by.</param>
        public static Dictionary<int, UiText> Labels(IReadOnlyDictionary<int, string> typed, IReadOnlyDictionary<int, string> known, int players)
        {
            var labels = new Dictionary<int, UiText>();
            foreach (var (slot, name) in typed)
            {
                if (name == null || known.ContainsKey(slot)) continue;
                bool taken = typed.Any(o => o.Key != slot && Same(o.Value, name)) || known.Any(o => o.Key != slot && Same(o.Value, name))
                    || Enumerable.Range(1, Math.Max(players, 1)).Any(n => Same(Texts.Get("player.name", n), name) || Same(Texts.In(Texts.English, "player.name", n), name));
                labels[slot] = taken ? Texts.Of("player.name_and_number", name, Texts.Of("player.name", slot)) : UiText.Raw(name);
            }
            return labels;
        }

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
