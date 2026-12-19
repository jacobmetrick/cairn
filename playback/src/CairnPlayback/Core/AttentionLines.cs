using System.Globalization;

namespace CairnPlayback.Core;

/// <summary>
/// Format spec 5.12, registry 2.1 and 2.2: what the recording player looked at (record key 33) and was offered (key 34),
/// as lines for the overlay's Attention section (0.28.0). Game-free: names come from the caller (<see cref="Name"/>, the
/// game's titles in a run), else from the model ID itself. Never a step: a replay is the same with or without them.
/// Tapes without the keys give no lines.
/// </summary>
public static class AttentionLines
{
    public const long AttentionKey = 33, OffersKey = 34;

    /// <summary>One line: the record it came from, and when it started, in ms before that record (0 for an offer).</summary>
    public sealed record Line(int Record, long Ago, string Text, bool Offer);

    /// <summary>
    /// The lines of the records numbered after <paramref name="afterRecord"/> up to <paramref name="upToRecord"/>, in order:
    /// each record's offers, then its attention by start. <paramref name="localSlot"/> is the replayed seat's slot (its
    /// entries are the player's own; a teammate's are prefixed "Player N").
    /// </summary>
    public static List<Line> Between(IEnumerable<TapeRecord> records, int afterRecord, int upToRecord, int localSlot = 0, Func<string, string?>? name = null)
    {
        var lines = new List<Line>();
        foreach (var r in records)
        {
            if (r.Index <= afterRecord || r.Index > upToRecord) continue;
            lines.AddRange(Of(r, localSlot, name));
        }
        return lines;
    }

    /// <summary>True when any record holds key 33 or 34.</summary>
    public static bool Any(IEnumerable<TapeRecord> records) => records.Any(r => r.Raw.Has(AttentionKey) || r.Raw.Has(OffersKey));

    public static IEnumerable<Line> Of(TapeRecord r, int localSlot = 0, Func<string, string?>? name = null)
    {
        var namer = new Namer(name);
        var lines = new List<Line>();
        foreach (var o in r.Raw.List(OffersKey) ?? new List<object?>())
            if (o is List<object?> offer && Offer(offer, namer) is { } text) lines.Add(new Line(r.Index, 0, text, true));
        var attention = new List<Line>();
        foreach (var a in r.Raw.List(AttentionKey) ?? new List<object?>())
            if (a is List<object?> entry && Attention(entry, localSlot, namer) is { } line) attention.Add(new Line(r.Index, line.Ago, line.Text, false));
        lines.AddRange(attention.OrderByDescending(l => l.Ago));
        return lines;
    }

    // ---- key 33 ----

    private static (long Ago, string Text)? Attention(List<object?> e, int localSlot, Namer n)
    {
        if (e.Count < 2 || Num(e[0]) is not { } type) return null;
        long ago = Num(e[1]) ?? 0;
        string Who(object? slot, string text) => Num(slot) is { } s && s != localSlot ? Texts.Get("attention.who", Texts.Get("player.name", s + 1), text) : text;
        switch (type)
        {
            case 0:
                return (0, Texts.Get("attention.more", Num(At(e, 2)) ?? 0));
            case 1 when e.Count >= 5:
                return (ago, Who(e[3], Timed(Screen(e[4], At(e, 5), n), e[2])));
            case 2 when e.Count >= 6:
                string what = Num(e[4]) == 4 ? Texts.Get("attention.rest_option", (Num(e[5]) ?? 0) + 1) : n.Model(e[5]);
                return (ago, Who(e[3], Timed(Texts.Get("attention.hovered", what), e[2])));
            case 3 when e.Count >= 4:
                return (ago, Who(e[2], Texts.Get("attention.emote", Reaction(e[3]))));
            case 4:
                return (ago, Who(At(e, 2), Texts.Get("attention.ping_end")));
            case 5 when e.Count >= 5:
                return (ago, Who(e[2], Texts.Get("attention.ping_map", Num(e[3]) + 1, Num(e[4]) + 1)));
            default:
                return null;
        }
    }

    private static readonly string[] Piles = { "", "attention.pile_draw", "attention.pile_hand", "attention.pile_discard", "attention.pile_exhaust", "attention.pile_play", "attention.pile_deck" };

    private static readonly string[] Reactions = { "", "!", "attention.skull", "attention.thumbs_down", "attention.sad_slime", "?", "attention.heart", "attention.thumbs_up", "attention.happy_cultist" };

    private static string Screen(object? code, object? detail, Namer n)
    {
        if (code is string name) return Texts.Get("attention.looked", Words(name));
        return Num(code) switch
        {
            2 => Texts.Get("attention.map"),
            3 => Texts.Get("attention.settings"),
            4 => Texts.Get("attention.compendium"),
            5 => Texts.Get("attention.pile_deck"),
            6 => Num(detail) is { } p && p > 0 && p < Piles.Length ? Texts.Get(Piles[p]) : Texts.Get("attention.pile"),
            7 => Texts.Get("attention.cards"),
            8 => Texts.Get("attention.choosing_cards"),
            9 => Texts.Get("attention.game_over"),
            10 => Texts.Get("attention.paused"),
            11 => Texts.Get("attention.rewards_screen"),
            12 => Texts.Get("attention.feedback"),
            13 => Texts.Get("attention.shared_relic"),
            14 => Num(detail) is { } s ? Texts.Get("attention.player_deck", s + 1) : Texts.Get("attention.mate_deck"),
            20 => Texts.Get("attention.inspected", n.Model(detail)),
            21 => Texts.Get("attention.inspected", n.Model(detail)),
            { } other => Texts.Get("attention.screen_n", other),
            null => Texts.Get("attention.a_screen"),
        };
    }

