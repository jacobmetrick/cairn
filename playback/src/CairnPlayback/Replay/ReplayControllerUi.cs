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
        // A Back on its way to its target (the game replaying from a fight copy, or a load) does not stop on the way.
        if (stuck == null && StepBack.Target != null) return BackGate.Go;
        // The UI check's "stuck" action: this decision waits as a stuck step would, for Skip (which then performs it).
        if (stuck == null && s.TakeTestStuck()) { stuck = "the UI check asked for a stuck step here"; Waiting = stuck; }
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
                        var gate = await s.BackAsync(this, step);
                        if (gate != BackGate.Go) return gate;
                        break;
                }
                await NextFrameAsync();
            }
            return BackGate.Reload;
        }
        finally
        {
            PausedAt = null;
            Stuck = null;
            s.Notify();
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
                if (s.Next(this, stuck: false) == ReplaySession.Command.Back && Script.Steps.Count > 0)
                {
                    var gate = await s.BackAsync(this, Script.Steps[^1]);
                    if (gate != BackGate.Go) return gate;
                }
                await NextFrameAsync();
            }
            return BackGate.Reload;
        }
        finally { AtEnd = false; s.Notify(); }
    }
}
