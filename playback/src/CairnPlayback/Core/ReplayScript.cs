#nullable enable
namespace CairnPlayback.Core;

/// <summary>What the replayer does with a record.</summary>
public enum StepRole
{
    /// <summary>A player input the replayer must perform, such as playing a card or picking an event option.</summary>
    Input,
    /// <summary>A player choice result handed to whatever the game is waiting on (card selection, card reward).</summary>
    Choice,
    /// <summary>Something the game does by itself after an input; the replayer waits for it and checks it.</summary>
    Expected,
    /// <summary>Recorded ground truth (boundary or checksum) to compare against the game's state.</summary>
    Checkpoint,
    /// <summary>Metadata with nothing to do, such as a checkpoint's save or a duplicate summary of an input.</summary>
    Info,
    /// <summary>Before the replay's start (a seek's checkpoint): not replayed.</summary>
    Discarded,
    /// <summary>Boundaries the game re-emits while resuming a saved run; the replayed run never left the room.</summary>
    ResumeEcho,
}

public sealed record ReplayStep(int Number, TapeRecord Record, StepRole Role)
{
    /// <summary>True when the step counts as "one recorded action or decision" for stepping.</summary>
    public bool IsDecision => Role is StepRole.Input or StepRole.Choice;
}

/// <summary>
/// Turns a tape's live records into an ordered replay script. Classification is by record kind and, for actions, by
/// net action type name: types the game enqueues on its own after an input are <see cref="StepRole.Expected"/>.
/// Ported from cairn-old-spgn <c>playback/src/Spgn/ReplayScript.cs</c> (c32aeabb), single player only. What SPGN needed
/// and a <c>.cairn</c> tape does not: superseded records (a save and quit's undone records) are left out by the reader
/// (format spec 5.6), so the old save-point inference (<c>MarkSaveAndResume</c>) is gone; in-progress tails and Spire
/// Codex journals are not handled here.
/// </summary>
public sealed class ReplayScript
{
    /// <summary>Actions the game issues by itself: the move after a map vote, the enemy-turn handshake.</summary>
    public static readonly IReadOnlySet<string> DerivedActionTypes = new HashSet<string>
    {
        "NetMoveToMapCoordAction",
        "NetReadyToBeginEnemyTurnAction",
    };

    /// <summary>
    /// Aux records that repeat what another record already drives: the treasure pick is the
    /// <c>NetPickRelicAction</c>, a shop purchase is the following ShopBuy record, a card select repeats a choice,
    /// and reward aux records repeat RewardClaim records.
    /// </summary>
    public static readonly IReadOnlySet<string> InfoAuxTypes = new HashSet<string>
    {
        AuxRecord.TreasureRelic,
        AuxRecord.ShopPurchase,
        AuxRecord.CardSelect,
        AuxRecord.RewardObtained,
        AuxRecord.RewardSkipped,
        AuxRecord.ActionResumed,
        AuxRecord.ActionCancelled,
    };

    private ReplayScript(IReadOnlyList<TapeRecord> records, List<ReplayStep> steps)
    {
        Records = records;
        Steps = steps;
        DecisionCount = steps.Count(s => s.IsDecision);
    }

    /// <summary>The tape's live records, in order.</summary>
    public IReadOnlyList<TapeRecord> Records { get; }

    public IReadOnlyList<ReplayStep> Steps { get; }

    /// <summary>Decisions (inputs and choices) of the whole tape.</summary>
    public int DecisionCount { get; private init; }

    /// <summary>The record a replay started from a checkpoint begins after, or null when it starts with the run.</summary>
    public int? StartRecord { get; private init; }

    /// <summary>Decisions before <see cref="StartRecord"/> (not replayed).</summary>
    public int DecisionsBefore { get; private init; }

    public static ReplayScript Build(IReadOnlyList<TapeRecord> records)
    {
        var roles = records.Select(Classify).ToArray();
        MarkResumeEchoes(records, roles);
        MarkLordsParasolPurchases(records, roles);
        var order = MovePurchasesBeforeTheirEffects(records, roles);
        var steps = new List<ReplayStep>(records.Count);
        int decision = 0;
        foreach (int i in order)
        {
            int number = roles[i] is StepRole.Input or StepRole.Choice ? ++decision : decision;
            steps.Add(new ReplayStep(number, records[i], roles[i]));
        }
        return new ReplayScript(records, steps);
    }

