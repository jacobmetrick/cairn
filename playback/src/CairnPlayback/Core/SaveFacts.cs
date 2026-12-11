#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace CairnPlayback.Core
{
    /// <summary>
    /// A few facts of a run, read from a checkpoint's save or from the live game after a seek, to check that the seek
    /// landed on the run the checkpoint holds. Deck, relics and max HP must match (entering a room does not change them);
    /// HP and gold are only noted when they differ, since a relic can change them on entering a room.
    /// </summary>
    public sealed class SaveFacts
    {
        public string Seed;
        public sealed class PlayerFacts
        {
            public ulong NetId;
            public int CurrentHp, MaxHp, Gold, Deck, Relics, Potions;
        }
        public List<PlayerFacts> Players = new List<PlayerFacts>();

        /// <summary>From the game's save JSON (`SerializableRun`: `rng.seed`, `players[].current_hp`, …).</summary>
        public static SaveFacts FromSaveJson(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var f = new SaveFacts();
            if (root.TryGetProperty("rng", out var rng) && rng.ValueKind == JsonValueKind.Object && rng.TryGetProperty("seed", out var seed))
                f.Seed = seed.ValueKind == JsonValueKind.String ? seed.GetString() : seed.ToString();
            if (root.TryGetProperty("players", out var players) && players.ValueKind == JsonValueKind.Array)
                foreach (var p in players.EnumerateArray())
                    f.Players.Add(new PlayerFacts
                    {
                        NetId = p.TryGetProperty("net_id", out var id) && id.TryGetUInt64(out ulong n) ? n : 0,
                        CurrentHp = Int(p, "current_hp"),
                        MaxHp = Int(p, "max_hp"),
                        Gold = Int(p, "gold"),
                        Deck = Count(p, "deck"),
                        Relics = Count(p, "relics"),
                        Potions = p.TryGetProperty("potions", out var pots) && pots.ValueKind == JsonValueKind.Array
                            ? pots.EnumerateArray().Count(x => x.ValueKind != JsonValueKind.Null) : 0,
                    });
            return f;
        }

        private static int Int(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.TryGetInt32(out int i) ? i : 0;
        private static int Count(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.GetArrayLength() : 0;

        /// <summary>Differences of <paramref name="live"/> from this (the checkpoint's): what must match, then notes.</summary>
        public (List<string> Mismatches, List<string> Notes) Compare(SaveFacts live)
        {
            var bad = new List<string>();
            var notes = new List<string>();
            if (!string.IsNullOrEmpty(Seed) && !string.IsNullOrEmpty(live.Seed) && Seed != live.Seed) bad.Add($"seed {live.Seed}, the save {Seed}");
            if (live.Players.Count != Players.Count) { bad.Add($"{live.Players.Count} players, the save {Players.Count}"); return (bad, notes); }
            for (int i = 0; i < Players.Count; i++)
            {
                var s = Players[i];
                var l = Players.Count == 1 ? live.Players[0] : live.Players.FirstOrDefault(x => x.NetId == s.NetId);
                // By slot, never by net ID: on a Steam run that is a Steam ID.
                string who = Players.Count == 1 ? "" : $"player {i + 1}: ";
                if (l == null) { bad.Add($"{who}missing"); continue; }
                if (l.Deck != s.Deck) bad.Add($"{who}deck {l.Deck} cards, the save {s.Deck}");
                if (l.Relics != s.Relics) bad.Add($"{who}{l.Relics} relics, the save {s.Relics}");
                if (l.MaxHp != s.MaxHp) bad.Add($"{who}max HP {l.MaxHp}, the save {s.MaxHp}");
                if (l.CurrentHp != s.CurrentHp) notes.Add($"{who}HP {l.CurrentHp}, the save {s.CurrentHp}");
                if (l.Gold != s.Gold) notes.Add($"{who}gold {l.Gold}, the save {s.Gold}");
            }
            return (bad, notes);
        }
    }
}
