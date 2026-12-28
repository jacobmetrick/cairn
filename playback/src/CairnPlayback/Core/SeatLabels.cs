#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using Cairn.Tape;

namespace CairnPlayback.Core
{
    /// <summary>
    /// What a co-op seat is called by the name typed for its tape (format spec 5.16, docs/design/player-name.md). No other line of Playback shows a
    /// typed name (the user, 2026-12-27): it is in the tape. <see cref="PlayedParts"/> has made the names plain.
    /// </summary>
    public static class SeatLabels
    {
        /// <summary>
        /// The names co-op seats are labelled with where the viewer's own computer knows none: each player's from their own tape. One that another
        /// player goes by too, or that reads as a player's number, gets the number beside it.
        /// </summary>
        /// <param name="typed">Player number to the name typed for that player's own tape.</param>
        /// <param name="known">Player number to the name this computer knows the player by.</param>
        public static Dictionary<int, UiText> Of(IReadOnlyDictionary<int, string> typed, IReadOnlyDictionary<int, string> known, int players)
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
