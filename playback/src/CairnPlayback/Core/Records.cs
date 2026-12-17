#nullable enable
namespace CairnPlayback.Core;

// The meaning-level records (format/registry.md section 3), as Playback's replay reads them. Ported from cairn-old-spgn
// playback/src/Spgn/Records.cs (c32aeabb): the same classes and fields, built from Cairn.Tape's records through
// CborMap (Cbor.cs) instead of the SPGN reader. Keys are the registry's; SPGN's anchor (key 1) is not written.

/// <summary>Record kinds (key 0, format/registry.md section 3).</summary>
public enum RecordKind
{
    Action = 1,
    Choice = 2,
    Boundary = 3,
    Session = 4,
    Aux = 5,
    Fault = 6,
    Checksum = 7,
    RewardClaim = 8,
    ShopBuy = 9,
    RestOption = 10,
    PlayResolved = 12,
    NetMessage = 13,
    ModState = 14,
    ConsoleCommand = 15,
    ModChoice = 16,
    ConsoleResult = 17,
    Opened = 19,
    Checkpoint = 20,
    ChoiceReserved = 21,
    RewardSetBegun = 22,
}

/// <summary>One body record. Subclasses expose typed fields for the known kinds.</summary>
public class TapeRecord
{
    protected TapeRecord(int index, long offset, CborMap raw)
    {
        Index = index;
        Offset = offset;
        Raw = raw;
        KindValue = raw.Int(0) ?? -1;
    }

    /// <summary>The record's number on the tape (format spec 2.3: records are numbered by position from 0).</summary>
    public int Index { get; }

    /// <summary>Offset of the record in its segment's decoded body, for diagnostics.</summary>
    public long Offset { get; }

    public CborMap Raw { get; }

    public int KindValue { get; }

    /// <summary>The kind, or null for a kind this reader does not know.</summary>
    public RecordKind? Kind => Enum.IsDefined(typeof(RecordKind), KindValue) ? (RecordKind)KindValue : null;

    /// <summary>Every key of the registry is the format's own (no producer-specific extensions, unlike SPGN).</summary>
    protected bool Ours => true;

    public virtual string Describe() => $"{Kind?.ToString() ?? $"kind {KindValue}"}";

    public override string ToString() => $"#{Index} {Describe()}";

    /// <summary>A record of the tape, typed by its kind.</summary>
    public static TapeRecord From(Cairn.Tape.TapeRecord record)
    {
        var raw = CborMap.From(record.Value);
        int index = checked((int)record.Number);
        long offset = record.Offset;
        return (RecordKind?)raw.Int(0) switch
        {
            RecordKind.Action => new ActionRecord(index, offset, raw),
            RecordKind.Choice => new ChoiceRecord(index, offset, raw),
            RecordKind.Boundary => new BoundaryRecord(index, offset, raw),
            RecordKind.Session => new SessionRecord(index, offset, raw),
            RecordKind.Aux => new AuxRecord(index, offset, raw),
            RecordKind.Fault => new FaultRecord(index, offset, raw),
            RecordKind.Checksum => new ChecksumRecord(index, offset, raw),
            RecordKind.RewardClaim => new RewardClaimRecord(index, offset, raw),
            RecordKind.ShopBuy => new ShopBuyRecord(index, offset, raw),
            RecordKind.RestOption => new RestOptionRecord(index, offset, raw),
            RecordKind.Opened => new OpenedRecord(index, offset, raw),
            RecordKind.PlayResolved => new PlayResolvedRecord(index, offset, raw),
            RecordKind.NetMessage => new NetMessageRecord(index, offset, raw),
            RecordKind.ConsoleCommand => new ConsoleCommandRecord(index, offset, raw),
            RecordKind.ConsoleResult => new ConsoleResultRecord(index, offset, raw),
            RecordKind.ModChoice => new ModChoiceRecord(index, offset, raw),
            _ => new TapeRecord(index, offset, raw),
        };
    }
}

