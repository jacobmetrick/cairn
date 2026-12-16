using Cairn.Tape;

/// <summary>
/// <c>opened &lt;out dir&gt; &lt;tape&gt;...</c>: copies of tapes from before Cairn Recorder 1.22.0 with the Opened records (kind 19,
/// format spec 5.7) written in, for our own test tapes and runs (docs/design/opened-record.md section 4). No player has such
/// a tape. The openings are worked out by the rules Cairn Playback 0.38.0 replayed by: a purchase or a rest option goes before
/// the choices and claims it led to, a card reward before its pick. A teammate's opening follows their message. What the tape
/// does not say (which of several card rewards was opened and closed) is left open in the record and reported. The local
/// card claims of Recorder 1.9.0 to 1.21.0 go after their pick, <c>shop_cancelled</c> goes, references to record numbers
/// follow, and the gap before a decision is split between the opening and what it asked for. The source is only read.
/// </summary>
static class OpenedConvert
{
    const int OpenedCapability = 13;
    const ulong DeckCard = 3, Index = 6;
    static readonly string[] ShopKinds = { "character_card", "colorless_card", "relic", "potion", "card_removal" };

    public static int Run(string outDir, IEnumerable<string> paths)
    {
        Directory.CreateDirectory(outDir);
        int bad = 0;
        foreach (string path in paths)
        {
            string name = Path.GetFileName(path), tail = path + TapeFormat.TailSuffix;
            if (Path.GetFullPath(outDir) == Path.GetDirectoryName(Path.GetFullPath(path))) throw new ArgumentException("the out folder holds the source tapes");
            var t = TapeReader.Read(File.ReadAllBytes(path), File.Exists(tail) ? File.ReadAllBytes(tail) : null);
            if (t.Header.Get(141) is { Type: CborType.Array } caps && caps.Items.Any(c => c.U == OpenedCapability)) { Console.WriteLine($"{name}: has its openings already; left out"); continue; }
            foreach (string f in new[] { name, name + TapeFormat.TailSuffix }) File.Delete(Path.Combine(outDir, f));
            var c = new One(t);
            c.Find();
            c.Write(new FileTapeStorage(outDir), name);
            var back = File.ReadAllBytes(Path.Combine(outDir, name));
            string newTail = Path.Combine(outDir, name + TapeFormat.TailSuffix);
            var r = TapeReader.Read(back, File.Exists(newTail) ? File.ReadAllBytes(newTail) : null);
            bool ok = !r.Damaged && r.Records.Count == c.Written && r.Records.Count(x => x.Superseded) >= t.Records.Count(x => x.Superseded);
            if (!ok) bad++;
            Console.WriteLine($"{name}: {(ok ? "ok" : "FAILED")}, {t.Records.Count} records + {c.Count} openings{(c.Guessed > 0 ? $"; {c.Guessed} card reward(s) the tape does not place among those on screen (matters only with several)" : "")}");
        }
        return bad == 0 ? 0 : 1;
    }

    sealed class One
    {
        readonly Tape _t;
        readonly List<CborValue> _r;
        readonly ulong _me;
        /// <summary>Openings by the record they go before, the outer one first.</summary>
        readonly Dictionary<int, List<(int Order, CborValue Record, bool Split)>> _before = new();
        readonly HashSet<int> _drop = new(), _used = new();
        /// <summary>A card claim moved behind its pick: the claim's record to the pick's.</summary>
        readonly Dictionary<int, int> _after = new();
        public int Count, Guessed, Written;

        public One(Tape t)
        {
            _t = t;
            _r = t.Records.Select(x => CborDecoder.DecodeOne(x.Bytes)).ToList();
            _me = t.Header.GetUInt(142) ?? _r.Where(v => K(v) == Kind.Aux && v.GetText(2) == "event_option").Select(v => v.GetUInt(3)).FirstOrDefault() ?? 1;
        }

        static long K(CborValue v) => (long)(v.GetUInt(0) ?? 999);
        static bool Aux(CborValue v, string type) => K(v) == Kind.Aux && v.GetText(2) == type;
        static bool Msg(CborValue v, string type) => K(v) == Kind.NetMessage && v.GetText(3) == type;
        static bool True(CborValue v, ulong key) => v.Get(key) is { Type: CborType.Simple, U: 21 };

