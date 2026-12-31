using System.Text;
using System.Text.Json;
using Cairn.Tape;

namespace Cairn.Server.Tests;

/// <summary>Tapes and run files of runs nobody played.</summary>
internal sealed record MadeUp
{
    public const long Noon = 1_765_454_400; // 2025-12-11 12:00 UTC

    public string Seed { get; init; } = "SEED1";
    public long Start { get; init; } = Noon;
    public string[] Characters { get; init; } = ["CHARACTER.IRONCLAD"];
    public int Ascension { get; init; } = 5;
    /// <summary>Net IDs of the players. The recording one is at <see cref="Seat"/>.</summary>
    public ulong[] Players { get; init; } = [1];
    public int Seat { get; init; } = 1;
    public string[] Acts { get; init; } = ["ACT.OVERGROWTH"];
    /// <summary>Makes another recording of the same run.</summary>
    public int Variant { get; init; }
    public string Game { get; init; } = "v0.115.0";
    public long Mode { get; init; } = 1;
    public int Floor { get; init; } = 48;
    /// <summary>With decks, floors and choices, in the run file and at the tape's end: <see cref="Entry"/>.</summary>
    public bool Story { get; init; }
    /// <summary>The account of each seat in the run file. With <see cref="Turned"/>, the players' places are the other way round than their accounts, as they often are.</summary>
    public ulong[]? Accounts { get; init; }
    public bool Turned { get; init; }
    public int Schema { get; init; } = 12;
    /// <summary>The story's five floors this often, for a run as long as real ones.</summary>
    public int Repeats { get; init; } = 1;
    public bool Win { get; init; } = true;
    public int RunTime { get; init; } = 2712;
    /// <summary>Another name for CARD.LEFT_ONE of the second floor, and for the fight there.</summary>
    public string Offered { get; init; } = "CARD.LEFT_ONE";
    /// <summary>How rare its badge is.</summary>
    public string Badge { get; init; } = "gold";
    public string Fight { get; init; } = "ENCOUNTER.SLIMES";
    public bool TakesOffered { get; init; }
    public bool GivenUp { get; init; }
    /// <summary>The floors that the tape has a room and a checkpoint for.</summary>
    public int[] Rooms { get; init; } = [];
    public long[] Capabilities { get; init; } = [1, 2, 3, 4, 5, 7, 14];

    /// <summary>A co-op run of Ironclad and Silent, seen from one seat.</summary>
    public static MadeUp Coop(int seat, long start = Noon) => new() { Characters = ["CHARACTER.IRONCLAD", "CHARACTER.SILENT"], Players = [1, 2], Seat = seat, Start = start, Variant = seat };

    private static CborValue Texts(IEnumerable<string> texts) => CborValue.Arr(texts.Select(CborValue.Str).ToArray());

    private CborValue Header()
    {
        var run = CborValue.NewMap().Set(1, Texts(Turned ? Characters.Reverse() : Characters)).Set(2, (ulong)Ascension).Set(3, (ulong)Mode).Set(4, Texts([])).Set(6, (ulong)Characters.Length).Set(9, (ulong)Start).Set(10, Texts(Acts));
        var players = CborValue.NewMap();
        foreach (ulong id in Players) players.Set(id, CborValue.NewMap());
        return CborValue.NewMap().Set(1, Seed).Set(2, Game).Set(3, CborValue.Arr()).Set(5, run).Set(6, Texts(["cairn-recorder", "1.30.0"])).Set(8, (ulong)Start)
            .Set(10, CborValue.Bool(Characters.Length > 1)).Set(120, players).Set(140, 1UL).Set(141, CborValue.Arr(Capabilities.Select(c => CborValue.UInt((ulong)c)).ToArray())).Set(142, Players[Seat - 1]);
    }

    public byte[] Tape(bool closed = true, bool recompressed = false)
    {
        var storage = new MemoryTapeStorage();
        using (var writer = TapeWriter.Create(storage, "a", Header())) Finish(writer, closed);
        return recompressed ? TapeRepack.Repack(storage.Read("a")) : storage.Read("a");
    }

    /// <summary>The run taken over from this one's tape, some time later.</summary>
    public byte[] Branch(byte[] source, string sourceName, int variant = 1, byte[]? otherHash = null)
    {
        var header = TapeReader.Read(source).Header;
        header.Set(BranchInfo.HeaderKey, new BranchInfo { SourceName = sourceName, SourceHash = otherHash ?? TapeReader.ReadSummary(source).index.Sha256, Copied = 1, SourceRecords = 2, Reason = "the player took over", Unix = Start + 100_000 + variant, RecorderName = "cairn-recorder", RecorderVersion = "1.30.0" }.ToCbor());
        var storage = new MemoryTapeStorage();
        using (var writer = TapeWriter.Create(storage, "a", header)) (this with { Variant = 1000 + variant }).Finish(writer, true);
        return storage.Read("a");
    }

    private void Finish(TapeWriter writer, bool closed)
    {
        writer.Append(CborDiag.Parse("{0: 3, 2: 0, 5: 0, 6: 0, 7: \"\"}"));
        foreach (int floor in Rooms)
        {
            writer.Append(CborDiag.Parse($"{{0: 20, 1: 1, 2: {floor}, 3: 0, 4: h'7b7d', 5: {{1: 0, 2: 0, 3: {{1: [0, 0]}}}}, 8: 13}}"));
            writer.Append(CborDiag.Parse($"{{0: 3, 2: 1, 5: {floor}, 6: 0, 7: \"CombatRoom\"}}"));
        }
        // Enough that compressing it again makes other bytes.
        for (int i = 0; i < 40; i++) writer.Append(CborDiag.Parse($"{{0: 7, 2: {i}, 3: {Variant * 1000 + i}, 4: \"finished action {i} of variant {Variant} of {Seed} at {Start}\"}}"));
        if (Story) writer.Append(CborDiag.Parse($"{{0: 23, 1: 0, 11: h'{Convert.ToHexString(Entry(Players))}'}}"));
        if (closed) writer.Close(CborDiag.Parse($"{{1: 0, 2: {Floor}, 3: 1234, 4: 2}}"));
    }