/// <summary>
/// A game action as it started executing. <see cref="Payload"/> is the game's own <c>PacketWriter</c>
/// serialization of <c>action.ToNetAction()</c>; decode it with the game's own serializers.
/// </summary>
public sealed class ActionRecord : TapeRecord
{
    public ActionRecord(int index, long offset, CborMap raw) : base(index, offset, raw)
    {
        TypeId = raw.Int(2) ?? -1;
        Owner = (ulong)(raw.Long(3) ?? 0);
        Payload = raw.Bytes(4) ?? Array.Empty<byte>();
        TypeName = raw.String(5) ?? "";
    }

    /// <summary>The recording build's action type ID. IDs shift between builds; prefer <see cref="TypeName"/>.</summary>
    public int TypeId { get; }
    public ulong Owner { get; }
    public byte[] Payload { get; }
    /// <summary>The net action type name, e.g. <c>NetPlayCardAction</c>.</summary>
    public string TypeName { get; }
    /// <summary>The game's <c>GameAction.Id</c> (key 6; written by spgn-recorder, not by Spirebird).</summary>
    public long? GameActionId => Ours ? Raw.Long(6) : null;

    public override string Describe() => $"Action {TypeName} ({Payload.Length} bytes)";
}

/// <summary>A player choice result, serialized as the game's <c>NetPlayerChoiceResult</c>.</summary>
public sealed class ChoiceRecord : TapeRecord
{
    public ChoiceRecord(int index, long offset, CborMap raw) : base(index, offset, raw)
    {
        ChoiceId = (uint)(raw.Long(2) ?? 0);
        Owner = (ulong)(raw.Long(3) ?? 0);
        Payload = raw.Bytes(4) ?? Array.Empty<byte>();
        ChoiceType = raw.Int(5) ?? -1;
        EventPage = raw.String(6);
    }

    public uint ChoiceId { get; }
    public ulong Owner { get; }
    public byte[] Payload { get; }
    /// <summary>The game's <c>PlayerChoiceType</c> value as recorded.</summary>
    public int ChoiceType { get; }
    public string? EventPage { get; }

    public override string Describe() => $"Choice {ChoiceId} type {ChoiceType} ({Payload.Length} bytes)";
}

public enum BoundaryType
{
    RunStart = 0,
    RoomEnter = 1,
    RoomExit = 2,
    ActEnter = 3,
    CombatStart = 4,
    CombatEnd = 5,
    TurnStart = 6,
    RunEnd = 7,
}

/// <summary>A run, room, act, combat or turn boundary, usually with RNG counters and a state anchor.</summary>
public sealed class BoundaryRecord : TapeRecord
{
    public BoundaryRecord(int index, long offset, CborMap raw) : base(index, offset, raw)
    {
        TypeValue = raw.Int(2) ?? -1;
        RunRng = raw.Has(3) ? raw.LongMap(3) : null;
        if (raw.Map(4) is { } players)
        {
            PlayerRng = new Dictionary<ulong, Dictionary<int, long>>();
            foreach (var (k, _) in players.Raw)
                if (k is long id) PlayerRng[(ulong)id] = players.LongMap(id);
        }
        TotalFloor = raw.Int(5);
        ActIndex = raw.Int(6);
        Room = raw.String(7);
        Data = raw.String(8);
        State = raw.Map(9) is { } st ? new StateAnchor(st) : null;
        Event = raw.String(10);
        RestOptions = raw.Has(11) ? raw.Strings(11) : null;
        if (raw.Map(12) is { } states)
        {
            _playerStates = new Dictionary<ulong, StateAnchor>();
            foreach (var (k, _) in states.Raw)
                if (k is long id && states.Map(id) is { } st2) _playerStates[(ulong)id] = new StateAnchor(st2);
        }
    }