    private static string Reaction(object? code) => code is string s ? Words(s)
        : Num(code) is { } i && i > 0 && i < Reactions.Length ? Texts.Get(Reactions[i]) : "?";

    // ---- key 34 ----

    private static string? Offer(List<object?> o, Namer n)
    {
        if (o.Count == 0 || Num(o[0]) is not { } type) return null;
        var items = o.Skip(1).ToList();
        switch (type)
        {
            case 1: return Texts.Get("attention.card_reward", List(items.Select(n.Card)));
            case 2:
                bool skip = items.Count > 0 && items[0] is true;
                return Texts.Get(skip ? "attention.choose_card_skip" : "attention.choose_card", List(items.Skip(1).Select(n.Card)));
            case 3: return Texts.Get("attention.choose_relic", List(items.Select(n.Model)));
            case 4: return Texts.Get("attention.chest", List(items.Select(n.Model)));
            case 5: return Texts.Get("attention.rewards", List(items.Select(i => Reward(i, n))));
            case 6: return Texts.Get("attention.shop", List(items.Select(i => ShopEntry(i, n))));
            case 7: return items.Count == 0 ? null : Texts.Get("attention.options", List(items.Select(EventOption)));
            default: return null;
        }
    }

    private static string Reward(object? r, Namer n)
    {
        if (r is not List<object?> a || a.Count == 0) return "?";
        object? value = At(a, 1);
        return a[0] is string other ? Words(other) : Num(a[0]) switch
        {
            1 => Texts.Get("attention.a_card"),
            2 => Texts.Get("attention.gold", Num(value) ?? 0),
            3 or 4 => value == null ? "?" : n.Model(value),
            5 => Texts.Get("attention.remove_card"),
            6 => value == null ? Texts.Get("attention.a_card") : n.Model(value),
            7 => Texts.Get("attention.upgrade_card"),
            _ => "?",
        };
    }

    private static string ShopEntry(object? e, Namer n)
    {
        if (e is not List<object?> a || a.Count < 3) return "?";
        string what = Num(a[0]) == 4 ? Texts.Get("attention.card_removal") : n.Card(At(a, 3));
        return Texts.Get(Num(a[2]) switch { 1 => "attention.price_sale", 2 => "attention.price_sold", _ => "attention.price" }, what, Num(a[1]) ?? 0);
    }

    private static string EventOption(object? o)
    {
        if (o is string key) return OptionName(key);
        if (o is not List<object?> a || a.Count == 0 || a[0] is not string k) return "?";
        bool locked = At(a, 1) is true;
        string option = At(a, 2) is string r ? Texts.Get("attention.option_relic", OptionName(k), Namer.Pretty(r)) : OptionName(k);
        return locked ? Texts.Get("attention.option_locked", option) : option;
    }

    private static string OptionName(string key)
    {
        var parts = key.Split('.');
        // PAGE.OPTION, or a whole key ending in options.OPTION(.title).
        string last = parts.Length >= 1 ? parts[^1] : key;
        if (last is "title" or "description" && parts.Length >= 2) last = parts[^2];
        return Words(last);
    }

    // ---- helpers ----

    private sealed class Namer
    {
        private readonly Func<string, string?>? _name;
        public Namer(Func<string, string?>? name) { _name = name; }

        public string Model(object? id)
        {
            if (id is not string s) return "?";
            string? named = null;
            try { named = _name?.Invoke(s); } catch { named = null; }
            return string.IsNullOrWhiteSpace(named) ? Pretty(s) : named!;
        }

        public string Card(object? card) => card switch
        {
            string s => Model(s),
            List<object?> a when a.Count >= 2 => Model(a[0]) + (Num(a[1]) is { } u && u > 1 ? $"+{u}" : "+"),
            _ => "?",
        };

        /// <summary><c>CARD.SHRUG_IT_OFF</c> → <c>Shrug It Off</c>.</summary>
        public static string Pretty(string id) => Words(id.Contains('.') ? id[(id.IndexOf('.') + 1)..] : id);
    }

    private static string Words(string s)
    {
        var text = s.Replace('_', ' ').Trim().ToLowerInvariant();
        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(text);
    }

    private static string List(IEnumerable<string> items)
    {
        var l = items.ToList();
        return l.Count == 0 ? Texts.Get("attention.nothing") : string.Join(Texts.Get("join.list"), l);
    }

    private static string Timed(string text, object? ms) => Num(ms) is { } m ? Texts.Get("attention.timed", text, Texts.Get("unit.seconds", (m / 1000.0).ToString("0.0", CultureInfo.InvariantCulture))) : text;

    private static object? At(List<object?> a, int i) => i < a.Count ? a[i] : null;

    private static long? Num(object? o) => o switch { long l => l, ulong u => (long)Math.Min(u, long.MaxValue), int i => i, _ => null };
}
