using Cairn.Tape;

namespace CairnRecorder;

/// <summary>
/// Builds the records of format/registry.md section 3 as CBOR maps. No game types: the session reads the game and
/// passes plain values, so these are unit-tested outside the game. Records carry no anchor (spec 5.3).
/// </summary>
internal static class Records
{
    public const int Action = 1, Choice = 2, Boundary = 3, Session = 4, Aux = 5, Fault = 6, Checksum = 7, RewardClaim = 8,
        ShopBuy = 9, RestOption = 10, PlayResolved = 12, NetMessage = 13, ModState = 14, ConsoleCommand = 15,
        ModChoice = 16, ConsoleResult = 17, Opened = 19, Checkpoint = 20, ChoiceReserved = 21, RewardSetBegun = 22, RunEnd = 23;

    // Aux types (registry 3.5).
    public const string AuxEventOption = "event_option", AuxRestOption = "rest_option", AuxTreasureRelic = "treasure_relic",
        AuxCardSelect = "card_select", AuxShopPurchase = "shop_purchase", AuxRewardObtained = "reward_obtained",
        AuxRewardSkipped = "reward_skipped", AuxCrystalSphereBoard = "crystal_sphere_board",
        AuxCrystalSphereClick = "crystal_sphere_click", AuxHookAction = "hook_action", AuxActionResumed = "action_resumed",
        AuxActionCancelled = "action_cancelled", AuxEndTurn = "end_turn";

    /// <summary>Aux <c>end_turn</c> key 4: whether the player may still take the end of the turn back.</summary>
    public const string EndTurnCanBackOut = "can_back_out", EndTurnCannotBackOut = "cannot_back_out";

    /// <summary>
    /// A turn ended by a direct <c>PlayerCmd.EndTurn</c> call outside any game action (registry 3.5 <c>end_turn</c>,
    /// spec 5.7): key 5 the player's turn number, key 4 <see cref="EndTurnCanBackOut"/> or <see cref="EndTurnCannotBackOut"/>.
    /// </summary>
    public static CborValue MakeEndTurn(ulong owner, int turnNumber, bool canBackOut) =>
        MakeAux(AuxEndTurn, owner, data: canBackOut ? EndTurnCanBackOut : EndTurnCannotBackOut, index: turnNumber);

    // Checkpoint points (registry 3.9).
    // Point 4 (1.10.0): a fight inside an event as it starts; its save is not one the game makes (spec 5.4).
    public const int PointStart = 0, PointRoom = 1, PointFightEnd = 2, PointEventEnd = 3, PointEventFightStart = 4;
    /// <summary>Session key 42 (spec 5.6): 3 = in place, a replayer reset the counters without a reload.</summary>
    public const int ResumeInPlace = 3;

    public static CborValue Start(int kind) => CborValue.NewMap().Set(0, (ulong)kind);

    public static CborValue Set(this CborValue map, ulong key, long value) => map.Set(key, CborValue.Int(value));
    public static CborValue Set(this CborValue map, ulong key, bool value) => map.Set(key, CborValue.Bool(value));
    public static CborValue Set(this CborValue map, ulong key, byte[] value) => map.Set(key, CborValue.Bin(value));

    public static CborValue SetIf(this CborValue map, ulong key, object? value) => value == null ? map : map.Set(key, Cbor.From(value));

    public static CborValue Texts(IEnumerable<string> items) => CborValue.Arr(items.Select(CborValue.Str).ToArray());

    public static CborValue Ints(IEnumerable<long> items) => CborValue.Arr(items.Select(CborValue.Int).ToArray());

    public static CborValue MakeAction(int typeId, ulong owner, byte[] payload, string typeName, uint? gameActionId) =>
        Start(Action).Set(2, typeId).Set(3, owner).Set(4, payload).Set(5, typeName).SetIf(6, gameActionId);

    public static CborValue MakeChoice(uint choiceId, ulong owner, byte[] payload, int choiceType, string? eventPage) =>
        Start(Choice).Set(2, choiceId).Set(3, owner).Set(4, payload).Set(5, choiceType).SetIf(6, eventPage);