    public int TypeValue { get; }
    public BoundaryType? Type => Enum.IsDefined(typeof(BoundaryType), TypeValue) ? (BoundaryType)TypeValue : null;
    /// <summary>Counter per <c>RunRngType</c> value, when recorded.</summary>
    public Dictionary<int, long>? RunRng { get; }
    /// <summary>Counter per <c>PlayerRngType</c> value, keyed by player net ID, when recorded.</summary>
    public Dictionary<ulong, Dictionary<int, long>>? PlayerRng { get; }
    public int? TotalFloor { get; }
    public int? ActIndex { get; }
    /// <summary>Room class name such as <c>CombatRoom</c> or <c>EventRoom</c>.</summary>
    public string? Room { get; }
    /// <summary>Extra data such as the encounter ID.</summary>
    public string? Data { get; }
    public StateAnchor? State { get; }
    public string? Event { get; }
    public IReadOnlyList<string>? RestOptions { get; }
    /// <summary>
    /// State anchor per player, keyed by net ID (key 12; spgn-recorder extension, multiplayer runs only).
    /// <see cref="State"/> stays the local player's anchor.
    /// </summary>
    public Dictionary<ulong, StateAnchor>? PlayerStates => Ours ? _playerStates : null;
    private readonly Dictionary<ulong, StateAnchor>? _playerStates;

    public override string Describe()
    {
        var parts = new List<string> { $"Boundary {Type?.ToString() ?? TypeValue.ToString()}" };
        if (TotalFloor is { } f) parts.Add($"floor {f}");
        if (Room is { Length: > 0 } r) parts.Add(r);
        if (Data is { Length: > 0 } d) parts.Add(d);
        if (Event is { Length: > 0 } e) parts.Add(e);
        return string.Join(" ", parts);
    }
}

/// <summary>The recorded state at a boundary: HP, gold, deck checksum, potions and relics.</summary>
public sealed class StateAnchor
{
    public StateAnchor(CborMap raw)
    {
        Hp = raw.Int(1);
        MaxHp = raw.Int(2);
        Gold = raw.Int(3);
        DeckCrc = raw.Long(4) is { } c ? (uint)c : null;
        Potions = raw.Has(5) ? raw.Strings(5) : null;
        RelicCount = raw.Int(6);
        Relics = raw.Has(7) ? raw.Strings(7) : null;
    }

    public int? Hp { get; }
    public int? MaxHp { get; }
    public int? Gold { get; }
    /// <summary>CRC-32C of the sorted deck lines; see <see cref="DeckCrc"/>.</summary>
    public uint? DeckCrc { get; }
    public IReadOnlyList<string>? Potions { get; }
    public int? RelicCount { get; }
    public IReadOnlyList<string>? Relics { get; }
}

/// <summary>Marks a resumed play session after save and exit.</summary>
public sealed class SessionRecord : TapeRecord
{
    public SessionRecord(int index, long offset, CborMap raw) : base(index, offset, raw)
    {
        ResumedAtUnix = raw.Long(2) ?? 0;
        RunRng = raw.LongMap(3);
    }

    /// <summary>Unix time of the resume (key 2). </summary>
    public long ResumedAtUnix { get; }
    public Dictionary<int, long> RunRng { get; }

    /// <summary>Key 42: 0 continue, 1 rollback, 2 gap, 3 in place (format spec 5.6).</summary>
    public int ResumeKind => Raw.Int(42) ?? 0;
    public const int ContinueKind = 0, RollbackKind = 1, GapKind = 2, InPlaceKind = 3;
    /// <summary>The game reloaded a save here (continue or rollback): it echoes the room entry, and the replay, which
    /// never left the run, resets what a reload resets (<c>ResumeReload</c>).</summary>
    public bool Reloaded => ResumeKind is ContinueKind or RollbackKind;
    public bool IsGap => ResumeKind == GapKind;
    public bool InPlace => ResumeKind == InPlaceKind;
    /// <summary>Key 43: the checkpoint the game loaded; absent on a gap.</summary>
    public int? LoadedCheckpoint => Raw.Int(43);

    public override string Describe() => $"Session resumed {(ResumedAtUnix is >= 0 and <= 253402300799 ? $"at {DateTimeOffset.FromUnixTimeSeconds(ResumedAtUnix):u}" : "at no time")} (resume kind {ResumeKind})";
}

