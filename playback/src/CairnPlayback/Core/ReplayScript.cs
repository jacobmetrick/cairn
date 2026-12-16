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
/// Ported from cairn-old-spgn <c>playback/src/Spgn/ReplayScript.cs</c> (c32aeabb), co-op as the recording seat. What SPGN needed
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
        AuxRecord.ShopCancelled, // a normal shop's card removal: its empty choice opens it (IsCancelledShopRemoval)
        AuxRecord.CardSelect,
        AuxRecord.RewardObtained,
        AuxRecord.RewardSkipped,
        AuxRecord.ActionResumed,
        AuxRecord.ActionCancelled,
    };

    private ReplayScript(IReadOnlyList<TapeRecord> records, List<ReplayStep> steps, IReadOnlyList<ulong>? playerIds = null, ulong? recording = null, ulong? local = null)
    {
        Records = records;
        Steps = steps;
        DecisionCount = steps.Where(s => s.IsDecision).Select(s => s.Number).Distinct().Count();
        PlayerIds = playerIds ?? Array.Empty<ulong>();
        RecordingPlayerId = recording;
        LocalPlayerId = recording == null ? null : local ?? recording;
    }

    /// <summary>A co-op tape's players by net ID, in slot order (empty for a single-player tape).</summary>
    public IReadOnlyList<ulong> PlayerIds { get; }

    /// <summary>
    /// Co-op: the player whose machine recorded the tape (header key 142). The replay plays the run as that player, the
    /// host of a lobby whose other players are the tape (<c>ReplayHostService</c>).
    /// </summary>
    public ulong? RecordingPlayerId { get; }

    /// <summary>
    /// Co-op: the seat the replay is watched as, its local player (<c>docs/SEAT-CHOICE.md</c>): the recording player by
    /// default, or any other player of the run, whose view the same tape can drive (<see cref="ViewsAnotherPlayer"/>).
    /// </summary>
    public ulong? LocalPlayerId { get; }

    /// <summary>
    /// Co-op, watched as a player other than the one who recorded the tape: the recording player's own decisions (event
    /// and rest options, reward claims, purchases, a Crystal Sphere's cells) become their messages to the host
    /// (<c>CoopView</c>), and the watched player's own messages (event options, votes, a chest) are performed on the
    /// screens.
    /// </summary>
    public bool ViewsAnotherPlayer => IsCoop && LocalPlayerId != RecordingPlayerId;

    /// <summary>A co-op tape replayed with every player's inputs: teammates' records are inputs of their owner.</summary>
    public bool IsCoop => PlayerIds.Count > 1 && RecordingPlayerId != null;

    /// <summary>True when the record belongs to a teammate of the watched (local) player on a co-op script.</summary>
    public bool IsTeammates(TapeRecord record) => IsCoop && OwnerOf(record) is { } o && o != LocalPlayerId;

    /// <summary>True when the record is the recording player's while another player is watched.</summary>
    public bool IsRecordingPlayersAsTeammate(TapeRecord record) => ViewsAnotherPlayer && OwnerOf(record) == RecordingPlayerId;

    /// <summary>A player's slot (0 = host) for labels. Never print net IDs: on Steam runs they are Steam IDs.</summary>
    public int SlotOf(ulong netId)
    {
        for (int i = 0; i < PlayerIds.Count; i++) if (PlayerIds[i] == netId) return i;
        return -1;
    }

    /// <summary>
    /// The player a record belongs to: actions, choices and aux records by key 3, reward claims, purchases and rest
    /// options by their owner keys, a teammate's message by its sender. Null for records with no player.
    /// </summary>
    public static ulong? OwnerOf(TapeRecord record) => record switch
    {
        ActionRecord a => a.Owner,
        ChoiceRecord c => c.Owner,
        AuxRecord x => x.Owner,
        RewardClaimRecord rc => rc.Owner,
        ShopBuyRecord sb => sb.Owner,
        RestOptionRecord ro => ro.Owner,
        NetMessageRecord m => m.Sender,
        _ => null,
    };

    /// <summary>The tape's live records, in order.</summary>
    public IReadOnlyList<TapeRecord> Records { get; }

    public IReadOnlyList<ReplayStep> Steps { get; }

    private Dictionary<int, int>? _positions;

    /// <summary>
    /// Where <paramref name="record"/>'s first step stands in <see cref="Steps"/>, or -1. The script's order is not the
    /// records' order: a Blitz purchase moves before its effects (<see cref="MovePurchasesBeforeTheirEffects"/>), so what
    /// comes before a decision is asked by position, never by record number (0.32.1: UKZK8EKNGQ67 floor 4, a Back from
    /// #319 aimed at #317, and the purchase #318 that comes first was taken for a target passed).
    /// </summary>
    public int Position(int record)
    {
        if (_positions == null)
        {
            var p = new Dictionary<int, int>();
            for (int k = 0; k < Steps.Count; k++) p.TryAdd(Steps[k].Record.Index, k);
            _positions = p;
        }
        return _positions.TryGetValue(record, out int at) ? at : -1;
    }

    /// <summary>Record <paramref name="a"/>'s step comes before <paramref name="b"/>'s (by record number when either has none).</summary>
    public bool Precedes(int a, int b)
    {
        int pa = Position(a), pb = Position(b);
        return pa >= 0 && pb >= 0 ? pa < pb : a < b;
    }

    /// <summary>Decisions (inputs and choices) of the whole tape.</summary>
    public int DecisionCount { get; private init; }

    /// <summary>The record a replay started from a checkpoint begins after, or null when it starts with the run.</summary>
    public int? StartRecord { get; private init; }

    /// <summary>Decisions before <see cref="StartRecord"/> (not replayed).</summary>
    public int DecisionsBefore { get; private init; }

    /// <param name="playerIds">Co-op: the run's players in slot order (the checkpoint save's players).</param>
    /// <param name="recording">Co-op: the player whose machine recorded the tape (header key 142).</param>
    /// <param name="view">Co-op: the player to watch the run as (null: the recording player).</param>
    public static ReplayScript Build(IReadOnlyList<TapeRecord> records, IReadOnlyList<ulong>? playerIds = null, ulong? recording = null, ulong? view = null)
    {
        bool coop = playerIds is { Count: > 1 } && recording != null;
        if (coop && !playerIds!.Contains(recording!.Value))
            throw new ArgumentException("the tape's recording player (header key 142) is not one of the run's players", nameof(recording));
        if (coop && view is { } v && !playerIds!.Contains(v))
            throw new ArgumentException("the seat to watch is not one of the run's players", nameof(view));
        ulong? local = coop ? view ?? recording : null;
        ConsoleResultRecord.Link(records);
        var roles = records.Select(Classify).ToArray();
        if (local is { } me)
            for (int i = 0; i < roles.Length; i++) roles[i] = ClassifyCoop(records[i], roles[i], me, recording!.Value);
        MarkResumeEchoes(records, roles);
        MarkLordsParasolPurchases(records, roles, local);
        // The recording player's Lord's Parasol purchases are the game's too when another player is watched.
        if (local != null && local != recording) MarkLordsParasolPurchases(records, roles, recording);
        var pickClaims = MarkCardClaimsBeforeTheirPicks(records, roles, local);
        var order = MovePurchasesBeforeTheirEffects(records, roles, local);
        var steps = new List<ReplayStep>(records.Count);
        int decision = 0;
        foreach (int i in order)
        {
            // A card claim written before its pick is one decision with that pick (as Back takes them): the pick keeps the
            // claim's number, so a tape counts as many decisions as before Recorder 1.9.0.
            int number = roles[i] is StepRole.Input or StepRole.Choice && !pickClaims.ContainsKey(i) ? ++decision : decision;
            steps.Add(new ReplayStep(number, records[i], roles[i]));
        }
        return new ReplayScript(records, steps, coop ? playerIds : null, coop ? recording : null, local) { PickClaims = pickClaims };
    }

    /// <summary>
    /// The local player's card reward picks whose claim comes right before them (Cairn Recorder 1.9.0 on, format spec
    /// 5.7): the Choice's record number to its claim's. The claim is the input that opens the reward (by its set ID and
    /// position) and the pick answers it; the two are one decision for Back (<c>StepBack.PreviousDecision</c>).
    /// </summary>
    public IReadOnlyDictionary<int, int> PickClaims { get; private init; } = new Dictionary<int, int>();

    /// <summary>
    /// This script for a replay that starts from the checkpoint at tape record <paramref name="record"/> (a seek): every
    /// step up to it becomes <see cref="StepRole.Discarded"/>, and the rest keep their roles. Decision numbers stay the
    /// whole tape's. A load enters the saved room through <c>RunManager.LoadIntoLatestMapCoord</c> and never runs
    /// <c>EnterAct</c>, so an act entry recorded between the checkpoint and the room's first decision does not come again
    /// (<see cref="LoadSkipsActEntry"/>).
    /// </summary>
    /// <summary>
    /// Take over (docs/TAKE-OVER.md section 3): the first tape record a branched tape does not copy when the replay hands
    /// the run over with <paramref name="cursor"/> the first step not yet performed: the lowest record number among the
    /// steps from it on (the script moves a purchase before its effects, and an aux can be written before its input),
    /// or <paramref name="recordCount"/> at the tape's end. Steps before the start of a seek are left out.
    /// </summary>
    public long CopyEnd(int cursor, long recordCount)
    {
        long end = recordCount;
        for (int k = Math.Max(0, cursor); k < Steps.Count; k++)
            if (Steps[k].Role != StepRole.Discarded && Steps[k].Record.Index < end) end = Steps[k].Record.Index;
        // A tape that ends in a Give Up ends with its run's end (the RunEnd Boundary, then the RunEnd record), which the
        // replay does not perform: the player goes on with that run, so a branch leaves its end out (0.36.0).
        foreach (var s in Steps)
            if (IsRunEnd(s) && s.Record.Index < end) end = s.Record.Index;
        // A purchase's shop_purchase aux is written just before its ShopBuy, from the same handler, and is information
        // the replay passes on its way to the ShopBuy's wait: it belongs to the purchase not made yet (the old world's
        // "Take over in a shop", 2026-12-02).
        for (int k = Math.Min(cursor, Steps.Count) - 1; k >= 0 && cursor < Steps.Count && Steps[cursor].Record is ShopBuyRecord buy; k--)
        {
            var s = Steps[k];
            if (s.Record.Index != end - 1 || s.Role != StepRole.Info || s.Record is not AuxRecord { AuxType: AuxRecord.ShopPurchase } aux || aux.Owner != buy.Owner) break;
            end = s.Record.Index;
        }
        return end;
    }

    /// <summary>
    /// A step before <paramref name="cursor"/> (performed) whose record is at or after the copy end: a purchase the
    /// script moved before its effects that the replay made while its effects are still to come. A branch there would
    /// leave it out, so Take over waits for the next decision. Null when there is none.
    /// </summary>
    public ReplayStep? PerformedPastCopyEnd(int cursor, long recordCount)
    {
        long end = CopyEnd(cursor, recordCount);
        for (int k = 0; k < Math.Min(cursor, Steps.Count); k++)
            if (Steps[k].Role is not (StepRole.Discarded or StepRole.Info) && !IsRunEnd(Steps[k]) && Steps[k].Record.Index >= end) return Steps[k];
        return null;
    }

    /// <summary>
    /// On a branched tape (header key 121, <paramref name="copied"/> records copied): the position of the player's first own
    /// move when it comes right after the copy, else -1. A branch taken past its source's end (0.36.0) can have a gap
    /// there: what the game still did by itself after the source's last record (an enemies' turn, the hand dealt) was over
    /// before the player moved, and no tape holds it. A checksum or boundary first is the copy's last move still
    /// finishing: no gap.
    /// </summary>
    public int FirstOwnMove(long copied)
    {
        for (int k = 0; k < Steps.Count; k++)
            if (Steps[k].Record.Index >= copied && Steps[k].Role is not (StepRole.Discarded or StepRole.Info))
                return Steps[k].Role == StepRole.Input ? k : -1;
        return -1;
    }

    /// <summary>
    /// A branched tape's gaps: the positions of <see cref="FirstOwnMove"/> and, on a branch of a branch (the header names its
    /// latest copy only), of every input before it with such a gap: the recorded checksums' IDs, one after another while a
    /// recorder listens, skip some from the one before that input to the one after it, with no Session between.
    /// </summary>
    public IReadOnlyList<int> BranchGaps(long copied)
    {
        var gaps = new List<int>();
        uint? last = null;
        int input = -1;
        bool several = false;
        for (int k = 0; k < Steps.Count; k++)
        {
            var s = Steps[k];
            if (s.Record is SessionRecord) last = null;
            if (s.Role is StepRole.Discarded or StepRole.ResumeEcho) continue;
            if (s.Role == StepRole.Input) { several = input >= 0; if (!several) input = k; }
            if (s.Record is not ChecksumRecord c) continue;
            if (last is { } before && c.ChecksumId > before + 1 && input >= 0 && !several && s.Record.Index < copied) gaps.Add(input);
            last = c.ChecksumId;
            input = -1;
            several = false;
        }
        int own = FirstOwnMove(copied);
        if (own >= 0 && !gaps.Contains(own)) gaps.Add(own);
        gaps.Sort();
        return gaps;
    }

    /// <summary>The Boundary that ends a run (the RunEnd record after it is information).</summary>
    public static bool IsRunEnd(ReplayStep step) => step.Role != StepRole.Discarded && step.Record is BoundaryRecord { Type: BoundaryType.RunEnd };

    public ReplayScript StartingAfter(int record)
    {
        var steps = Steps.Select(s => s.Record.Index <= record && s.Role != StepRole.Discarded ? s with { Role = StepRole.Discarded } : s).ToList();
        bool actEntry = false;
        bool fightEnd = IsFightEndCheckpoint(record);
        for (int i = 0; i < steps.Count; i++)
        {
            var s = steps[i];
            if (s.Record.Index <= record || s.Role is StepRole.Discarded or StepRole.ResumeEcho) continue;
            if (s.IsDecision) break;
            if (s.Record is BoundaryRecord { Type: BoundaryType.ActEnter })
            {
                steps[i] = s with { Role = StepRole.Discarded };
                actEntry = true;
            }
            // A fight-end checkpoint (point 2) is saved before the fight's CombatEnd is written; its load lands on the
            // reward screen without ending a fight (only a Back loads one: StepBack).
            if (fightEnd && s.Record is BoundaryRecord { Type: BoundaryType.CombatEnd })
                steps[i] = s with { Role = StepRole.Discarded };
            // An event's fight with no rewards (Battleworn Dummy): the fight-end save's load rebuilds the event under the
            // finished fight and goes on into it (CombatRoom.StartPreFinishedCombat: ProceedWithoutRewards, the event's
            // Resume) inside the load, so the combat room's exit back into the event (the room left on, key 7) is the
            // load's and comes before the replay starts (ER0ZY92QYFGU #2774 after a load of #2772).
            if (fightEnd && s.Record is BoundaryRecord { Type: BoundaryType.RoomExit, Room: "EventRoom" })
                steps[i] = s with { Role = StepRole.Discarded };
        }
        return new ReplayScript(Records, steps, PlayerIds, RecordingPlayerId, LocalPlayerId)
        {
            PickClaims = PickClaims,
            DecisionCount = DecisionCount,
            StartRecord = record,
            DecisionsBefore = Steps.Where(s => s.IsDecision && s.Record.Index <= record).Select(s => s.Number).Distinct().Count(),
            LoadSkipsActEntry = actEntry,
            StartsAtFightEnd = fightEnd,
        };
    }

    /// <summary>The replay starts from a fight-end checkpoint (point 2): its load puts the run on the fight's reward screen.</summary>
    public bool StartsAtFightEnd { get; private init; }

    /// <summary>True when the record at <paramref name="record"/> is a Checkpoint of point 2 (a fight's end).</summary>
    public bool IsFightEndCheckpoint(int record)
    {
        foreach (var r in Records)
            if (r.Index == record) return r.KindValue == (int)RecordKind.Checkpoint && r.Raw.Int(1) == 2;
        return false;
    }

    /// <summary>
    /// The fight-end checkpoint a reload (Session key 42 = 0 or 1) went back to when the fight's CombatEnd boundary was
    /// written after it and so was undone by the reload (superseded, format spec 5.6): the reader leaves it out, but a
    /// replay that played the fight from before that checkpoint raised the CombatEnd itself, and the game raises none on
    /// the reload (it lands on the reward screen). Null otherwise. The checkpoint is key 43, or the last live checkpoint
    /// before the Session. 177V1Z0CN13T (k12): a Save and Quit on floor 5's rewards, checkpoint #206, CombatEnd #207
    /// superseded; floor 7's CombatEnd was compared with floor 5's.
    /// </summary>
    public int? FightEndUndoneBy(SessionRecord session)
    {
        if (!session.Reloaded) return null;
        int at = -1;
        for (int i = 0; i < Records.Count; i++)
            if (ReferenceEquals(Records[i], session)) { at = i; break; }
        if (at < 0) return null;
        for (int i = at - 1; i >= 0; i--)
        {
            var r = Records[i];
            if (r is BoundaryRecord { Type: BoundaryType.CombatEnd }) return null;
            if (r.KindValue != (int)RecordKind.Checkpoint) continue;
            if (session.LoadedCheckpoint is { } loaded && r.Index != loaded) continue;
            return r.Raw.Int(1) == 2 ? r.Index : null;
        }
        return null;
    }

    /// <summary>
    /// True when the checkpoint was saved inside the game's <c>EnterAct</c>, before the act's entry finished: the act
    /// entry was recorded after it and before the first decision. That is the first room of a run that starts with Neow
    /// (<c>EnterAct</c> enters it through <c>EnterMapCoord</c>, which saves, then raises <c>ActEntered</c> and runs
    /// <c>Hook.AfterActEntered</c>). A load never runs that hook, so whatever the act's entry adds (the Cursed Run
    /// modifier's curse, daily 25_11_2026_1P) would be missing; the replay runs it before the first step.
    /// </summary>
    public bool LoadSkipsActEntry { get; private init; }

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

    /// <summary>A Blitz merchant purchase (v0.113): an aux shop_purchase naming the entry type, with no ShopBuy record. One opened
    /// and closed without a card too (<c>shop_cancelled</c>, 0.38.0): it is started the same way, before its empty choice.</summary>
    public static bool IsBlitzPurchase(TapeRecord record) => BlitzEntryType(record) != null;

    /// <summary>The Blitz merchant entry type a shop_purchase or shop_cancelled aux record names, or null.</summary>
    public static string? BlitzEntryType(TapeRecord record) =>
        record is AuxRecord { AuxType: AuxRecord.ShopPurchase or AuxRecord.ShopCancelled } aux
            ? new[] { aux.DataText, aux.Data2Text }.FirstOrDefault(t => t?.StartsWith("BlitzMerchant", StringComparison.Ordinal) == true)
            : null;

    /// <summary>
    /// A Blitz purchase is written when it completes, after the card reward pick, relic claims or deck selection it
    /// led to (seen on 5N4GN1NF8L8Y). The replayer has to buy first, so each purchase moves in front of the reward
    /// claims, choices and checksums recorded just before it, back to the previous purchase or other input.
    /// </summary>
    public static List<int> MovePurchasesBeforeTheirEffects(IReadOnlyList<TapeRecord> records, StepRole[] roles, ulong? local = null)
    {
        var order = Enumerable.Range(0, records.Count).ToList();
        var previous = new Dictionary<ulong, int>();
        // On a co-op tape only the purchases the replay drives move (the recording player's): a teammate's purchase
        // arrives as their own message in recorded order. Only the buyer's own records are its effects.
        bool Driven(int i) => local == null || OwnerOf(records[i]) is not { } o || o == local || roles[i] == StepRole.Input;
        for (int p = 0; p < order.Count; p++)
        {
            int original = order[p];
            if (!IsBlitzPurchase(records[original]) || !Driven(original)) continue;
            ulong buyer = OwnerOf(records[original]) ?? 0;
            bool Same(TapeRecord r) => local == null || OwnerOf(r) is not { } o || o == buyer;
            int last = previous.GetValueOrDefault(buyer, -1);
            int start = p;
            while (start > 0)
            {
                int k = start - 1;
                if (order[k] > last && IsPurchaseEffect(records[order[k]]) && Same(records[order[k]]))
                {
                    start--;
                    continue;
                }
                // A map vote and move written between a purchase's effects and the purchase itself, all before the
                // room's exit: the vote was taken while the purchase was still finishing (a dual run's replayer moving
                // on, J342LPTVTCR2 #83-#86). Look past them when an effect of the same purchase comes before them.
                int j = k;
                while (j >= 0 && order[j] > last && IsMapMove(records[order[j]]) && Same(records[order[j]])) j--;
                if (j < k && j >= 0 && order[j] > last && IsPurchaseEffect(records[order[j]]) && Same(records[order[j]]))
                {
                    start = j + 1;
                    continue;
                }
                break;
            }
            previous[buyer] = original;
            if (start == p) continue;
            order.RemoveAt(p);
            order.Insert(start, original);
        }
        return order;
    }

    private static bool IsMapMove(TapeRecord r) =>
        r is ActionRecord { TypeName: "NetVoteForMapCoordAction" or "NetMoveToMapCoordAction" };

    private static bool IsPurchaseEffect(TapeRecord r) => r switch
    {
        RewardClaimRecord or ChoiceRecord or ChecksumRecord or RestOptionRecord => true,
        // A potion discarded to make room for the potions a purchase offers, between their claims (EJQXA03K2YT8 #1183).
        ActionRecord { TypeName: "NetDiscardPotionGameAction" } => true,
        // On a joiner's tape the host's reward picks and the purchase itself are the host's messages (UKZK8EKNGQ67).
        NetMessageRecord { TypeName: "RewardSelectedMessage" or "RewardSetSkippedMessage" or "MerchantEntryPurchasedMessage" } => true,
        AuxRecord { AuxType: AuxRecord.CardSelect or AuxRecord.RewardObtained or AuxRecord.RewardSkipped or AuxRecord.HookAction } => true,
        // The new Recorder's records written with a reward set or a settled choice.
        { KindValue: (int)RecordKind.RewardSetBegun or (int)RecordKind.ChoiceReserved } => true,
        _ => false,
    };

    /// <summary>
    /// A card claim that comes right before the Choice of the same player (Cairn Recorder 1.9.0 on: the local player's
    /// card reward completed by that pick, format spec 5.7) is an input: the replay opens that reward and the Choice
    /// picks. Earlier tapes, and teammates' claims, write the claim after its pick, where it stays expected.
    /// </summary>
    internal static Dictionary<int, int> MarkCardClaimsBeforeTheirPicks(IReadOnlyList<TapeRecord> records, StepRole[] roles, ulong? local)
    {
        var pickClaims = new Dictionary<int, int>();
        for (int i = 0; i + 1 < records.Count; i++)
        {
            if (records[i] is not RewardClaimRecord { Type: RewardType.Card, Skipped: false, SetId: not null } claim
                || records[i + 1] is not ChoiceRecord pick || roles[i] != StepRole.Expected || roles[i + 1] != StepRole.Choice) continue;
            if (claim.Owner is { } owner && owner != pick.Owner) continue;
            if (local is { } me && pick.Owner != me) continue;
            roles[i] = StepRole.Input;
            pickClaims[pick.Index] = claim.Index;
        }
        return pickClaims;
    }

    /// <summary>
    /// After a Session record of a reload (a continue, rollback or gap, format spec 5.6), the boundaries the game emits
    /// while loading back into the room (run start, combat start, room enter, act enter) are echoes of the room entry
    /// the save was made at, not new boundaries (the replay takes them as the ones it raised itself, without comparing).
    /// The point-0 checkpoint the recorder writes there, checksums and the counter records (kinds 21, 22) in between are
    /// passed over. A Session in place (key 42 = 3) reloads nothing, so nothing after it is an echo.
    /// </summary>
    internal static void MarkResumeEchoes(IReadOnlyList<TapeRecord> records, StepRole[] roles)
    {
        for (int s = 0; s < records.Count; s++)
        {
            if (records[s] is not SessionRecord session || session.InPlace) continue;
            for (int i = s + 1; i < records.Count; i++)
            {
                if (records[i] is ChecksumRecord || records[i].KindValue is (int)RecordKind.Checkpoint
                    or (int)RecordKind.ChoiceReserved or (int)RecordKind.RewardSetBegun) continue;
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
    public static void MarkLordsParasolPurchases(IReadOnlyList<TapeRecord> records, StepRole[] roles, ulong? local = null)
    {
        for (int r = 0; r < records.Count; r++)
        {
            if (records[r] is not BoundaryRecord { Type: BoundaryType.RoomEnter } room || room.Room != "MerchantRoom") continue;
            for (int i = r + 1; i < records.Count; i++)
            {
                if (roles[i] is StepRole.Discarded or StepRole.ResumeEcho) continue;
                // On a co-op tape a teammate's purchases arrive as their messages; only the recording player's count.
                if (local != null && OwnerOf(records[i]) is { } owner && owner != local) continue;
                if (records[i] is ShopBuyRecord { Price: 0 }) { roles[i] = StepRole.Expected; continue; }
                if (records[i] is ShopBuyRecord || records[i] is BoundaryRecord) break;
                if (roles[i] == StepRole.Input) break;
            }
        }
    }

    /// <summary>
    /// Roles on a co-op tape, replayed with every player's inputs as <paramref name="local"/>, the watched player.
    /// A teammate's inputs reached the recording machine as network messages, and the replayer hands them to the game
    /// the same way: their actions, choices, resumes and hook actions, and their kind-13 messages (reward picks,
    /// purchases, event and rest options, votes). What those messages then did (the teammate's reward claims, purchases,
    /// rest options and aux records) is information. The host issues the map move itself. The watched player's own
    /// records keep their single-player roles. When the watched player is not <paramref name="recording"/>
    /// (<c>docs/SEAT-CHOICE.md</c>), the recording player's own out-of-combat decisions (event and rest options, a Crystal
    /// Sphere's cells, Blitz purchases, reward claims, purchases) are inputs too, sent as that player's messages
    /// (<c>CoopView</c>), and the watched player's own messages are inputs performed on the screens, except those their
    /// claim, purchase and rest-option records drive (a seat's tape has them for every player). Ported from
    /// cairn-old-spgn <c>ReplayScript.ClassifyCoop</c> (its 0.8.0, "Viewing another player").
    /// </summary>
    public static StepRole ClassifyCoop(TapeRecord record, StepRole single, ulong local, ulong recording)
    {
        ulong? owner = OwnerOf(record);
        bool mine = owner is null || owner == local;
        bool recorderAsTeammate = local != recording && owner == recording;
        return record switch
        {
            NetMessageRecord { TypeName: var name } when HostDecidedMessages.Contains(name) => StepRole.Expected,
            // A mod's message (kind 13 key 7) from the watched player: that player's mod sends it itself in the replay.
            NetMessageRecord { Mod: not null } when mine => StepRole.Info,
            NetMessageRecord { TypeName: var name } when mine => DrivenByClaimRecords.Contains(name) ? StepRole.Info : StepRole.Input,
            NetMessageRecord => StepRole.Input,
            ActionRecord { TypeName: "NetMoveToMapCoordAction" } => StepRole.Expected,
            ActionRecord { TypeName: "NetReadyToBeginEnemyTurnAction" } when mine => StepRole.Expected,
            ActionRecord => StepRole.Input,
            AuxRecord { AuxType: AuxRecord.ActionResumed or AuxRecord.HookAction } => mine ? StepRole.Info : StepRole.Input,
            ChoiceRecord => StepRole.Choice,
            _ when mine => single,
            // A direct end of the turn (Recorder 1.14.0) sent nothing a host could be handed: CoopView stops there and
            // says so, rather than guessing.
            AuxRecord { AuxType: AuxRecord.EventOption or AuxRecord.RestOption or AuxRecord.CrystalSphereClick or AuxRecord.EndTurn } when recorderAsTeammate => StepRole.Input,
            AuxRecord a when recorderAsTeammate && IsBlitzPurchase(a) => StepRole.Input,
            RewardClaimRecord or ShopBuyRecord when recorderAsTeammate => StepRole.Input,
            _ => StepRole.Info,
        };
    }

    /// <summary>
    /// The watched player's own messages whose effect the tape also records as reward-claim and purchase records (for
    /// every player): those records drive the screens and the messages are information.
    /// </summary>
    public static readonly IReadOnlySet<string> DrivenByClaimRecords = new HashSet<string>
    {
        "RewardSelectedMessage",
        "RewardSetSkippedMessage",
        "MerchantEntryPurchasedMessage",
    };

    /// <summary>
    /// Messages only a joining player receives: the host's decision from everyone's inputs. On a joiner's tape they
    /// come from the host; the replaying game is the host and makes the decision itself (the game throws if a host
    /// receives one). Seen on GF3JAA623YPV's joiner tape: the outcome of a shared event vote.
    /// </summary>
    public static readonly IReadOnlySet<string> HostDecidedMessages = new HashSet<string>
    {
        "SharedEventOptionChosenMessage",
    };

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
        // A teammate's message: information on its own; a co-op script makes it an input (ClassifyCoop).
        NetMessageRecord => StepRole.Info,
        // A console command that changes the run (E14) is an input the replayer issues, unless a co-op
        // ConsoleCmdGameAction ran it: then that action record is the input. Other commands touch only the recording
        // machine (progress, settings, UI) and must not be replayed.
        ConsoleCommandRecord { ChangesRun: true, GameActionId: null } => StepRole.Input,
        // A pick on a mod's own screen: an input this Playback cannot perform yet (design 11.3 step 5). The replay
        // stops there and says so, rather than going on without it.
        { KindValue: (int)RecordKind.ModChoice } => StepRole.Input,
        _ => StepRole.Info,
    };
}
