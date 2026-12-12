using CairnPlayback.Core;
using Godot;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Runs;

namespace CairnPlayback;

/// <summary>
/// One replay started from the tape browser, driven from the overlay (design 11.3 step 5): the seek that starts it, the
/// replays after it (a Back by load and a seek to another floor start a new one, as the check's loop does), and what
/// the overlay asks for: Step, Play/Pause and its speed, Skip at a stuck step, Back, a floor to seek to, Quit. The
/// replay waits for it at each decision (<see cref="ReplayController.UiGateAsync"/>, through <see cref="Next"/>).
/// <para>
/// Speed: the load and anything the replay does on its way to where the player asked to be (a Back's target, a seek's
/// room) run fast (<see cref="SeekSpeed"/>, <see cref="FastSwitches"/>, the screen covered for a Back); once it waits
/// for the player, the game runs at the player's own settings, so Step and Play show the fight as it was played.
/// </para>
/// </summary>
internal sealed class ReplaySession
{
    public static ReplaySession? Current { get; private set; }

    public enum Command { Wait, Go, Back }

    public string TapeCopy { get; }
    public string Name { get; }
    public PlaybackTape Tape { get; }
    /// <summary>The run's floors as the floor strip shows them (<see cref="RoomStrip"/>).</summary>
    public IReadOnlyList<RoomGlyph> Rooms { get; }
    public ReplayController? Controller { get; private set; }

    public bool Playing { get; private set; }
    /// <summary>Decisions a second while playing (<see cref="SpeedScale"/>).</summary>
    public double Speed { get; set; } = 1;
    /// <summary>A load, a Back or a seek under way (shown instead of the controls' state), else null.</summary>
    public string? Busy { get; private set; }
    /// <summary>The last thing the session wants the player to know (a seek that failed, nothing to go back to).</summary>
    public string? Notice { get; private set; }
    /// <summary>The run's floor now (the live run's), 0 before the run is up.</summary>
    public int Floor => RunManager.Instance.DebugOnlyGetState()?.TotalFloor ?? 0;
    public bool FastForward { get; private set; }
    public bool Ended { get; private set; }

    /// <summary>Raised when the session's state changes (the overlay also refreshes a few times a second).</summary>
    public event Action? Changed;

    private int _steps;
    private bool _back, _skip, _quit;
    private int? _seekFloor;
    private ulong _lastGo;
    private SeekSpeed? _fast;

    private ReplaySession(string copy, PlaybackTape tape, IReadOnlyList<RoomGlyph> rooms)
    {
        TapeCopy = copy;
        Name = Path.GetFileNameWithoutExtension(copy);
        Tape = tape;
        Rooms = rooms;
    }

    /// <summary>
    /// From the main menu: copies <paramref name="path"/> into Playback's folder, opens the copy and starts the replay at
    /// <paramref name="floor"/> (null: the tape's first room), paused at its first decision. Throws when the tape cannot
    /// be read; the run itself loads in the background, and a load that fails shows in the overlay.
    /// </summary>
    public static ReplaySession Start(string path, int? floor)
    {
        if (Current != null) throw new InvalidOperationException("a replay is already running");
        string copy = WorkDir.CopyTape(path);
        var tape = PlaybackTape.OpenCached(copy);
        if (tape.Floors.Count == 0) throw new InvalidDataException("the tape holds no room checkpoint to start from");
        List<RoomGlyph> rooms;
        try { rooms = RoomStrip.Of(tape); }
        catch (Exception ex) when (ex is InvalidDataException or System.Text.Json.JsonException)
        {
            ModEntry.LogError($"floor strip: {ex.Message}");
            rooms = tape.Floors.Select(f => new RoomGlyph { Floor = f, Checkpoint = tape.FindRoom(f)?.Record }).ToList();
        }
        var s = new ReplaySession(copy, tape, rooms);
        Current = s;
        StepBack.Interactive = true;
        StepBack.NewTape();
        ReplayProgress.Guard.Begin();
        ModEntry.Log($"replay of {s.Name} from the tape browser, from {(floor is int f ? $"floor {f}" : "the start")}");
        ReplayOverlay.Show(s);
        TaskHelper.RunSafely(s.DriveAsync(floor?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? SeekTargets.Start));
        return s;
    }