/// <summary>An out-of-combat decision the action stream misses, such as <c>event_option</c>.</summary>
public sealed class AuxRecord : TapeRecord
{
    public const string RestOption = "rest_option";
    public const string HookAction = "hook_action";
    public const string EventOption = "event_option";
    public const string TreasureRelic = "treasure_relic";
    public const string ShopPurchase = "shop_purchase";
    public const string RewardObtained = "reward_obtained";
    public const string RewardSkipped = "reward_skipped";
    public const string CrystalSphereBoard = "crystal_sphere_board";
    public const string CrystalSphereClick = "crystal_sphere_click";
    public const string CardSelect = "card_select";
    /// <summary>spgn-recorder extension: a game action resumed after a player choice; <see cref="GameActionId"/> names it.</summary>
    public const string ActionResumed = "action_resumed";
    /// <summary>
    /// Cairn extension E18: an action the game enqueued, and so gave an ID (<see cref="GameActionId"/>), then cancelled
    /// before it ran. Its ID is on no other record.
    /// </summary>
    public const string ActionCancelled = "action_cancelled";
    /// <summary>
    /// Cairn Recorder 1.14.0: the local player's turn ended by a direct <c>PlayerCmd.EndTurn</c> call with no game action
    /// running (the game's AutoSlay, a tool that drives the game), which no Action record holds. Key 5 (<see
    /// cref="OptionIndex"/>) the turn number, key 4 <c>can_back_out</c> or <c>cannot_back_out</c>.
    /// </summary>
    public const string EndTurn = "end_turn";

    public AuxRecord(int index, long offset, CborMap raw) : base(index, offset, raw)
    {
        AuxType = raw.String(2) ?? "";
        Owner = (ulong)(raw.Long(3) ?? 0);
        Data = raw.Get(4);
        OptionIndex = raw.Int(5);
        Data2 = raw.Get(6);
        Gold = raw.Int(7);
    }

    /// <summary>The game's <c>GameAction.Id</c> for <c>hook_action</c> and <c>action_resumed</c> (key 8, spgn-recorder extension).</summary>
    public long? GameActionId => Ours ? Raw.Long(8) : null;
    /// <summary>The hook ID of a <c>hook_action</c> (<c>GenericHookGameAction.HookId</c>, key 9, spgn-recorder extension).</summary>
    public long? HookId => Ours ? Raw.Long(9) : null;
    /// <summary>The <c>GameActionType</c> name of a <c>hook_action</c> (key 10, spgn-recorder extension).</summary>
    public string? ActionType => Ours ? Raw.String(10) : null;

    public string AuxType { get; }
    public ulong Owner { get; }
    public object? Data { get; }
    public int? OptionIndex { get; }
    public object? Data2 { get; }
    public int? Gold { get; }

    public string? DataText => Data as string;
    public string? Data2Text => Data2 as string;

    public override string Describe()
    {
        string detail = AuxType switch
        {
            EventOption => $"{DataText} option {OptionIndex} {Data2Text}",
            _ => $"{Format(Data)} {Format(Data2)}".Trim(),
        };
        return $"Aux {AuxType} {detail}".Trim();
    }

    private static string Format(object? o) => o switch
    {
        null => "",
        string s => s.Length > 80 ? s[..80] + "…" : s,
        List<object?> l => "[" + string.Join(",", l.Take(12).Select(Format)) + (l.Count > 12 ? ",…" : "") + "]",
        _ => o.ToString() ?? "",
    };
}

public sealed class FaultRecord : TapeRecord
{
    public FaultRecord(int index, long offset, CborMap raw) : base(index, offset, raw) => Message = raw.String(2) ?? "";

    public string Message { get; }

    public override string Describe() => $"Fault: {Message}";
}

/// <summary>The game's <c>ChecksumTracker</c> value after an action, optionally with the full combat state.</summary>
public sealed class ChecksumRecord : TapeRecord
{
    public ChecksumRecord(int index, long offset, CborMap raw) : base(index, offset, raw)
    {
        ChecksumId = (uint)(raw.Long(2) ?? 0);
        Value = (uint)(raw.Long(3) ?? 0);
        Context = raw.String(4);
        StateBase64 = raw.String(5);
        StateText = raw.String(6);
    }

