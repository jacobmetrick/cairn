using CairnPlayback.Core;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Runs;

namespace CairnPlayback;

/// <summary>
/// The replay's side of Back (design 11.4, <see cref="StepBack"/>): the copies it takes on its way (a fight copy before
/// each fight action, a room copy before each decision outside a fight), what of its own bookkeeping goes back with a
/// copy (<see cref="Mark"/>), and the gate before each decision where a Back is made. Kept apart from the replay loop,
/// which calls in at four places.
/// </summary>
internal sealed partial class ReplayController
{
    internal enum BackGate { Go, Rewound, Reload }

    /// <summary>A Back that loads a checkpoint: the replay stops, and the check loads it and replays to the target.</summary>
    internal StepBack.Reload? PendingReload { get; set; }

    /// <summary>
    /// The replay's own state at a copy, written back with it: what it has seen of the game (actions, boundaries and
    /// their snapshots), the recorded checksums matched, resumes still to reset, teammates' choice
    /// IDs, the mod-state replay's progress and a held mod-screen pick. What the game did after the copy is the future again.
    /// </summary>
    internal sealed class Mark
    {
        public int ObservedActions, ObservedActionCursor, Checksums;
        public Dictionary<BoundaryType, int> Observed = new(), Consumed = new(), Snapshots = new();
        public Dictionary<ulong, int> LiveResumes = new();
        public Dictionary<ulong, uint> TeammateChoices = new();
        public (int[], KeyValuePair<int, int>[])? Resume;
        public (int Record, int Floor)? RoomOpener;
        public string? RefusedConsole;
        public object? ModState;
        public object? BoughtByTheGame;
        public ModChoiceReplay.Held? HeldModChoice;
    }

    internal Mark TakeMark() => new()
    {
        ObservedActions = _observedActions.Count,
        ObservedActionCursor = _observedActionCursor,
        Checksums = _checksums?.Next ?? 0,
        Observed = new(_observedBoundaries),
        Consumed = new(_consumedBoundaries),
        Snapshots = _snapshots.ToDictionary(kv => kv.Key, kv => kv.Value.Count),
        LiveResumes = new(_liveResumes),
        TeammateChoices = new(_teammateChoices),
        Resume = _resumeReload?.Save(),
        RoomOpener = _roomOpener,
        RefusedConsole = RefusedConsole,
        ModState = ModState?.SaveForBack(),
        BoughtByTheGame = ShopPurchases.SaveForBack(),
        HeldModChoice = HeldModChoice,
    };

    private void PutMark(Mark m)
    {
        int n = Math.Min(m.ObservedActions, _observedActions.Count);
        _observedActions.RemoveRange(n, _observedActions.Count - n);
        _observedOwners.RemoveRange(n, _observedOwners.Count - n);
        _observedActionCursor = Math.Min(m.ObservedActionCursor, n);
        if (_checksums != null) _checksums.Next = m.Checksums;
        _observedBoundaries.Clear();
        foreach (var (k, v) in m.Observed) _observedBoundaries[k] = v;
        _consumedBoundaries.Clear();
        foreach (var (k, v) in m.Consumed) _consumedBoundaries[k] = v;
        foreach (var (type, list) in _snapshots)
        {
            int keep = Math.Min(m.Snapshots.GetValueOrDefault(type), list.Count);
            list.RemoveRange(keep, list.Count - keep);
        }
        ResumeOrder.Reset();
        ShopPurchases.RestoreForBack(m.BoughtByTheGame);
        _liveResumes.Clear();
        foreach (var (k, v) in m.LiveResumes) _liveResumes[k] = v;
        _teammateChoices.Clear();
        foreach (var (k, v) in m.TeammateChoices) _teammateChoices[k] = v;
        if (m.Resume is { } r) _resumeReload?.Restore(r);
        _roomOpener = m.RoomOpener;
        RefusedConsole = m.RefusedConsole;
        if (m.ModState != null) ModState?.RestoreForBack(m.ModState);
        HeldModChoice = m.HeldModChoice;
        _combatWon = null;
        _wonRoom = null;
        _combatBegan = null;
        _broker.Clear();
    }

