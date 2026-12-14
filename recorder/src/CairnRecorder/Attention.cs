using Cairn.Tape;

namespace CairnRecorder;

/// <summary>
/// Format spec 5.12, registry 2.1 (key 33): what the players looked at and signalled between records (screens, hovers,
/// emotes, pings), none of which changes the run. Entries collect here as they end and ride on the next record written,
/// so they add no records; each says how many ms before that record it started. Ported from cairn-old-spgn
/// <c>SpgnWriter.AttentionLog</c> (E17), with a slot always written (the format has no null) and model IDs as text.
/// Game-free: the unit tests compile it.
/// </summary>
public sealed class AttentionLog
{
    public const ulong Key = 33;

    /// <summary>Entries one record carries at most; the rest of the gap's entries are counted in an overflow entry.</summary>
    public const int MaxPerRecord = 64;

    private readonly Func<long> _nowMs;
    private readonly List<(long StartMs, long? Duration, int Type, int Slot, object[] Detail)> _pending = new();
    private readonly Dictionary<(int Type, int Slot), (long StartMs, object[] Detail)> _open = new();
    private int _dropped;

    public AttentionLog(Func<long> nowMs) { _nowMs = nowMs; }

    /// <summary>Hovers shorter than this (ms) are passing glances and are not kept.</summary>
    public long MinHoverMs { get; set; } = 250;

    /// <summary>Screens shorter than this (ms) are not kept (a teammate's screen flickering between overlays).</summary>
    public long MinScreenMs { get; set; } = 100;

    public int PendingCount => _pending.Count;
    public int OpenCount => _open.Count;

    /// <summary>A moment (an emote, a ping): <c>[type, ago, slot, detail...]</c>.</summary>
    public void Moment(AttentionType type, int slot, params object[] detail) => Add(_nowMs(), null, (int)type, slot, detail);

    /// <summary>
    /// Opens a view (a screen, a hover) for a slot, closing the one of the same type open before it. A view with the same
    /// detail as the open one continues it. An empty detail closes the open view only.
    /// </summary>
    public void Open(AttentionType type, int slot, params object[] detail)
    {
        var key = ((int)type, slot);
        if (_open.TryGetValue(key, out var open) && SameDetail(open.Detail, detail)) return;
        Close(type, slot);
        if (detail.Length > 0) _open[key] = (_nowMs(), detail);
    }

    /// <summary>Closes the open view of a type for a slot, if any: it becomes an entry when it lasted long enough.</summary>
    public void Close(AttentionType type, int slot)
    {
        if (!_open.Remove(((int)type, slot), out var open)) return;
        long duration = _nowMs() - open.StartMs;
        long min = type == AttentionType.Hover ? MinHoverMs : MinScreenMs;
        if (duration < min) return;
        Add(open.StartMs, duration, (int)type, slot, open.Detail);
    }

    /// <summary>Closes every open view (the end of a recording).</summary>
    public void CloseAll()
    {
        foreach (var (type, slot) in _open.Keys.ToList()) Close((AttentionType)type, slot);
    }

    /// <summary>Sets key 33 on a record about to be written, with the entries that ended since the record before.</summary>
    public void Attach(CborValue record)
    {
        if (_pending.Count == 0 && _dropped == 0) return;
        long now = _nowMs();
        var list = CborValue.Arr();
        foreach (var e in _pending) list.Items.Add(Entry(e.Type, Math.Max(0, now - e.StartMs), e.Duration, e.Slot, e.Detail));
        if (_dropped > 0) list.Items.Add(CborValue.Arr(CborValue.UInt(0), CborValue.UInt(0), CborValue.UInt((ulong)_dropped)));
        record.Set(Key, list);
        _pending.Clear();
        _dropped = 0;
    }

    /// <summary>Forgets everything not yet written and every open view.</summary>
    public void Reset()
    {
        _pending.Clear();
        _open.Clear();
        _dropped = 0;
    }

    private void Add(long start, long? duration, int type, int slot, object[] detail)
    {
        if (_pending.Count >= MaxPerRecord) { _dropped++; return; }
        _pending.Add((start, duration, type, slot, detail));
    }

    private static CborValue Entry(int type, long ago, long? duration, int slot, object[] detail)
    {
        var a = CborValue.Arr(CborValue.UInt((ulong)type), CborValue.UInt((ulong)ago));
        if (duration is { } d) a.Items.Add(CborValue.UInt((ulong)Math.Max(0, d)));
        a.Items.Add(CborValue.UInt((ulong)Math.Max(0, slot)));
        foreach (var item in detail) a.Items.Add(Cbor.From(item));
        return a;
    }

    private static bool SameDetail(object[] a, object[] b) => a.Length == b.Length && a.Zip(b).All(p => Equals(p.First, p.Second));
}

