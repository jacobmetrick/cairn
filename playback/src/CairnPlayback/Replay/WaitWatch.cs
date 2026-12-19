using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Runs;

namespace CairnPlayback;

/// <summary>
/// What Playback waits on, for a stall nobody can reproduce (0.21.1): once seen, Playback 0.20.0 stalled 28 s after the
/// overlay's seek to an event fight's Rewards (9LJM56441HVB floor 45, frames at about 620 ms under a parallel replay),
/// then hung on the next Back; reruns, and about 60 seek-and-Back cycles under load, were clean. So the waits say what
/// they wait on, and a session that makes no progress says where it is:
/// <list type="bullet">
/// <item>every poll the replay makes (<see cref="ReplayController.WaitUntilAsync"/>) and a seek's wait for the room to
/// be ready is noted here while it runs (where in the code, since when); one that holds only after
/// <see cref="SlowSeconds"/> or times out is logged with its time and frames;</item>
/// <item>while a replay from the overlay is busy (a load, a Back or seek on its way, a step) and not waiting for the
/// player, <see cref="Tick"/> logs a state line after 10 s, 30 s and 60 s, then each minute: the session's and the
/// replay's state, the wait under way, and the game's (room stack, room change, executor, queued actions, overlay on top,
/// map). The unattended check gets the wait lines only, so a hung check still goes quiet for the env's stall killer.</item>
/// </list>
/// </summary>
internal static class WaitWatch
{
    /// <summary>A wait that holds only after this long is logged.</summary>
    public const double SlowSeconds = 3;

    /// <summary>The waits that timed out since <see cref="Forget"/>, in order (0.41.0): the replay stood still for nothing. A
    /// check says so in its result (<c>N-waits</c>), since a replay that pauses and then goes on is clean in all else.</summary>
    public static readonly List<string> TimedOut = new();

    public static void Forget() => TimedOut.Clear();

    private sealed class Entry
    {
        public string What = "";
        public ulong Since;
    }

    private static Entry? _current;

    /// <summary>Notes a wait under way; dispose to end it. The latest wait started is the one shown.</summary>
    public static IDisposable Begin(string what)
    {
        var e = new Entry { What = what, Since = Time.GetTicksMsec() };
        _current = e;
        return new End(e);
    }

    private sealed class End : IDisposable
    {
        private readonly Entry _e;
        public End(Entry e) => _e = e;
        public void Dispose() { if (ReferenceEquals(_current, _e)) _current = null; }
    }

    /// <summary>The wait under way and for how long, or "none".</summary>
    public static string Current =>
        _current is { } e ? $"{e.What} for {(Time.GetTicksMsec() - e.Since) / 1000.0:0.0} s" : "none";

    /// <summary>The line for a wait that was slow or timed out, or null when it was neither.</summary>
    public static string? Report(string what, bool held, double seconds, int frames, double timeoutSeconds)
    {
        if (held ? seconds < SlowSeconds : timeoutSeconds < SlowSeconds) return null;
        return $"Wait at {what}: {(held ? "held" : "timed out")} after {seconds:0.0} s over {frames} frame(s) (timeout {timeoutSeconds:0.#} s).";
    }

    /// <summary>The caller's place, short: <c>File.cs:LINE</c>.</summary>
    public static string Place(string file, int line) => $"{Path.GetFileName(file)}:{line}";

    /// <summary>The game's state, for a stall line: what the waits look at.</summary>
    public static string GameState()
    {
        try
        {
            var rm = RunManager.Instance;
            var state = rm.DebugOnlyGetState();
            var cm = CombatManager.Instance;
            string room = state == null ? "no run"
                : $"room {state.CurrentRoom?.GetType().Name ?? "none"} (stack {state.CurrentRoomCount}{(state.CurrentRoom?.IsPreFinished == true ? ", pre-finished" : "")}), floor {state.TotalFloor}";
            var queued = GameQueues.QueuedActions().Select(a => $"{a.GetType().Name}:{a.State}").Take(6).ToList();
            string combat = !cm.IsInProgress ? "no fight"
                : $"fight on, side {cm.DebugOnlyGetState()?.CurrentSide}, ending phase {(cm.EndingPlayerTurnPhaseOne ? 1 : cm.EndingPlayerTurnPhaseTwo ? 2 : 0)}, actions {(cm.PlayerActionsDisabled ? "disabled" : "allowed")}";
            var map = NMapScreen.Instance;
            return $"{room}; changing rooms {GameBuild.IsChangingRooms}; executor {(rm.ActionExecutor.IsRunning ? "running" : "idle")}; "
                + $"queued [{string.Join(", ", queued)}]; {combat}; overlay top {NOverlayStack.Instance?.Peek()?.GetType().Name ?? "none"}; "
                + $"map {(map == null ? "none" : map.IsOpen ? "open" : "closed")}";
        }
        catch (Exception ex) { return $"game state unreadable ({ex.GetType().Name}: {ex.Message})"; }
    }

    // ---------------------------------------------------------------- a busy session

    private static ulong _busySince;
    private static int _reported;
    private static readonly double[] ReportAt = { 10, 30, 60 };

    /// <summary>Each frame while a replay from the overlay lasts (<see cref="ReplaySession"/>): a state line when it has
    /// been busy, not waiting for the player, for 10 s, 30 s, 60 s and then each minute.</summary>
    public static void Tick(ReplaySession s)
    {
        var c = s.Controller;
        bool waitingForPlayer = s.Busy == null && StepBack.Target == null && c != null && (c.PausedAt != null || c.AtEnd);
        // Stopped for good with a notice (nothing to do until the player seeks or quits) is waiting for the player too.
        waitingForPlayer |= s.Busy == null && StepBack.Target == null && (c == null || c.IsStopped) && s.Notice != null;
        ulong now = Time.GetTicksMsec();
        if (waitingForPlayer || s.Ended) { _busySince = 0; _reported = 0; return; }
        if (_busySince == 0) { _busySince = now; _reported = 0; return; }
        double busy = (now - _busySince) / 1000.0;
        double next = _reported < ReportAt.Length ? ReportAt[_reported] : ReportAt[^1] + 60 * (_reported - ReportAt.Length + 1);
        if (busy < next) return;
        _reported++;
        string line = $"Stall watch: busy for {busy:0} s ({s.Busy?.English ?? "no busy text"}); "
            + (c == null ? "no replay" : $"replay {c.Status}, at #{c.Current?.Record.Index.ToString() ?? "end"} ({c.Current?.Role}), "
                + $"waiting \"{c.Waiting ?? "-"}\", paused {(c.PausedAt != null ? "#" + c.PausedAt.Record.Index : "no")}")
            + $"; Back target {StepBack.Target?.ToString() ?? "none"}, Back loading {StepBack.Loading}; wait under way: {Current}; game: {GameState()}; asset loader: {AssetLoaderState.Describe()}.";
        ModEntry.Log(line);
        c?.Log.Line(line);
        c?.Log.Flush();
    }
}