    // ---------------------------------------------------------------- what the overlay asks for

    public void Step() { if (Ended) return; Playing = false; _steps++; Notice = null; Raise(); }

    public void TogglePlay() { if (Ended) return; Playing = !Playing; _lastGo = 0; Notice = null; Raise(); }

    public void Pause() { Playing = false; Raise(); }

    /// <summary>Moves of the player's own the input guard refused (<see cref="ReplayInputGuard"/>).</summary>
    public int RefusedCount { get; private set; }

    /// <summary>The input guard refused a move of the player's own: say why in the overlay.</summary>
    internal void Refused(string what)
    {
        RefusedCount++;
        Notice = $"You can't {what} during a replay: Step or Play moves it on. When it is stuck or at the tape's end you can play.";
        Raise();
    }

    public void Skip() { if (Controller?.Stuck != null) { _skip = true; Raise(); } }

    public void Back()
    {
        if (Ended || Busy != null || !CanBack) return;
        Playing = false;
        _back = true;
        Raise();
    }

    /// <summary>Back can be asked for: the replay waits at a decision (or at the tape's end) and nothing else is under way.</summary>
    public bool CanBack => Busy == null && Controller is { } c && (c.PausedAt != null || c.AtEnd);

    public bool CanSkip => Controller?.Stuck != null;

    /// <summary>Loads <paramref name="floor"/>'s room checkpoint, paused at its first decision.</summary>
    public void SeekTo(int floor)
    {
        if (Ended || Busy != null || Tape.FindRoom(floor) == null) return;
        Playing = false;
        _seekFloor = floor;
        Busy = $"Loading floor {floor}…";
        Notice = null;
        // The replay stops at its next wait (a decision, a stuck step, the end), so the run is torn down with the game idle.
        Raise();
    }

    /// <summary>The UI check: the next decision waits as a stuck step (<see cref="UiCheck"/>).</summary>
    internal bool TestStuck { get; set; }

    internal bool TakeTestStuck()
    {
        if (!TestStuck) return false;
        TestStuck = false;
        return true;
    }

    public void Quit()
    {
        if (Ended) return;
        _quit = true;
        Playing = false;
        Busy = "Leaving the replay…";
        Controller?.Stop("quit from the overlay");
        Raise();
    }

    // ---------------------------------------------------------------- the replay's side

    /// <summary>The replay waits at a decision (or a stuck step, or the tape's end) and asks what to do.</summary>
    internal Command Next(ReplayController rc, bool stuck)
    {
        if (_seekFloor is int seek) { rc.Stop($"seek to floor {seek} from the overlay"); return Command.Wait; }
        if (FastForward) FastOff();
        if (Busy != null) { Busy = null; Raise(); }
        if (_back) { _back = false; return Command.Back; }
        if (stuck)
        {
            if (!_skip) return Command.Wait;
            _skip = false;
            Raise();
            return Command.Go;
        }
        _skip = false;
        if (rc.AtEnd) return Command.Wait;
        ulong now = Time.GetTicksMsec();
        if (_steps > 0) { _steps--; _lastGo = now; return Command.Go; }
        if (Playing && now - _lastGo >= (ulong)(1000 / Math.Max(SpeedScale.Min, Speed))) { _lastGo = now; return Command.Go; }
        return Command.Wait;
    }

    /// <summary>The overlay's Back, from the decision <paramref name="step"/> the replay waits at.</summary>
    internal async Task<ReplayController.BackGate> BackAsync(ReplayController rc, ReplayStep step)
    {
        Busy = "Going back…";
        Raise();
        FastOn();
        var gate = await StepBack.UserBackAsync(rc, step);
        if (gate == ReplayController.BackGate.Go)
        {
            FastOff();
            Busy = null;
            Notice = "This is the tape's first decision: nothing to go back to.";
            Raise();
        }
        else if (gate == ReplayController.BackGate.Reload && rc.PendingReload is { } reload)
            Busy = $"Going back: loading floor {Tape.Index.Checkpoints.FirstOrDefault(c => c.Record == reload.Checkpoint)?.Floor}…";
        return gate;
    }