    /// <summary>
    /// This script for a replay that starts from the checkpoint at tape record <paramref name="record"/> (a seek): every
    /// step up to it becomes <see cref="StepRole.Discarded"/>, and the rest keep their roles. Decision numbers stay the
    /// whole tape's. A load enters the saved room through <c>RunManager.LoadIntoLatestMapCoord</c> and never runs
    /// <c>EnterAct</c>, so an act entry recorded between the checkpoint and the room's first decision does not come again.
    /// </summary>
    public ReplayScript StartingAfter(int record)
    {
        var steps = Steps.Select(s => s.Record.Index <= record && s.Role != StepRole.Discarded ? s with { Role = StepRole.Discarded } : s).ToList();
        for (int i = 0; i < steps.Count; i++)
        {
            var s = steps[i];
            if (s.Record.Index <= record || s.Role is StepRole.Discarded or StepRole.ResumeEcho) continue;
            if (s.IsDecision) break;
            if (s.Record is BoundaryRecord { Type: BoundaryType.ActEnter }) steps[i] = s with { Role = StepRole.Discarded };
        }
        return new ReplayScript(Records, steps)
        {
            DecisionCount = DecisionCount,
            StartRecord = record,
            DecisionsBefore = Steps.Count(s => s.IsDecision && s.Record.Index <= record),
        };
    }

    /// <summary>True when the tape's record before <paramref name="record"/> is a fight's CombatEnd boundary, or the
    /// checkpoint at <paramref name="record"/> is a fight end's (point 2): a load puts the run back on its reward screen.</summary>
    public bool AfterFightEnd(int record)
    {
        for (int i = 0; i < Records.Count; i++)
        {
            if (Records[i].Index != record) continue;
            if (Records[i].KindValue == (int)RecordKind.Checkpoint && Records[i].Raw.Int(1) == 2) return true;
            return i > 0 && Records[i - 1] is BoundaryRecord { Type: BoundaryType.CombatEnd };
        }
        return false;
    }

    /// <summary>A Blitz merchant purchase (v0.113): an aux shop_purchase naming the entry type, with no ShopBuy record.</summary>
    public static bool IsBlitzPurchase(TapeRecord record) => BlitzEntryType(record) != null;

    /// <summary>The Blitz merchant entry type a shop_purchase aux record names, or null.</summary>
    public static string? BlitzEntryType(TapeRecord record) =>
        record is AuxRecord { AuxType: AuxRecord.ShopPurchase } aux
            ? new[] { aux.DataText, aux.Data2Text }.FirstOrDefault(t => t?.StartsWith("BlitzMerchant", StringComparison.Ordinal) == true)
            : null;

    /// <summary>
    /// A Blitz purchase is written when it completes, after the card reward pick, relic claims or deck selection it
    /// led to (seen on 5N4GN1NF8L8Y). The replayer has to buy first, so each purchase moves in front of the reward
    /// claims, choices and checksums recorded just before it, back to the previous purchase or other input.
    /// </summary>
    public static List<int> MovePurchasesBeforeTheirEffects(IReadOnlyList<TapeRecord> records, StepRole[] roles)
    {
        var order = Enumerable.Range(0, records.Count).ToList();
        int last = -1;
        for (int p = 0; p < order.Count; p++)
        {
            int original = order[p];
            if (!IsBlitzPurchase(records[original])) continue;
            int start = p;
            while (start > 0 && order[start - 1] > last && IsPurchaseEffect(records[order[start - 1]])) start--;
            last = original;
            if (start == p) continue;
            order.RemoveAt(p);
            order.Insert(start, original);
        }
        return order;
    }

    private static bool IsPurchaseEffect(TapeRecord r) => r switch
    {
        RewardClaimRecord or ChoiceRecord or ChecksumRecord or RestOptionRecord => true,
        // A potion discarded to make room for the potions a purchase offers, between their claims (EJQXA03K2YT8 #1183).
        ActionRecord { TypeName: "NetDiscardPotionGameAction" } => true,
        AuxRecord { AuxType: AuxRecord.CardSelect or AuxRecord.RewardObtained or AuxRecord.RewardSkipped or AuxRecord.HookAction } => true,
        // The new Recorder's records written with a reward set or a settled choice.
        { KindValue: (int)RecordKind.RewardSetBegun or (int)RecordKind.ChoiceReserved } => true,
        _ => false,
    };

