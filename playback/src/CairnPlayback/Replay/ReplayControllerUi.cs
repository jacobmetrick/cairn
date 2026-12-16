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
    /// The decision at <see cref="PausedAt"/> has a choice that opens over the options the player had (a Smith's cards over
    /// the rest site's options, a card reward over the rewards, a closed chest: Replay/OptionsStop.cs), and the replay
    /// waits at the options, nothing opened: Step (or Play) opens the choice, and the next one makes it. Both waits are
    /// the one decision.
    /// </summary>
    internal bool AtOptions { get; private set; }

    /// <summary>The replay waits with that choice open: a Back goes to its options first.</summary>
    internal bool OptionsOpened { get; private set; }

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
        return rm.IsChangingRooms || rm.ActionExecutor.IsRunning || GameQueues.QueuedActions().Any()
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
        bool opened = s.TakeLandOpened();
        (Func<ShownSelection> Show, string What, bool Ahead)? selection = null;
        // What waits here: the options alone (0.35.0), or the choice open, where a Back arrives (the last stop before where
        // it came from) and where the decision has no options of its own.
        async Task ArriveAsync()
        {
            bool options = await HasOptionsStopAsync(step);
            if (options && !opened)
            {
                AtOptions = true;
                Log.Line($"#{step.Record.Index} step {step.Number}: waiting at the options; the next Step opens the choice.");
                return;
            }
            selection = await OpenForWaitAsync(step);
            OptionsOpened = options;
        }
        if (open && stuck == null) await ArriveAsync();
        if (_stopped) { AtOptions = OptionsOpened = false; return BackGate.Reload; }
        bool downForTakeOver = false;
        PausedAt = step;
        Stuck = stuck;
        s.Notify();
        try
        {
            while (!_stopped)
            {
                // Take over where the option is not started (a Smith, a shop removal): the view makes way for the room, whose
                // option the player chooses; called off, it comes back.
                if (selection is { Ahead: true } ahead && s.TakeOverPending != downForTakeOver)
                {
                    downForTakeOver = s.TakeOverPending;
                    if (downForTakeOver) DeckSelectView.Close();
                    else DeckSelectView.Show(ahead.Show, ahead.What);
                }
                switch (s.Next(this, stuck != null))
                {
                    case ReplaySession.Command.Go when AtOptions:
                        // The choice opens; the replay waits again, at the same decision.
                        AtOptions = false;
                        PausedAt = null;
                        s.Notify();
                        selection = await OpenForWaitAsync(step);
                        if (_stopped) return BackGate.Reload;
                        OptionsOpened = true;
                        PausedAt = step;
                        s.Notify();
                        break;
                    case ReplaySession.Command.Go:
                        return BackGate.Go;
                    case ReplaySession.Command.Back when OptionsOpened:
                        // To the options: a view of the replay's own comes down (nothing was started); a choice the game
                        // opened (a card reward, the chest) is undone as any Back undoes one, to this same decision.
                        DeckSelectView.Close();
                        if (selection is { Ahead: true })
                        {
                            selection = null;
                            downForTakeOver = false;
                            OptionsOpened = false;
                            AtOptions = true;
                            s.BackAtOptions();
                            Log.Line($"#{step.Record.Index} step {step.Number}: Back to the options (the card selection put away).");
                            break;
                        }
                        return await s.BackAsync(this, step, toOptions: true);
                    case ReplaySession.Command.Back:
                        DeckSelectView.Close();
                        var gate = await s.BackAsync(this, step);
                        if (gate != BackGate.Go) return gate;
                        if (!open) { open = true; await ArriveAsync(); }
                        break;
                    case ReplaySession.Command.Turn:
                        // A turn seek: a copy written back or a load (as a Back), or forward, where this step is performed
                        // and the replay plays on to the turn's first decision.
                        DeckSelectView.Close();
                        var (turnGate, forward) = await s.TurnAsync(this, step);
                        if (forward) return BackGate.Go;
                        if (turnGate != BackGate.Go) return turnGate;
                        if (!open) { open = true; await ArriveAsync(); }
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
            AtOptions = OptionsOpened = false;
            s.Notify();
        }
    }

    /// <summary>Opens what the player saw at decision <paramref name="step"/>, for the overlay's wait there; the card
    /// selection on screen, if it waits with one.</summary>
    private async Task<(Func<ShownSelection> Show, string What, bool Ahead)?> OpenForWaitAsync(ReplayStep step)
    {
        // A map vote waits with the map open, as the player saw it: the vote's own step opens it otherwise (leaving the
        // rewards or the room first), so the wait showed the room before and Step chose at once. The Back gate took its
        // copy already, before the room was left.
        if (step.Record is ActionRecord { TypeName: "NetVoteForMapCoordAction" })
        {
            _performing++;
            try { await UiDriver.AdvanceToMapAsync(this); }
            finally { _performing--; _performedUntil = Godot.Time.GetTicksMsec() + OwnMoveGraceMs; }
        }
        // A chest's relic pick, the watched player's or a teammate's, waits with the chest open and the round's relics on
        // offer, as the players saw them (0.34.3): the pick's own step opened the chest, and only for the watched player's.
        if (step.Record is ActionRecord { TypeName: "NetPickRelicAction" })
        {
            _performing++;
            try { await OfferTreasureBeforeWaitAsync(step); }
            finally { _performing--; _performedUntil = Godot.Time.GetTicksMsec() + OwnMoveGraceMs; }
        }
        // A card reward's pick waits with the cards offered on screen, as the player saw them: the replay opens the reward
        // first when the pick's own step would (a claim recorded after its pick); a claim before its pick opened it already.
        if (step.Role == StepRole.Choice)
        {
            _performing++;
            try { await OpenCardRewardBeforeWaitAsync(step); }
            finally { _performing--; _performedUntil = Godot.Time.GetTicksMsec() + OwnMoveGraceMs; }
        }
        // A card selection waits with the game's own screen up, read-only: one the game asked the replay's selector for (a
        // transform, an upgrade, an enchantment: 0.33.2; a fight's hand, pile or choice of cards: 0.34.0), or a Smith's or a
        // shop removal's, whose option the pick's step starts (0.34.0). The selector answers the pick; the screen comes down first.
        (Func<ShownSelection> Show, string What, bool Ahead)? selection = null;
        _performing++;
        try { selection = await SelectionForWaitAsync(step); }
        finally { _performing--; _performedUntil = Godot.Time.GetTicksMsec() + OwnMoveGraceMs; }
        if (_stopped) return null;
        if (selection is { } up && DeckSelectView.Show(up.Show, up.What))
            Log.Line($"#{step.Record.Index} step {step.Number}: the card selection ({up.What}) is on screen for the wait at its pick.");
        return selection;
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