    public uint ChecksumId { get; }
    public uint Value { get; }
    public string? Context { get; }
    /// <summary>Base64 <c>NetFullCombatState</c>, when recorded.</summary>
    public string? StateBase64 { get; }
    /// <summary>Readable dump of the same state, when recorded.</summary>
    public string? StateText { get; }

    public override string Describe() => $"Checksum {ChecksumId} = {Value}" + (Context is { Length: > 0 } c ? $" ({c})" : "");
}

public enum RewardType
{
    None = 0,
    Card = 1,
    Gold = 2,
    Potion = 3,
    Relic = 4,
    RemoveCard = 5,
    SpecialCard = 6,
    CardUpgrade = 7,
}

public sealed class RewardClaimRecord : TapeRecord
{
    public RewardClaimRecord(int index, long offset, CborMap raw) : base(index, offset, raw)
    {
        SetIndex = raw.Int(2) ?? 0;
        Type = (RewardType)(raw.Int(3) ?? 0);
        Model = raw.String(4);
        Upgraded = raw.Bool(5) ?? false;
        Skipped = raw.Bool(6) ?? false;
        Gold = raw.Int(7);
        DeckIndices = raw.List(8)?.OfType<long>().Select(l => (int)l).ToList();
    }

    /// <summary>The reward owner's net ID (key 9, spgn-recorder extension). Null on tapes without it.</summary>
    public ulong? Owner => Ours && Raw.Long(9) is { } o ? (ulong)o : null;
    /// <summary>The reward set's ID when the reward was selected (key 10, Cairn Recorder 1.9.0 on, format spec 5.7).</summary>
    public int? SetId => Ours ? Raw.Int(10) : null;
    /// <summary>The reward's position among the set's rewards when it was selected (key 11).</summary>
    public int? Position => Ours ? Raw.Int(11) : null;
    public int SetIndex { get; }
    public RewardType Type { get; }
    public string? Model { get; }
    public bool Upgraded { get; }
    public bool Skipped { get; }
    public int? Gold { get; }
    public IReadOnlyList<int>? DeckIndices { get; }

    public override string Describe() =>
        $"RewardClaim set {SetIndex} {Type}" + (SetId is { } sid ? $" (set #{sid} reward {Position})" : "") + (Model != null ? $" {Model}" : "") + (Skipped ? " skipped" : "") + (Gold is { } g ? $" {g} gold" : "");
}

public enum ShopEntryKind
{
    CharacterCard = 0,
    ColorlessCard = 1,
    Relic = 2,
    Potion = 3,
    CardRemoval = 4,
}

public sealed class ShopBuyRecord : TapeRecord
{
    public ShopBuyRecord(int index, long offset, CborMap raw) : base(index, offset, raw)
    {
        EntryKind = (ShopEntryKind)(raw.Int(2) ?? 0);
        Slot = raw.Int(3) ?? -1;
        Model = raw.String(4);
        Price = raw.Int(5);
        Upgraded = raw.Bool(6) ?? false;
        DeckIndices = raw.List(7)?.OfType<long>().Select(l => (int)l).ToList();
    }

    /// <summary>The buyer's net ID (key 8, spgn-recorder extension). Null on tapes without it.</summary>
    public ulong? Owner => Ours && Raw.Long(8) is { } o ? (ulong)o : null;
    /// <summary>
    /// The entry's <c>MerchantEntry.Id</c> in the buyer's own shop (key 9). Only on a tape translated from a Spire Codex
    /// journal, whose <c>buy</c> rows name the entry but not whether a card is a colorless one.
    /// </summary>
    public uint? EntryId => Ours && Raw.Long(9) is { } e and >= 0 and <= uint.MaxValue ? (uint)e : null;
    public ShopEntryKind EntryKind { get; }
    public int Slot { get; }
    public string? Model { get; }
    public int? Price { get; }
    public bool Upgraded { get; }
    public IReadOnlyList<int>? DeckIndices { get; }

    public override string Describe() => $"ShopBuy {EntryKind} slot {Slot} {Model} for {Price}";
}