/// <summary>Entry types of key 33 (registry 2.1). The numbers are part of the format.</summary>
public enum AttentionType
{
    /// <summary><c>[0, 0, n]</c>: n more entries ended in the gap than one record carries.</summary>
    Overflow = 0,
    /// <summary><c>[1, ago, duration, slot, screen, detail?]</c>: a screen the player had open.</summary>
    Screen = 1,
    /// <summary><c>[2, ago, duration, slot, hover, what]</c>: something the player hovered.</summary>
    Hover = 2,
    /// <summary><c>[3, ago, slot, reaction, x, y]</c>: an emote from the reaction wheel.</summary>
    Reaction = 3,
    /// <summary><c>[4, ago, slot]</c>: an end-turn ping.</summary>
    EndTurnPing = 4,
    /// <summary><c>[5, ago, slot, col, row]</c>: a map ping.</summary>
    MapPing = 5,
}

/// <summary>
/// Format spec 5.12, registry 2.2 (key 34): what the game offered the recording player, shown since the record before,
/// whether or not it was taken. Like key 33 it rides on the next record written. Ported from cairn-old-spgn
/// <c>SpgnWriter.OfferLog</c>. Game-free.
/// </summary>
public sealed class OfferLog
{
    public const ulong Key = 34;
    public const int MaxPerRecord = 16;

    private readonly List<CborValue> _pending = new();

    public int PendingCount => _pending.Count;

    public void Add(OfferType type, params object[] items)
    {
        if (_pending.Count >= MaxPerRecord) return;
        var a = CborValue.Arr(CborValue.UInt((ulong)type));
        foreach (var item in items) a.Items.Add(Cbor.From(item));
        _pending.Add(a);
    }

    public void Attach(CborValue record)
    {
        if (_pending.Count == 0) return;
        var list = CborValue.Arr();
        list.Items.AddRange(_pending);
        record.Set(Key, list);
        _pending.Clear();
    }

    public void Reset() => _pending.Clear();

    /// <summary>A card: the model, or [model, upgrades] when upgraded.</summary>
    public static object Card(string model, int upgrades) => upgrades > 0 ? new object[] { model, upgrades } : model;

    /// <summary>A shop entry: <c>[kind, price, state, model?]</c>; state 0 for sale, 1 on sale, 2 sold out.</summary>
    public static object[] ShopEntry(int kind, int price, bool stocked, bool onSale, object? model)
    {
        int state = !stocked ? 2 : onSale ? 1 : 0;
        return model == null ? new object[] { kind, Math.Max(0, price), state } : new object[] { kind, Math.Max(0, price), state, model };
    }

    /// <summary>An event option: its key, or <c>[key, locked, relic?]</c> when it is locked or shows a relic.</summary>
    public static object EventOption(string key, bool locked, string? relic) =>
        relic == null && !locked ? key : relic == null ? new object[] { key, locked } : new object[] { key, locked, relic };

    /// <summary>
    /// An event option's text key as written: <c>PAGE.OPTION</c> for the usual <c>EVENT.pages.PAGE.options.OPTION</c>
    /// of the event being played (the room entry names the event, Boundary key 10), else the whole key.
    /// </summary>
    public static string ShortEventKey(string eventEntry, string textKey)
    {
        string prefix = eventEntry + ".pages.";
        if (!textKey.StartsWith(prefix, StringComparison.Ordinal)) return textKey;
        var parts = textKey[prefix.Length..].Split('.');
        return parts.Length == 3 && parts[1] == "options" ? parts[0] + "." + parts[2] : textKey;
    }
}

/// <summary>Offer types of key 34 (registry 2.2). The numbers are part of the format.</summary>
public enum OfferType
{
    CardReward = 1,
    ChooseACard = 2,
    ChooseARelic = 3,
    TreasureRelics = 4,
    Rewards = 5,
    Shop = 6,
    EventOptions = 7,
}

/// <summary>
/// The registry 2.1 code tables: a game name maps to its number, and a name the table lacks is written as text, so a
/// later game build with new values loses nothing.
/// </summary>
public static class SideCodes
{
    /// <summary>Screens (the game's <c>NetScreenType</c> names, v0.114.0 order), then Cairn's own from 20.</summary>
    public static readonly IReadOnlyList<string> Screens = new[]
    {
        "None", "Room", "Map", "Settings", "Compendium", "DeckView", "CardPile", "SimpleCardsView", "CardSelection",
        "GameOver", "PauseMenu", "Rewards", "Feedback", "SharedRelicPicking", "RemotePlayerExpandedState",
    };

    public const int InspectCard = 20;
    public const int InspectRelic = 21;

    /// <summary>Piles (the game's <c>PileType</c> names, v0.114.0 order).</summary>
    public static readonly IReadOnlyList<string> Piles = new[] { "None", "Draw", "Hand", "Discard", "Exhaust", "Play", "Deck" };

    /// <summary>Reactions (the game's <c>ReactionType</c> names, v0.114.0 order).</summary>
    public static readonly IReadOnlyList<string> Reactions = new[]
    {
        "None", "Exclamation", "Skull", "ThumbDown", "SadSlime", "QuestionMark", "Heart", "ThumbUp", "HappyCultist",
    };

    /// <summary>Hover kinds.</summary>
    public const int HoverCard = 1, HoverRelic = 2, HoverPotion = 3, HoverRestOption = 4;

    public static object Code(IReadOnlyList<string> table, string name)
    {
        for (int i = 0; i < table.Count; i++) if (table[i] == name) return i;
        return name;
    }
}