    /// <summary>After a copy of <paramref name="record"/> was written back: the replay goes on from that decision, with
    /// its own state as it was there. False when the decision is not in this replay's script.</summary>
    internal bool BackRewind(int record)
    {
        int index = -1;
        for (int k = 0; k < Script.Steps.Count; k++) if (Script.Steps[k].Record.Index == record) { index = k; break; }
        if (index < 0 || FightCopies.MarkAt(record) is not Mark mark) return false;
        PutMark(mark);
        Cursor = index;
        return true;
    }

    // ---------------------------------------------------------------- the four calls from the replay loop

    /// <summary>Before the checkpoint loads (<see cref="Prepare"/>).</summary>
    private void BackPrepare()
    {
        FightCopies.Clear();
        PendingReload = null;
    }

    /// <summary>
    /// The replay starts (<see cref="RunAsync"/>). From a fight-end checkpoint (point 2, which only a Back loads): the
    /// load put the run back on the fight's reward screen by entering the finished room again, which the tape does not
    /// record (its fight's end comes before, its next room entry is the next room's). What the load raised is not
    /// compared; the script leaves out the fight's end (<see cref="ReplayScript.StartingAfter"/>).
    /// </summary>
    private void BackRunStarts()
    {
        if (Script.StartRecord is not int start || !Script.StartsAtFightEnd) return;
        _observedBoundaries.Clear();
        _snapshots.Clear();
        _loadedRoomEntered = true;
        ModState?.ForgetLoadRoomEntry();
        Log.Line($"Loaded the save at the fight's end (checkpoint #{start}): back on its reward screen; the room entry the load raised is not compared.");
    }

    /// <summary>On each room entry: the previous room's copies go (<see cref="FightCopies.OnRoomEntered"/>).</summary>
    private void BackRoomEntered()
    {
        if (StepBack.Enabled) FightCopies.OnRoomEntered();
    }

    /// <summary>
    /// Before a fight action is handed to the game, with the game idle: a copy of the fight, for a Back to this decision.
    /// </summary>
    private void BackBeforeFightAction(ReplayStep step)
    {
        if (!StepBack.Enabled || _stopped || !CombatManager.Instance.IsInProgress || RunManager.Instance.ActionExecutor.IsRunning) return;
        FightCopies.Capture(this, step.Record.Index);
    }

    /// <summary>
    /// Before each decision: the room copy for it (outside a fight), then the Back check's work there
    /// (<see cref="StepBack.AtGateAsync"/>): arriving at a Back's target, or making a Back.
    /// </summary>
    private async Task<BackGate> BackGateAsync(ReplayStep step)
    {
        if (!StepBack.Enabled || !step.IsDecision || HandedOver) return BackGate.Go;
        // A resume's reset of the counters first: a copy taken before it would hold the counters from before the reset,
        // which runs only once (29NTCMDF6R1Q #815 in the old world).
        _resumeReload?.BeforeRecord(step.Record.Index, Log.Line);
        // A teammate's decision (co-op): the local room is not waited for. Their option can be under way until their next
        // messages, which are the steps that follow, so waiting for the room to be idle (3 s for an option under way,
        // 5 s for the copy) only timed out: about 8 s per teammate message (0HMKWXD21573 #5, #7, #9 in the Back sweep).
        // The copy is taken when the room is idle now; otherwise a Back to this decision loads, as one to a teammate's
        // choice already does.
        if (Script.IsTeammates(step.Record))
        {
            if (!CombatManager.Instance.IsInProgress && (StepBack.OnRewardScreen(Script, step.Record.Index) || RoomScreens.Kind() != null))
                await FightCopies.CaptureInRoomAsync(this, step.Record.Index, step.Record is RewardClaimRecord or ChoiceRecord or OpenedRecord { What: OpenedWhat.Reward }, waitSeconds: 0);
            return await StepBack.AtGateAsync(this, step);
        }
        // Another player watched: their own word that they leave a rest site or shop, which this game says by itself. The party
        // is on its way out, so there is no room to copy (0.49.2: 5 s).
        if (IsLeavingMessage(step)) return await StepBack.AtGateAsync(this, step);
        int? insideOption = null;
        if (!CombatManager.Instance.IsInProgress)
        {
            insideOption = await InsideOptionAsync(step);
            if (insideOption is int o) StepBack.InsideOption(TapePath, step.Record.Index, o);
            // A choice inside an option or an opening is a stop of its own without a copy: the room is never idle while its
            // screen is open (waiting for it cost 5 s at every card pick), and a Back to it starts from the copy taken before
            // what opened it.
            if (step.Record is ChoiceRecord && (Script.Openers.ContainsKey(step.Record.Index)
                || insideOption != null && _broker.HasPending && RewardScreen.Offered() == null))
                return await StepBack.AtGateAsync(this, step);
            // A choice with no opening of its own, asked for by the decision before it: a relic that asks for a card as it is
            // gained (claimed from rewards, as Neow's Bones offers them, or given by the console). No copy either (0.49.1):
            // it would not hold the game's open question, so a Back written back there left the choice asked of nobody, and
            // on a rewards screen the copy waited 5 s for the claimed reward. The question first, so that it is not asked
            // into a run a Back has written back meanwhile.
            if (step.Record is ChoiceRecord)
            {
                await WaitUntilAsync(IsAskingForChoice, 3, mayTimeOut: true);
                StepBack.AskedByPrevious(this, step.Record.Index);
                return await StepBack.AtGateAsync(this, step);
            }
        }
        // Outside a fight (a won fight's reward screen, a rest site, a shop, an event): a copy of the run first. Inside an
        // option, only a rewards screen it offered can take one (a screen of the option's own holds its progress in nodes).
        if (!CombatManager.Instance.IsInProgress && (StepBack.OnRewardScreen(Script, step.Record.Index) || RoomScreens.Kind() != null)
            && (insideOption == null || RewardScreen.Offered() != null))
            await FightCopies.CaptureInRoomAsync(this, step.Record.Index, step.Record is RewardClaimRecord or ChoiceRecord or OpenedRecord { What: OpenedWhat.Reward }, insideOption != null);
        return await StepBack.AtGateAsync(this, step);
    }