    /// <summary>
    /// After a Session record (a resume, format spec 5.6), the boundaries the game emits while loading back into the
    /// room (run start, combat start, room enter, act enter) are echoes: the replayed run never left the room. The
    /// point-0 checkpoint the recorder writes there and checksums in between are passed over.
    /// </summary>
    internal static void MarkResumeEchoes(IReadOnlyList<TapeRecord> records, StepRole[] roles)
    {
        for (int s = 0; s < records.Count; s++)
        {
            if (records[s] is not SessionRecord) continue;
            for (int i = s + 1; i < records.Count; i++)
            {
                if (records[i] is ChecksumRecord || records[i].KindValue == (int)RecordKind.Checkpoint) continue;
                if (records[i] is BoundaryRecord { Type: BoundaryType.RunStart or BoundaryType.CombatStart or BoundaryType.RoomEnter or BoundaryType.ActEnter })
                    roles[i] = StepRole.ResumeEcho;
                else break;
            }
        }
    }

    /// <summary>
    /// Lord's Parasol buys every stocked entry by itself, for 0 gold, when a merchant room is entered
    /// (<c>LordsParasol.AfterRoomEntered</c>, v0.114.0). The tape records those as ordinary ShopBuy records at price 0
    /// right after the room entry (9LJM56441HVB floors 37 and 46). They are the game's doing, so they become
    /// <see cref="StepRole.Expected"/>: the replayer waits for the entry to sell out instead of buying it. The run ends
    /// at the first player input or paid purchase. The removal's deck selection (a choice) stays a choice.
    /// </summary>
    public static void MarkLordsParasolPurchases(IReadOnlyList<TapeRecord> records, StepRole[] roles)
    {
        for (int r = 0; r < records.Count; r++)
        {
            if (records[r] is not BoundaryRecord { Type: BoundaryType.RoomEnter } room || room.Room != "MerchantRoom") continue;
            for (int i = r + 1; i < records.Count; i++)
            {
                if (roles[i] is StepRole.Discarded or StepRole.ResumeEcho) continue;
                if (records[i] is ShopBuyRecord { Price: 0 }) { roles[i] = StepRole.Expected; continue; }
                if (records[i] is ShopBuyRecord || records[i] is BoundaryRecord) break;
                if (roles[i] == StepRole.Input) break;
            }
        }
    }

    public static StepRole Classify(TapeRecord record) => record switch
    {
        ActionRecord a => DerivedActionTypes.Contains(a.TypeName) ? StepRole.Expected : StepRole.Input,
        ChoiceRecord => StepRole.Choice,
        // Hook actions are not replayable inputs and have no net form to compare against.
        AuxRecord { AuxType: AuxRecord.HookAction } => StepRole.Info,
        // The generated Crystal Sphere board is ground truth to compare; each cell click is an input.
        AuxRecord { AuxType: AuxRecord.CrystalSphereBoard } => StepRole.Checkpoint,
        // Blitz merchants have no ShopBuy record; the aux record names the entry bought, so it drives the purchase.
        AuxRecord x when IsBlitzPurchase(x) => StepRole.Input,
        AuxRecord x when InfoAuxTypes.Contains(x.AuxType) => StepRole.Info,
        AuxRecord => StepRole.Input,
        // A rest option is recorded twice (aux rest_option and kind 10); the aux record drives it.
        RestOptionRecord => StepRole.Info,
        RewardClaimRecord { Type: RewardType.Card } => StepRole.Expected,
        RewardClaimRecord { Skipped: true } => StepRole.Expected,
        RewardClaimRecord => StepRole.Input,
        ShopBuyRecord => StepRole.Input,
        BoundaryRecord or ChecksumRecord => StepRole.Checkpoint,
        // A teammate's message: co-op tapes are not replayed yet (refused before the replay starts).
        NetMessageRecord => StepRole.Info,
        // A console command or a pick on a mod's own screen: an input this Playback cannot perform yet (design 11.3
        // step 5). The replay stops there and says so, rather than going on without it.
        { KindValue: (int)RecordKind.ConsoleCommand or (int)RecordKind.ModChoice } => StepRole.Input,
        _ => StepRole.Info,
    };
}
