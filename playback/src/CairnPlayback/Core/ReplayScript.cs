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
    /// <c>NetPickRelicAction</c>, a purchase and a rest option are their Opened record, a card select repeats a choice, and
    /// reward aux records repeat RewardClaim records.
    /// </summary>
    public static readonly IReadOnlySet<string> InfoAuxTypes = new HashSet<string>
    {
        AuxRecord.TreasureRelic,
        AuxRecord.ShopPurchase,
        AuxRecord.RestOption,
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

    private Dictionary<int, HashSet<long>>? _cancelledIds;

    /// <summary>
    /// The action ID the replay's game has to give out next, when its counter is at <paramref name="next"/>: past the IDs
    /// the recording's game gave to a player's actions it then cancelled (`action_cancelled`: a card queued behind one that
    /// asks for a choice, or behind the fight's last). The replay never queues those, so their IDs are spent here. The
    /// actions the game queues by itself are left out: the replay's game queues and cancels them too. IDs are unique up to
    /// a Session, which can restart them, so only the stretch the replay stands in (<paramref name="cursor"/>) is read; in
    /// it the record can come before or after the resume that took the next ID (a co-op client can have the resume first).
    /// </summary>
    public uint SkipCancelledIds(uint next, int cursor)
    {
        if (_cancelledIds == null)
        {
            var all = new Dictionary<int, HashSet<long>>();
            int start = 0;
            for (int i = 0; i < Steps.Count; i++)
            {
                if (Steps[i].Record is SessionRecord) start = i;
                if (Steps[i].Role is StepRole.Discarded or StepRole.ResumeEcho
                    || Steps[i].Record is not AuxRecord { AuxType: AuxRecord.ActionCancelled, GameActionId: { } id } x
                    || x.DataText is not { } type || type == "GenericHookGameAction" || DerivedActionTypes.Contains("Net" + type)) continue;
                if (!all.TryGetValue(start, out var ids)) all[start] = ids = new HashSet<long>();
                ids.Add(id);
            }
            _cancelledIds = all;
        }
        if (_cancelledIds.Count == 0) return next;
        int from = Math.Min(cursor, Steps.Count - 1);
        while (from > 0 && Steps[from].Record is not SessionRecord) from--;
        if (_cancelledIds.TryGetValue(Math.Max(from, 0), out var spent))
            while (spent.Contains(next)) next++;
        return next;
    }

    /// <summary>How far ahead <see cref="LaterAction"/> looks, in steps.</summary>
    private const int LaterActionReach = 60;

    /// <summary>The player's action still to come in this fight (from <paramref name="cursor"/> on) that the tape gives action
    /// ID <paramref name="id"/>, or null.</summary>
    public ActionRecord? LaterAction(uint id, int cursor)
    {
        for (int i = Math.Max(cursor, 0); i < Steps.Count && i < cursor + LaterActionReach; i++)
        {
            var s = Steps[i];
            if (s.Role is StepRole.Discarded or StepRole.ResumeEcho) continue;
            if (s.Record is SessionRecord or BoundaryRecord { Type: BoundaryType.CombatEnd or BoundaryType.RoomExit }) return null;
            if (s.Role == StepRole.Input && s.Record is ActionRecord { GameActionId: { } has } action && has == id) return action;
        }
        return null;
    }

    /// <summary>
    /// The action ID the resume of <paramref name="owner"/>'s action takes, when the game would give it
    /// <paramref name="next"/>: past the IDs of cards that player had clicked already while the action ran
    /// (0.50.2). Not every choice cancels those (Headbutt's does not), they ran after the resume, so the tape has them later,
    /// with lower IDs; and the replay queues them only then. Another player's card too, when the tape has the resumed action
    /// going on (<paramref name="goesOn"/>, <see cref="GoesOnAt"/>) before that card: it stood behind a choice of its own
    /// player's. One that ran first is not passed: the resume waits for it (<c>ResumeOrder</c>).
    /// </summary>
    public uint ResumeId(uint next, int cursor, ulong owner, int goesOn)
    {
        next = SkipCancelledIds(next, cursor);
        while (LaterAction(next, cursor) is { } later && (later.Owner == owner || Position(later.Index) > goesOn)) next = SkipCancelledIds(next + 1, cursor);
        return next;
    }

    /// <summary>
    /// The step by which the resumed action <paramref name="id"/> of <paramref name="owner"/> has gone on, on the tape: its checksum as it
    /// finished (<paramref name="finished"/>: that checksum's context, null when not known), or what its player's queue ran
    /// after it, or its next resume. <see cref="int.MaxValue"/> when the fight's records do not say.
    /// </summary>
    public int GoesOnAt(int cursor, ulong owner, uint id, string? finished)
    {
        int from = cursor;
        for (int i = Math.Max(0, cursor - LaterActionReach); i < Steps.Count && i < cursor + LaterActionReach; i++)
        {
            if (Steps[i].Record is SessionRecord && i < cursor) from = cursor;
            if (Steps[i] is { Role: not (StepRole.Discarded or StepRole.ResumeEcho), Record: AuxRecord { AuxType: AuxRecord.ActionResumed, GameActionId: { } of } r }
                && r.Owner == owner && of == id) from = i + 1;
        }
        for (int i = Math.Max(from, 0); i < Steps.Count && i < from + LaterActionReach; i++)
        {
            var s = Steps[i];
            if (s.Role is StepRole.Discarded or StepRole.ResumeEcho) continue;
            if (s.Record is SessionRecord or BoundaryRecord { Type: BoundaryType.CombatEnd or BoundaryType.RoomExit }) break;
            if (s.Record is ActionRecord a && a.Owner == owner) return i;
            if (s.Record is AuxRecord { AuxType: AuxRecord.ActionResumed or AuxRecord.HookAction } x && x.Owner == owner) return i;
            if (finished != null && s.Record is ChecksumRecord { Context: { } context } && WithoutObjectNumbers(context) == WithoutObjectNumbers(finished)) return i;
        }
        return int.MaxValue;
    }

    /// <summary>
    /// The step at which the resumed action's finish is on the tape (its checksum, <paramref name="finished"/>), or null when the tape
    /// does not say, or the action asked again first. Of two actions that go on after a choice the one that resumed first finishes
    /// first, as the game runs the lower ID first; the records of their resumes can stand the other way round: on a joiner's tape the
    /// host's resume of a card that still waits to run there is written behind that card (Cairn Recorder 1.21.2).
    /// </summary>
    public int? FinishedAt(int cursor, ulong owner, uint id, string? finished) =>
        GoesOnAt(cursor, owner, id, finished) is var at && at != int.MaxValue && Steps[at].Record is ChecksumRecord ? at : null;

    /// <summary>
    /// The first action still to come that ran before the resumed action went on (<paramref name="goesOn"/>) with an ID below
    /// <paramref name="next"/>: another resume passed over it (<see cref="ResumeId"/>), so the counter no longer tells. The resume
    /// waits for it; <paramref name="queued"/> says which the game has already. Null when there is none, or
    /// when the tape does not say when the action went on.
    /// </summary>
    public ActionRecord? PassedButFirst(int cursor, int goesOn, uint next, Func<uint, bool> queued)
    {
        if (goesOn == int.MaxValue) return null;
        for (int i = Math.Max(cursor, 0); i < Steps.Count && i < goesOn; i++)
            if (Steps[i] is { Role: StepRole.Input, Record: ActionRecord { GameActionId: { } id } action } && id < next && !queued((uint)id)) return action;
        return null;
    }

    /// <summary>A checksum's context without the numbers that name an object of one launch ("(13304536)").</summary>
    private static string WithoutObjectNumbers(string context) => System.Text.RegularExpressions.Regex.Replace(context, @"\(\d+\)", "");

    /// <summary>
    /// The ID an action gets that the replay queues for the step at <paramref name="cursor"/>, when the game gives it
    /// <paramref name="given"/>: the recorded one when a resume passed over it (<see cref="ResumeId"/>: it is below the
    /// game's), or when every ID before it belongs to a player's action still to come or cancelled. Else the game's.
    /// </summary>
    public uint QueuedId(uint given, int cursor, ulong owner, string netType)
    {
        if (cursor < 0 || cursor >= Steps.Count || DerivedActionTypes.Contains(netType)
            || Steps[cursor] is not { Role: StepRole.Input, Record: ActionRecord { GameActionId: { } g } record }
            || record.Owner != owner || record.TypeName != netType || g < 0 || g > uint.MaxValue) return given;
        uint recorded = (uint)g;
        if (recorded < given) return given - recorded <= LaterActionReach ? recorded : given;
        for (uint id = given; id < recorded; id++)
            if (SkipCancelledIds(id, cursor) == id && LaterAction(id, cursor + 1) == null) return given;
        return recorded;
    }

    /// <summary>
    /// The ID a hook action of <paramref name="owner"/> gets as the game queues it, when the game gives it <paramref name="given"/>: the
    /// recorded one when every ID before it belongs to a player's action that ran after the hook's on the tape, or to a
    /// cancelled one. A card can be clicked behind Headbutt before a teammate's hook action is queued: the card has the lower
    /// ID and waits for the choice, the hook action runs at once (COOPACTS01: card 21, hook 22, resume 23). Else the game's.
    /// </summary>
    public uint HookActionId(uint given, int cursor, ulong owner, long hookId)
    {
        if (HookAt(cursor, owner, hookId) is not (>= 0 and var at, var recorded) || recorded <= given || recorded - given > LaterActionReach) return given;
        for (uint id = given; id < recorded; id++)
            if (SkipCancelledIds(id, cursor) == id && !(LaterAction(id, cursor) is { } later && Position(later.Index) > at)) return given;
        return (uint)recorded;
    }

    /// <summary>
    /// The resume that has to come before a hook action of <paramref name="owner"/>'s, when the game's next action ID is
    /// <paramref name="next"/>: the hook's own on the tape is higher, no action still to come has the next one, and the tape has the
    /// resume of an action before the hook that the game has not resumed yet (<paramref name="waiting"/>), which took it. A teammate
    /// whose game was slow at a turn's start asked for their hook only after a card of the other player's had asked and gone on
    /// (COOPACTS01 on solomon, 2026-12-29: Armaments 23, its resume 24, the hook 25; the replay had the last two the other way
    /// round, and the checksum between them differed). Null when there is none.
    /// </summary>
    public int? ResumeBeforeHook(uint next, int cursor, ulong owner, long hookId, Func<uint, bool> waiting)
    {
        if (HookAt(cursor, owner, hookId) is not (>= 0 and var at, var recorded) || recorded <= next || recorded - next > LaterActionReach
            || LaterAction(next, cursor) != null) return null;
        for (int i = at - 1; i >= 0 && i >= at - LaterActionReach; i--)
        {
            var s = Steps[i];
            if (s.Role is StepRole.Discarded or StepRole.ResumeEcho) continue;
            if (s.Record is SessionRecord or BoundaryRecord { Type: BoundaryType.CombatEnd or BoundaryType.RoomExit }) break;
            if (s.Record is AuxRecord { AuxType: AuxRecord.ActionResumed, GameActionId: { } of } && of >= 0 && of < recorded && waiting((uint)of)) return s.Record.Index;
        }
        return null;
    }

    /// <summary>Where the tape has a player's hook action, around the step <paramref name="cursor"/>, and its action ID; -1 when it does not.</summary>
    private (int At, long Id) HookAt(int cursor, ulong owner, long hookId)
    {
        int at = -1;
        for (int i = Math.Max(0, cursor - LaterActionReach); i < Steps.Count && i < cursor + LaterActionReach; i++)
        {
            var s = Steps[i];
            if (s.Role is StepRole.Discarded or StepRole.ResumeEcho) continue;
            if (s.Record is SessionRecord or BoundaryRecord { Type: BoundaryType.CombatEnd or BoundaryType.RoomExit })
            {
                if (i >= cursor) break;
                at = -1; // another fight's, or before the IDs began again
            }
            if (s.Record is AuxRecord { AuxType: AuxRecord.HookAction } x && x.Owner == owner && x.HookId == hookId) at = i;
        }
        return at >= 0 && Steps[at].Record is AuxRecord { GameActionId: { } id } ? (at, id) : (-1, 0);
    }

    /// <summary>
    /// The page of the shared event that the vote at step <paramref name="at"/> is for: the message's own
    /// (<paramref name="messagePage"/>, null when it is no vote), or for the recording player's event option the outcomes their
    /// game had by then in this room. Null when the step is no vote.
    /// </summary>
    public uint? VotePage(int at, Func<NetMessageRecord, uint?> messagePage)
    {
        if (Steps[at].Record is NetMessageRecord message) return messagePage(message);
        if (Steps[at].Record is not AuxRecord { AuxType: AuxRecord.EventOption }) return null;
        uint page = 0;
        for (int i = at - 1; i >= 0 && !BeginsRoom(Steps[i]); i--)
            if (Steps[i] is { Role: not (StepRole.Discarded or StepRole.ResumeEcho), Record: NetMessageRecord { TypeName: "SharedEventOptionChosenMessage" } }) page++;
        return page;
    }

    /// <summary>
    /// The vote at step <paramref name="at"/> came too late to count, when the shared event is on <paramref name="livePage"/>: its page is
    /// over, and the player had voted on it before (they clicked again as the vote was decided, 0.50.4). A
    /// player's only vote on a page is never too late: the page can't be over without it.
    /// </summary>
    public bool IsLateVote(int at, uint livePage, Func<NetMessageRecord, uint?> messagePage)
    {
        if (VotePage(at, messagePage) is not { } page || page >= livePage || OwnerOf(Steps[at].Record) is not { } voter) return false;
        for (int i = at - 1; i >= 0 && !BeginsRoom(Steps[i]); i--)
            if (Steps[i].Role is not (StepRole.Discarded or StepRole.ResumeEcho) && OwnerOf(Steps[i].Record) == voter && VotePage(i, messagePage) == page) return true;
        return false;
    }

    private static bool BeginsRoom(ReplayStep s) => s.Record is SessionRecord or BoundaryRecord { Type: BoundaryType.RoomEnter };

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
        OpenedRecord op => op.Owner,
        NetMessageRecord m => m.Sender,
        _ => null,
    };

    /// <summary>The tape's live records, in order.</summary>
    public IReadOnlyList<TapeRecord> Records { get; }

    public IReadOnlyList<ReplayStep> Steps { get; }

    private Dictionary<int, int>? _positions;

    /// <summary>
    /// Where <paramref name="record"/>'s first step stands in <see cref="Steps"/>, or -1. The script's order can
    /// differ from the records' (<see cref="MoveOpenedBeforeEarlyChoices"/>), so what comes before a decision is asked by
    /// position, never by record number.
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
        MarkResumeEchoes(records, roles, coop ? recording : null);
        MarkPurchasesOfTheGame(records, roles);
        MarkMessagesBeforeTheirOpened(records, roles, local);
        var order = MoveOpenedBeforeEarlyChoices(records, local != recording ? local : null);
        MoveEarlyChoicesBehindTheirActions(records, order, local != recording ? local : null, recording);
        MoveHeldBehindTheEntry(records, order, local != recording ? local : null);
        var openers = FindOpeners(records, order, roles, local);
        var steps = new List<ReplayStep>(records.Count);
        int decision = 0;
        foreach (int i in order)
        {
            // A card reward opened and its first pick are one decision: the pick keeps the opening's number.
            bool withOpener = openers.TryGetValue(records[i].Index, out var opener) && opener.RewardType == RewardType.Card;
            int number = roles[i] is StepRole.Input or StepRole.Choice && !withOpener ? ++decision : decision;
            steps.Add(new ReplayStep(number, records[i], roles[i]));
        }
        return new ReplayScript(records, steps, coop ? playerIds : null, coop ? recording : null, local) { Openers = openers.ToDictionary(kv => kv.Key, kv => kv.Value.Index) };
    }

    /// <summary>
    /// The watched player's choices that an Opened record asked for, first choice only: the Choice's record number to the
    /// opening's. The replay waits at the opening (the options the player had), then at the choice with its screen open.
    /// </summary>
    public IReadOnlyDictionary<int, int> Openers { get; private init; } = new Dictionary<int, int>();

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
    /// steps from it on, or <paramref name="recordCount"/> at the tape's end. Steps before the start of a seek are left out.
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
        return end;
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

    public ReplayScript StartingAfter(int record, bool startsMidRun = false)
    {
        bool fightEnd = IsFightEndCheckpoint(record);
        var ahead = fightEnd ? RewardInputsAheadOf(record) : new HashSet<int>();
        var steps = Steps.Select(s => s.Record.Index <= record && s.Role != StepRole.Discarded && !ahead.Contains(s.Record.Index) ? s with { Role = StepRole.Discarded } : s).ToList();
        bool actEntry = false;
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
            // A fight won inside its first turn start, by a console command typed then: the game saves the win before that turn
            // start takes its checksum, which a load of the save never takes (0.50.12; the next fight's was compared with it).
            if (fightEnd && s.Record is ChecksumRecord { Context: "After player turn start" })
                steps[i] = s with { Role = StepRole.Discarded };
            // An event's fight with no rewards (Battleworn Dummy): the fight-end save's load rebuilds the event under the
            // finished fight and goes on into it (CombatRoom.StartPreFinishedCombat: ProceedWithoutRewards, the event's
            // Resume) inside the load, so the combat room's exit back into the event (the room left on, key 7) is the
            // load's and comes before the replay starts (ER0ZY92QYFGU #2774 after a load of #2772).
            if (fightEnd && s.Record is BoundaryRecord { Type: BoundaryType.RoomExit, Room: "EventRoom" })
                steps[i] = s with { Role = StepRole.Discarded };
        }
        actEntry |= !startsMidRun && StartsInNeowsRoom(record);
        return new ReplayScript(Records, steps, PlayerIds, RecordingPlayerId, LocalPlayerId)
        {
            Openers = Openers,
            DecisionCount = DecisionCount,
            StartRecord = record,
            DecisionsBefore = Steps.Where(s => s.IsDecision && s.Record.Index <= record && !ahead.Contains(s.Record.Index)).Select(s => s.Number).Distinct().Count(),
            LoadSkipsActEntry = actEntry,
            StartsAtFightEnd = fightEnd,
        };
    }

    /// <summary>
    /// What other players did with a fight's rewards before the fight-end checkpoint at <paramref name="record"/> was saved
    /// (0.50.12): their game was ahead, and this one held their message until it offered the rewards, after that save. The
    /// save has neither the reward nor the message, so a load of it gets them again (ZA1D8XB8TS64: gold claimed at #1368,
    /// checkpoint #1372; a Back that loaded it left the teammate 11 gold short). From the fight's start on: a player's
    /// reward messages, and their picks after the first of them. Not once their rewards began before the save.
    /// </summary>
    private HashSet<int> RewardInputsAheadOf(int record)
    {
        var ahead = new HashSet<int>();
        if (!IsCoop) return ahead;
        var claiming = new HashSet<ulong>();
        foreach (var s in Steps.Where(s => s.Record.Index < record && s.Role != StepRole.Discarded).OrderBy(s => s.Record.Index))
        {
            if (s.Record is BoundaryRecord { Type: BoundaryType.CombatStart } || s.Record.KindValue == (int)RecordKind.RewardSetBegun)
            {
                ahead.Clear();
                claiming.Clear();
                continue;
            }
            if (!IsTeammates(s.Record) || OwnerOf(s.Record) is not { } owner) continue;
            if (s is { Role: StepRole.Input, Record: NetMessageRecord { TypeName: "RewardSelectedMessage" or "RewardSetSkippedMessage" } }) claiming.Add(owner);
            else if (s.Role != StepRole.Choice || !claiming.Contains(owner)) continue;
            ahead.Add(s.Record.Index);
        }
        return ahead;
    }

    /// <summary>The next room entry from step <paramref name="cursor"/> on that this replay comes to. While a checkpoint loads the cursor
    /// is at the tape's first step, and what lies before the checkpoint is not the replay's (0.50.16: the run's first room was taken).</summary>
    public BoundaryRecord? NextRoomEntry(int cursor) =>
        Steps.Skip(cursor).FirstOrDefault(s => s.Role != StepRole.Discarded && s.Record is BoundaryRecord { Type: BoundaryType.RoomEnter })?.Record as BoundaryRecord;

    /// <summary>
    /// Where shops are not synchronized, a purchase is two messages of its buyer's: what it cost (<c>GoldLostMessage</c>), then
    /// what it gave. The first of them for the second at <paramref name="got"/>, read from the tape (0.50.16): a Back can land
    /// between the two, where nothing the replay remembered would still hold. Null when nothing was paid for it.
    /// </summary>
    public NetMessageRecord? PaymentFor(NetMessageRecord got)
    {
        int at = Steps.ToList().FindIndex(s => ReferenceEquals(s.Record, got));
        for (int i = at - 1; i >= 0; i--)
        {
            if (Steps[i].Role == StepRole.Discarded) continue;
            if (Steps[i].Record is BoundaryRecord { Type: BoundaryType.RoomEnter }) return null;
            if (Steps[i].Record is not NetMessageRecord message || message.Sender != got.Sender) continue;
            if (message.TypeName == "GoldLostMessage") return message;
            if (message.TypeName is "RewardObtainedMessage" or "MerchantCardRemovalMessage") return null;
        }
        return null;
    }

    /// <summary>
    /// The checkpoint is the entry of the run's first room with no map before it (Neow's, which the game enters inside
    /// <c>EnterAct</c>): nothing was decided before it. The tape of a game before v0.113 has no act entry there to tell by,
    /// as that game raises <c>ActEntered</c> only for acts that begin on the map (0.50.0: no Cursed Run curse in a replay).
    /// A run the game loaded there (a tape that starts mid-run, a reload) never ran the hooks, so neither does its replay.
    /// </summary>
    private bool StartsInNeowsRoom(int record)
    {
        if (Steps.Any(s => s.Record.Index <= record && s.IsDecision)) return false;
        var next = Steps.FirstOrDefault(s => s.Record.Index > record && (s.IsDecision || s.Record is SessionRecord or BoundaryRecord { Type: BoundaryType.RoomEnter }));
        return next?.Record is BoundaryRecord { ActIndex: 0, TotalFloor: 1 };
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

    /// <summary>
    /// A ShopBuy of a purchase a player opened is what came of it (information); one with no Opened before it is the game's:
    /// Lord's Parasol buys every stocked entry by itself when a merchant room is entered (9LJM56441HVB floors 37 and 46). The
    /// replay waits for that entry to sell out instead of buying it.
    /// </summary>
    private static void MarkPurchasesOfTheGame(IReadOnlyList<TapeRecord> records, StepRole[] roles)
    {
        var opened = new HashSet<ulong>();
        for (int i = 0; i < records.Count; i++)
        {
            if (records[i] is BoundaryRecord) opened.Clear();
            else if (records[i] is OpenedRecord { What: OpenedWhat.Shop } o) opened.Add(o.Owner);
            else if (records[i] is ShopBuyRecord buy && !opened.Remove(buy.Owner ?? 0) && roles[i] == StepRole.Info) roles[i] = StepRole.Expected;
        }
    }

    /// <summary>
    /// How many items each player had when the room entry at <paramref name="entry"/> was recorded: the purchases between the
    /// room before and it, which only the game itself can have made. One with no buyer named is <paramref name="local"/>'s.
    /// </summary>
    public IReadOnlyDictionary<ulong, int> BoughtBeforeEntry(ReplayStep entry, ulong local)
    {
        var bought = new Dictionary<ulong, int>();
        for (int i = Position(entry.Record.Index) - 1; i >= 0 && Steps[i].Record is not (BoundaryRecord or SessionRecord); i--)
            if (Steps[i].Record is ShopBuyRecord buy) bought[buy.Owner ?? local] = bought.GetValueOrDefault(buy.Owner ?? local) + 1;
        return bought;
    }

    /// <summary>
    /// The next thing <paramref name="owner"/> does after <paramref name="step"/> in this room is a pick, with nothing of theirs
    /// opened or taken before it: it belongs to what they took at that step (Scroll Boxes from Neow's Bones, KL6JNYCGHY8H #13,
    /// whose bundle #15 comes after the other player's map vote).
    /// </summary>
    public bool PickFollows(ReplayStep step, ulong owner)
    {
        int at = Position(step.Record.Index);
        for (int i = at + 1; at >= 0 && i < Steps.Count; i++)
        {
            if (Steps[i].Record is BoundaryRecord or SessionRecord) return false;
            if (OwnerOf(Steps[i].Record) != owner) continue;
            if (Steps[i].Record is ChoiceRecord) return true;
            if (Steps[i].Record is OpenedRecord or RewardClaimRecord or AuxRecord or ActionRecord or NetMessageRecord) return false;
        }
        return false;
    }

    /// <summary>The watched player's message that chose a rest option, right before its Opened record: that record drives it.</summary>
    private static void MarkMessagesBeforeTheirOpened(IReadOnlyList<TapeRecord> records, StepRole[] roles, ulong? local)
    {
        for (int i = 0; i + 1 < records.Count; i++)
            if (records[i] is NetMessageRecord { TypeName: "OptionIndexChosenMessage" } m && m.Sender == local
                && records[i + 1] is OpenedRecord { What: OpenedWhat.Rest } o && o.Owner == local) roles[i] = StepRole.Info;
    }

    /// <summary>
    /// A teammate's choice can reach the recording machine before the opening it answers is made there (UKZK8EKNGQ67 floor 8:
    /// the reward was not up yet). Watched as that teammate, the opening goes first: in front of the player's earliest choice
    /// in the room whose ID is not below the opening's next one (<see cref="OpenedRecord.NextChoice"/>).
    /// </summary>
    private static List<int> MoveOpenedBeforeEarlyChoices(IReadOnlyList<TapeRecord> records, ulong? teammate)
    {
        var order = Enumerable.Range(0, records.Count).ToList();
        if (teammate == null) return order;
        for (int p = 0; p < order.Count; p++)
        {
            if (records[order[p]] is not OpenedRecord { NextChoice: { } next } o || o.Owner != teammate) continue;
            int to = p;
            for (int k = p - 1; k >= 0 && records[order[k]] is not (BoundaryRecord or SessionRecord); k--)
                if (records[order[k]] is ChoiceRecord c && c.Owner == teammate && c.ChoiceId >= next) to = k;
            if (to == p) continue;
            int moved = order[p];
            order.RemoveAt(p);
            order.Insert(to, moved);
        }
        return order;
    }

    /// <summary>
    /// In a fight too a teammate's choice can be on the tape before the card that asks for it: the recording machine was
    /// behind, and got the choice before it ran the card (0.49.3: FOURTAPE01, the choice #440 of the card #442). As a
    /// teammate's it can be sent early, the game keeps it; watched as that teammate the game has to ask first, so the choice
    /// goes right behind its action. The action is the one the player's next resume names (or, for its second choice,
    /// the resume before that one). A resume whose choice stands between the two, or was settled by the game itself
    /// (ChoiceReserved), has no early one; a choice without a resume stays where it is. That is what an enemy's move asks of every
    /// player: the recording game comes to the end of the enemies' turn only with all the answers, so as many of the player's open
    /// choices as the recording player (<paramref name="recording"/>) made in that turn are such ones (0.61.1: COOPACTS01's Knowledge
    /// Demon waited for ever, its choice moved behind an Armaments of the next turn).
    /// </summary>
    private static void MoveEarlyChoicesBehindTheirActions(IReadOnlyList<TapeRecord> records, List<int> order, ulong? teammate, ulong? recording)
    {
        if (teammate == null) return;
        int askedByEnemies = 0;
        var open = new List<int>();               // the player's choices of this fight that no resume took yet
        var began = new Dictionary<long, int>();  // the player's actions of this fight by ID: their records
        var settled = new HashSet<long>();
        int? resumed = null;
        bool fight = false;
        for (int p = 0; p < order.Count; p++)
        {
            int at = order[p];
            var record = records[at];
            if (record is SessionRecord or BoundaryRecord { Type: not BoundaryType.TurnStart })
            {
                open.Clear(); began.Clear(); settled.Clear();
                resumed = null;
                fight = record is BoundaryRecord { Type: BoundaryType.CombatStart } || fight && record is BoundaryRecord { Type: BoundaryType.RoomEnter };
            }
            if (!fight) continue;
            if (record.KindValue == (int)RecordKind.ChoiceReserved)
            {
                if ((ulong)(record.Raw.Long(1) ?? 0) == teammate && record.Raw.Long(3) is { } by) settled.Add(by);
                continue;
            }
            if (record is ChecksumRecord { Context: "After enemy turn start" }) askedByEnemies = 0;
            else if (record is ChecksumRecord { Context: "After enemy turn end" }) open.RemoveRange(0, Math.Min(askedByEnemies, open.Count));
            else if (record is ChoiceRecord && OwnerOf(record) == recording) askedByEnemies++;
            if (OwnerOf(record) != teammate) continue;
            switch (record)
            {
                case ChoiceRecord: open.Add(at); break;
                case ActionRecord { GameActionId: { } id }: began[id] = at; break;
                case AuxRecord { AuxType: AuxRecord.HookAction, GameActionId: { } id }: began[id] = at; break;
                case AuxRecord { AuxType: AuxRecord.ActionResumed, GameActionId: { } id }:
                    int? asker = began.TryGetValue(id, out int a) ? a : resumed;
                    resumed = at;
                    if (settled.Remove(id) || asker is not { } from) break;
                    int behind = order.IndexOf(from);
                    int inPlace = open.FindIndex(c => order.IndexOf(c) > behind);
                    if (inPlace >= 0) { open.RemoveAt(inPlace); break; }
                    if (open.Count == 0) break;
                    int early = open[0];
                    open.RemoveAt(0);
                    order.Remove(early);              // it stood before its action, so that moves up by one
                    order.Insert(behind, early);
                    break;
            }
        }
    }

    /// <summary>A message whose sender can be asked for a pick by what they did.</summary>
    private static readonly IReadOnlySet<string> AskingMessages = new HashSet<string> { "OptionIndexChosenMessage", "MerchantCardRemovalMessage" };

    /// <summary>
    /// A teammate who was in the room first bought or chose there before the recording machine was in it: that game held their
    /// messages and took them as it arrived, before its own room entry (FOURTAPE01 on v0.111.1, the recorder 1.4 s behind). Watched
    /// as that teammate, they can do it only once they are there, so it goes right behind the room's entry. A pick of theirs is not
    /// held and so stands before the message of the option that asked for it: it goes behind that.
    /// </summary>
    private static void MoveHeldBehindTheEntry(IReadOnlyList<TapeRecord> records, List<int> order, ulong? teammate)
    {
        if (teammate == null) return;
        List<int> done = new(), picks = new();
        bool held = false;
        for (int p = 0; p < order.Count; p++)
        {
            var record = records[order[p]];
            if (record is SessionRecord or BoundaryRecord)
            {
                if (held && record is BoundaryRecord { Type: BoundaryType.RoomEnter })
                {
                    var behind = new List<int>();
                    var left = new Queue<int>(picks);
                    foreach (int i in done)
                    {
                        behind.Add(i);
                        if (left.Count > 0 && (records[i] is OpenedRecord || records[i] is NetMessageRecord m && AskingMessages.Contains(m.TypeName))) behind.Add(left.Dequeue());
                    }
                    behind.AddRange(left);
                    order.RemoveAll(behind.Contains);      // all stood before the entry, which moves up by as many
                    order.InsertRange(p - behind.Count + 1, behind);
                }
                done.Clear();
                picks.Clear();
                held = false;
            }
            else if (OwnerOf(record) != teammate) continue;
            else if (record is ChoiceRecord) picks.Add(order[p]);
            else if (held || record is NetMessageRecord { Deferred: true, Mod: null })
            {
                held = true;
                done.Add(order[p]);
            }
        }
    }

    /// <summary>A player's pick for an option the recording game still held (it stands before that message): nothing asks for it until
    /// the message is sent, so nothing is waited for, or the message would come after the room's entry.</summary>
    public bool IsForHeldOption(ReplayStep pick)
    {
        if (OwnerOf(pick.Record) is not { } owner) return false;
        for (int i = Position(pick.Record.Index) + 1; i > 0 && i < Steps.Count && Steps[i].Record is not (BoundaryRecord or SessionRecord); i++)
            if (Steps[i].Record is NetMessageRecord { Deferred: true, Mod: null } m && m.Sender == owner) return true;
        return false;
    }

    /// <summary>
    /// The players who did something in the room before the recording machine was in it (its game held their messages, as above), so
    /// their state at the room entry <paramref name="entry"/> has that in it already. The replay may not by then: watched as
    /// that player it can't, and a replay that pauses at one of these messages, or steps back to it, is in the room before it is sent.
    /// </summary>
    public IReadOnlySet<ulong> AheadAt(ReplayStep entry)
    {
        var ahead = new HashSet<ulong>();
        foreach (var r in Records)
        {
            if (ReferenceEquals(r, entry.Record)) return ahead;
            if (r is BoundaryRecord or SessionRecord) ahead.Clear();
            else if (r is NetMessageRecord { Deferred: true, Mod: null } m) ahead.Add(m.Sender);
        }
        return new HashSet<ulong>();
    }

    /// <summary>The opening that asked for each of the watched player's choices (<see cref="Openers"/>): the latest one
    /// before it, with no other choice of theirs in between.</summary>
    private static Dictionary<int, OpenedRecord> FindOpeners(IReadOnlyList<TapeRecord> records, List<int> order, StepRole[] roles, ulong? local)
    {
        var openers = new Dictionary<int, OpenedRecord>();
        OpenedRecord? open = null;
        foreach (int i in order)
        {
            if (local != null && OwnerOf(records[i]) is { } owner && owner != local) continue;
            switch (records[i])
            {
                case OpenedRecord { What: not OpenedWhat.Chest } o when roles[i] == StepRole.Input: open = o; break;
                case ChoiceRecord c when open != null: openers[c.Index] = open; open = null; break;
                // What came of an opening that asked for nothing, another input, or the room left.
                case RewardClaimRecord when roles[i] == StepRole.Input: open = null; break;
                case ShopBuyRecord or RestOptionRecord or BoundaryRecord or ActionRecord: open = null; break;
            }
        }
        return openers;
    }

    /// <summary>
    /// After a Session record of a reload (a continue, rollback or gap, format spec 5.6), the boundaries the game emits
    /// while loading back into the room (run start, combat start, room enter, act enter) are echoes of the room entry
    /// the save was made at, not new boundaries (the replay takes them as the ones it raised itself, without comparing).
    /// The point-0 checkpoint the recorder writes there, checksums, the counter records (kinds 21, 22) and the save's
    /// mod state (kind 14, 0.49.3) in between are passed over. A Session in place (key 42 = 3) reloads nothing, so nothing after it is an echo.
    /// <para>
    /// Co-op: the players' machines load side by side, so what another player than <paramref name="recording"/> did (their
    /// messages and what came of them) can be on the tape before this machine's room entry, and is passed over up to that
    /// entry. After it the load is done: a boundary behind a teammate's record is then a new one (an event's fight).
    /// </para>
    /// </summary>
    internal static void MarkResumeEchoes(IReadOnlyList<TapeRecord> records, StepRole[] roles, ulong? recording = null)
    {
        for (int s = 0; s < records.Count; s++)
        {
            if (records[s] is not SessionRecord session || session.InPlace) continue;
            bool entered = false;
            for (int i = s + 1; i < records.Count; i++)
            {
                if (records[i] is ChecksumRecord || records[i].KindValue is (int)RecordKind.Checkpoint
                    or (int)RecordKind.ChoiceReserved or (int)RecordKind.RewardSetBegun or (int)RecordKind.ModState) continue;
                if (!entered && recording != null && OwnerOf(records[i]) is { } owner && owner != recording) continue;
                if (records[i] is not BoundaryRecord { Type: BoundaryType.RunStart or BoundaryType.CombatStart or BoundaryType.RoomEnter or BoundaryType.ActEnter } echo) break;
                roles[i] = StepRole.ResumeEcho;
                entered |= echo.Type == BoundaryType.RoomEnter;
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
    /// (<c>docs/SEAT-CHOICE.md</c>), the recording player's own out-of-combat decisions (event options, a Crystal Sphere's
    /// cells, what they opened, reward claims) are inputs too, sent as that player's messages (<c>CoopView</c>), and the
    /// watched player's own messages are inputs performed on the screens, except those their Opened and claim records
    /// drive (a seat's tape has them for every player). Ported from
    /// cairn-old-spgn <c>ReplayScript.ClassifyCoop</c> (its 0.8.0, "Viewing another player").
    /// </summary>
    public static StepRole ClassifyCoop(TapeRecord record, StepRole single, ulong local, ulong recording)
    {
        ulong? owner = OwnerOf(record);
        bool mine = owner is null || owner == local;
        bool recorderAsTeammate = local != recording && owner == recording;
        return record switch
        {
            // Left out by the Recorder (format spec 5.14): nothing to hand over.
            NetMessageRecord { LeftOut: not null } => StepRole.Info,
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
            AuxRecord { AuxType: AuxRecord.EventOption or AuxRecord.CrystalSphereClick or AuxRecord.EndTurn } when recorderAsTeammate => StepRole.Input,
            OpenedRecord when recorderAsTeammate => StepRole.Input,
            // Their skipped claims are the message that leaves the rewards.
            RewardClaimRecord claim when recorderAsTeammate => claim.Skipped ? StepRole.Input : single,
            _ => StepRole.Info,
        };
    }

    /// <summary>
    /// The watched player's own messages whose effect the tape also records as Opened and reward-claim records (for every
    /// player): those records drive the screens and the messages are information.
    /// </summary>
    public static readonly IReadOnlySet<string> DrivenByClaimRecords = new HashSet<string>
    {
        "RewardSelectedMessage",
        "RewardSetSkippedMessage",
        "MerchantEntryPurchasedMessage",
        "TreasureChestOpenedMessage",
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
        AuxRecord x when InfoAuxTypes.Contains(x.AuxType) => StepRole.Info,
        AuxRecord => StepRole.Input,
        // What a player opens is the input; what came of it (a purchase, a rest option, a claim) is written when it is done.
        OpenedRecord => StepRole.Input,
        RestOptionRecord or ShopBuyRecord => StepRole.Info,
        RewardClaimRecord { Skipped: true } or RewardClaimRecord { Type: RewardType.Card or RewardType.RemoveCard or RewardType.CardUpgrade } => StepRole.Expected,
        RewardClaimRecord => StepRole.Input,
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