        static ulong? Owner(CborValue v) => K(v) switch
        {
            Kind.Action or Kind.Choice or Kind.Aux => v.GetUInt(3),
            Kind.RewardClaim => v.GetUInt(9),
            Kind.ShopBuy => v.GetUInt(8),
            Kind.RestOption => v.GetUInt(5),
            Kind.NetMessage => v.GetUInt(2),
            Kind.ChoiceReserved or Kind.RewardSetBegun => v.GetUInt(1),
            _ => null,
        };

        static bool IsChoice(CborValue v, ulong type) => K(v) == Kind.Choice && v.GetUInt(5) == type;
        /// <summary>A deck choice of no card: the type's bits, then a count of 0.</summary>
        static bool IsEmptyDeck(CborValue v) => IsChoice(v, DeckCard) && v.Get(4).Bytes is { Length: > 0 } b && b[0] == 3 && b.Skip(1).All(x => x == 0);
        static bool IsCardClaim(CborValue v) => K(v) == Kind.RewardClaim && v.GetUInt(3) == 1 && !True(v, 6);
        static bool IsBoundary(CborValue v) => K(v) is Kind.Boundary or Kind.Session;

        static bool IsEffect(CborValue v) => K(v) is Kind.RewardClaim or Kind.Choice or Kind.Checksum or Kind.ChoiceReserved or Kind.RewardSetBegun
            || K(v) == Kind.Aux && v.GetText(2) is "card_select" or "reward_obtained" or "reward_skipped" or "hook_action" or "shop_purchase"
            || K(v) == Kind.Action && v.GetText(5) == "NetDiscardPotionGameAction";

        static string Blitz(CborValue v) => (Aux(v, "shop_purchase") || Aux(v, "shop_cancelled"))
            ? new[] { v.GetText(4), v.GetText(6) }.FirstOrDefault(x => x?.StartsWith("BlitzMerchant", StringComparison.Ordinal) == true) : null;

        void Open(int before, int order, ulong owner, int what, string which, CborValue from = null, string model = null, ulong? position = null, ulong? set = null, ulong? price = null, bool split = true)
        {
            var m = CborValue.NewMap().Set(0, (ulong)Kind.Opened).Set(1, owner).Set(2, (ulong)what);
            if (which != null) m.Set(3, which);
            if (model != null) m.Set(4, model);
            if (position is { } p) m.Set(5, p);
            if (set is { } s) m.Set(6, s);
            m.Set(7, NextChoice(before, owner));
            if (price is { } c) m.Set(8, c);
            if (!_before.TryGetValue(before, out var list)) _before[before] = list = new();
            list.Add((order, m, split));
            Count++;
        }

        ulong NextChoice(int at, ulong owner)
        {
            for (int i = at; i < _r.Count && !IsBoundary(_r[i]); i++)
                if (K(_r[i]) is Kind.Choice && Owner(_r[i]) == owner) return _r[i].GetUInt(2) ?? 0;
            for (int i = Math.Min(at, _r.Count) - 1; i >= 0; i--)
            {
                if (K(_r[i]) == Kind.Session) return 0;
                if (K(_r[i]) is Kind.Choice or Kind.ChoiceReserved && Owner(_r[i]) == owner) return (_r[i].GetUInt(2) ?? 0) + 1;
            }
            return 0;
        }