    /// <summary>Boundary (registry 3.3). <paramref name="checkpoint"/>: key 41 on a room entry.</summary>
    public static CborValue MakeBoundary(int type, IReadOnlyDictionary<int, long>? runRng,
        IReadOnlyDictionary<ulong, IReadOnlyDictionary<int, long>>? playerRng, int floor, int act, string room, string? data,
        CborValue? anchor, string? eventId, IReadOnlyList<string>? restOptions, IReadOnlyDictionary<ulong, CborValue>? players,
        uint? modStateDigest, long? checkpoint)
    {
        var m = Start(Boundary).Set(2, type);
        if (runRng != null) m.Set(3, RngMap(runRng));
        if (playerRng != null) m.Set(4, PlayerRngMap(playerRng));
        m.Set(5, floor).Set(6, act).Set(7, room ?? "");
        m.SetIf(8, data);
        if (anchor != null) m.Set(9, anchor);
        m.SetIf(10, eventId);
        if (restOptions != null) m.Set(11, Texts(restOptions));
        if (players is { Count: > 0 })
        {
            var pm = CborValue.NewMap();
            foreach (var kv in players) pm.Pairs.Add(new(CborValue.UInt(kv.Key), kv.Value));
            m.Set(12, pm);
        }
        m.SetIf(30, modStateDigest);
        m.SetIf(41, checkpoint);
        return m;
    }

    /// <summary>A player's state anchor (boundary key 9, SPGN core 8.1).</summary>
    public static CborValue StateAnchor(int hp, int maxHp, int gold, uint deckCrc, IReadOnlyList<string> potions, int relicCount,
        IReadOnlyList<string>? relics)
    {
        var m = CborValue.NewMap().Set(1, hp).Set(2, maxHp).Set(3, gold).Set(4, (long)deckCrc).Set(5, Texts(potions)).Set(6, relicCount);
        if (relics != null) m.Set(7, Texts(relics));
        return m;
    }

    public static CborValue RngMap(IReadOnlyDictionary<int, long> rng)
    {
        var m = CborValue.NewMap();
        foreach (var kv in rng.OrderBy(kv => kv.Key)) m.Pairs.Add(new(CborValue.Int(kv.Key), CborValue.Int(kv.Value)));
        return m;
    }

    public static CborValue PlayerRngMap(IReadOnlyDictionary<ulong, IReadOnlyDictionary<int, long>> rng)
    {
        var m = CborValue.NewMap();
        foreach (var kv in rng) m.Pairs.Add(new(CborValue.UInt(kv.Key), RngMap(kv.Value)));
        return m;
    }

    /// <summary>Session (registry 3.4): written first in a resumed session's new segment.</summary>
    public static CborValue MakeSession(long unixSeconds, IReadOnlyDictionary<int, long>? runRng,
        IReadOnlyDictionary<ulong, IReadOnlyDictionary<int, long>>? playerRng, IReadOnlyList<string>? acts, CborValue? unlocks,
        CborValue? modInventory, CborValue? console, int resumeKind, long? from)
    {
        var m = Start(Session).Set(2, unixSeconds);
        if (runRng != null) m.Set(3, RngMap(runRng));
        if (playerRng != null) m.Set(4, PlayerRngMap(playerRng));
        if (acts is { Count: > 0 }) m.Set(10, Texts(acts));
        if (unlocks != null) m.Set(20, unlocks);
        if (modInventory != null) m.Set(30, modInventory);
        if (console != null) m.Set(32, console);
        if (resumeKind != 0) m.Set(42, resumeKind);
        m.SetIf(43, from);
        return m;
    }

    public static CborValue MakeAux(string type, ulong owner, string? data = null, string? data2 = null, int? index = null,
        int? gold = null, uint? gameActionId = null, uint? hookId = null, string? actionType = null) =>
        Start(Aux).Set(2, type).Set(3, owner).SetIf(4, data).SetIf(5, index).SetIf(6, data2).SetIf(7, gold)
            .SetIf(8, gameActionId).SetIf(9, hookId).SetIf(10, actionType);

    public static CborValue MakeFault(string message) => Start(Fault).Set(2, message ?? "");

    public static CborValue MakeChecksum(uint id, uint value, string context, byte[]? fullState) =>
        Start(Checksum).Set(2, id).Set(3, value).Set(4, context ?? "").SetIf(5, fullState);

    /// <summary>RewardClaim (registry 3.7). Types: 1 card, 2 gold, 3 potion, 4 relic, 5 card removal, 6 special card, 7 upgrade.</summary>
    public static CborValue MakeRewardClaim(int setIndex, int type, ulong owner, string? model = null, bool? upgraded = null,
        bool skipped = false, int? gold = null, IReadOnlyList<int>? deckIndices = null, int? setId = null, int? position = null)
    {
        var m = Start(RewardClaim).Set(2, setIndex).Set(3, type).SetIf(4, model).SetIf(5, upgraded);
        if (skipped) m.Set(6, true);
        m.SetIf(7, gold);
        if (deckIndices is { Count: > 0 }) m.Set(8, Ints(deckIndices.Select(i => (long)i)));
        return m.Set(9, owner).SetIf(10, setId).SetIf(11, position);
    }