    /// <summary>The next step is a teammate's message that they leave the room, and the party's move out of it runs and waits
    /// for that: nothing more happens until the step is made.</summary>
    internal bool AtLeavingMessageTheGameWaitsFor =>
        RoomLeaving.Waits && Cursor < Script.Steps.Count && Script.Steps[Cursor] is { Role: StepRole.Input } step
        && Script.IsTeammates(step.Record) && IsLeavingMessage(step);

    private bool IsLeavingMessage(ReplayStep step) => step.Record is NetMessageRecord
        && _messages.TryGetValue(step.Record.Index, out var decoded) && decoded.Ok && GameBuild.IsLeavingRoom(decoded.Message);

    private (int Record, int Floor)? _roomOpener;

    /// <summary>
    /// The decision whose option <paramref name="step"/> is inside, or null: in a rest site, a shop or an event, a
    /// decision reached while the option of the room's last decision is still under way (a card choice it asks for, the
    /// rewards screen it offered, a screen of its own such as a mini-game). The room's exit (a map vote) never is.
    /// Otherwise this decision becomes the room's last. Ported from cairn-old-spgn (§8.28 there).
    /// </summary>
    private async Task<int?> InsideOptionAsync(ReplayStep step)
    {
        int floor = RunManager.Instance.DebugOnlyGetState()?.TotalFloor ?? -1;
        if (RoomScreens.Kind() is not CopyKind kind) { _roomOpener = null; return null; }
        bool Shown() => IsAskingForChoice() || MegaCrit.Sts2.Core.Nodes.Screens.Overlays.NOverlayStack.Instance?.Peek() != null;
        // Another player's event option that waits for their choice shows nothing here and ends only with a later record of the
        // tape: not waited for, and this decision is not inside it (THREETAPE1 as player 2, #188 to #205: 3 s each).
        if (_roomOpener is { } o && o.Floor == floor && Script.Precedes(o.Record, step.Record.Index)
            && step.Record is not ActionRecord { TypeName: "NetVoteForMapCoordAction" }
            && RoomScreens.OptionUnderWay(kind)
            && await WaitUntilAsync(() => !RoomScreens.OptionUnderWay(kind) || Shown() || RoomScreens.OnlyOthersOptionsWait(kind), 3)
            && RoomScreens.OptionUnderWay(kind) && Shown())
            return o.Record;
        _roomOpener = (step.Record.Index, floor);
        return null;
    }

    /// <summary>The tape's choice at <paramref name="record"/> chose nothing: a screen the player opened and cancelled (a
    /// Smith closed without upgrading, a shop's card removal).</summary>
    internal bool IsCancelledChoice(int record) =>
        _choices.TryGetValue(record, out var d) && d.Ok && d.Result is { } r && IsEmpty(r);
}
