using CairnPlayback.Core;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Runs;

namespace CairnPlayback;

/// <summary>
/// The replay's side of the overlay (<see cref="ReplaySession"/>, <see cref="ReplayOverlay"/>): a replay started from the
/// tape browser waits at each decision for Step or Play, waits at a stuck step for Skip instead of ending, and waits at
/// the tape's end, each wait open to Back, a seek to a floor and Quit. The unattended check has no session and none of
/// this. Kept apart from the replay loop, which calls in at three places.
/// </summary>
internal sealed partial class ReplayController
{
    /// <summary>The overlay's session that drives this replay; null for the unattended check.</summary>
    internal ReplaySession? Session { get; init; }

    /// <summary>The decision the replay waits at for the overlay, or null while it runs.</summary>
    internal ReplayStep? PausedAt { get; private set; }

    /// <summary>Why the step at <see cref="PausedAt"/> could not be performed: Skip goes past it.</summary>
    internal string? Stuck { get; private set; }

    /// <summary>
    /// The replay waits at something the watched player opened (<see cref="OpenedRecord"/>): the options they had are on
    /// screen (the rest site's, the shop, the rewards, a closed chest), nothing opened. Step opens it, and the replay waits
    /// again at the choice it asks for. Both are steps of the tape, so Back stops at each as Step does.
    /// </summary>
    internal bool AtOptions => PausedAt?.Record is OpenedRecord opened && !Script.IsTeammates(opened);

    /// <summary>The replay waits at the end of the tape.</summary>
    internal bool AtEnd { get; private set; }

    /// <summary>At the tape's end the game has finished the replay's last step: from here on every move is the player's own,
    /// and the first one takes the run over (docs/TAKE-OVER.md section 2).</summary>
    internal bool EndSettled { get; private set; }

    /// <summary>The replay came to the tape's end just now: a click of its last step may still be on its way.</summary>
    internal bool EndJustReached => AtEnd && Godot.Time.GetTicksMsec() - _endReached < EndClickMs;
    private ulong _endReached;
    private const ulong EndClickMs = 300;

    /// <summary>The run itself is over (won, lost or given up): no move is left to take it over with.</summary>
    internal bool RunOver => RunManager.Instance.IsGameOver || RunManager.Instance.WinTime > 0;

    /// <summary>The wait for <see cref="EndSettled"/>: the game quiet this long, and at most this long in all (a tape that ends
    /// with an action waiting for a choice never gets quiet).</summary>
    private const ulong EndQuietMs = 500, EndSettleMaxMs = 30_000;

    private static bool GameBusy()
    {
        var rm = RunManager.Instance;
        var cm = CombatManager.Instance;
        return GameBuild.IsChangingRooms || rm.ActionExecutor.IsRunning || GameQueues.QueuedActions().Any()
            || cm.IsInProgress && (cm.EndingPlayerTurnPhaseOne || cm.EndingPlayerTurnPhaseTwo || cm.PlayerActionsDisabled || cm.DebugOnlyGetState()?.CurrentSide != CombatSide.Player
                // The game takes actions from the start of the turn on, and deals the hand and runs the turn's hooks after that.
                || Me?.PlayerCombatState?.Phase != PlayerTurnPhase.Play);
    }

    // For the input guard (Ui/ReplayInputGuard.cs), ported from cairn-old-spgn's controller.
    /// <summary>How long after a step the game may still act on the replay's own clicks (a handler that runs later).</summary>
    private const ulong OwnMoveGraceMs = 1500;
    private int _issuing, _performing;
    private ulong _performedUntil;

    /// <summary>True while the replay itself queues an action for the local player.</summary>
    internal bool IsIssuing => _issuing > 0;

    /// <summary>True only while the replay is inside a step.</summary>
    internal bool IsPerformingStep => _performing > 0;