    /// <param name="note">Makes other bytes of the same history, as the mod does when it writes one again.</param>
    public byte[] RunFile(string note = "", bool win = true) => Story ? Entry(Accounts ?? Characters.Select((_, i) => 76561190000000000UL + (ulong)i).ToArray(), note) : Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new Dictionary<string, object>
    {
        ["schema_version"] = 9, ["platform_type"] = "steam", ["game_mode"] = "standard", ["is_custom_game"] = false, ["win"] = win, ["seed"] = Seed, ["start_time"] = Start, ["run_time"] = 2712.5, ["ascension"] = Ascension,
        ["build_id"] = Game, ["was_abandoned"] = false, ["acts"] = Acts, ["modifiers"] = Array.Empty<object>(), ["note"] = note,
        ["players"] = Characters.Select((c, i) => new Dictionary<string, object> { ["id"] = 76561190000000000UL + (ulong)i, ["character"] = c }),
        ["map_point_history"] = new[] { new int[17], new int[16], new int[15] },
    }));

    /// <summary>The game's account of a short run of five floors. Each seat has cards and a relic of its own: CARD.MINE_1, RELIC.MINE_1 for the first.</summary>
    private byte[] Entry(ulong[] ids, string note = "")
    {
        int[] seats = Enumerable.Range(1, Characters.Length).ToArray();
        if (Turned) Array.Reverse(seats);
        object Card(string id, int upgrade = 0, int floor = 1, string? enchantment = null) => new { id, current_upgrade_level = upgrade, floor_added_to_deck = floor, enchantment = enchantment == null ? null : new { id = enchantment, amount = 1 } };
        object Point(string type, (string Type, string Id, int Turns)[] rooms, Func<int, Dictionary<string, object>> stats) => new
        {
            map_point_type = type, rooms = rooms.Select(r => new { room_type = r.Type, model_id = r.Id, turns_taken = r.Turns }),
            player_stats = seats.Select(s => { var own = stats(s); own["player_id"] = ids[s - 1]; own["damage_taken"] = s * 10; own["current_hp"] = 60; own["max_hp"] = 80; own["current_gold"] = 99; return own; }),
        };
        return JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
        {
            ["schema_version"] = Schema, ["game_mode"] = "standard", ["win"] = Win, ["seed"] = Seed, ["start_time"] = Start, ["run_time"] = RunTime, ["ascension"] = Ascension, ["build_id"] = Game, ["was_abandoned"] = GivenUp,
            ["acts"] = Acts, ["modifiers"] = Array.Empty<object>(), ["note"] = note, ["killed_by_encounter"] = Win ? "NONE.NONE" : "ENCOUNTER.BIG_BOSS", ["killed_by_event"] = "NONE.NONE",
            ["players"] = seats.Select(s => new
            {
                id = ids[s - 1], character = Characters[s - 1], relics = new[] { new { id = $"RELIC.MINE_{s}", floor_added_to_deck = 1 } }, potions = new[] { new { id = "POTION.FIRE_POTION", slot_index = 0 } },
                deck = new[] { Card("CARD.STRIKE"), Card("CARD.STRIKE"), Card($"CARD.MINE_{s}", 1, 2, "ENCHANTMENT.SHARP"), Card("CARD.SCARE", 0, 3) }, badges = new[] { new { id = "SPEEDY", rarity = Badge } },
            }),
            ["map_point_history"] = Enumerable.Range(0, Repeats).SelectMany(_ => new[]
            {
                new[]
                {
                    Point("ancient", [("event", "EVENT.NEOW", 0)], s => new() { ["relic_choices"] = new[] { new { choice = $"RELIC.MINE_{s}", was_picked = true } }, ["ancient_choice"] = new[] { Ancient($"MINE_{s}", true), Ancient("NOT_TAKEN", false) } }),
                    Point("monster", [("monster", Fight, 3)], s => new()
                    {
                        ["card_choices"] = new object[] { new { card = Card($"CARD.MINE_{s}"), was_picked = true }, new { card = Card(Offered), was_picked = TakesOffered } }, ["cards_gained"] = TakesOffered ? new[] { Card(Offered), Card($"CARD.MINE_{s}") } : new[] { Card($"CARD.MINE_{s}") }, ["potion_used"] = new[] { "POTION.BLOCK_POTION" },
                    }),
                    Point("shop", [("shop", "", 0)], s => new() { ["card_choices"] = new object[] { new { card = Card("CARD.TOO_DEAR"), was_picked = false } }, ["cards_gained"] = new[] { Card("CARD.SCARE") }, ["cards_removed"] = new[] { Card("CARD.CURSE") } }),
                },
                [
                    Point("unknown", [("event", "EVENT.AMBUSH", 0), ("monster", "ENCOUNTER.AMBUSHERS", 5)], s => new() { ["event_choices"] = new[] { new { title = new { key = "AMBUSH.pages.INITIAL.options.FIGHT.title", table = "events" } } } }),
                    Point("rest_site", [("rest_site", "", 0)], s => new() { ["rest_site_choices"] = new[] { "SMITH" }, ["upgraded_cards"] = new[] { $"CARD.MINE_{s}" } }),
                ],
            }),
        });

        static object Ancient(string key, bool chosen) => new { TextKey = key, title = new { key = key + ".title", table = "relics" }, was_chosen = chosen };
    }
}
