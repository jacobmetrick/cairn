using Cairn.Tape;

namespace CairnTool;

/// <summary>
/// `raw`: the raw input layer of each tape (format spec 5.7). Every RawInput is well formed (sender, form 2, a known
/// message type, bytes); per room, the local player's RawInputs pair up with the meaning-level records of the same
/// inputs; and no Fault says a raw form failed the recorder's round trip (<c>check_raw_inputs</c>). The bytes
/// themselves are the game's and need the game to decode: the recorder's round trip does that while it records.
/// </summary>
public static class Raw
{
    /// <summary>The message types a RawInput holds (recorder Records.RawInputMessageTypes, game v0.114.0).</summary>
    public static readonly IReadOnlySet<string> MessageTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        "RewardSelectedMessage", "RewardSetSkippedMessage", "MerchantEntryPurchasedMessage", "CardRemovedMessage",
        "OptionIndexChosenMessage", "VotedForSharedEventOptionMessage", "RestSiteSkippedMessage",
        "TreasureChestOpenedMessage", "CrystalSphereRewardsMessage",
    };

    /// <summary>One per-room pairing rule: the raw messages of an input against the meaning-level records of it.</summary>
    sealed class Pair
    {
        public string Name = "";
        public int Raw, Meaning;
        /// <summary>How many more raw messages than meaning-level records the room may hold (reward: card screens left without a pick).</summary>
        public int Slack;
    }

    public sealed class Result
    {
        public int Records, RawInputs, Problems;
        public SortedDictionary<string, int> ByType = new(StringComparer.Ordinal);
        public SortedDictionary<string, (int raw, int meaning)> Pairs = new(StringComparer.Ordinal);
        public List<string> Lines = new();
        public List<string> Notes = new();
    }

    public static int Run(Options opt, TextWriter o, TextWriter err)
    {
        int worst = Exit.Ok;
        foreach (var path in opt.Files)
        {
            int code = Cli.TryLoad(opt, path, out var l, out var why);
            if (l == null)
            {
                o.WriteLine($"{path}: {(code == Exit.Unreadable ? "NOT A READABLE TAPE" : "CANNOT OPEN")}: {why}");
                worst = Math.Max(worst, code);
                continue;
            }
            var r = Check(l.Tape);
            if (r.Problems > 0) worst = Math.Max(worst, Exit.Damaged);
            o.WriteLine($"{path}: {(r.Problems == 0 ? "OK" : $"{r.Problems} PROBLEM(S)")}: {r.RawInputs} raw inputs in {r.Records} live records");
            o.WriteLine("  by type   " + (r.ByType.Count == 0 ? "none" : string.Join(", ", r.ByType.Select(kv => $"{kv.Key} {kv.Value}"))));
            foreach (var (name, (raw, meaning)) in r.Pairs) o.WriteLine($"  {name,-9} {raw} raw, {meaning} meaning-level");
            foreach (var line in r.Lines) o.WriteLine("  problem: " + line);
            foreach (var line in r.Notes) o.WriteLine("  note: " + line);
        }
        return worst;
    }

    /// <summary>
    /// The local player's RawInputs against the meaning-level records of the same inputs (README.md, `raw`):
    /// per room (one room-enter Boundary to the next), reward: every RewardClaim taken (not skipped) has a
    /// RewardSelectedMessage, and a room's extra RewardSelectedMessages are at most its Choices (a card reward's screen
    /// closed without a pick: a message and a Choice, no claim taken); shop: MerchantEntryPurchasedMessage against ShopBuys
    /// and Blitz <c>shop_purchase</c> Auxes; rest: OptionIndexChosenMessage in a rest site against RestOptions. Event, in
    /// order over the tape: each <c>event_option</c> Aux is followed by one OptionIndexChosenMessage (outside a rest site)
    /// or VotedForSharedEventOptionMessage before the next option, even past a room entry (an option that starts a fight
    /// sends its message after the fight's room entry); an option the run ends inside (its message never sent) is a note.
    /// The other messages (set skipped, rest site left, chest opened, Crystal Sphere rewards, card removed) have no
    /// meaning-level record to pair with and are only counted.
    /// </summary>
    public static Result Check(Tape tape)
    {
        var r = new Result();
        ulong? local = tape.Header?.GetUInt(142);
        var live = tape.Records.Where(x => !x.Superseded).ToList();
        r.Records = live.Count;
        local ??= live.Where(x => x.Kind == Kind.RawInput).Select(x => x.Value.GetUInt(2)).FirstOrDefault(v => v != null) ?? 1;

        string room = "";
        long roomStart = -1;
        var pairs = NewPairs();
        int eventRaw = 0, eventMeaning = 0;
        long? openEvent = null;

        string Where() => $"the room from record {roomStart} ({(room.Length == 0 ? "before the first room" : room)})";

        void CloseRoom()
        {
            foreach (var p in pairs.Values)
            {
                var (raw, meaning) = r.Pairs.TryGetValue(p.Name, out var t) ? t : (0, 0);
                r.Pairs[p.Name] = (raw + p.Raw, meaning + p.Meaning);
                if (p.Raw < p.Meaning || p.Raw > p.Meaning + p.Slack)
                {
                    r.Problems++;
                    r.Lines.Add($"{p.Name}: {p.Raw} raw against {p.Meaning} meaning-level" + (p.Slack > 0 ? $" (+{p.Slack} choices)" : "") + $" in {Where()}");
                }
            }
            pairs = NewPairs();
        }

        void EventRaw(TapeRecord rec)
        {
            eventRaw++;
            if (openEvent == null)
            {
                r.Problems++;
                r.Lines.Add($"event: record {rec.Number}'s message has no event option before it");
            }
            openEvent = null;
        }

        foreach (var rec in live)
        {
            var v = rec.Value;
            switch (rec.Kind)
            {
                case Kind.Boundary when v.GetUInt(2) == 1:
                    CloseRoom();
                    room = v.GetText(7) ?? "";
                    roomStart = rec.Number;
                    break;
                case Kind.Boundary when v.GetUInt(2) == 7 && openEvent != null:
                    r.Notes.Add($"event: the run ended inside the option of record {openEvent} (the game never sent its message)");
                    openEvent = null;
                    break;
                case Kind.RawInput:
                    r.RawInputs++;
                    var type = Validate(rec, r);
                    if (type == null) break;
                    r.ByType[type] = r.ByType.TryGetValue(type, out int n) ? n + 1 : 1;
                    switch (type)
                    {
                        case "RewardSelectedMessage": pairs["reward"].Raw++; break;
                        case "MerchantEntryPurchasedMessage": pairs["shop"].Raw++; break;
                        case "OptionIndexChosenMessage" when room == "RestSiteRoom": pairs["rest"].Raw++; break;
                        case "OptionIndexChosenMessage" or "VotedForSharedEventOptionMessage": EventRaw(rec); break;
                    }
                    break;
                case Kind.RewardClaim when v.GetUInt(9) == local && v.Get(6) is not { IsTrue: true }:
                    pairs["reward"].Meaning++;
                    break;
                case Kind.Choice when v.GetUInt(3) == local:
                    pairs["reward"].Slack++;
                    break;
                case Kind.ShopBuy when v.GetUInt(8) == local:
                case Kind.Aux when v.GetText(2) == "shop_purchase" && v.GetUInt(3) == local
                                   && (v.GetText(6) ?? "").StartsWith("BlitzMerchant", StringComparison.Ordinal):
                    pairs["shop"].Meaning++;
                    break;
                case Kind.Aux when v.GetText(2) == "event_option" && v.GetUInt(3) == local:
                    eventMeaning++;
                    if (openEvent != null)
                    {
                        r.Problems++;
                        r.Lines.Add($"event: the option of record {openEvent} has no message before the next option (record {rec.Number})");
                    }
                    openEvent = rec.Number;
                    break;
                case Kind.RestOption when (v.GetUInt(5) ?? local) == local:
                    pairs["rest"].Meaning++;
                    break;
                case Kind.Fault when (v.GetText(2) ?? "").StartsWith("raw round trip", StringComparison.Ordinal):
                    r.Problems++;
                    r.Lines.Add($"record {rec.Number}: {v.GetText(2)}");
                    break;
            }
        }
        CloseRoom();
        if (openEvent != null) r.Notes.Add($"event: the tape ends inside the option of record {openEvent}");
        r.Pairs["event"] = (eventRaw, eventMeaning);
        return r;
    }

    static Dictionary<string, Pair> NewPairs() => new[] { "reward", "shop", "rest" }.ToDictionary(n => n, n => new Pair { Name = n });

    /// <summary>The message type of a well-formed RawInput, or null after noting what is wrong.</summary>
    static string? Validate(TapeRecord rec, Result r)
    {
        var v = rec.Value;
        string? why = null, type = null;
        var raw = v.Get(40);
        if (v.GetUInt(2) == null) why = "no sender (key 2)";
        else if (raw == null || raw.Type != CborType.Array || raw.Items.Count != 3) why = "key 40 is not [form, type name, bytes]";
        else if (raw.Items[0].Type != CborType.UInt || raw.Items[0].U != 2) why = $"form {raw.Items[0]} (a RawInput holds form 2)";
        else if (raw.Items[1].Type != CborType.Text || !MessageTypes.Contains(raw.Items[1].Text)) why = $"unknown message type {raw.Items[1]}";
        else if (raw.Items[2].Type != CborType.Bytes || raw.Items[2].Bytes.Length == 0) why = "no bytes";
        else type = raw.Items[1].Text;
        if (why != null)
        {
            r.Problems++;
            r.Lines.Add($"record {rec.Number}: RawInput {why}");
        }
        return type;
    }
}