    /// <summary>
    /// True when a move through an entry point the replay uses too is the replay's: inside a step or shortly after it,
    /// or during a Back or a load. Not shortly after it at a decision's options (0.35.0): the player's click there would
    /// choose one of them, and nothing of the replay's is still to come once it waits at them.
    /// </summary>
    internal bool IsOwnMove => _performing > 0 || _backMove > 0 || !AtOptions && Godot.Time.GetTicksMsec() < _performedUntil
        || StepBack.Target != null || StepBack.Loading;

    private int _backMove;

    /// <summary>A click a Back makes itself on its way to a copy (leaving a rewards screen): the replay's own for the length
    /// of the call alone, so the player's stay refused while the Back runs (0.35.5).</summary>
    internal void AsOwnMove(Action click)
    {
        _backMove++;
        try { click(); }
        finally { _backMove--; }
    }

    /// <summary>Before decision <paramref name="step"/> (after the Back gate took its copies).</summary>
    private Task<BackGate> UiGateAsync(ReplayStep step) => UiWaitAsync(step, stuck: null);

    /// <summary>Decision <paramref name="step"/> could not be performed: wait for Skip, Back, a seek or Quit.</summary>
    private Task<BackGate> UiStuckAsync(ReplayStep step) => UiWaitAsync(step, Waiting ?? Status);

    private async Task<BackGate> UiWaitAsync(ReplayStep step, string? stuck)
    {
        var s = Session!;
        // A Back on its way to its target (the game replaying from a fight copy, or a load) does not stop on the way. Past
        // its target (a decision whose Back gate was skipped), the target is given up and the replay waits here (0.21.1).
        StepBack.PassedTarget(this, step.Record.Index);
        if (stuck == null && StepBack.Target != null) return BackGate.Go;
        // Stuck on the way to a Back's or a seek's target: the target is given up, so the player has the controls again
        // and a later seek is not run on past its room to the old target.
        if (stuck != null && StepBack.Target != null) StepBack.ForgetTarget();
        // The UI check's "stuck" action: this decision waits as a stuck step would, for Skip (which then performs it).
        if (stuck == null && s.TakeTestStuck()) { stuck = "the UI check asked for a stuck step here"; Waiting = stuck; }
        // The wait's screen first (the map, a card reward, a card selection). Not when a Back or a seek was asked for while
        // the last step ran: the replay leaves this wait at once; should it stay after all, the screen opens then (0.34.4).
        bool open = stuck != null || !s.LeavesNextWait;
        if (open && stuck == null) await OpenForWaitAsync(step);
        if (_stopped) return BackGate.Reload;
        bool closing = false;
        PausedAt = step;
        Stuck = stuck;
        s.Notify();
        try
        {
            while (!_stopped)
            {
                CombatScreen.RepeatLostUpdate();
                // Take over at a card selection the player could have closed (a Smith, a shop removal): back to where it was
                // opened first, so the room is theirs. The replay's selector holds the selection itself.
                if (s.TakeOverPending && !closing && ClosesForTakeOver)
                {
                    closing = true;
                    var opening = await s.BackAsync(this, step);
                    if (opening != BackGate.Go) return opening;
                }
                switch (s.Next(this, stuck != null))
                {
                    case ReplaySession.Command.Go:
                        return BackGate.Go;
                    case ReplaySession.Command.Back:
                        DeckSelectView.Close();
                        var gate = await s.BackAsync(this, step);
                        if (gate != BackGate.Go) return gate;
                        if (!open) { open = true; await OpenForWaitAsync(step); }
                        break;
                    case ReplaySession.Command.Turn:
                        // A turn seek: a copy written back or a load (as a Back), or forward, where this step is performed
                        // and the replay plays on to the turn's first decision.
                        DeckSelectView.Close();
                        var (turnGate, forward) = await s.TurnAsync(this, step);
                        if (forward) return BackGate.Go;
                        if (turnGate != BackGate.Go) return turnGate;
                        if (!open) { open = true; await OpenForWaitAsync(step); }
                        break;
                }
                await NextFrameAsync();
            }
            return BackGate.Reload;
        }
        finally
        {
            DeckSelectView.Close();
            PausedAt = null;
            Stuck = null;
            s.Notify();
        }
    }