    /// <summary>ShopBuy (registry 3.7). Kinds: 0 character card, 1 colorless card, 2 relic, 3 potion, 4 card removal.</summary>
    public static CborValue MakeShopBuy(int kind, int slot, string? model, int price, bool? upgraded, IReadOnlyList<int>? deckIndices, ulong buyer)
    {
        var m = Start(ShopBuy).Set(2, kind).Set(3, slot).SetIf(4, model).Set(5, price).SetIf(6, upgraded);
        if (deckIndices is { Count: > 0 }) m.Set(7, Ints(deckIndices.Select(i => (long)i)));
        return m.Set(8, buyer);
    }

    public static CborValue MakeRestOption(string option, IReadOnlyList<int>? deckIndices, bool success, ulong owner)
    {
        var m = Start(RestOption).Set(2, option ?? "");
        if (success && deckIndices is { Count: > 0 }) m.Set(3, Ints(deckIndices.Select(i => (long)i)));
        return m.Set(4, success).Set(5, owner);
    }

    public static CborValue MakePlayResolved(int cardIndex, string model) => Start(PlayResolved).Set(2, cardIndex).Set(3, model ?? "");

    /// <param name="leftOut">Key 9 (format spec 5.14): why a mod's message is left out; then it has no payload (key 4).</param>
    public static CborValue MakeNetMessage(ulong sender, string typeName, byte[] payload, int typeId, bool deferred, string? mod = null,
        bool beforeRun = false, string? leftOut = null)
    {
        var m = Start(NetMessage).Set(2, sender).Set(3, typeName);
        if (leftOut == null) m.Set(4, payload);
        m.Set(5, typeId);
        m.SetIf(9, leftOut);
        if (deferred) m.Set(6, true);
        m.SetIf(7, mod);
        if (beforeRun) m.Set(8, true);
        return m;
    }

    /// <summary>
    /// Checkpoint (registry 3.9): the game's save as JSON (encoding 0), its schema version, counters (key 5, absent when
    /// they could not be read), combat leftovers (key 6, absent when no player has a combat state) and mod state (key 7,
    /// mod ID → CBOR bytes of that mod's entries).
    /// </summary>
    public static CborValue MakeCheckpoint(int point, int floor, byte[] saveJson, int schemaVersion, Counters? counters,
        IReadOnlyDictionary<string, byte[]>? modState, IReadOnlyList<CombatLeftovers>? leftovers = null)
    {
        var m = Start(Checkpoint).Set(1, point).Set(2, floor).Set(3, 0).Set(4, saveJson);
        if (counters != null) m.Set(5, counters.ToCbor());
        if (leftovers is { Count: > 0 }) m.Set(6, CombatLeftovers.ToCbor(leftovers));
        if (modState is { Count: > 0 })
        {
            var mm = CborValue.NewMap();
            foreach (var kv in modState.OrderBy(kv => kv.Key, StringComparer.Ordinal)) mm.Pairs.Add(new(CborValue.Str(kv.Key), CborValue.Bin(kv.Value)));
            m.Set(7, mm);
        }
        return m.Set(8, schemaVersion);
    }

    /// <summary>
    /// RunEnd (registry 3.11, spec 5.9): the result and the run's history entry, the <c>RunHistory</c> the game builds in
    /// <c>RunHistoryUtilities.CreateRunHistoryEntry</c>, as the JSON of its <c>.run</c> (schema version stamped).
    /// </summary>
    public static CborValue MakeRunEnd(int result, byte[] runHistoryJson) =>
        Start(RunEnd).Set(1, result).Set(11, runHistoryJson);

    public static CborValue MakeChoiceReserved(ulong owner, uint choiceId, uint? actionId, uint? resumeActionId) =>
        Start(ChoiceReserved).Set(1, owner).Set(2, choiceId).SetIf(3, actionId).SetIf(4, resumeActionId);