        public void Find()
        {
            string room = "";
            bool fight = false;
            var sets = new Dictionary<ulong, (ulong Id, int Cards)>();
            var chests = new HashSet<ulong>();
            for (int i = 0; i < _r.Count; i++)
            {
                var v = _r[i];
                if (K(v) == Kind.Session) { sets.Clear(); fight = false; }
                if (K(v) == Kind.Boundary)
                {
                    ulong type = v.GetUInt(2) ?? 99;
                    if (type == BoundaryType.CombatStart) fight = true;
                    if (type is BoundaryType.CombatEnd or BoundaryType.RoomExit) fight = false;
                    if (type == BoundaryType.RoomEnter) { room = v.GetText(7) ?? ""; chests.Clear(); }
                    // Not at the entry: a resume on a rewards screen begins its set before the echoed room entry.
                    if (type == BoundaryType.RoomExit) sets.Clear();
                    continue;
                }
                if (Owner(v) is not { } who) continue;
                bool mine = who == _me;
                if (K(v) == Kind.RewardSetBegun) sets[who] = (v.GetUInt(2) ?? 0, 0);
                // Chests: a teammate's message, the recording player's first pick in the room.
                if (Msg(v, "TreasureChestOpenedMessage") && chests.Add(who)) Open(i + 1, 0, who, 3, null, split: false);
                if (mine && room == "TreasureRoom" && K(v) == Kind.Action && v.GetText(5) == "NetPickRelicAction" && chests.Add(who)) Open(i, 0, who, 3, null);
                if (Aux(v, "shop_cancelled")) _drop.Add(i);
                // Purchases and rest options, by what came of them.
                bool shop = K(v) == Kind.ShopBuy && (v.GetUInt(5) ?? 0) > 0, blitz = Blitz(v) != null, removal = Aux(v, "shop_cancelled") && !blitz, rest = K(v) == Kind.RestOption;
                if (shop || blitz || removal || rest)
                {
                    int s = Start(i, who, shop ? (int)(v.GetUInt(2) ?? 0) : -1, mine, rest ? "OptionIndexChosenMessage" : "MerchantEntryPurchasedMessage", out bool byMessage);
                    if (rest) Open(s, 0, who, 1, v.GetText(2), split: !byMessage);
                    else if (blitz) Open(s, 0, who, 0, Blitz(v), split: !byMessage);
                    else if (removal) Open(s, 0, who, 0, ShopKinds[4], position: 0, split: !byMessage);
                    else Open(s, 0, who, 0, ShopKinds[(int)v.GetUInt(2)!], model: v.GetText(4), position: v.GetUInt(3), price: v.GetUInt(5), split: !byMessage);
                }
                // A shop's card removal closed before 1.21.0: an empty deck choice nothing above took.
                if (IsEmptyDeck(v) && room == "MerchantRoom" && !ClaimedLater(i, who)) Open(i, 0, who, 0, ShopKinds[4], position: 0);
                // A fight's removal reward closed: the same on its rewards screen.
                if (IsEmptyDeck(v) && room == "CombatRoom" && !fight && sets.TryGetValue(who, out var shown))
                {
                    var same = NextRemoval(i, who);
                    Open(i, 1, who, 2, "card_removal", position: same?.GetUInt(11), set: same?.GetUInt(10) ?? shown.Id);
                }
                // Card rewards: an index choice with a rewards set up, outside a fight.
                if (IsChoice(v, Index) && !fight && sets.TryGetValue(who, out var set))
                {
                    int claim = mine && i > 0 && IsCardClaim(_r[i - 1]) && Owner(_r[i - 1]) == who && !_after.ContainsValue(i - 1) && !_used.Contains(i - 1) ? i - 1 : -1;
                    bool before = claim >= 0;
                    if (!before) claim = NextOf(i, who) is int n && IsCardClaim(_r[n]) && !FollowedByPick(n, who) ? n : -1;
                    if (claim >= 0) _used.Add(claim);
                    if (before) _after[claim] = i;
                    sets[who] = (set.Id, set.Cards + 1);
                    var c = claim >= 0 ? _r[claim] : null;
                    if (c?.GetUInt(11) == null && (c == null || set.Cards > 0)) Guessed++;
                    int at = mine ? i : TeammateOpened(i, who) is int m ? m : i;
                    Open(at, 1, who, 2, "card", split: at == i, position: c?.GetUInt(11), set: c?.GetUInt(10) ?? set.Id);
                }
                // A removal or upgrade reward: its claim after the deck choice.
                if (K(v) == Kind.RewardClaim && v.GetUInt(3) is 5 or 7 && !True(v, 6) && PreviousOf(i, who) is int d && IsChoice(_r[d], DeckCard))
                    Open(d, 1, who, 2, v.GetUInt(3) == 5 ? "card_removal" : "card_upgrade", position: v.GetUInt(11), set: v.GetUInt(10));
            }
        }