    /// <summary>The wait is at a selection that can be closed, opened by the decision before it: Take over goes there first.</summary>
    internal bool ClosesForTakeOver => CanCloseAsked && PausedAt is { } at && Script.Openers.TryGetValue(at.Record.Index, out int opener)
        && StepBack.PreviousDecision(this, at.Record.Index) == opener;

    /// <summary>Puts on screen what the player saw at decision <paramref name="step"/>, for the overlay's wait there.</summary>
    private async Task OpenForWaitAsync(ReplayStep step)
    {
        _performing++;
        try
        {
            // A map vote waits with the map open, as the player saw it: the vote's own step opens it otherwise (leaving the
            // rewards or the room first), so the wait showed the room before and Step chose at once. The Back gate took its
            // copy already, before the room was left.
            if (step.Record is ActionRecord { TypeName: "NetVoteForMapCoordAction" }) await UiDriver.AdvanceToMapAsync(this);
            // A relic pick waits until the last round's awards are over (a Blitz chest's second round).
            if (step.Record is ActionRecord { TypeName: "NetPickRelicAction" }) await WaitForTreasureAwardsAsync(step.Record.Index);
            await ShowSelectionForWaitAsync(step);
        }
        finally { _performing--; _performedUntil = Godot.Time.GetTicksMsec() + OwnMoveGraceMs; }
    }

    /// <summary>
    /// A card selection waits with the game's own screen up, read-only (<see cref="DeckSelectView"/>): the game has asked the
    /// replay's selector for it. In a fight that is waited for (the asking card's animation or a turn start's hook comes
    /// first). The selector answers at the pick's step; the screen comes down first.
    /// </summary>
    private async Task ShowSelectionForWaitAsync(ReplayStep step)
    {
        if (step.Role != StepRole.Choice || Script.IsTeammates(step.Record)) return;
        if (CombatManager.Instance.IsInProgress && !IsAskingForChoice())
        {
            SetWaiting("Waiting for the game to ask for this choice");
            // A Back or a seek asked for meanwhile leaves this wait: not waited out, and no view for it (0.34.5).
            await WaitUntilAsync(() => IsAskingForChoice() || Session?.LeavesNextWait == true, 10);
            Waiting = null;
        }
        if (_stopped || Session?.LeavesNextWait == true || _broker.Peek() is not { Show: { } show } asked) return;
        if (DeckSelectView.Show(show, asked.Description))
            Log.Line($"#{step.Record.Index} step {step.Number}: the card selection ({asked.Description}) is on screen for the wait at its pick.");
    }

    /// <summary>At the tape's end: a Back goes on in this replay (<see cref="BackGate.Rewound"/>); a seek or Quit stops it.</summary>
    private async Task<BackGate> UiAtEndAsync()
    {
        var s = Session!;
        _endReached = Godot.Time.GetTicksMsec();
        AtEnd = true;
        s.Notify();
        Status = Divergences.Count == 0 ? "At the end of the tape, no divergence" : $"At the end of the tape, {Divergences.Count} divergence(s)";
        ulong busyUntil = _endReached;
        try
        {
            while (!_stopped)
            {
                if (!EndSettled)
                {
                    ulong now = Godot.Time.GetTicksMsec();
                    if (GameBusy()) busyUntil = now;
                    EndSettled = now - busyUntil >= EndQuietMs || now - _endReached >= EndSettleMaxMs;
                }
                var command = s.Next(this, stuck: false);
                if (command == ReplaySession.Command.Back && Script.Steps.Count > 0)
                {
                    var gate = await s.BackAsync(this, Script.Steps[^1]);
                    if (gate != BackGate.Go) return gate;
                }
                else if (command == ReplaySession.Command.Turn && Script.Steps.Count > 0)
                {
                    var (gate, _) = await s.TurnAsync(this, Script.Steps[^1]);
                    if (gate != BackGate.Go) return gate;
                }
                await NextFrameAsync();
            }
            return BackGate.Reload;
        }
        finally { AtEnd = EndSettled = false; s.Notify(); }
    }
}