    /// <summary>
    /// ModChoice (kind 16, registry 3.8, E13 part E): the result of a screen a mod showed itself. Key 6 (the field) only
    /// when the screen has more than one task; key 8 (the result) only when it completed; key 10 (the outcome) only
    /// when it did not; keys 9 and 11 only the RNG streams that moved while the screen was open.
    /// </summary>
    public static CborValue MakeModChoice(ulong owner, string screen, string? field, CborValue? result, int? outcome,
        IReadOnlyDictionary<int, long>? runRng, IReadOnlyDictionary<ulong, IReadOnlyDictionary<int, long>>? playerRng)
    {
        var m = Start(ModChoice).Set(2, owner).Set(5, screen ?? "").SetIf(6, field);
        if (result != null) m.Set(8, result);
        if (runRng is { Count: > 0 }) m.Set(9, RngMap(runRng));
        m.SetIf(10, outcome);
        if (playerRng is { Count: > 0 }) m.Set(11, PlayerRngMap(playerRng));
        return m;
    }

    /// <summary>A ModChoice result (kind 16 key 8): value type in key 1, the value in key 2, for type 99 its text in key 3.</summary>
    public static CborValue MakeModChoiceResult(int valueType, object? value = null, string? text = null) =>
        CborValue.NewMap().Set(1, valueType).SetIf(2, value).SetIf(3, text);

    // Opened key 2 (registry 3.12): what was opened.
    public const int OpenedShop = 0, OpenedRest = 1, OpenedReward = 2, OpenedChest = 3;

    /// <summary>
    /// Opened (kind 19, spec 5.7): a player opens a shop entry, a rest-site option, a card, removal or upgrade reward, or a
    /// chest, written before anything it asks or does. <paramref name="nextChoice"/>: the player's next choice ID then.
    /// </summary>
    public static CborValue MakeOpened(ulong owner, int what, string? which, string? model = null, int? position = null,
        int? setId = null, uint? nextChoice = null, int? price = null) =>
        Start(Opened).Set(1, owner).Set(2, what).SetIf(3, which).SetIf(4, model).SetIf(5, position).SetIf(6, setId)
            .SetIf(7, nextChoice).SetIf(8, price);

    public static CborValue MakeRewardSetBegun(ulong owner, int setId) => Start(RewardSetBegun).Set(1, owner).Set(2, setId);

    public static CborValue MakeConsoleCommand(string command, IReadOnlyList<string> args, ulong? issuer, uint? gameActionId,
        bool? networked, bool? debugOnly)
    {
        var m = Start(ConsoleCommand).Set(2, command ?? "");
        if (args.Count > 0) m.Set(3, Texts(args));
        return m.SetIf(4, issuer).SetIf(5, gameActionId).SetIf(6, networked).SetIf(7, debugOnly);
    }

    /// <summary>Kind 17 key 3 keeps the game's message trimmed and cut to this many characters (as the old Recorder).</summary>
    public const int ConsoleMessageLimit = 200;

    public static CborValue MakeConsoleResult(bool? success, string? message, ulong? encounterSeed, string? threw)
    {
        var m = Start(ConsoleResult).SetIf(2, success);
        message = message?.Trim();
        if (message is { Length: > ConsoleMessageLimit }) message = message[..ConsoleMessageLimit];
        if (!string.IsNullOrEmpty(message)) m.Set(3, message);
        return m.SetIf(4, encounterSeed).SetIf(5, threw);
    }
}

/// <summary>Checkpoint key 5 (spec 5.4): the game's counters at the save point.</summary>
internal sealed record Counters(uint NextActionId, uint NextHookId, IReadOnlyList<(ulong NetId, uint NextChoice, int NextRewardSet)> Players)
{
    public CborValue ToCbor()
    {
        var players = CborValue.NewMap();
        foreach (var p in Players)
            players.Pairs.Add(new(CborValue.UInt(p.NetId), CborValue.Arr(CborValue.UInt(p.NextChoice), CborValue.Int(p.NextRewardSet))));
        return CborValue.NewMap().Set(1, (ulong)NextActionId).Set(2, (ulong)NextHookId).Set(3, players);
    }
}

/// <summary>
/// Checkpoint key 6 (registry 3.9, spec 5.4): one player's combat state as the last fight left it, which the state
/// checksum reads out of a fight and the save does not hold. Phase is the game's <c>PlayerTurnPhase</c> as a number.
/// </summary>
internal sealed record CombatLeftovers(ulong NetId, int TurnNumber, int Phase, int Energy, int Stars)
{
    public static CborValue ToCbor(IReadOnlyList<CombatLeftovers> players)
    {
        var m = CborValue.NewMap();
        foreach (var p in players)
            m.Pairs.Add(new(CborValue.UInt(p.NetId), CborValue.Arr(CborValue.Int(p.TurnNumber), CborValue.Int(p.Phase),
                CborValue.Int(p.Energy), CborValue.Int(p.Stars))));
        return m;
    }
}
