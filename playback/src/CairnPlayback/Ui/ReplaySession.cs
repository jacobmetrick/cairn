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

    public enum Command { Wait, Go, Back, Turn }

    /// <summary>Where in a room a seek lands: the room's start, its fight's start (a fight inside an event), its rewards.</summary>
    public enum Point { Room, Fight, Rewards }

    public string TapeCopy { get; }
    public string Name { get; }
    public PlaybackTape Tape { get; }
    /// <summary>The run's floors as the floor strip shows them (<see cref="RoomStrip"/>).</summary>
    public IReadOnlyList<RoomGlyph> Rooms { get; }
    public ReplayController? Controller { get; private set; }

    public bool Playing { get; private set; }
    /// <summary>Decisions a second while playing (<see cref="SpeedScale"/>). Setting it (the slider) leaves recorded tempo.</summary>
    public double Speed
    {
        get => _speed;
        set { _speed = value; if (RecordedTempo) { RecordedTempo = false; RunTimer.StopRunOn(); _tempo = null; } }
    }
    private double _speed = 1;

    // ---------------------------------------------------------------- recorded tempo (docs/DECISION-TIMING.md)

    /// <summary>
    /// The longest wait recorded tempo keeps for one decision: a longer think (the player away from the keys, reading a
    /// wiki with the game still focused) is shortened to this, with a note. Time paused and with the window unfocused is
    /// left out before it, with a note.
    /// </summary>
    public const long TempoCapMs = 15_000;

    /// <summary>Play paces each decision as the recorded player took it (the button beside the speed slider).</summary>
    public bool RecordedTempo { get; private set; }

    /// <summary>The tape has decision timing (Cairn Recorder 1.19.0 on): recorded tempo can be chosen.</summary>
    public bool HasTiming => RunTimer.ClockFor(Tape).PlayersPace;
    /// <summary>The tape records a replay: its timing, if any, is the replay's pace (format spec 5.13).</summary>
    public bool OfReplay => RunTimer.ClockFor(Tape).OfReplay;

    /// <summary>The wait recorded tempo keeps before the decision it waits at, and why it is shorter than recorded.</summary>
    public sealed record TempoWait(int Record, long WaitMs, long ActiveMs, long PausedMs, long UnfocusedMs)
    {
        public bool Capped => ActiveMs > WaitMs;
    }

    private TempoWait? _tempo;

    /// <summary>The wait under way in recorded tempo (for the overlay's note), or null.</summary>
    public TempoWait? Tempo => RecordedTempo && Playing ? _tempo : null;

    /// <summary>The button: recorded tempo on (and Play, if paused), or off again (the slider's speed).</summary>
    public void ToggleRecordedTempo()
    {
        if (Ended || TakenOver || !HasTiming) return;
        RecordedTempo = !RecordedTempo;
        _tempo = null;
        RunTimer.StopRunOn();
        if (RecordedTempo && !Playing) { TakeOverPending = false; Playing = true; _lastGo = 0; Notice = null; }
        ModEntry.Log($"overlay: recorded tempo {(RecordedTempo ? "on" : "off")}");
        Raise();
    }

    /// <summary>
    /// Recorded tempo's wait before <paramref name="record"/>: the recorded time from the last performed record to it,
    /// with paused and unfocused time left out and the rest shortened to <see cref="TempoCapMs"/>.
    /// </summary>
    private TempoWait TempoFor(ReplayController rc, int record)
    {
        if (_tempo is { } t && t.Record == record) return t;
        int after = Math.Max(rc.LastPerformedRecordIndex, (rc.Script.StartRecord ?? 0) - 1);
        var clock = RunTimer.ClockFor(Tape);
        var gap = clock.Keys.Gap(after, record);
        _tempo = new TempoWait(record, Math.Min(gap.ActiveMs, TempoCapMs), gap.ActiveMs, gap.PausedMs, gap.UnfocusedMs);
        // The timer runs on as the player's did: up to the recorded time the wait stands for (pauses out, as the game's).
        RunTimer.RunOn(Math.Min(clock.MsAt(record) - clock.MsAt(after), _tempo.WaitMs));
        Raise();
        return _tempo;
    }
    /// <summary>A load, a Back or a seek under way (shown instead of the controls' state), else null.</summary>
    public UiText? Busy { get; private set; }
    /// <summary>The last thing the session wants the player to know (a seek that failed, nothing to go back to).</summary>
    public UiText? Notice { get; private set; }
    /// <summary>Why the replay can't go on from where it is (a load that failed, a stop for good), until something else is asked for.</summary>
    public UiText? Problem => _problem == Notice ? _problem : null;
    private UiText? _problem;
    /// <summary>"Start with the overlay hidden" is on and the player has the overlay up (<see cref="ReplayOverlay.TogglePanel"/>, <see cref="ReplayOverlay.Reveal"/>).</summary>
    internal bool OverlayRevealed { get; set; }
    /// <summary>The run's floor now (the live run's), 0 before the run is up.</summary>
    public int Floor => RunManager.Instance.DebugOnlyGetState()?.TotalFloor ?? 0;
    public bool FastForward { get; private set; }
    public bool Ended { get; private set; }

    /// <summary>Raised when the session's state changes (the overlay also refreshes a few times a second).</summary>
    public event Action? Changed;

    private int _steps;
    private bool _back, _skip, _quit, _ran;
    private int? _seekFloor;
    private (int Floor, Point Point)? _seekPoint;
    private (int Target, UiText What)? _turn;
    private ReplayScript? _lookup;

    /// <summary>The whole tape's script as a replay from its start sees it (built once), whatever point this replay started from.</summary>
    public ReplayScript WholeScript => _lookup ??= Lookup();
    private List<FightSpan>? _fights;
    private ulong _lastGo;
    /// <summary>The frame Play's last decision began in: the next one waits for another frame (<see cref="Next"/>).</summary>
    private ulong _lastGoFrame;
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
    /// <param name="watch">Co-op: the player number to watch the tape as (docs/SEAT-CHOICE.md), null for its own seat.</param>
    public static ReplaySession Start(string path, int? floor, Point point = Point.Room, int? turn = null, int? watch = null)
    {
        // Turn 1 is the fight's start (0.20.3, the user's look: "Fight" and "1" were the same place); a later turn is the
        // checkpoint before its first decision, then the replay to it.
        int? laterTurn = turn > 1 ? turn : null;
        if (Current != null) throw new InvalidOperationException("a replay is already running");
        if (RunManager.Instance.IsInProgress) throw Texts.Of("history.in_run").On(new InvalidOperationException("a run is up"));
        SeatChoice.Player = watch;
        string copy = TapeFiles.CopyTape(path);
        var tape = TapeFiles.Open(copy);
        ModBuildGate.Require(tape);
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
        ModEntry.Log($"replay of {s.Name} from Run History, from {(floor is int f ? $"floor {f}" : "the start")}{(watch is int w ? $", watched as player {w}" : "")}");
        LoadingScreen.Show((floor is int at ? Texts.Of("session.loading_floor", at) : Texts.Of("session.loading_tape")).Shown, s.Name);
        ReplayOverlay.Show(s);
        // 0.21.1: a session busy for long says where it is (WaitWatch).
        ((SceneTree)Engine.GetMainLoop()).ProcessFrame += s.WatchFrame;
        string target = floor?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? SeekTargets.Start;
        // A point inside the room: the checkpoint before its decision, then the replay to it (StepBack.GoTo).
        if (floor is int tf && turn == 1 && rooms.FirstOrDefault(r => r.Floor == tf) is { FightInRoom: true }) point = Point.Fight;
        if (floor is int pf && point != Point.Room && laterTurn == null && s.PlanPoint(pf, point) is { } plan) target = "#" + plan.Checkpoint;
        if (floor is int ff && laterTurn is int lt && rooms.FirstOrDefault(r => r.Floor == ff) is { } room && s.FightOf(room) is { } fight
            && fight.TurnStart(lt) is int turnTarget
            && StepBack.GoTo(tape, turnTarget, "turn-load", "overlay-turn", $"turn {lt} of floor {ff}'s fight") is { } turnPlan)
            target = "#" + turnPlan.Checkpoint;
        else if (point == Point.Room) s.LiftAtFight(floor);
        TaskHelper.RunSafely(s.DriveAsync(target));
        return s;
    }

    // ---------------------------------------------------------------- what the overlay asks for

    /// <summary>
    /// Step: one decision, counted only while the replay waits at one (or is stuck there). A press while it is still
    /// performing the last (a room's wait, a fast-forward) only stops Play: the replay stops at the next decision. Before
    /// 0.33.3 each such press was kept, and the replay then ran that many decisions at once (the user's UKZK8EKNGQ67
    /// floor 4 merchant, pressing Step during a 15 s wait).
    /// </summary>
    public void Step()
    {
        if (Ended || TakenOver) return;
        TakeOverPending = false;
        Playing = false;
        if (Controller is { PausedAt: not null } && _steps == 0) _steps++;
        Notice = null;
        Raise();
    }

    public void TogglePlay() { if (Ended || TakenOver) return; TakeOverPending = false; Playing = !Playing; _lastGo = 0; _tempo = null; RunTimer.StopRunOn(); Notice = null; Raise(); }

    public void Pause() { Playing = false; _tempo = null; RunTimer.StopRunOn(); Raise(); }

    /// <summary>Moves of the player's own the input guard refused (<see cref="ReplayInputGuard"/>).</summary>
    public int RefusedCount { get; private set; }

    /// <summary>The input guard refused a move of the player's own: say why in the overlay.</summary>
    internal void Refused(UiText why)
    {
        RefusedCount++;
        Notice = why;
        Raise();
    }

    // ---------------------------------------------------------------- take over (docs/TAKE-OVER.md)

    /// <summary>Take over was pressed: the player's next own move ends the replay and the run is theirs.</summary>
    public bool TakeOverPending { get; private set; }

    /// <summary>The run was handed to the player: the replay is over, the run goes on until the main menu.</summary>
    public bool TakenOver { get; private set; }

    /// <summary>Why Take over cannot be pressed now, or null when it can.</summary>
    public UiText? CannotTakeOver =>
        Ended || TakenOver ? Texts.Of("takeover.over")
        : Busy != null ? Texts.Of("takeover.wait")
        : Controller is not { } c ? Texts.Of("takeover.not_started")
        : c.PausedAt == null && !c.AtEnd ? Texts.Of("takeover.pause_first")
        : c.ClosesForTakeOver ? null
        : c.CannotTakeOver;

    public bool CanTakeOver => CannotTakeOver == null;

    /// <summary>Take over: the replay stays paused, and the player's next own move hands the run over (Resume replay goes back).</summary>
    public void TakeOver()
    {
        if (CannotTakeOver is { } why) { Notice = why; Raise(); return; }
        Playing = false;
        _steps = 0;
        TakeOverPending = true;
        Notice = null;
        ModEntry.Log("overlay: Take over pressed; the player's next move ends the replay");
        Raise();
    }

    /// <summary>Resume replay: Take over is called off, the replay keeps the run.</summary>
    public void ResumeReplay()
    {
        if (!TakeOverPending) return;
        TakeOverPending = false;
        ModEntry.Log("overlay: Take over called off (Resume replay)");
        Raise();
    }

    /// <summary>
    /// The player's first own move after Take over (<see cref="ReplayInputGuard"/>), before it runs: the replay ends, the
    /// run is the player's, and Cairn Recorder, if its record_take_over is on, records it as a branch of the tape. False when the run could not be
    /// handed over here (then the guard refuses the move as before). At the tape's end Take over need not be pressed (0.36.0):
    /// nothing of the replay is left, so the first own move takes the run over, in co-op too.
    /// </summary>
    internal bool HandOff(string move)
    {
        if (TakenOver || Ended || Controller is not { } c || !TakeOverPending && !c.EndSettled) return false;
        // The game still finishing the replay's last move: Take over stays armed and the move is refused for now.
        if (c.CannotTakeOver is { } why) { if (why != ReplayController.StillFinishingNote) TakeOverPending = false; Notice = why; Raise(); return false; }
        TakeOverPending = false;
        TakenOver = true;
        Playing = false;
        FastOff();
        DisarmLift();
        StepBack.Interactive = false;
        StepBack.ForgetTarget();
        StepBack.NewTape();
        FightCopies.Clear();
        PlaybackStatus.Driving = false;
        c.HandOff($"{ReplayController.TakeOverReason} ({move})", stop: true);
        LoadingScreen.Hide();
        DrawingOff.EndAll("the run was taken over");
        ReplayOverlay.Hide();
        Notice = Texts.Of(PlaybackStatus.Recorded ? "session.yours_recorded" : "session.yours");
        ModEntry.Log($"replay of {Name} handed over to the player at their move \"{move}\"; the run is not saved");
        Raise();
        return true;
    }

    public void Skip() { if (Controller?.Stuck != null) { _skip = true; Raise(); } }

    /// <summary>
    /// Back: Play stops, and the replay goes to the previous decision and waits there. While a step runs (Play under way)
    /// the Back is made at the next wait, with the game idle, so it undoes the step that ran. Before 0.34.4 the button was
    /// off while a step ran, and during Play nearly every press was lost with the replay playing on.
    /// </summary>
    public void Back()
    {
        if (Ended || TakenOver || !CanBack) return;
        TakeOverPending = false;
        Pause();
        _steps = 0;
        _back = true;
        // Busy until the Back is made: no other command gets in between, and further presses while it runs are not kept.
        Busy = Texts.Of("session.going_back");
        Notice = null;
        HurryStep(cover: true);
        Raise();
    }

    /// <summary>A Back or a seek asked for while a step runs is made when the step is done: the rest of it (an enemies'
    /// turn took 2 to 5 s at the player's speed) runs fast, under a Back's still (a seek has its loading screen).</summary>
    private void HurryStep(bool cover)
    {
        if (Controller is not { PausedAt: null, AtEnd: false }) return;
        if (cover) ScreenCover.Show();
        FastOn();
    }

    /// <summary>Back can be asked for: a replay runs or waits (at a decision, stuck, at the tape's end) and nothing else is under way.</summary>
    public bool CanBack => Busy == null && Live;

    /// <summary>A replay is there to take a command: it has not stopped for good, and a gap's load is not under way.</summary>
    private bool Live => Controller is { IsStopped: false, Finished: false };

    /// <summary>A Back, a turn seek, a seek or a seat switch is asked for and leaves the next wait at once: that wait need
    /// not open the map or a card reward first (<see cref="ReplayController.UiGateAsync"/>).</summary>
    internal bool LeavesNextWait => _back || _turn != null || _seekFloor != null || _seekPoint != null || _watchAs != null;

    public bool CanSkip => Controller?.Stuck != null;

    /// <summary>The points a seek to <paramref name="room"/> can land on, the room's start first.</summary>
    public static IReadOnlyList<Point> PointsOf(RoomGlyph room)
    {
        var points = new List<Point>();
        if (!room.Seekable) return points;
        points.Add(Point.Room);
        if (room.FightInRoom) points.Add(Point.Fight);
        if (room.FightEnd != null && room.RewardsDecided) points.Add(Point.Rewards);
        return points;
    }

    public static string Describe(Point point, RoomGlyph room) => point switch
    {
        Point.Fight => Texts.Get("point.fight"),
        Point.Rewards => Texts.Get("point.end"), // the fight's end: its rewards, or the event going on (0.20.4, the user's word)
        _ => room.FightInRoom || room.RoomType == "event" ? Texts.Get("point.event") : room.FightEnd != null ? Texts.Get("point.fight") : Texts.Get("point.room"),
    };

    /// <summary>The decision a seek to <paramref name="point"/> of <paramref name="floor"/> waits at: the first after the
    /// fight's start or end. Null for the room's start (its checkpoint) or when the tape has none.</summary>
    internal int? TargetOf(int floor, Point point)
    {
        var room = Rooms.FirstOrDefault(r => r.Floor == floor);
        long? after = point switch { Point.Fight => room?.FightStart, Point.Rewards => room?.FightEnd, _ => null };
        if (after is not long a) return null;
        _lookup ??= Lookup();
        return _lookup.Steps.FirstOrDefault(st => st.IsDecision && st.Record.Index > a)?.Record.Index;
    }

    private ReplayScript Lookup() => ScriptOf(Tape);

    /// <summary>The whole tape's script, as a replay from its start sees it (co-op: the watched seat's, SeatChoice).</summary>
    public static ReplayScript ScriptOf(PlaybackTape tape)
    {
        var records = tape.Tape.Records.Where(x => !x.Superseded).Select(TapeRecord.From).ToList();
        var first = tape.RoomCheckpoints.OrderBy(c => c.Record).FirstOrDefault();
        var players = tape.Multiplayer && first != null ? SaveFacts.FromSaveJson(tape.Load(first).SaveJson).Players.Select(p => p.NetId).ToList() : null;
        return SeatChoice.Script(tape, records, players);
    }

    /// <summary>Plans a seek to a point inside the room (<see cref="StepBack.GoTo"/>); null when it cannot be reached.</summary>
    private StepBack.Reload? PlanPoint(int floor, Point point)
    {
        if (TargetOf(floor, point) is not int target) return null;
        return StepBack.GoTo(Tape, target, point == Point.Fight ? "seek-fight" : "seek-rewards");
    }

    /// <summary>Loads <paramref name="floor"/>'s room checkpoint, paused at its first decision; or, for a fight's start or
    /// its rewards, the checkpoint before that decision and the replay to it.</summary>
    public void SeekTo(int floor, Point point = Point.Room)
    {
        if (Ended || TakenOver || Busy != null || Tape.FindRoom(floor) == null) return;
        TakeOverPending = false;
        if (point != Point.Room && TargetOf(floor, point) == null) { Notice = Texts.Of(point == Point.Fight ? "session.no_fight" : "session.no_rewards", floor); Raise(); return; }
        Playing = false;
        if (point == Point.Room) _seekFloor = floor;
        else _seekPoint = (floor, point);
        Busy = Texts.Of(point switch { Point.Fight => "session.loading_fight", Point.Rewards => "session.loading_end", _ => "session.loading_floor" }, floor);
        LoadingScreen.Show(Busy.Shown, Name);
        Notice = null;
        HurryStep(cover: false);
        // The replay stops at its next wait (a decision, a stuck step, the end), so the run is torn down with the game idle.
        Raise();
    }

    // ---------------------------------------------------------------- turns

    /// <summary>The tape's fights and the first decision of each of their turns (<see cref="FightTurns"/>).</summary>
    public IReadOnlyList<FightSpan> Fights => _fights ??= FightTurns.Of(_lookup ??= Lookup());

    /// <summary>The fight of <paramref name="room"/>'s floor, or null when it has none (or none with a turn).</summary>
    public FightSpan? FightOf(RoomGlyph room) =>
        room.FightStart is long start && Fights.FirstOrDefault(f => f.Start == start) is { Turns.Count: > 0 } fight ? fight : null;

    /// <summary>The fight the replay is in and its turn there (0 before turn 1), from the decision it waits at or is
    /// about to perform; null between fights.</summary>
    public (FightSpan Fight, int Turn)? CurrentTurn
    {
        get
        {
            if ((Controller?.PausedAt ?? Controller?.Current) is not { } step) return null;
            if (FightTurns.At(Fights, step.Record.Index) is not { } fight) return null;
            return (fight, fight.TurnOf(step.Record.Index));
        }
    }

    /// <summary>The first decision after <paramref name="fight"/>'s end: its rewards, or the event going on after an event's
    /// fight, or the room's exit. Null when the tape has none.</summary>
    public int? AfterFight(FightSpan fight)
    {
        if (_afterFight.TryGetValue(fight.Start, out var known)) return known;
        int? after = fight.End is int end ? (_lookup ??= Lookup()).Steps.FirstOrDefault(s => s.IsDecision && s.Record.Index > end)?.Record.Index : null;
        return _afterFight[fight.Start] = after;
    }

    private readonly Dictionary<int, int?> _afterFight = new();

    /// <summary>The fight whose end the replay waits right after (at its rewards, or where its event goes on), or null.</summary>
    private FightSpan? JustAfter(int here) => Fights.LastOrDefault(f => f.End is int e && e < here && AfterFight(f) == here);

    /// <summary>The overlay's previous-turn button goes to: the start of this turn when the replay waits after it, else
    /// the start of the turn before; right after a fight (its rewards), its last turn. Null when there is none, or the
    /// replay is at its end. While a step runs (Play), the start of the turn it is in, also from that turn's first step.</summary>
    public int? PreviousTurnTarget
    {
        get
        {
            if (!Live || Here is not { } step) return null;
            int here = step.Record.Index;
            if (FightTurns.At(Fights, here) is not { } fight) return JustAfter(here) is { Turns.Count: > 0 } before ? before.Turns[^1] : null;
            int turn = fight.TurnOf(here);
            if (turn == 0) return null;
            return fight.Turns[turn - 1] < here || Controller!.PausedAt == null ? fight.Turns[turn - 1] : fight.TurnStart(turn - 1);
        }
    }

    /// <summary>The decision the replay waits at, or the step it performs now; null at the tape's end.</summary>
    private ReplayStep? Here => Controller?.PausedAt ?? Controller?.Current;

    /// <summary>The overlay's next-turn button goes to: the start of the next turn of this fight; at its last turn, the
    /// first decision after the fight (0.20.3, the user's look: its rewards, or the event going on). Null otherwise.</summary>
    public int? NextTurnTarget
    {
        get
        {
            if (!Live || Here is not { } step || FightTurns.At(Fights, step.Record.Index) is not { } fight) return null;
            return fight.TurnStart(fight.TurnOf(step.Record.Index) + 1) ?? AfterFight(fight);
        }
    }

    /// <summary>A turn seek can be asked for: a replay runs or waits (while a step runs, the seek is made at the next
    /// wait, as a Back is), or could not start (then the seek loads), and nothing else is under way.</summary>
    public bool CanTurn => !Ended && !TakenOver && Busy == null && (Controller == null || Live);

    /// <summary>The previous-turn button: to the start of this turn, or of the one before; from a fight's rewards, its last turn.</summary>
    public void PreviousTurn()
    {
        if (PreviousTurnTarget is not int target || Here is not { } step) return;
        var fight = FightTurns.At(Fights, step.Record.Index) ?? JustAfter(step.Record.Index);
        if (fight != null) SeekRecord(fight, target);
    }

    /// <summary>The next-turn button: to the start of the next turn of this fight, or past its end.</summary>
    public void NextTurn()
    {
        if (NextTurnTarget is int target && CurrentTurn is { } at) SeekRecord(at.Fight, target);
    }

    /// <summary>
    /// A turn tick of the floor chooser: to the start of turn <paramref name="turn"/> of <paramref name="fight"/>. Turn 1
    /// from outside the fight is the fight's start (the room's start for a combat room, the Fight point in an event), as
    /// "Fight" was before 0.20.3: its opening effects are seen. Inside the fight it is a turn seek (a write-back).
    /// </summary>
    public void SeekTurn(FightSpan fight, int turn)
    {
        if (turn == 1 && CurrentTurn?.Fight != fight && Rooms.FirstOrDefault(r => r.FightStart == fight.Start) is { } room)
        {
            SeekTo(room.Floor, room.FightInRoom ? Point.Fight : Point.Room);
            return;
        }
        if (fight.TurnStart(turn) is int target) SeekRecord(fight, target);
    }

    private void SeekRecord(FightSpan fight, int target)
    {
        if (!CanTurn) return;
        TakeOverPending = false;
        bool past = fight.End is int end && target > end;
        int turn = fight.TurnOf(target);
        var what = past ? Texts.Of("session.the_fight_end", fight.Floor) : Texts.Of("session.the_turn", turn, fight.Floor);
        Pause();
        _steps = 0;
        _turn = (target, what);
        Busy = past ? Texts.Of("session.going_fight_end") : Texts.Of("session.going_turn", turn);
        Notice = null;
        HurryStep(cover: true);
        ModEntry.Log($"overlay: turn seek asked for: {what.English} (record #{target})");
        Raise();
    }

    /// <summary>The replay waits at <paramref name="step"/> and a turn seek was asked for: by a copy, forward, or a load
    /// (<see cref="StepBack.TurnAsync"/>).</summary>
    internal async Task<(ReplayController.BackGate Gate, bool Forward)> TurnAsync(ReplayController rc, ReplayStep step)
    {
        var (target, what) = _turn!.Value;
        _turn = null;
        FastOn();
        var r = await StepBack.TurnAsync(rc, step, target, what.English);
        if (r.Gate == ReplayController.BackGate.Go && !r.Forward)
        {
            FastOff();
            _ = TaskHelper.RunSafely(ScreenCover.HideAsync());
            Busy = null;
            Raise();
        }
        else if (r.Gate == ReplayController.BackGate.Reload && rc.PendingReload is { } reload)
        {
            long? floor = Tape.Index.Checkpoints.FirstOrDefault(c => c.Record == reload.Checkpoint)?.Floor;
            Busy = Texts.Of("session.going_to_floor", what, floor?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "");
            // Another room: the whole loading screen, as a seek to a floor; within the room a Back's small reel.
            if (reload.Path.Contains("room", StringComparison.Ordinal) && !reload.Path.Contains("in-room", StringComparison.Ordinal)) LoadingScreen.Show(Busy.Shown, Name);
            else LoadingScreen.ShowSmall();
        }
        return r;
    }

    /// <summary>A turn seek with no replay waiting (it could not start, or stopped): the checkpoint before the turn's
    /// first decision loaded and the replay to it.</summary>
    private async Task<SeekResult> TurnLoadAsync()
    {
        var (target, what) = _turn!.Value;
        _turn = null;
        if (StepBack.GoTo(Tape, target, "turn-load", "overlay-turn", what.English) is not { } plan)
            return new SeekResult { Result = "refused", Detail = $"no checkpoint before record #{target}" };
        Busy = Texts.Of("session.going_to", what);
        LoadingScreen.Show(Busy.Shown, Name);
        FastOn();
        try { return await StepBack.ReloadAsync(TapeCopy, plan, CheckRun.MakeReplay(TapeCopy, this)); }
        catch (Exception ex)
        {
            ModEntry.LogError(ex.ToString());
            StepBack.ForgetTarget();
            return new SeekResult { Result = "refused", Detail = ex.Message };
        }
    }

    // ---------------------------------------------------------------- the watched seat (docs/SEAT-CHOICE.md)

    private (int Player, int Here)? _watchAs;

    /// <summary>Co-op: the run's player count (the seats the overlay offers), 0 for a single-player tape.</summary>
    public int Seats => WholeScript.IsCoop ? WholeScript.PlayerIds.Count : 0;

    /// <summary>Co-op: the number of the player watched now (1 for the first slot), 0 for a single-player tape.</summary>
    public int WatchedPlayer => WholeScript.LocalPlayerId is ulong me ? WholeScript.SlotOf(me) + 1 : 0;

    /// <summary>Co-op: the number of the player who recorded the tape, 0 for a single-player tape.</summary>
    public int RecordingPlayer => WholeScript.IsCoop && WholeScript.RecordingPlayerId is ulong r ? WholeScript.SlotOf(r) + 1 : 0;

    /// <summary>The watched seat can be switched: a co-op tape, the replay waiting at a decision, nothing under way.</summary>
    public bool CanWatch => Seats > 1 && !Ended && !TakenOver && Busy == null && Controller is { PausedAt: not null };

    /// <summary>
    /// The overlay's seat buttons: the run goes on as player <paramref name="player"/> from the decision the replay waits
    /// at. The game builds its run screens (the hand, the top bar, the deck, the map's marker, the rewards) around the
    /// local player as a room loads, so the switch is a load at this point with that seat local: the latest checkpoint
    /// before the decision (the whole multiplayer save), then the replay to it as a Back's load does
    /// (<see cref="StepBack.GoTo"/>). The replay does not start over; every later seek and Back keeps the seat.
    /// </summary>
    public void WatchAs(int player)
    {
        if (!CanWatch || player < 1 || player > Seats || player == WatchedPlayer) return;
        TakeOverPending = false;
        Playing = false;
        _watchAs = (player, Controller!.PausedAt!.Record.Index);
        Busy = Texts.Of("session.watching", player);
        Notice = null;
        ModEntry.Log($"overlay: watch as player {player} asked for at record #{_watchAs.Value.Here}");
        Raise();
    }

    /// <summary>The switch asked for: the seat chosen, then the load at the decision the replay waited at.</summary>
    private async Task<SeekResult> WatchAsAsync()
    {
        var (player, here) = _watchAs!.Value;
        _watchAs = null;
        SeatChoice.Player = player;
        // The whole tape's script is the new seat's: its decisions are not the old seat's (the recording player's own
        // claims and purchases become teammate's messages, the watched player's become screens).
        _lookup = null;
        _fights = null;
        _afterFight.Clear();
        StepBack.NewTape();
        FightCopies.Clear();
        RunHistoryTapes.Watched(player);
        // The new seat's first decision from the step the replay waited at, in script order (record numbers can
        // differ from it); by record number when that step is not in it.
        var steps = WholeScript.Steps;
        int from = steps.ToList().FindIndex(s => s.Record.Index == here);
        int? target = (from >= 0 ? steps.Skip(from) : steps.Where(s => s.Record.Index >= here)).FirstOrDefault(s => s.IsDecision)?.Record.Index;
        string what = $"player {player}'s view at record #{here}";
        if (target is not int t || StepBack.GoTo(Tape, t, "seat-load", "overlay-seat", what) is not { } plan)
        {
            Notice = Texts.Of("session.watching_from_start", player);
            return await LoadAsync("#" + Tape.FindRoom(Floor)!.Record, Floor);
        }
        ModEntry.Log($"overlay: watching as player {player}: checkpoint #{plan.Checkpoint}, then the replay to record #{t}");
        // A Back's still over the load and the replay to the decision, as a Back by load has (0.31.5: the switch showed
        // only the small reel, which keeps drawing, so the fast-forward was seen: the hand dealt, the merchant hurrying).
        ScreenCover.Show();
        LoadingScreen.ShowSmall();
        FastOn();
        try { return await StepBack.ReloadAsync(TapeCopy, plan, CheckRun.MakeReplay(TapeCopy, this)); }
        catch (Exception ex)
        {
            ModEntry.LogError(ex.ToString());
            StepBack.ForgetTarget();
            return new SeekResult { Result = "refused", Detail = ex.Message };
        }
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
        TakeOverPending = false;
        Busy = Texts.Of(TakenOver ? "session.leaving_run" : "session.leaving_replay");
        LoadingScreen.Show(Busy.Shown);
        Controller?.Stop("quit from the overlay");
        Raise();
    }

    // ---------------------------------------------------------------- the replay's side

    /// <summary>The replay waits at a decision (or a stuck step, or the tape's end) and asks what to do.</summary>
    internal Command Next(ReplayController rc, bool stuck)
    {
        if (_seekFloor is int seek) { rc.Stop($"seek to floor {seek} from the overlay"); return Command.Wait; }
        if (_seekPoint is { } sp) { rc.Stop($"seek to floor {sp.Floor}'s {sp.Point} from the overlay"); return Command.Wait; }
        if (_watchAs is { } wa) { rc.Stop($"watch as player {wa.Player} from the overlay"); return Command.Wait; }
        if (_turn != null) return Command.Turn;
        if (_back) { _back = false; return Command.Back; } // still fast, and busy (BackAsync ends both when it goes nowhere)
        if (FastForward) FastOff();
        if (Busy != null) { Busy = null; Raise(); }
        // The run is up and the replay waits: the loading screen (or a Back's reel) comes off.
        if (LoadingScreen.Shown) LoadingScreen.Hide();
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
        if (_steps > 0) { _steps--; _lastGo = now; _tempo = null; RunTimer.StopRunOn(); return Command.Go; }
        // The game gets a frame between two decisions, however late the next one is. A shop purchase that takes the game longer than the
        // speed's wait made each next one due at once, so a big shop ran in one frame (0.59.5, 6GZD7XRM1MAU floor 22 at 16/s: 12 GB).
        ulong frame = Engine.GetProcessFrames();
        if (Playing && frame == _lastGoFrame) return Command.Wait;
        if (Playing && RecordedTempo && rc.PausedAt is { } at)
        {
            // Recorded tempo: from the last Go (or from Play), as long as the player took before this decision.
            if (_lastGo == 0) _lastGo = now;
            var wait = TempoFor(rc, at.Record.Index);
            if (now - _lastGo < (ulong)wait.WaitMs) return Command.Wait;
            _lastGo = now;
            _lastGoFrame = frame;
            _tempo = null;
            return Command.Go;
        }
        if (Playing && now - _lastGo >= (ulong)(1000 / Math.Max(SpeedScale.Min, Speed))) { _lastGo = now; _lastGoFrame = frame; return Command.Go; }
        return Command.Wait;
    }

    /// <summary>The overlay's Back, from the decision <paramref name="step"/> the replay waits at to the one before it.</summary>
    internal async Task<ReplayController.BackGate> BackAsync(ReplayController rc, ReplayStep step)
    {
        Busy = Texts.Of("session.going_back");
        Raise();
        FastOn();
        var gate = await StepBack.UserBackAsync(rc, step);
        if (gate == ReplayController.BackGate.Go)
        {
            FastOff();
            Busy = null;
            _ = TaskHelper.RunSafely(ScreenCover.HideAsync());
            Notice = Texts.Of("session.first_decision");
            Raise();
        }
        else if (gate == ReplayController.BackGate.Reload && rc.PendingReload is { } reload)
        {
            Busy = Texts.Of("session.going_back_floor", Tape.Index.Checkpoints.FirstOrDefault(c => c.Record == reload.Checkpoint)?.Floor.ToString() ?? "");
            LoadingScreen.ShowSmall();
        }
        return gate;
    }

    // ---------------------------------------------------------------- the loop

    private async Task DriveAsync(string target)
    {
        FastOn();
        Busy = Texts.Of("session.loading_tape");
        Raise();
        SeekResult r;
        try { r = await Seek.RunAsync(TapeCopy, target, ModEntry.Log, CheckRun.MakeReplay(TapeCopy, this)); }
        catch (Exception ex) { r = new SeekResult { Result = "refused", Detail = ex.Message }; ModEntry.LogError(ex.ToString()); }
        while (!_quit)
        {
            if (r.Replay is not { } replay || r.Result != "clean")
            {
                r.Replay?.Stop($"the load was {r.Result}");
                StepBack.ForgetTarget();
                FastOff();
                Busy = null;
                _back = false;
                _ = TaskHelper.RunSafely(ScreenCover.HideAsync());
                _problem = Notice = Texts.Of("session.cannot_start", TapeText.Plain(r.Detail));
                LoadingScreen.Hide();
                Controller = null;
                // Nothing to go on from: no replay ran yet, or the failed load left no run to stand in. Back to the main menu, and
                // Run History says why (0.43.0; before, the panel stayed up over a screen with no way out).
                if (!_ran || RunManager.Instance.DebugOnlyGetState() == null || r.Result == "stuck")
                {
                    ModEntry.Log("replay: " + Notice.English + " Back to the main menu.");
                    RunHistoryTapes.Failed = Texts.Of("session.not_replayed", Name, TapeText.Plain(r.Detail));
                    break;
                }
                Raise();
                ModEntry.Log("replay: " + Notice.English);
                // Wait for a floor to seek to or Quit.
                while (!_quit && _seekFloor == null && _seekPoint == null && _turn == null) await NextFrameAsync();
                if (_quit) break;
                r = _turn != null ? await TurnLoadAsync() : _seekPoint != null ? await PointAsync() : await LoadAsync("#" + Tape.FindRoom(_seekFloor!.Value)!.Record, _seekFloor);
                continue;
            }
            Controller = replay;
            Raise();
            _ran = true;
            await replay.RunAsync();
            if (_quit) break;
            if (TakenOver)
            {
                // The player has the run: nothing more to drive. The session lasts until the main menu (Give Up, the run's
                // end), keeping the profile and the driven-run guards.
                Controller = null;
                Busy = null;
                Raise();
                while (!_quit) await NextFrameAsync();
                break;
            }
            if (replay.PendingReload is { } reload)
            {
                FastOn();
                r = await StepBack.ReloadAsync(TapeCopy, reload, CheckRun.MakeReplay(TapeCopy, this));
                continue;
            }
            if (_watchAs != null)
            {
                r = await WatchAsAsync();
                continue;
            }
            if (_seekPoint != null)
            {
                r = await PointAsync();
                continue;
            }
            if (_turn != null)
            {
                r = await TurnLoadAsync();
                continue;
            }
            if (_seekFloor is int floor)
            {
                r = await LoadAsync("#" + Tape.FindRoom(floor)!.Record, floor);
                continue;
            }
            if (replay.Finished && replay.GapCheckpoint is int gap)
            {
                Notice = Texts.Of("session.gap");
                LoadingScreen.Show(Texts.Get("session.gap_loading"), Name);
                r = await LoadAsync("#" + gap);
                continue;
            }
            // Stopped for good (a step the replay could not perform and nothing asked of it): wait for a seek or Quit.
            _problem = Notice = UiText.Raw(replay.Status);
            _back = false;
            Busy = null;
            FastOff();
            _ = TaskHelper.RunSafely(ScreenCover.HideAsync());
            LoadingScreen.Hide();
            Raise();
            while (!_quit && _seekFloor == null && _seekPoint == null && _turn == null) await NextFrameAsync();
        }
        FastOff();
        Controller = null;
        Raise();
        if (RunManager.Instance.DebugOnlyGetState() != null && NGame.Instance is { } game)
            await game.ReturnToMainMenu();
        else End("quit");
    }

    /// <summary>The seek to a point asked for: its checkpoint loaded, the replay on its way to the decision.</summary>
    private async Task<SeekResult> PointAsync()
    {
        var (floor, point) = _seekPoint!.Value;
        _seekPoint = null;
        if (PlanPoint(floor, point) is not { } plan) return await LoadAsync("#" + Tape.FindRoom(floor)!.Record);
        FastOn();
        try { return await StepBack.ReloadAsync(TapeCopy, plan, CheckRun.MakeReplay(TapeCopy, this)); }
        catch (Exception ex)
        {
            ModEntry.LogError(ex.ToString());
            StepBack.ForgetTarget();
            return new SeekResult { Result = "refused", Detail = ex.Message };
        }
    }

    private async Task<SeekResult> LoadAsync(string target, int? floor = null)
    {
        _seekFloor = null;
        LiftAtFight(floor);
        StepBack.ForgetTarget(); // a seek to a room start waits at its first decision, not at an older target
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
        DisarmLift();
        StepBack.Interactive = false;
        PlaybackStatus.Driving = false;
        PlaybackStatus.TakenOver = false;
        ReplayProgress.Guard.Release(why);
        SeatChoice.Player = null;
        LoadingScreen.Hide();
        DrawingOff.EndAll("the replay ended");
        ReplayOverlay.Hide();
        ((SceneTree)Engine.GetMainLoop()).ProcessFrame -= WatchFrame;
        if (Current == this) Current = null;
        ModEntry.Log($"replay of {Name} ended ({why})");
        Raise();
    }

    /// <summary>The main menu is ready: any replay from the overlay is over.</summary>
    public static void OnMainMenu() => Current?.End("back at the main menu");

    private bool _liftArmed;

    /// <summary>
    /// A seek to a fight room's start (a monster, elite or boss room, from its room checkpoint): the loading screen comes
    /// off and the seek's speed ends as the game sets the fight up (<c>CombatManager.CombatSetUp</c>), so its opening
    /// effects play at the player's speed under their eyes (0.18.9, the user's look: ER0ZY92QYFGU act 3, the Dazeds
    /// shuffled in and Twisted Funnel's poison were over before the screen lifted at the first decision). Not for a point
    /// inside a room, which replays decisions to it first.
    /// </summary>
    private void LiftAtFight(int? floor)
    {
        DisarmLift();
        var room = floor is int f ? Rooms.FirstOrDefault(r => r.Floor == f) : null;
        if (room == null || room.RoomType is not ("monster" or "elite" or "boss")) return;
        MegaCrit.Sts2.Core.Combat.CombatManager.Instance.CombatSetUp += OnFightSetUp;
        _liftArmed = true;
    }

    private void DisarmLift()
    {
        if (!_liftArmed) return;
        MegaCrit.Sts2.Core.Combat.CombatManager.Instance.CombatSetUp -= OnFightSetUp;
        _liftArmed = false;
    }

    private void OnFightSetUp(MegaCrit.Sts2.Core.Combat.CombatState _)
    {
        DisarmLift();
        if (Ended || _quit) return;
        FastOff();
        if (LoadingScreen.FullShown) LoadingScreen.Hide();
        ModEntry.Log("seek: the fight is set up; the loading screen comes off for its opening effects");
        Raise();
    }

    private void FastOn()
    {
        FastForward = true;
        FastSwitches.On = true;
        SoundOff.Begin(this);
        _fast ??= SeekSpeed.Current ?? new SeekSpeed();
    }

    private void FastOff()
    {
        if (!FastForward && _fast == null) return;
        FastForward = false;
        FastSwitches.On = false;
        SoundOff.End(this);
        _fast?.Dispose();
        _fast = null;
        if (!Ended) LeftoverCardVfx.AfterFastForward(); // a card transform's shine the fast-forward left frozen (0.20.3)
    }

    private void WatchFrame()
    {
        // Taken over: no replay to watch; the pause menu offers the game's Give Up only (the overlay is gone).
        if (TakenOver) { if (!Ended && !_quit) PauseMenuStop.Follow(Quit); return; }
        CombatScreen.RepeatLostUpdate();
        try { WaitWatch.Tick(this); }
        catch (Exception ex) { ModEntry.LogError("stall watch: " + ex.Message); }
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
