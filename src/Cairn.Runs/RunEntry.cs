#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Cairn.Tape;

namespace Cairn.Runs;

/// <summary>What an item of a run is.</summary>
public enum ItemKind : short { Card = 1, Relic = 2, Potion = 3, Badge = 4, Choice = 5, RestSite = 6 }

/// <summary>What became of it. The numbers are in the database: never reuse one.</summary>
public enum ItemHow : short
{
    /// <summary>There when the run ended.</summary>
    AtEnd = 1,
    /// <summary>Offered and taken.</summary>
    Picked = 2,
    /// <summary>Offered and not taken.</summary>
    Skipped = 3,
    /// <summary>Paid for. A card only: relics and potions from a shop are <see cref="Picked"/> in the game's own account.</summary>
    Bought = 4,
    /// <summary>Came without a choice, from an event for example.</summary>
    Gained = 5,
    Removed = 6,
    /// <summary>Turned into another card.</summary>
    Transformed = 7,
    Upgraded = 8,
    Used = 9,
    ThrownAway = 10,
}

/// <summary>One card, relic or whatever of the player whose run it is. <paramref name="Extra"/>: a card's enchantment, a badge's rarity.
/// <paramref name="Upgrade"/>: a card's upgrades, and how far a badge is above bronze (<see cref="LevelOf"/>), so that "this or better" is asked of both alike.</summary>
public sealed record RunItem(ItemKind Kind, ItemHow How, string What, int? Floor = null, int Upgrade = 0, string? Extra = null)
{
    /// <summary>Bronze 0, silver 1, gold 2. The same badge comes in one or more of them.</summary>
    public static int LevelOf(string rarity) => rarity switch { "silver" => 1, "gold" => 2, _ => 0 };
}

/// <summary>A room of the run. The player's numbers are those of the whole floor and stand at one room of it only: its first fight, else its first room.</summary>
public sealed record RunRoom(int Floor, int Act, string Point, string Kind, string What, int Turns, int? DamageTaken = null, int? Hp = null, int? MaxHp = null, int? Gold = null);

/// <summary>
/// The game's own account of a finished run, its <c>.run</c> file, as far as search and statistics need it. A tape holds the same (format spec 5.9), with
/// stand-ins for the players' IDs. Everything in it may be made up.
/// </summary>
public sealed record RunEntry
{
    /// <summary>Raised when this learns to read more: every run is then worked out again, in the background.</summary>
    public const int Version = 2;

    private const int MaxItems = 3000, MaxFloors = 400, MaxRooms = 800, MaxPlayers = 64;

    /// <summary>The players' IDs, sorted: the order that tapes number them by. Empty if the file doesn't give each a different one. Never to be shown or logged.</summary>
    public required ulong[] Players { get; init; }
    /// <summary>Which of <see cref="Players"/> it is about, from 0. Null: not known, and then <see cref="Items"/> is empty.</summary>
    public int? Own { get; init; }
    public string Character { get; init; } = "";
    /// <summary>The fight or event that ended the run. Null: nothing did.</summary>
    public string? EndedBy { get; init; }
    public IReadOnlyList<RunItem> Items { get; init; } = [];
    public IReadOnlyList<RunRoom> Rooms { get; init; } = [];

    /// <summary>The game's entry in a tape, exactly as it writes a run file. Null: the tape has none, as before Recorder 1.13.0.</summary>
    public static byte[]? InTape(Tape.Tape tape) =>
        tape.Records.LastOrDefault(r => r.Kind == Kind.RunEnd && !r.Superseded)?.Value.Get(11) is { Type: CborType.Bytes } entry ? entry.Bytes : null;