        /// <summary>Right after the teammate's message that opened the card reward picked at <paramref name="i"/>: the one right
        /// before the pick, or after it when the pick reached the recording machine first.</summary>
        int? TeammateOpened(int i, ulong who)
        {
            if (PreviousOf(i, who) is int p && Msg(_r[p], "RewardSelectedMessage")) return p + 1;
            return NextOf(i, who) is int n && Msg(_r[n], "RewardSelectedMessage") && NextOf(n, who) is int c && IsCardClaim(_r[c]) ? n + 1 : null;
        }

        /// <summary>The claim at <paramref name="n"/> is one of Recorder 1.9.0 on, right before a pick of its own.</summary>
        bool FollowedByPick(int n, ulong who) => who == _me && _r[n].GetUInt(10) != null && n + 1 < _r.Count && IsChoice(_r[n + 1], Index) && Owner(_r[n + 1]) == who;

        int? NextOf(int i, ulong who)
        {
            for (int k = i + 1; k < _r.Count && !IsBoundary(_r[k]); k++) if (Owner(_r[k]) == who && !Aux(_r[k], "card_select")) return k;
            return null;
        }

        int? PreviousOf(int i, ulong who)
        {
            for (int k = i - 1; k >= 0 && !IsBoundary(_r[k]); k--) if (Owner(_r[k]) == who && !Aux(_r[k], "card_select")) return k;
            return null;
        }

        /// <summary>The removal reward the player takes later on the same screen: the closed one, as far as the tape can say.</summary>
        CborValue NextRemoval(int i, ulong who)
        {
            for (int k = i + 1; k < _r.Count && !IsBoundary(_r[k]); k++)
                if (K(_r[k]) == Kind.RewardClaim && Owner(_r[k]) == who && _r[k].GetUInt(3) == 5 && !True(_r[k], 6)) return _r[k];
            return null;
        }

        /// <summary>The empty deck choice belongs to a purchase that says so after it: a shop_cancelled, or a Blitz one.</summary>
        bool ClaimedLater(int i, ulong who) => NextOf(i, who) is int n && (Aux(_r[n], "shop_cancelled") || Blitz(_r[n]) != null);

        /// <summary>
        /// Where the purchase or rest option whose result is record <paramref name="i"/> was opened: right after a teammate's
        /// message, else before the player's effects that come right before the result.
        /// </summary>
        int Start(int i, ulong who, int shopKind, bool mine, string message, out bool byMessage)
        {
            byMessage = false;
            if (!mine)
                for (int k = i - 1; k >= 0 && !IsBoundary(_r[k]); k--)
                    if (Msg(_r[k], message) && Owner(_r[k]) == who && _used.Add(k)) { byMessage = true; return k + 1; }
            int start = i;
            for (int k = i - 1; k >= 0 && !IsBoundary(_r[k]); k--)
            {
                var v = _r[k];
                if (K(v) != Kind.Checksum && Owner(v) != who) continue;
                bool own = k == i - 1 && Aux(v, "shop_purchase") && Blitz(v) == null || Aux(v, "rest_option") && k == i - 1;
                if (own) { start = k; continue; }
                // A card, a potion or a colorless card asks for nothing; a removal for one deck choice; a relic or a Blitz entry for any.
                if (shopKind is 0 or 1 or 3 || !IsEffect(v) || Aux(v, "shop_purchase") || _used.Contains(k) && K(v) == Kind.Choice) break;
                if (K(v) == Kind.Checksum) continue;
                if (shopKind >= 0 && IsEmptyDeck(v)) break;
                start = k;
                if (K(v) == Kind.Choice) _used.Add(k);
                if (shopKind == 4) break;
            }
            return start;
        }