    // ---------------------------------------------------------------- the loop

    private async Task DriveAsync(string target)
    {
        FastOn();
        Busy = "Loading the tape…";
        Raise();
        SeekResult r;
        try { r = await Seek.RunAsync(TapeCopy, target, ModEntry.Log, CheckRun.MakeReplay(TapeCopy, this)); }
        catch (Exception ex) { r = new SeekResult { Result = "refused", Detail = ex.Message }; ModEntry.LogError(ex.ToString()); }
        while (!_quit)
        {
            if (r.Replay is not { } replay || r.Result != "clean")
            {
                r.Replay?.Stop($"the load was {r.Result}");
                FastOff();
                Busy = null;
                Notice = $"The replay could not start here: {r.Detail}";
                Controller = null;
                Raise();
                ModEntry.Log("replay: " + Notice);
                // Wait for a floor to seek to or Quit.
                while (!_quit && _seekFloor == null) await NextFrameAsync();
                if (_quit) break;
                r = await LoadAsync("#" + Tape.FindRoom(_seekFloor!.Value)!.Record);
                continue;
            }
            Controller = replay;
            Raise();
            await replay.RunAsync();
            if (_quit) break;
            if (replay.PendingReload is { } reload)
            {
                FastOn();
                r = await StepBack.ReloadAsync(TapeCopy, reload, CheckRun.MakeReplay(TapeCopy, this));
                continue;
            }
            if (_seekFloor is int floor)
            {
                r = await LoadAsync("#" + Tape.FindRoom(floor)!.Record);
                continue;
            }
            if (replay.Finished && replay.GapCheckpoint is int gap)
            {
                Notice = "A gap in the tape (the run was played elsewhere): going on from the checkpoint after it.";
                r = await LoadAsync("#" + gap);
                continue;
            }
            // Stopped for good (a step the replay could not perform and nothing asked of it): wait for a seek or Quit.
            Notice = replay.Status;
            Raise();
            while (!_quit && _seekFloor == null) await NextFrameAsync();
        }
        FastOff();
        Controller = null;
        Raise();
        if (RunManager.Instance.DebugOnlyGetState() != null && NGame.Instance is { } game)
            await game.ReturnToMainMenu();
        else End("quit");
    }

    private async Task<SeekResult> LoadAsync(string target)
    {
        _seekFloor = null;
        FastOn();
        try { return await StepBack.LoadInPlaceAsync(TapeCopy, target, CheckRun.MakeReplay(TapeCopy, this)); }
        catch (Exception ex)
        {
            ModEntry.LogError(ex.ToString());
            return new SeekResult { Result = "refused", Detail = ex.Message };
        }
    }

    /// <summary>The main menu is up (or the session failed before the run): the replay is over.</summary>
    public void End(string why)
    {
        if (Ended) return;
        Ended = true;
        _quit = true;
        Controller?.Stop(why);
        FastOff();
        StepBack.Interactive = false;
        PlaybackStatus.Driving = false;
        ReplayProgress.Guard.Release(why);
        ReplayOverlay.Hide();
        if (Current == this) Current = null;
        ModEntry.Log($"replay of {Name} ended ({why})");
        Raise();
    }

    /// <summary>The main menu is ready: any replay from the overlay is over.</summary>
    public static void OnMainMenu() => Current?.End("back at the main menu");

    private void FastOn()
    {
        FastForward = true;
        FastSwitches.On = true;
        _fast ??= SeekSpeed.Current ?? new SeekSpeed();
    }

    private void FastOff()
    {
        if (!FastForward && _fast == null) return;
        FastForward = false;
        FastSwitches.On = false;
        _fast?.Dispose();
        _fast = null;
    }

    /// <summary>The replay's own state changed (it waits, or goes on): the overlay refreshes.</summary>
    internal void Notify() => Raise();

    private void Raise() => Changed?.Invoke();

    private static async Task NextFrameAsync()
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
    }
}
