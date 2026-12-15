using CairnPlayback.Core;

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

    /// <summary>The replay waits at the end of the tape.</summary>
    internal bool AtEnd { get; private set; }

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
    /// or during a Back or a load.
    /// </summary>
    internal bool IsOwnMove => _performing > 0 || Godot.Time.GetTicksMsec() < _performedUntil
        || StepBack.Target != null || StepBack.Loading;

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
        // The wait's screen first (the map, a card reward, a deck selection). Not when a Back or a seek was asked for while
        // the last step ran: the replay leaves this wait at once; should it stay after all, the screen opens then.
        bool open = stuck != null || !s.LeavesNextWait;
        if (open && stuck == null) await OpenForWaitAsync(step);
        PausedAt = step;
        Stuck = stuck;
        s.Notify();
        try
        {
            while (!_stopped)
            {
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

    /// <summary>Opens what the player saw at decision <paramref name="step"/>, for the overlay's wait there.</summary>
    private async Task OpenForWaitAsync(ReplayStep step)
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
        // A card reward's pick waits with the cards offered on screen, as the player saw them: the replay opens the reward
        // first when the pick's own step would (a claim recorded after its pick); a claim before its pick opened it already.
        if (step.Role == StepRole.Choice)
        {
            _performing++;
            try { await OpenCardRewardBeforeWaitAsync(step); }
            finally { _performing--; _performedUntil = Godot.Time.GetTicksMsec() + OwnMoveGraceMs; }
            // A deck selection the game asked the replay's selector for (a transform, an upgrade, an enchantment): its
            // screen, read-only, for the wait (0.33.2). The selector answers the pick; the screen comes down first.
            if (_broker.Peek() is { Show: not null } asked && DeckSelectView.Show(asked))
                Log.Line($"#{step.Record.Index} step {step.Number}: the card selection ({asked.Description}) is on screen for the wait at its pick.");
        }
    }

    /// <summary>At the tape's end: a Back goes on in this replay (<see cref="BackGate.Rewound"/>); a seek or Quit stops it.</summary>
    private async Task<BackGate> UiAtEndAsync()
    {
        var s = Session!;
        AtEnd = true;
        s.Notify();
        Status = Divergences.Count == 0 ? "At the end of the tape, no divergence" : $"At the end of the tape, {Divergences.Count} divergence(s)";
        try
        {
            while (!_stopped)
            {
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
        finally { AtEnd = false; s.Notify(); }
    }
}
