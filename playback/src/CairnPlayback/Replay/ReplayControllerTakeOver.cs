using CairnPlayback.Core;

namespace CairnPlayback;

/// <summary>
/// Take over (docs/TAKE-OVER.md): the replay hands its run to the player. The tape's records before the copy end
/// (<see cref="ReplayScript.CopyEnd"/>) describe the run as it stands; <see cref="PlaybackStatus.HandedOff"/> hands them
/// to Cairn Recorder, which records the player's play after them as a branched tape (format spec 5.11).
/// </summary>
internal sealed partial class ReplayController
{
    public const string TakeOverReason = "the player took over";

    /// <summary>Why a hand-off waits while the game finishes the replay's last move (the move is refused, Take over stays armed).</summary>
    internal const string StillFinishingText = "The game is still finishing the replay's last move: try again in a moment.";

    /// <summary>The first tape record a branch made now would not copy.</summary>
    internal long CopyEnd
    {
        get
        {
            long end = Script.CopyEnd(Cursor, Tape.Tape.Records.Count);
            // A recorded checksum the game has not made yet (its move still finishing): the branch records it live.
            if (_checksums?.PendingRecord is int pending && pending < end) end = pending;
            return end;
        }
    }

    /// <summary>A step already performed whose record lies past the copy end because a checksum before it is still to
    /// come: the game is finishing the last move, and a hand-off now would lose that step.</summary>
    private bool StillFinishing()
    {
        long end = CopyEnd;
        for (int k = 0; k < Math.Min(Cursor, Script.Steps.Count); k++)
        {
            var s = Script.Steps[k];
            if (s.Role is not (StepRole.Discarded or StepRole.ResumeEcho or StepRole.Info) && s.Record is not ChecksumRecord && s.Record.Index >= end) return true;
        }
        return false;
    }

    /// <summary>Why the run cannot be handed over here, or null when it can.</summary>
    internal string? CannotTakeOver
    {
        get
        {
            if (Script.IsCoop) return "In co-op the replay plays every player from the tape: Take over is for single-player tapes.";
            if (_stopped) return "The replay has stopped.";
            // A choice the replay answers is open (its card selector holds the game's request): handed over now, the
            // player's pick would go to the replay's selector, which is gone.
            if (_broker.HasPending) return "A choice the replay answers is open: Step once more, then take over.";
            long end = CopyEnd;
            if (Script.PerformedPastCopyEnd(Cursor, Tape.Tape.Records.Count) is { } ahead)
                return $"The replay made a move ahead of its place on the tape (record #{ahead.Record.Index}): Step once more, then take over.";
            if (StillFinishing()) return StillFinishingText;
            if (StepBack.StartedEarlyPast(TapePath, (int)Math.Min(end, int.MaxValue)))
                return "The replay opened the next reward ahead of its pick: Step once more, then take over.";
            return null;
        }
    }

    /// <summary>The run was handed over in this replay (a check's hand-off goes on replaying, as the player would).</summary>
    internal bool HandedOver { get; private set; }

    /// <summary>
    /// Hands the run over: raises <see cref="PlaybackStatus.HandedOff"/> with the tape's bytes and the copy end, on the game
    /// thread, before the player's move runs. From the overlay the replay stops first (<paramref name="stop"/>); a check
    /// keeps replaying the rest of the tape as the player. Returns the copy end.
    /// </summary>
    internal long HandOff(string reason, bool stop)
    {
        long end = CopyEnd;
        byte[] file = TapeFiles.Read(TapePath);
        byte[]? tail = TapeFiles.ReadTail(TapePath);
        string name = Path.GetFileName(TapePath);
        Log.Line($"Take over at decision {CurrentDecision} (record #{Current?.Record.Index.ToString() ?? "end"}): {reason}. " +
                 $"The tape's records before #{end} (of {Tape.Tape.Records.Count}) describe the run; the rest is the player's.");
        HandedOver = true;
        // The run's timer goes on from the recorded run's time up to the copy end, as the branch's timing does (spec 5.13).
        RunTimer.HandOff(Tape, (int)Math.Min(int.MaxValue, end - 1), Log.Line);
        if (stop) Stop($"handed over to the player ({reason})");
        PlaybackStatus.TakenOver = true;
        int heard = PlaybackStatus.RaiseHandedOff(name, file, tail, end, reason);
        Log.Line(heard > 0 ? "Cairn Recorder heard the hand-off (it records a branch when its record_take_over is on; its log says)." : "Nothing listens for the hand-off (Cairn Recorder is not loaded): the run is not recorded.");
        Log.Flush();
        return end;
    }

    /// <summary>
    /// <c>--cairn-check-takeover=RECORD</c> (<see cref="CheckRun"/>): at the first decision at or after RECORD the check
    /// hands the run over as the overlay does, then goes on replaying the tape as the player, the Recorder recording.
    /// </summary>
    private void CheckTakeOver(ReplayStep step)
    {
        if (Session != null || HandedOver || PlaybackStatus.TakenOver || CheckRun.TakeOverAt is not int at || step.Record.Index < at) return;
        if (CannotTakeOver is { } why) { Log.Line($"Check take over waits: {why}"); return; }
        HandOff(TakeOverReason + " (--cairn-check-takeover)", stop: false);
    }
}