    /// <param name="own">Gets the sorted IDs and says which one it is about. Not asked if there is only one player.</param>
    /// <returns>Null: this is no such account.</returns>
    public static RunEntry? Read(ReadOnlyMemory<byte> json, Func<ulong[], int?> own)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 64 });
            return Read(document.RootElement, own);
        }
        catch (JsonException) { return null; }
        catch (InvalidOperationException) { return null; } // text that is no text, such as half a surrogate
    }

    /// <summary>The same for a file that is parsed already.</summary>
    /// <exception cref="InvalidOperationException">Text that is no text, such as half a surrogate.</exception>
    public static RunEntry? Read(JsonElement run, Func<ulong[], int?> own)
    {
        var players = ListOf(run, "players").Take(MaxPlayers + 1).ToList();
        if (players.Count is 0 or > MaxPlayers) return null;
        var ids = players.ConvertAll(p => Id(p, "id"));
        ulong[] sorted = ids.All(i => i != null) && ids.Distinct().Count() == ids.Count ? ids.Select(i => i!.Value).Order().ToArray() : [];
        int? place = players.Count == 1 ? 0 : sorted.Length > 0 && own(sorted) is int known && known >= 0 && known < sorted.Length ? known : null;
        ulong? id = place is int p1 && sorted.Length > 0 ? sorted[p1] : null;
        JsonElement? player = place == null ? null : players.Count == 1 ? players[0] : players[ids.IndexOf(id)];

        var names = new Names(Number(run, "schema_version"));
        var items = new List<RunItem>();
        if (player is { } its) AtEnd(its, names, items);
        var rooms = Floors(run, names, items, players.Count == 1, place == null ? null : id);
        if (items.Count > MaxItems) items.RemoveRange(MaxItems, items.Count - MaxItems);
        return new RunEntry
        {
            Players = sorted, Own = place, Character = player is { } who ? names.Of(Text(who, "character")) : "",
            EndedBy = True(run, "win") ? null : Ended(names.Of(Text(run, "killed_by_encounter"))) ?? Ended(names.Of(Text(run, "killed_by_event"))),
            Items = items, Rooms = rooms,
        };
    }

    /// <summary>The game writes <c>NONE.NONE</c> when nothing did.</summary>
    private static string? Ended(string by) => by.Length == 0 || by.StartsWith("NONE.", StringComparison.Ordinal) ? null : by;

    private static void AtEnd(JsonElement player, Names names, List<RunItem> items)
    {
        foreach (var card in ListOf(player, "deck").Take(MaxItems)) Add(items, Card(card, ItemHow.AtEnd, null, names));
        foreach (var relic in ListOf(player, "relics").Take(MaxItems)) Add(items, new(ItemKind.Relic, ItemHow.AtEnd, names.Of(Text(relic, "id")), Floor(relic)));
        foreach (var potion in ListOf(player, "potions").Take(100)) Add(items, new(ItemKind.Potion, ItemHow.AtEnd, names.Of(Text(potion, "id"))));
        foreach (var badge in ListOf(player, "badges").Take(200)) Add(items, new(ItemKind.Badge, ItemHow.AtEnd, names.Of(Text(badge, "id")), Upgrade: RunItem.LevelOf(Text(badge, "rarity") ?? ""), Extra: Plain.Text(Text(badge, "rarity"), 40)));
    }

    /// <summary>Goes through the map's floors, counted from 1 through all acts, as the game and Playback do.</summary>
    private static List<RunRoom> Floors(JsonElement run, Names names, List<RunItem> items, bool alone, ulong? id)
    {
        var rooms = new List<RunRoom>();
        int floor = 0, act = 0;
        foreach (var points in ListOf(run, "map_point_history").Take(64))
        {
            act++;
            if (points.ValueKind != JsonValueKind.Array) continue;
            foreach (var point in points.EnumerateArray())
            {
                if (++floor > MaxFloors) return rooms;
                string kind = Plain.Text(Text(point, "map_point_type"), 40);
                var here = ListOf(point, "rooms").Take(10).Select(r => new RunRoom(floor, act, kind, Plain.Text(Text(r, "room_type"), 40), names.Of(Text(r, "model_id")), Plain.Number(Number(r, "turns_taken")))).ToList();
                JsonElement? stats = alone ? First(ListOf(point, "player_stats")) : id == null ? null : First(ListOf(point, "player_stats").Where(s => Id(s, "player_id") == id));
                if (stats is { } own)
                {
                    int at = Math.Max(0, here.FindIndex(r => r.What.StartsWith("ENCOUNTER.", StringComparison.Ordinal)));
                    if (here.Count > 0) here[at] = here[at] with { DamageTaken = Plain.Number(Number(own, "damage_taken")), Hp = Plain.Number(Number(own, "current_hp")), MaxHp = Plain.Number(Number(own, "max_hp")), Gold = Plain.Number(Number(own, "current_gold")) };
                    if (items.Count < MaxItems) Choices(own, floor, here.Any(r => r.Kind == "shop"), names, items);
                }
                if (rooms.Count + here.Count <= MaxRooms) rooms.AddRange(here);
            }
        }
        return rooms;
    }

    private static void Choices(JsonElement stats, int floor, bool shop, Names names, List<RunItem> items)
    {
        // Every card that came, picked ones included. What is left over after those came another way; in a shop, it was paid for.
        var gained = ListOf(stats, "cards_gained").Take(MaxItems).Select(c => Card(c, shop ? ItemHow.Bought : ItemHow.Gained, floor, names)).ToList();
        foreach (var choice in ListOf(stats, "card_choices").Take(MaxItems))
        {
            if (Get(choice, "card") is not { } offered) continue;
            var card = Card(offered, True(choice, "was_picked") ? ItemHow.Picked : ItemHow.Skipped, floor, names);
            Add(items, card);
            if (card.How == ItemHow.Picked && gained.FindIndex(g => g.What == card.What) is >= 0 and var same) gained.RemoveAt(same);
        }
        foreach (var card in gained) Add(items, card);

        foreach (var (list, kind) in new[] { ("relic_choices", ItemKind.Relic), ("potion_choices", ItemKind.Potion) })
            foreach (var choice in ListOf(stats, list).Take(MaxItems)) Add(items, new(kind, True(choice, "was_picked") ? ItemHow.Picked : ItemHow.Skipped, names.Of(Text(choice, "choice")), floor));
        // An Ancient's offers. A relic that was taken is among the relics already.
        foreach (var choice in ListOf(stats, "ancient_choice").Take(100))
        {
            bool taken = True(choice, "was_chosen");
            var title = Get(choice, "title") ?? default;
            if (Text(title, "table") != "relics") Add(items, new(ItemKind.Choice, taken ? ItemHow.Picked : ItemHow.Skipped, Plain.Text(Text(title, "key")), floor));
            else if (!taken) Add(items, new(ItemKind.Relic, ItemHow.Skipped, names.Of("RELIC." + Text(choice, "TextKey")), floor));
        }
        foreach (var choice in ListOf(stats, "event_choices").Take(100))
            if (Get(choice, "title") is { } title && Text(title, "table") == "events") Add(items, new(ItemKind.Choice, ItemHow.Picked, Plain.Text(Text(title, "key")), floor));
        foreach (string? choice in Texts(stats, "rest_site_choices")) Add(items, new(ItemKind.RestSite, ItemHow.Picked, Plain.Text(choice), floor));

        foreach (var card in ListOf(stats, "cards_removed").Take(MaxItems)) Add(items, Card(card, ItemHow.Removed, floor, names));
        foreach (var change in ListOf(stats, "cards_transformed").Take(MaxItems))
        {
            if (Get(change, "original_card") is { } before) Add(items, Card(before, ItemHow.Transformed, floor, names));
            if (Get(change, "final_card") is { } after) Add(items, Card(after, ItemHow.Gained, floor, names));
        }
        foreach (string? card in Texts(stats, "upgraded_cards")) Add(items, new(ItemKind.Card, ItemHow.Upgraded, names.Of(card), floor));
        foreach (string? relic in Texts(stats, "relics_removed")) Add(items, new(ItemKind.Relic, ItemHow.Removed, names.Of(relic), floor));
        foreach (string? potion in Texts(stats, "potion_used")) Add(items, new(ItemKind.Potion, ItemHow.Used, names.Of(potion), floor));
        foreach (string? potion in Texts(stats, "potion_discarded")) Add(items, new(ItemKind.Potion, ItemHow.ThrownAway, names.Of(potion), floor));
    }

    /// <param name="floor">Null: the floor it came on, as the card itself says.</param>
    private static RunItem Card(JsonElement card, ItemHow how, int? floor, Names names) => new(ItemKind.Card, how, names.Of(Text(card, "id")), floor ?? Floor(card), Plain.Number(Number(card, "current_upgrade_level"), 0, 999),
        Get(card, "enchantment") is { } enchantment && names.Of(Text(enchantment, "id")) is { Length: > 0 } id ? id : null);

    private static void Add(List<RunItem> items, RunItem item)
    {
        if (item.What.Length > 0 && items.Count < MaxItems) items.Add(item);
    }

    private static int? Floor(JsonElement of) => Number(of, "floor_added_to_deck") is long floor ? Plain.Number(floor, 0, 10_000) : null;

    private static JsonElement? Get(JsonElement of, string name) => of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var value) ? value : null;
    private static string? Text(JsonElement of, string name) => Get(of, name) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;
    private static bool True(JsonElement of, string name) => Get(of, name) is { ValueKind: JsonValueKind.True };
    private static ulong? Id(JsonElement of, string name) => Get(of, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetUInt64(out ulong id) ? id : null;
    private static long? Number(JsonElement of, string name) => Get(of, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetDouble(out double d) && Math.Abs(d) < 1e15 ? (long)d : null;
    private static IEnumerable<JsonElement> ListOf(JsonElement of, string name) => Get(of, name) is { ValueKind: JsonValueKind.Array } v ? v.EnumerateArray() : [];
    private static IEnumerable<string?> Texts(JsonElement of, string name) => ListOf(of, name).Take(MaxItems).Select(t => t.ValueKind == JsonValueKind.String ? t.GetString() : null);
    private static JsonElement? First(IEnumerable<JsonElement> of) { foreach (var item in of) return item; return null; }

    /// <summary>
    /// The IDs the game gave another name later. It replaces them itself when it loads an older run file (its <c>RunHistory</c> migrations), so a search finds
    /// old runs by today's names. By the file's own version, as a name may come back for something else. To be looked at with every new game version.
    /// </summary>
    private readonly struct Names(long? schema)
    {
        private static readonly (int Since, string Before, string Now)[] Renamed =
        [
            (9, "CARD.PREPARE", "CARD.PREPARED"),
            (9, "ENCOUNTER.TOADPOLES_NORMAL", "ENCOUNTER.SEAPUNK_NORMAL"),
            (10, "CARD.SCARE", "CARD.SIDESTEP"), // game v0.110
            (12, "CARD.RAPID_SHOT", "CARD.TWIN_SHOT"), // game v0.114
        ];

        public string Of(string? id)
        {
            string name = Plain.Text(id);
            foreach (var (since, before, now) in Renamed)
                if (schema < since && name == before) name = now;
            return name;
        }
    }
}