public enum OpenedWhat
{
    Shop = 0,
    Rest = 1,
    Reward = 2,
    Chest = 3,
}

/// <summary>
/// A player opens a shop entry, a rest-site option, a card, removal or upgrade reward, or a chest (kind 19, registry 3.12,
/// Cairn Recorder 1.22.0 on): the input, written before anything it asks or does. What came of it is on its own records.
/// </summary>
public sealed class OpenedRecord : TapeRecord
{
    public OpenedRecord(int index, long offset, CborMap raw) : base(index, offset, raw)
    {
        Owner = (ulong)(raw.Long(1) ?? 0);
        What = (OpenedWhat)(raw.Int(2) ?? -1);
        Which = raw.String(3) ?? "";
        Model = raw.String(4);
        Position = raw.Int(5);
        SetId = raw.Int(6);
        NextChoice = raw.Long(7) is { } n ? (uint)n : null;
        Price = raw.Int(8);
    }

    public ulong Owner { get; }
    public OpenedWhat What { get; }
    /// <summary>The shop entry's kind (<see cref="ShopKind"/>) or class name, the rest option's ID, the reward's kind.</summary>
    public string Which { get; }
    public string? Model { get; }
    /// <summary>The shop slot, or the reward's position in its set.</summary>
    public int? Position { get; }
    public int? SetId { get; }
    /// <summary>The player's next choice ID as it opened: the first choice it asks for has it.</summary>
    public uint? NextChoice { get; }
    public int? Price { get; }

    private static readonly string[] ShopKinds = { "character_card", "colorless_card", "relic", "potion", "card_removal" };

    /// <summary>A normal shop's entry; null for an entry named by its class (a Blitz merchant's).</summary>
    public ShopEntryKind? ShopKind => What == OpenedWhat.Shop && Array.IndexOf(ShopKinds, Which) is var i and >= 0 ? (ShopEntryKind)i : null;

    public RewardType RewardType => What != OpenedWhat.Reward ? RewardType.None
        : Which switch { "card" => RewardType.Card, "card_removal" => RewardType.RemoveCard, "card_upgrade" => RewardType.CardUpgrade, _ => RewardType.None };

    public override string Describe() => ($"Opened {What switch { OpenedWhat.Shop => "shop", OpenedWhat.Rest => "rest option", OpenedWhat.Reward => "reward", OpenedWhat.Chest => "chest", _ => "?" }} {Which}"
        + (SetId is { } set ? $" (set #{set} reward {Position})" : Position is { } slot ? $" slot {slot}" : "") + (Model != null ? $" {Model}" : "")).Trim();
}

public sealed class RestOptionRecord : TapeRecord
{
    public RestOptionRecord(int index, long offset, CborMap raw) : base(index, offset, raw)
    {
        Option = raw.String(2) ?? "";
        DeckIndices = raw.List(3)?.OfType<long>().Select(l => (int)l).ToList();
        Success = raw.Bool(4);
    }

    /// <summary>The player's net ID (key 5, spgn-recorder extension). Null on tapes without it.</summary>
    public ulong? Owner => Ours && Raw.Long(5) is { } o ? (ulong)o : null;

    /// <summary>HEAL, SMITH, DIG, LIFT, COOK, CLONE, KINDLE, HATCH or MEND.</summary>
    public string Option { get; }
    public IReadOnlyList<int>? DeckIndices { get; }
    public bool? Success { get; }

    public override string Describe() => $"RestOption {Option}" + (DeckIndices is { Count: > 0 } d ? $" deck[{string.Join(",", d)}]" : "");
}

public sealed class PlayResolvedRecord : TapeRecord
{
    public PlayResolvedRecord(int index, long offset, CborMap raw) : base(index, offset, raw)
    {
        CardIndex = raw.Int(2);
        Model = raw.String(3);
    }

    public int? CardIndex { get; }
    public string? Model { get; }

    public override string Describe() => $"PlayResolved card {CardIndex} = {Model}";
}