        public void Write(ITapeStorage storage, string name)
        {
            var header = CborDecoder.DecodeOne(_t.Header.Encode());
            var caps = header.Get(141) is { Type: CborType.Array } a ? a.Items.Select(x => x.U).ToList() : new List<ulong>();
            header.Set(141, CborValue.Arr(caps.Append((ulong)OpenedCapability).Order().Select(CborValue.UInt).ToArray()));
            // A claim that goes behind its pick leaves the time before the two to the pick.
            foreach (var (claim, pick) in _after)
                foreach (ulong k in new ulong[] { 23, 24, 25, 26, 28 })
                {
                    if (_r[claim].Get(k) is not { } moved) continue;
                    _r[pick].Set(k, k is 24 or 28 ? moved : CborValue.UInt(moved.U + (_r[pick].GetUInt(k) ?? 0)));
                    if (k == 23) _r[claim].Set(k, 0); else _r[claim].Pairs.RemoveAll(p => p.Key.U == k);
                }
            // The new order: (old record or -1, value, old segment).
            var order = new List<(int Old, CborValue Value, int Segment)>();
            for (int i = 0; i < _r.Count; i++)
            {
                int segment = _t.Records[i].Segment;
                var v = _r[i];
                if (_before.TryGetValue(i, out var opened))
                    foreach (var (_, record, split) in opened.OrderBy(x => x.Order))
                    {
                        if (split) Split(record, v, Owner(v) == record.GetUInt(1)); else record.Set(23, 0);
                        if (v.Get(23) == null) record.Pairs.RemoveAll(p => p.Key.U == 23);
                        order.Add((-1, record, segment));
                    }
                if (_drop.Contains(i) || _after.ContainsKey(i)) continue;
                order.Add((i, v, segment));
                foreach (var claim in _after.Where(kv => kv.Value == i)) order.Add((claim.Key, _r[claim.Key], segment));
            }
            var number = new Dictionary<long, long>();
            for (int n = 0; n < order.Count; n++) if (order[n].Old >= 0) number[order[n].Old] = n;
            long Moved(ulong old) => number.TryGetValue((long)old, out long n) ? n : order.Count;
            foreach (var (_, v, _) in order)
            {
                if (K(v) == Kind.Boundary && v.GetUInt(41) is { } cp) v.Set(41, (ulong)Moved(cp));
                if (K(v) == Kind.Session && v.GetUInt(43) is { } from) v.Set(43, (ulong)Moved(from));
            }
            if (BranchInfo.Of(header) != null && header.Get(121) is { } branch && branch.GetUInt(3) is { } copied) branch.Set(3, (ulong)Moved(copied));

            var w = TapeWriter.Create(storage, name, header);
            int at = 0;
            foreach (var (_, v, segment) in order)
            {
                if (segment > at) { w.Dispose(); w = TapeWriter.Resume(storage, name); at = segment; }
                else if (K(v) == Kind.Checkpoint && v.GetUInt(1) == 1 && w.NextRecord > 0) w.Cut();
                w.Append(v);
            }
            Written = order.Count;
            bool closed = _t.Status == TapeStatus.Closed;
            if (closed) w.Close(_t.Index.Claims);
            w.Dispose();
            if (closed) TapeRepack.Repack(storage, name);
        }

        /// <summary>The time before <paramref name="next"/>, what the opening asked for, is the opening's and its own, half each of
        /// the active part (nothing on the tape divides it); all of it is the opening's when it asked for nothing. What starts a segment or changes the speed, and time paused or away, is the opening's.</summary>
        static void Split(CborValue opened, CborValue next, bool sameOwner)
        {
            if (next.GetUInt(23) is not { } gap) return;
            ulong away = (next.GetUInt(25) ?? 0) + (next.GetUInt(26) ?? 0), half = gap > away && (K(next) == Kind.Choice || opened.GetUInt(2) == 3) ? (gap - away) / 2 : 0;
            ulong? think = sameOwner ? next.GetUInt(22) : null;
            if (think is { } t) { ulong own = half > 0 ? t / 2 : 0; opened.Set(22, t - own); next.Set(22, own); }
            opened.Set(23, gap - half);
            foreach (ulong k in new ulong[] { 24, 25, 26, 28 })
                if (next.Get(k) is { } moved) { opened.Set(k, moved); next.Pairs.RemoveAll(p => p.Key.U == k); }
            next.Set(23, half);
        }
    }
}