/// <summary>
/// spgn-recorder extension (kind 13): a network message from another player, recorded when the game hands it to its
/// handlers (<c>RunLocationTargetedMessageBuffer.CallHandlersOfType</c>). This is how a co-op teammate's out-of-combat
/// decisions reach the local game: reward picks and skips, shop purchases, event options and votes, rest-site skips,
/// chest openings. <see cref="Payload"/> is the message's own <c>PacketWriter</c> serialization, without the message
/// bus header (type byte and sender). Every kind-13 record is a teammate's: the local player's own messages never pass
/// through that buffer. Format from spgn-recorder's <c>docs/FORMAT.md</c> ("Co-op"); reader ported from its 386346d.
/// </summary>
public sealed class NetMessageRecord : TapeRecord
{
    public NetMessageRecord(int index, long offset, CborMap raw) : base(index, offset, raw)
    {
        Sender = (ulong)(raw.Long(2) ?? 0);
        TypeName = raw.String(3) ?? "";
        Payload = raw.Bytes(4) ?? Array.Empty<byte>();
        TypeId = raw.Int(5) ?? -1;
        Deferred = raw.Bool(6) ?? false;
        Mod = raw.String(7);
        BeforeRun = raw.Bool(8) ?? false;
        LeftOut = raw.String(9);
    }

    /// <summary>The net ID of the player the message came from.</summary>
    public ulong Sender { get; }
    /// <summary>The message class name, e.g. <c>RewardSelectedMessage</c>.</summary>
    public string TypeName { get; }
    public byte[] Payload { get; }
    /// <summary>The recording build's message type ID. IDs shift between builds; prefer <see cref="TypeName"/>.</summary>
    public int TypeId { get; }
    /// <summary>True when the game held the message until the local player reached the message's location.</summary>
    public bool Deferred { get; }
    /// <summary>
    /// Cairn E1 key 7: the manifest ID of the mod that declares the message type (<c>""</c> when no loaded mod owned
    /// it); null for the game's own messages.
    /// </summary>
    public string? Mod { get; }
    /// <summary>Cairn E1 key 8: the game handed the message to its handlers before the run started.</summary>
    public bool BeforeRun { get; }
    /// <summary>Key 9 (format spec 5.14): a mod's message the Recorder left out, the players' IDs in it not replaceable; why. No payload.</summary>
    public string? LeftOut { get; }

    public override string Describe() => $"NetMessage {TypeName} ({Payload.Length} bytes)"
        + (Mod != null ? $" from mod {(Mod.Length > 0 ? Mod : "(unknown)")}" : "")
        + (Deferred ? " deferred" : "") + (BeforeRun ? " before the run" : "") + (LeftOut != null ? " left out by the Recorder: " + TapeText.Plain(LeftOut) : "");
}


// Kinds 15 and 17 (registry 3.8), ported from cairn-old-spgn playback/src/Spgn/ConsoleCommandRecord.cs (c32aeabb).
/// <summary>
/// Cairn extension E14 (kind 15): a dev console command, written when the game runs it
/// (<c>DevConsole.ProcessCommand(Player, string, string[])</c>), before the command's own effects. In a co-op run a
/// run-changing command travels as a <c>ConsoleCmdGameAction</c>; then the action record (kind 1) is the input and
/// <see cref="GameActionId"/> names it.
/// </summary>
public sealed class ConsoleCommandRecord : TapeRecord
{
    public ConsoleCommandRecord(int index, long offset, CborMap raw) : base(index, offset, raw)
    {
        Command = raw.String(2) ?? "";
        Args = raw.Strings(3);
        Issuer = raw.Long(4) is { } issuer ? (ulong)issuer : null;
        GameActionId = raw.Long(5);
        Networked = raw.Bool(6);
        DebugOnly = raw.Bool(7);
    }

    /// <summary>The command name as typed (the game matches it case-insensitively).</summary>
    public string Command { get; }
    /// <summary>The arguments as the command received them, blanks removed.</summary>
    public List<string> Args { get; }
    /// <summary>The issuing player's net ID; null when the game passed no player.</summary>
    public ulong? Issuer { get; }
    /// <summary>The game action ID of the <c>ConsoleCmdGameAction</c> that ran the command (co-op); null when it ran directly.</summary>
    public long? GameActionId { get; }
    /// <summary>The command's <c>IsNetworked</c>: true for the commands that change the run. Null when the game has no command of that name.</summary>
    public bool? Networked { get; }
    /// <summary>The command's <c>DebugOnly</c>: running one sets the run's own "used a debug command" flag.</summary>
    public bool? DebugOnly { get; }
    /// <summary>False when the game has no command of that name (a typo, or <c>help</c>): the command did nothing.</summary>
    public bool Known => Networked != null;
    /// <summary>True for a command that changes the run: a known, networked command.</summary>
    public bool ChangesRun => Networked == true;

    /// <summary>
    /// The game's answer to this command (E14 part B, the kind-17 record after it); null on tapes without one (Cairn before
    /// 0.5.9, or the recorder could not write it).
    /// </summary>
    public ConsoleResultRecord? Result { get; internal set; }
    /// <summary>The game's <c>CmdResult.success</c> (E14 part B); null without a result, or when the command threw.</summary>
    public bool? Succeeded => Result?.Success;
    /// <summary>The seed the command gave an encounter's RNG (E14 part B, key 4): a seedless <c>fight</c>'s roll.</summary>
    public ulong? EncounterSeed => Result?.EncounterSeed;
    /// <summary>The game's message for the command (E14 part B, key 3), trimmed and cut to 200 characters.</summary>
    public string? Message => Result?.Message;
    /// <summary>The exception the command threw, when it threw (E14 part B, key 5).</summary>
    public string? Threw => Result?.Threw;
    /// <summary>
    /// True when the tape says the game refused the command or it threw; false when it ran; null when the tape has no
    /// result (E14 only).
    /// </summary>
    public bool? Refused => Result == null ? null : Result.Success != true;

    /// <summary>The line to hand back to the game's console: the name and arguments joined by spaces.</summary>
    public string Line => Args.Count == 0 ? Command : Command + " " + string.Join(" ", Args);

    public override string Describe() => $"Console `{Line}`" + (Known ? "" : " (no such command)");
}

/// <summary>
/// Cairn extension E14 part B (kind 17): the game's answer to the console command (kind 15) before it, written when
/// <c>DevConsole.ProcessCommand(Player, string, string[])</c> returns or throws. Records of the command's own effects
/// can come between the two.
/// </summary>
public sealed class ConsoleResultRecord : TapeRecord
{
    public ConsoleResultRecord(int index, long offset, CborMap raw) : base(index, offset, raw)
    {
        Success = raw.Bool(2);
        Message = raw.String(3);
        EncounterSeed = raw.Long(4) is { } seed ? unchecked((ulong)seed) : null;
        Threw = raw.String(5);
    }

    /// <summary>The game's <c>CmdResult.success</c>; null when the command threw.</summary>
    public bool? Success { get; }
    /// <summary>The game's <c>CmdResult.msg</c>, trimmed, at most 200 characters; null when empty.</summary>
    public string? Message { get; }
    /// <summary>The seed the command gave an encounter's RNG (a seedless <c>fight</c>); null when it gave none.</summary>
    public ulong? EncounterSeed { get; }
    /// <summary>The full type name of the exception the command threw; null when it did not throw.</summary>
    public string? Threw { get; }

    /// <summary>
    /// Gives each console command its result: the first kind-17 record after it, before the next kind-15 record.
    /// </summary>
    public static void Link(IEnumerable<TapeRecord> records)
    {
        ConsoleCommandRecord? open = null;
        foreach (var record in records)
        {
            switch (record)
            {
                case ConsoleCommandRecord command: open = command; break;
                case ConsoleResultRecord result when open != null: open.Result = result; open = null; break;
            }
        }
    }

    public override string Describe() =>
        Threw != null ? $"Console result: threw {Threw}"
        : $"Console result: {(Success == true ? "ran" : "refused")}" + (Message is { Length: > 0 } m ? $" ({m})" : "");
}
