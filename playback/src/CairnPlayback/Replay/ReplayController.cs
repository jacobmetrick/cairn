using CairnPlayback.Core;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Models;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Game;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Game.Sync;
using MegaCrit.Sts2.Core.Runs;

namespace CairnPlayback;

/// <summary>
/// Replays a tape's meaning-level records after a seek (design 11.3 step 3): walks the <see cref="ReplayScript"/> from
/// the record after the checkpoint the seek loaded, performs inputs, hands recorded choices to the game, waits for the
/// actions the game issues by itself, compares every boundary with the game's state (<see cref="StateCheck"/>) and
/// every state checksum with the tape's (<see cref="ChecksumCheck"/>). Inputs are fired without waiting for them to
/// finish, because many of them only finish after a later choice record (an event option that opens a card grid, a
/// rest site Smith); progress is checked through the expected actions and boundaries that follow.
/// <para>
/// Ported from cairn-old-spgn <c>ReplayController</c> (c32aeabb), for the unattended check: it runs at full speed to
/// the end of the tape and stops at the first step it cannot perform. Left out, for later steps of design 11.3: the
/// overlay, pausing and stepping, take over, step back and its copies, viewing a co-op run as another seat than the
/// tape's (each seat's own tape is that seat's view), mod state and mod screens,
/// attention. Resumes (Session records, format spec 5.6): a continue, rollback or Session in place resets what a reload
/// resets (<see cref="ResumeReload"/>), the room entry a reload echoes is taken as the one the replay saw, and a gap ends
/// this replay at its checkpoint, which <see cref="CheckRun"/> loads to go on (<see cref="GapCheckpoint"/>). What SPGN
/// needed and a <c>.cairn</c> tape does not: the run plan,
/// the run-history and counter inference, choice-ID settling, cancelled-ID skipping by `action_cancelled` records (<see cref="SkipSpentActionIds"/> does it from the recorded IDs) and the engine's combat loads (a
/// checkpoint holds the save and its counters, design 5.3).
/// </para>
/// </summary>
internal sealed partial class ReplayController
{
    public static ReplayController? Active { get; private set; }

    private Dictionary<int, DecodedAction> _actions = new();
    private Dictionary<int, DecodedChoice> _choices = new();
    private Dictionary<int, DecodedMessage> _messages = new();
    private readonly HashSet<int> _sentMessages = new();
    private NetIdTable? _netIds;

    /// <summary>The decoded message of a record, to read; null when it does not decode.</summary>
    internal MegaCrit.Sts2.Core.Multiplayer.Serialization.INetMessage? MessageOf(NetMessageRecord record) => _messages.TryGetValue(record.Index, out var decoded) && decoded.Ok ? decoded.Message : null;

    /// <summary>
    /// The message to hand to the game, decoded anew when it was handed over before (0.50.16: a Back put the game back, and the
    /// replay goes over it again). The game keeps what a message holds: the card of a <c>RewardObtainedMessage</c> is the very
    /// one it puts into the buyer's deck, and a second time it "already has an owner".
    /// </summary>
    private MegaCrit.Sts2.Core.Multiplayer.Serialization.INetMessage MessageToSend(DecodedMessage decoded)
    {
        if (_sentMessages.Add(decoded.Record.Index) || _netIds == null) return decoded.Message!;
        using (new TapeIdScope(_netIds))
            return TapeDecoder.DecodeMessage(decoded.Record).Message ?? decoded.Message!;
    }
    /// <summary>Co-op: per teammate, the next choice ID not yet answered (see <see cref="TeammateChoiceAsync"/>).</summary>
    private readonly Dictionary<ulong, uint> _teammateChoices = new();
    /// <summary>Co-op: per player, how many of their actions the game resumed after a choice.</summary>
    private readonly Dictionary<ulong, int> _liveResumes = new();
    private readonly Dictionary<BoundaryType, int> _observedBoundaries = new();
    private readonly Dictionary<BoundaryType, int> _consumedBoundaries = new();
    private readonly List<string> _observedActions = new();
    private readonly List<ulong> _observedOwners = new();
    private int _observedActionCursor;
    private readonly ChoiceBroker _broker;
    private IDisposable? _selectorScope;
    private bool _stopped;

    /// <summary>The replay was stopped (a Back's load, a seek, Quit, a step it could not perform).</summary>
    internal bool IsStopped => _stopped;
    private ChecksumCheck? _checksums;
    private ActionExecutor? _executor;
    private ResumeReload? _resumeReload;
    private readonly ulong _startedMsec = Time.GetTicksMsec();

    public ReplayController(string tapePath, PlaybackTape tape, ReplayScript script)
    {
        TapePath = tapePath;
        Tape = tape;
        Script = script;
        Log = new ReplayLog(tapePath);
        _broker = new ChoiceBroker(() => CombatManager.Instance.DebugOnlyGetState(),
            r => Log.Line($"Choice request dropped unanswered ({r.Description}: " +
                $"{string.Join(", ", r.Options.Select(c => c.Id.Entry))}): it was asked in a combat that has ended, " +
                "which abandons it in the game; the recording made no choice for it"));
    }

    public string TapePath { get; }
    public PlaybackTape Tape { get; }
    public ReplayScript Script { get; }
    /// <summary>The seek's checkpoint carried the last fight's leftovers (key 6) and the load put them back, so the first
    /// checksum is not settled by a search (<see cref="CombatLeftovers"/>).</summary>
    public bool LeftoversFromCheckpoint { get; init; }
    public ReplayLog Log { get; }
    public int Cursor { get; private set; }
    public string Status { get; private set; } = "Starting";
    public string? Waiting { get; private set; }
    public List<Divergence> Divergences { get; } = new();
    public bool Finished { get; private set; }

    /// <summary>A pick on a mod's screen (kind 16) whose screen a later input opens; see <see cref="ModChoiceReplay.SettleAsync"/>.</summary>
    internal ModChoiceReplay.Held? HeldModChoice { get; set; }

    /// <summary>
    /// The replay reached a gap (a Session with key 42 = 2: the run was played elsewhere, its decisions are not on the
    /// tape): the record of the point-0 checkpoint after it, which the check loads to go on from there. The replay ends
    /// there, <see cref="Finished"/>, its results so far kept.
    /// </summary>
    public int? GapCheckpoint { get; private set; }

    /// <summary>Full speed: a check always; a replay from the overlay while it fast-forwards (a load, a Back on its way).</summary>
    public bool Seeking => Session?.FastForward ?? true;

    public ReplayStep? Current => Cursor < Script.Steps.Count ? Script.Steps[Cursor] : null;

    /// <summary>Index of the last tape record the replay performed, or -1 before the first.</summary>
    internal int LastPerformedRecordIndex => Cursor > 0 ? Script.Steps[Cursor - 1].Record.Index : -1;

    /// <summary>The decision the replay is at (the whole tape's numbering).</summary>
    public int CurrentDecision => Current?.Number ?? Script.DecisionCount;

    public double ElapsedSeconds => (Time.GetTicksMsec() - _startedMsec) / 1000.0;

    public ChecksumCheck? Checksums => _checksums;

    /// <summary>The recorded run's result (index claims key 1: 0 victory, 1 defeat, 2 abandoned), or null in progress.</summary>
    public long? RecordedResult => Tape.Index?.Claims?.GetInt(1);

    internal static Player? Me
    {
        get
        {
            var state = RunManager.Instance.DebugOnlyGetState();
            // In a co-op replay before the room names the local player: the replay host's own seat.
            return LocalContext.GetMe(state) ?? (ReplayHostService.Current is { } host ? state?.GetPlayer(host.NetId) : null);
        }
    }

    // ---------------------------------------------------------------- lifecycle

    /// <summary>
    /// Before the checkpoint loads: decodes the payloads, then listens to the game's events so the boundaries the load
    /// itself raises (the room entry, a fight's first turn) are seen.
    /// </summary>
    public void Prepare()
    {
        if (Active != null) throw new InvalidOperationException("A replay is already running.");
        MatchedMods.Use(Tape.Tape.Header);
        if (Script.IsCoop) PlayerNames.ForTape(Tape, Script.PlayerIds);
        var netIds = Tape.Tape.Header.GetText(110) is { Length: > 0 } table ? NetIdTable.Parse(table)
            : throw new InvalidDataException("the tape has no net-ID table (header key 110), so its payloads cannot be decoded");
        var (actions, choices) = TapeDecoder.DecodeAll(Script.Steps.Where(s => s.Role != StepRole.Discarded).Select(s => s.Record), netIds);
        _actions = actions.ToDictionary(a => a.Record.Index);
        _choices = choices.ToDictionary(c => c.Record.Index);
        int badActions = actions.Count(a => !a.Ok), badChoices = choices.Count(c => !c.Ok);
        Log.Line($"Decoded {actions.Count - badActions}/{actions.Count} actions and {choices.Count - badChoices}/{choices.Count} choices with this build's serializers.");
        foreach (var a in actions.Where(a => !a.Ok).Take(20)) Log.Line($"  #{a.Record.Index} {a.Record.TypeName}: {a.Error}");
        foreach (var c in choices.Where(c => !c.Ok).Take(20)) Log.Line($"  #{c.Record.Index} choice: {c.Error}");
        if (Script.IsCoop)
        {
            _netIds = netIds;
            var messages = TapeDecoder.DecodeMessages(Script.Steps.Where(s => s.Role != StepRole.Discarded).Select(s => s.Record), netIds);
            _messages = messages.ToDictionary(m => m.Record.Index);
            int badMessages = messages.Count(m => !m.Ok);
            Log.Line($"Co-op: replaying as {PlayerLabel(Script.LocalPlayerId!.Value)} of {Script.PlayerIds.Count}, the host of a lobby whose "
                + $"other players are the tape; decoded {messages.Count - badMessages}/{messages.Count} players' messages.");
            if (Script.ViewsAnotherPlayer)
                Log.Line($"Co-op: watched as {PlayerLabel(Script.LocalPlayerId!.Value)}, not the seat that recorded the tape; "
                    + $"{PlayerLabel(Script.RecordingPlayerId!.Value)}'s own decisions are sent as their messages (docs/SEAT-CHOICE.md).");
            CoopView.Reset();
            ResumeOrder.Reset();
            foreach (var m in messages.Where(m => !m.Ok).Take(20)) Log.Line($"  #{m.Record.Index} {m.Record.TypeName}: {m.Error}");
        }
        PrepareModState();
        TurnStartConsole.Reset();
        BackPrepare();
        Active = this;
        Hook();
    }

    /// <summary>The tape's mod state (kind 14, Boundary key 30); null when it has none.</summary>
    internal ModStateReplay? ModState { get; private set; }

    /// <summary>
    /// Mod state (E13 parts B and C), before the checkpoint loads: the mod build check (a tape from another game version or with other gameplay mods: <see cref="ModBuildGate"/>), then refuses a tape that keeps state of a mod this game has
    /// not loaded, and applies the first recorded mod config in memory (mods read their config when the run loads).
    /// </summary>
    private void PrepareModState()
    {
        foreach (string note in ModBuildGate.Require(Tape)) Log.Line(note);
        ModStateReplay.CheckMods(Script);
        var runParams = CborMap.From(Tape.Tape.Header.Get(5));
        var e10 = TapeModifierProps.ReadList(runParams.List(8), runParams.List(4)?.Count ?? 0);
        ModState = ModStateReplay.For(Script, e10);
        if (ModState is not { } modState) return;
        Log.Line($"Note: this tape keeps mod state: {modState.Records} ModState record(s), put back at their place by saved properties, "
            + $"and {modState.Digests} room-entry digest(s), checked against the replay.");
        if (modState.Excluded.Count > 0)
            Log.Line($"Note: the recorder left out the state of {string.Join(", ", modState.Excluded)} on purpose (its mod_state_exclude); not recorded, not applied and not in the digests.");
        if (modState.ConfigValues > 0 && modState.OtherSeatLine is { } otherSeat) Log.Line(otherSeat);
        else if (modState.ConfigValues > 0)
        {
            Log.Line($"Mod config on the tape ({modState.ConfigValues} value(s), declared or scanned), applied in memory for the replay:");
            foreach (string line in modState.ApplyConfigBeforeRun()) Log.Line(line);
        }
    }

    /// <summary>After the run is set up from the checkpoint and before its room loads: checks and the card selector.</summary>
    public void AfterSetUp()
    {
        _executor = RunManager.Instance.ActionExecutor;
        _executor.BeforeActionExecuted += OnBeforeActionExecuted;
        _checksums = new ChecksumCheck(this, Script);
        _checksums.Attach();
        _resumeReload = ResumeReload.For(Script);
        if (_resumeReload != null)
        {
            Log.Line($"The tape resumes {_resumeReload.Count} time(s) in what is replayed; the ID counters a reload resets are reset there.");
            // A teammate's choice IDs count again from 0 after a resume.
            _resumeReload.Reset += () => { foreach (var id in _teammateChoices.Keys.ToList()) _teammateChoices[id] = 0; };
        }
        // LocalContext names the player once the room loads; a single-player run has one.
        var player = Me ?? RunManager.Instance.DebugOnlyGetState()?.Players.SingleOrDefault()
            ?? throw new InvalidOperationException("No local player in the replay run.");
        // Co-op: each teammate's next choice ID is the checkpoint's (key 5, set by the load).
        if (Script.IsCoop && RunManager.Instance.DebugOnlyGetState() is { } run)
        {
            var ids = RunManager.Instance.PlayerChoiceSynchronizer.ChoiceIds;
            foreach (var p in run.Players)
            {
                int slot = run.GetPlayerSlotIndex(p);
                if (p.NetId != player.NetId) _teammateChoices[p.NetId] = slot >= 0 && slot < ids.Count ? ids[slot] : 0;
            }
        }
        // The local selector, not a per-player one: with a per-player selector the game reserves no choice ID, does
        // not pause the action for the choice (so no resume and no new action ID) and reports nothing, unlike the live
        // run. With the local selector it does all of that except the report, which ReplaySelector makes itself.
        _selectorScope = GameBuild.UseLocalSelector(new ReplaySelector(_broker, player));
        // A console command typed while the loaded fight's first turn was starting: the turn start is held for it, so before the room loads.
        TurnStartConsole.Arm(Script.Steps, Cursor);
    }

    /// <summary>Wall time and frames per kind of step (<c>Step timings</c> in the log).</summary>
    internal StepTimings Timings { get; } = new();

    /// <summary>The room move under way waits for a teammate's message this replay will not deliver any more.</summary>
    internal bool RoomMoveHeld { get; set; }

    /// <summary><see cref="RoomMoveHeld"/> of the replay stopped last.</summary>
    internal static bool LastRoomMoveHeld { get; private set; }

    public void Stop(string reason)
    {
        if (_stopped) return;
        LastRoomMoveHeld = RoomMoveHeld || AtLeavingMessageTheGameWaitsFor;
        _stopped = true;
        Status = $"Stopped: {reason}";
        Unhook();
        // After Unhook: a turn start held for a command goes on here, and a Back away from that command is no place to compare its checksum (0.50.12).
        TurnStartConsole.Reset();
        _selectorScope?.Dispose();
        _selectorScope = null;
        _broker.Clear();
        Log.Line($"Replay stopped: {reason}");
        foreach (string line in Timings.Lines()) Log.Line(line);
        Log.Flush();
        if (Active == this) Active = null;
    }

    // ---------------------------------------------------------------- game hooks

    private void Hook()
    {
        RunManager.Instance.RunStarted += OnRunStarted;
        RunManager.Instance.RoomEntered += OnRoomEntered;
        RunManager.Instance.RoomExited += OnRoomExited;
        RunManager.Instance.ActEntered += OnActEntered;
        CombatManager.Instance.CombatSetUp += OnCombatSetUp;
        CombatManager.Instance.CombatBegan += OnCombatBegan;
        // Subscribed before the combat screen subscribes (it does so per combat), so this runs first.
        CombatManager.Instance.CombatWon += OnCombatWon;
        CombatManager.Instance.CombatEnded += OnCombatEnded;
        CombatManager.Instance.TurnStarted += OnTurnStarted;
    }

    private void Unhook()
    {
        RunManager.Instance.RunStarted -= OnRunStarted;
        RunManager.Instance.RoomEntered -= OnRoomEntered;
        RunManager.Instance.RoomExited -= OnRoomExited;
        RunManager.Instance.ActEntered -= OnActEntered;
        CombatManager.Instance.CombatSetUp -= OnCombatSetUp;
        CombatManager.Instance.CombatBegan -= OnCombatBegan;
        CombatManager.Instance.CombatWon -= OnCombatWon;
        CombatManager.Instance.CombatEnded -= OnCombatEnded;
        CombatManager.Instance.TurnStarted -= OnTurnStarted;
        if (_executor != null) _executor.BeforeActionExecuted -= OnBeforeActionExecuted;
        _executor = null;
        if (_checksums is { HasRecords: true } checks) { checks.Detach(); Log.Line(checks.Summary()); }
    }

    private void OnRunStarted(RunState _) => Observe(BoundaryType.RunStart);
    private void OnRoomExited() { _enteredBeforeFirstTurn = null; Observe(BoundaryType.RoomExit); }
    private void OnActEntered() => Observe(BoundaryType.ActEnter);
    private void OnCombatSetUp(CombatState _)
    {
        _resumeReload?.OnCombatSetUp(Log.Line);
        _combatBegan = null;
        _firstTurnStarted = false;
        _combatSetUp = CaptureNow(nameof(BoundaryType.CombatStart));
        Observe(BoundaryType.CombatStart, _combatSetUp);
    }

    // A replay started from a save: the loaded combat room rolls its first enemy intents before it raises
    // RoomEntered, so the room entry's MonsterAi counter is one ahead of the recording's, every other value equal and the
    // combat start, every turn start and every state checksum after it matching (5GA605Z88E8V floor 2; the game's own
    // Continue of that save showed the same, 2026-12-02). So the first room entry of a loaded start also passes with the
    // state at combat set-up, before any intent.
    private StateSnapshot? _combatSetUp;
    private bool _loadedRoomEntered;

    // A combat room raises RoomEntered after it starts the combat's turn loop (CombatRoom.StartCombat). Under a
    // fast-forward (fast mode Instant) the first turn, with its draws and shuffles, can run before RoomEntered
    // (ER0ZY92QYFGU floor 38). So when the combat began before RoomEntered, the room entry also gets the state at
    // CombatBegan.
    private StateSnapshot? _combatBegan;
    private void OnCombatBegan(CombatState _)
    {
        _combatBegan = CaptureNow("combat began");
        if (_combatBegan != null)
            _enteredBeforeFirstTurn?.Alternatives.Add((_combatBegan, "the state when the combat began (the recording's first turn ran before the room-entered event)"));
    }

    // The other way round: the replay raised RoomEntered before the combat's first turn started, while the recording was
    // made with the game's waits instant (fast mode Instant or non-interactive mode: Cmd.Wait returns at once under
    // either), so its turn loop ran on into the first turn before the event. ER0ZY92QYFGU floor 38: the turn loop waits
    // after CombatBegan (the combat-start banner, Cmd.CustomScaledWait) only at the player's speed; then the first turn's
    // BeforeHandDraw puts Funerary Mask's three Souls into the draw pile at random places (three Shuffle draws), in the
    // recording before its room entry, in a replay at the player's speed after it. The game does the same things in the
    // same order either way; only where RoomEntered falls among them moves. Such a room entry also gets the state when the
    // combat began and at its first turn start, and its check waits for that turn start.
    private StateSnapshot? _enteredBeforeFirstTurn;
    private bool _firstTurnStarted = true;
    private void OnTurnStarted(CombatState _)
    {
        var snapshot = CaptureNow(nameof(BoundaryType.TurnStart));
        if (snapshot != null)
            _enteredBeforeFirstTurn?.Alternatives.Add((snapshot, "the state at the combat's first turn start (the recording's first turn ran before the room-entered event)"));
        _enteredBeforeFirstTurn = null;
        _firstTurnStarted = true;
        Observe(BoundaryType.TurnStart, snapshot);
    }
    private void OnRoomEntered()
    {
        // The event put back under its fight by an event fight's load (point 4, or the game's own for its end, point 2):
        // not a room entry of the recording's.
        if (EventFightLoad.EnteringBase) return;
        var snapshot = CaptureNow(nameof(BoundaryType.RoomEnter));
        bool combatRoom = RunManager.Instance.DebugOnlyGetState()?.CurrentRoom is MegaCrit.Sts2.Core.Rooms.CombatRoom;
        // Both may apply to a loaded combat room, and either may be the one that matches: a turn-1 relic that draws from
        // CombatCardGeneration before the hand (Ocarina) ran before the room-entered event, while the AfterRoomEntered
        // hooks' draws came before CombatBegan (2Q8ER2S6B9XM floor 46: only the CombatBegan state matches).
        if (snapshot != null && _combatBegan != null && combatRoom)
            snapshot.Alternatives.Add((_combatBegan, "the state when the combat began (the replay's first turn ran before the room-entered event)"));
        if (snapshot != null && Script.StartRecord != null && !_loadedRoomEntered && _combatSetUp != null && combatRoom)
            snapshot.Alternatives.Add((_combatSetUp, "the state at combat set-up (a loaded combat room rolls its first intents before the room-entered event)"));
        // A relic that acts before the combat begins and waits as it does (Tea of Discourtesy shuffles Dazed in): the recording,
        // at the player's speed, raised the event during that wait (0.50.0, floor 20 of sts2-envs' tour-events-2 on v0.111.1).
        else if (snapshot != null && _combatBegan != null && _combatSetUp != null && combatRoom)
            snapshot.Alternatives.Add((_combatSetUp, "the state at combat set-up (the replay's combat began before the room-entered event)"));
        _loadedRoomEntered = true;
        _enteredBeforeFirstTurn = snapshot != null && !_firstTurnStarted && combatRoom
            ? snapshot : null;
        _combatBegan = null;
        ModState?.OnRoomEntered();
        Observe(BoundaryType.RoomEnter, snapshot);
        BackRoomEntered();
    }

    // The recorders write a combat end at CombatEnded. Under fast mode Instant the combat screen rolls the rewards on
    // CombatWon, before CombatEnded, a combat's worth of Rewards RNG early (0VSKKWZQY9D2). So a won combat's end is
    // captured at CombatWon, which this handler sees first; a lost combat has none and is captured at CombatEnded.
    private StateSnapshot? _combatWon;
    private MegaCrit.Sts2.Core.Rooms.CombatRoom? _wonRoom, _endedByFallback;
    private ulong _wonAt;
    private void OnCombatWon(MegaCrit.Sts2.Core.Rooms.CombatRoom room)
    {
        _combatWon = CaptureNow("combat won");
        _wonRoom = room;
        _wonAt = Time.GetTicksMsec();
        TurnStartConsole.OnCombatWon();
    }

    private void OnCombatEnded(MegaCrit.Sts2.Core.Rooms.CombatRoom room)
    {
        _wonRoom = null;
        if (ReferenceEquals(room, _endedByFallback)) { _endedByFallback = null; return; }
        // A boss's rewards may be rolled inside CombatWon or later depending on the recording's speed setting
        // (9LJM56441HVB, U8212Q653QEF): a boss also gets the state at CombatEnded, and its combat end passes if either
        // matches.
        if (_combatWon != null && room.RoomType == MegaCrit.Sts2.Core.Rooms.RoomType.Boss)
        {
            if (CaptureNow("boss combat ended") is { } ended)
                _combatWon.Alternatives.Add((ended, "the state after the boss rewards were rolled (recorded under Fast speed)"));
        }
        Observe(BoundaryType.CombatEnd, _combatWon);
        _combatWon = null;
    }

    /// <summary>
    /// A fight an event starts without leaving the event (Battleworn Dummy) can be won without CombatEnded in a replay,
    /// while the recorders wrote a combat end there (9LJM56441HVB, ER0ZY92QYFGU). So while the replay waits for a combat
    /// end, a combat won a second ago and over since then counts as ended, with the CombatWon snapshot.
    /// </summary>
    private void EndWonCombatWithoutEndedEvent()
    {
        if (_wonRoom == null || Time.GetTicksMsec() - _wonAt < 1000 || CombatManager.Instance.IsInProgress) return;
        Log.Line($"Combat won with no CombatEnded from the game ({_wonRoom.Encounter?.Id}); counting its end from the win.");
        _endedByFallback = _wonRoom;
        _wonRoom = null;
        Observe(BoundaryType.CombatEnd, _combatWon);
        _combatWon = null;
    }


    private readonly Dictionary<BoundaryType, List<StateSnapshot?>> _snapshots = new();

    private StateSnapshot? CaptureNow(string where)
    {
        try { return StateSnapshot.Capture(RunManager.Instance.DebugOnlyGetState(), Me); }
        catch (Exception ex) { ModEntry.LogError($"Snapshot at {where} failed: {ex.Message}"); return null; }
    }

    private void Observe(BoundaryType type, StateSnapshot? captured = null)
    {
        _observedBoundaries[type] = _observedBoundaries.GetValueOrDefault(type) + 1;
        var snapshot = captured ?? CaptureNow(type.ToString());
        if (!_snapshots.TryGetValue(type, out var list)) _snapshots[type] = list = new List<StateSnapshot?>();
        list.Add(snapshot);
    }

    private StateSnapshot? _runEndSnapshot;

    /// <summary>Called from a prefix on <c>RunManager.OnEnded</c>: the state the recorders write as the run end.</summary>
    internal void ObserveRunEnd()
    {
        try { _runEndSnapshot ??= StateSnapshot.Capture(RunManager.Instance.DebugOnlyGetState(), Me); }
        catch (Exception ex) { ModEntry.LogError($"Snapshot at the run end failed: {ex.Message}"); }
    }

    private void OnBeforeActionExecuted(GameAction action)
    {
        if (_executor != null) NonInteractiveSwitch.BeforeAction(_executor, action);
        // An action paused for a player choice goes through the executor again when it resumes: not a new action. A hook's too:
        // the tape has its resume as any other's (0.39.1; not counted before, so every later action of a teammate waited 5 s).
        if (action.State == MegaCrit.Sts2.Core.Entities.Actions.GameActionState.ReadyToResumeExecuting)
        {
            _liveResumes[action.OwnerId] = _liveResumes.GetValueOrDefault(action.OwnerId) + 1;
            return;
        }
        string? name = null;
        try { name = action.ToNetAction().GetType().Name; }
        catch { /* Hook actions have no net form; the recorder writes them as aux hook_action. */ }
        if (name == null) return;
        _observedActions.Add(name);
        _observedOwners.Add(action.OwnerId);
    }

    // ---------------------------------------------------------------- main loop

    /// <summary>Runs the script to its end or to the first step it cannot perform.</summary>
    public async Task RunAsync()
    {
        Status = "Running";
        Log.Line($"Replaying from record #{(Script.StartRecord ?? -1) + 1} (decision {Script.DecisionsBefore + 1} of {Script.DecisionCount}).");
        if (Script.LoadSkipsActEntry && RunManager.Instance.DebugOnlyGetState() is { } enteredRun)
        {
            // The checkpoint was saved inside EnterAct, before Hook.AfterActEntered (ReplayScript.LoadSkipsActEntry).
            try
            {
                await MegaCrit.Sts2.Core.Hooks.Hook.AfterActEntered(enteredRun);
                Log.Line("Ran the act's entry hooks (AfterActEntered) the load skipped: the checkpoint was saved while the act was being entered.");
            }
            catch (Exception ex)
            {
                ModEntry.LogError($"AfterActEntered after the load failed: {ex}");
            }
        }
        BackRunStarts();
    again:
        while (!_stopped && Cursor < Script.Steps.Count)
        {
            var step = Script.Steps[Cursor];
            Waiting = null;
            if (step.Record is SessionRecord { IsGap: true } && step.Role != StepRole.Discarded && GapCheckpointAfter(Cursor) is { } gap)
            {
                GapCheckpoint = gap;
                Log.Line($"#{step.Record.Index}: a gap (the run was played elsewhere; its decisions are not on the tape): this replay ends here, and the check goes on from checkpoint #{gap}.");
                break;
            }
            // Back (design 11.4): copies, and the check's Backs, before each decision (Back/ReplayControllerBack.cs).
            if (step.IsDecision && StepBack.Enabled)
            {
                Timings.Begin();
                var gate = await BackGateAsync(step);
                Timings.End("Back gate (copies, and a check's Backs)");
                if (_stopped || gate == BackGate.Reload) break;
                if (gate == BackGate.Rewound) continue;
            }
            // A check's Take over (--cairn-check-takeover, Replay/ReplayControllerTakeOver.cs).
            if (step.IsDecision) CheckTakeOver(step);
            // The overlay (Replay/ReplayControllerUi.cs): paused, stepping or playing at its speed.
            if (Session != null && step.IsDecision)
            {
                var go = await UiGateAsync(step);
                if (_stopped || go == BackGate.Reload) break;
                if (go == BackGate.Rewound) continue;
            }
            bool ok;
            try
            {
                CombatReplaySwitch.Apply();
                _resumeReload?.BeforeRecord(step.Record.Index, Log.Line);
                _performing++;
                try
                {
                    await TurnStartConsole.BeforeStepAsync(this, Script.Steps, Cursor);
                    Timings.Begin();
                    ok = await ExecuteAsync(step);
                    Timings.End(step);
                }
                finally { _performing--; _performedUntil = Time.GetTicksMsec() + OwnMoveGraceMs; }
            }
            catch (Exception ex)
            {
                Diverge(step, "replayer error", $"{ex.GetType().Name}: {ex.Message}");
                ModEntry.LogError(ex.ToString());
                ok = false;
            }
            if (_stopped) break;
            if (!ok && Session != null && !_stopped)
            {
                // From the overlay a stuck step waits for Skip (or a Back, a seek, Quit) instead of ending the replay.
                var go = await UiStuckAsync(step);
                if (_stopped || go == BackGate.Reload) break;
                if (go == BackGate.Rewound) continue;
                ok = true;
            }
            if (!ok) { Stop($"stuck at step {step.Number}: {Waiting ?? "see the log"}"); break; }
            Cursor++;
        }
        if (!_stopped && HeldModChoice != null) await ModChoiceReplay.SettleAsync(this, null);
        // From the overlay the end of the tape waits too: a Back from there goes on in this replay.
        if (!_stopped && Session != null && GapCheckpoint == null && await UiAtEndAsync() == BackGate.Rewound) goto again;
        CombatReplaySwitch.Restore();
        if (_stopped) return;
        Finished = true;
        TurnStartConsole.Reset();
        Status = Divergences.Count == 0 ? "Finished with no divergence" : $"Finished with {Divergences.Count} divergence(s)";
        Waiting = null;
        Unhook();
        _selectorScope?.Dispose();
        _selectorScope = null;
        if (ModState?.Summary() is { } modStateSummary) Log.Line(modStateSummary);
        Log.Line(Status);
        foreach (string line in Timings.Lines()) Log.Line(line);
        Log.Flush();
        if (Active == this) Active = null;
    }

    private async Task<bool> ExecuteAsync(ReplayStep step)
    {
        // Kind 16: a pick held for a screen a later input opens must be answered before the replay goes past that input.
        if (step.Role is not (StepRole.Discarded or StepRole.ResumeEcho) && step.Record is not ModChoiceRecord
            && !await ModChoiceReplay.SettleAsync(this, step))
            return false;
        if (step.Role == StepRole.Input && step.Record is not ModChoiceRecord) await WaitForActEntryAsync(step);
        if (step.Role is StepRole.Input or StepRole.Choice && Script.IsTeammates(step.Record))
            return await TeammateInputAsync(step);
        switch (step.Role)
        {
            case StepRole.Info when ModState != null && TapeModState.From(step.Record) is { } recordedModState:
                return await ModState.ApplyAsync(this, step, recordedModState);
            case StepRole.Info when step.Record is SessionRecord session && Script.FightEndUndoneBy(session) is { } fightEnd
                                    && (Script.StartRecord is not { } start || start < fightEnd):
                await TakeUndoneCombatEndAsync(session, fightEnd);
                return true;
            case StepRole.Info when step.Record is ConsoleCommandRecord command:
                Log.Line($"#{step.Record.Index} step {step.Number}: {ConsoleReplay.Skipped(command)}");
                return true;
            case StepRole.Info when step.Record is RestOptionRecord rested && ReplayScript.OwnerOf(rested) is { } sleeper:
                await CoopView.AwaitRestOptionsDoneAsync(this, sleeper);
                return true;
            case StepRole.Info:
            case StepRole.Discarded:
                return true;
            case StepRole.ResumeEcho:
                if (step.Record is BoundaryRecord echo && echo.Type is { } echoType) await TakeEchoAsync(echo, echoType);
                return true;
            case StepRole.Checkpoint:
                return step.Record switch
                {
                    BoundaryRecord b => await CheckBoundaryAfterConsoleAsync(step, b),
                    AuxRecord { AuxType: AuxRecord.CrystalSphereBoard } board => await UiDriver.CheckCrystalSphereBoardAsync(this, step, board),
                    _ => true,
                };
            case StepRole.Expected:
                return await ExpectedAsync(step);
            case StepRole.Choice:
                return await ChoiceAsync(step);
            case StepRole.Input when step.Record is ModChoiceRecord modChoice:
                // Kind 16: the screen this answers is waiting, so NoScreenWaitingAsync must not run first.
                return await ModChoiceReplay.AnswerAsync(this, step, modChoice);
            case StepRole.Input:
                await CloseBranchGapAsync(step);
                if (!await NoScreenWaitingAsync(step)) return false;
                // Watching a seat that did not record the tape: that player's own messages are done on the screens.
                if (step.Record is NetMessageRecord own)
                    return await CoopView.PerformLocalMessageAsync(this, step, own, _messages.GetValueOrDefault(own.Index));
                return await InputAsync(step);
            default:
                return true;
        }
    }

    /// <summary>
    /// Waits until the act being entered has run its act-entered hooks (<see cref="ActEntry"/>), so an input is not
    /// performed before effects the recording player saw land first. A screen that waits for a pick ends the wait.
    /// </summary>
    private async Task WaitForActEntryAsync(ReplayStep step)
    {
        if (!ActEntry.InProgress) return;
        SetWaiting("Waiting for the act to be entered");
        if (!await WaitUntilAsync(() => !ActEntry.InProgress || ScreenAnswer.FindWaiting() != null, 20))
            Log.Line($"#{step.Record.Index} step {step.Number}: the act was still being entered after 20 s; going on.");
    }

    /// <summary>
    /// False, with a divergence, when a screen the replay does not answer waits on the top of the overlays for a result
    /// the tape has no choice for: performing the next input would close it. A screen that is closing gets two seconds.
    /// </summary>
    private async Task<bool> NoScreenWaitingAsync(ReplayStep step)
    {
        if (ScreenAnswer.FindWaiting() == null) return true;
        await WaitUntilAsync(() => ScreenAnswer.FindWaiting() == null, 2);
        if (ScreenAnswer.FindWaiting() is not { } screen) return true;
        Diverge(step, "mod screen", $"{screen.GetType().Name} is waiting for a choice the tape does not have "
            + $"({string.Join(", ", ScreenAnswer.PendingTasks(screen))}); the replay stops here rather than close it");
        return false;
    }

    // ---------------------------------------------------------------- boundaries

    /// <summary>The point-0 checkpoint a gap's Session at step <paramref name="cursor"/> is followed by (format spec 5.6).</summary>
    private int? GapCheckpointAfter(int cursor)
    {
        for (int i = cursor + 1; i < Script.Steps.Count; i++)
        {
            var r = Script.Steps[i].Record;
            if (r.KindValue == (int)RecordKind.Checkpoint) return r.Index;
            if (r is not ChecksumRecord) return null;
        }
        return null;
    }

    /// <summary>
    /// A room entry the game echoed while loading back in after a resume (<see cref="StepRole.ResumeEcho"/>). Its values
    /// are the reload's (a loaded combat room rolls its first intents before RoomEntered), so it is not compared. But
    /// the replay may have raised the same boundary itself: the room entry it performed before the resume (the reload
    /// went back to that room's entry, and the records in between are superseded), or the load a seek or a gap made of
    /// the point-0 checkpoint just before. That one is taken here, so the next boundary of its type is compared with
    /// the next one the game raises. A resume from a fight's end raises none in the replay: after a short wait (the game
    /// waits for the next input by then) the echo is passed over.
    /// </summary>
    private async Task TakeEchoAsync(BoundaryRecord echo, BoundaryType type)
    {
        int wanted = _consumedBoundaries.GetValueOrDefault(type) + 1;
        bool seen = await WaitUntilAsync(() => _observedBoundaries.GetValueOrDefault(type) >= wanted, EchoWaitSeconds, mayTimeOut: true);
        if (!seen) { Log.Line($"#{echo.Index}: {Describe(echo)} echoed by the resume; the replay raised none (passed over)."); return; }
        _consumedBoundaries[type] = wanted;
        Log.Line($"#{echo.Index}: {Describe(echo)} echoed by the resume: taken as the one the replay raised (not compared).");
    }

    private const double EchoWaitSeconds = 3;

    /// <summary>
    /// A reload back to a fight-end checkpoint (point 2) undid the fight's CombatEnd, written after that checkpoint
    /// (<see cref="ReplayScript.FightEndUndoneBy"/>): the tape has none, but this replay played the fight and raised it.
    /// It is taken here, not compared, so the next fight's CombatEnd is compared with the next one the game raises.
    /// Before 0.31.2 it was left over, and the next fight's end was compared with this fight's state (177V1Z0CN13T
    /// floor 7 against floor 5's: floor, HP, gold, deck and RNG all "wrong").
    /// </summary>
    private async Task TakeUndoneCombatEndAsync(SessionRecord session, int fightEnd)
    {
        const BoundaryType type = BoundaryType.CombatEnd;
        int wanted = _consumedBoundaries.GetValueOrDefault(type) + 1;
        SetWaiting($"Waiting for the fight's end undone by the resume at #{session.Index}");
        bool seen = await WaitUntilAsync(() =>
        {
            EndWonCombatWithoutEndedEvent();
            return _observedBoundaries.GetValueOrDefault(type) >= wanted;
        }, TimeoutFor(type));
        if (!seen) { Log.Line($"#{session.Index}: the resume went back to fight-end checkpoint #{fightEnd}, whose CombatEnd it undid; the replay raised none (passed over)."); return; }
        _consumedBoundaries[type] = wanted;
        Log.Line($"#{session.Index}: the resume went back to fight-end checkpoint #{fightEnd} and undid the fight's CombatEnd: the one the replay raised is taken (not compared).");
    }

    private async Task<bool> CheckBoundaryAsync(ReplayStep step, BoundaryRecord boundary)
    {
        if (boundary.Type is not { } type) return true;
        var (reached, snapshot) = await ReachBoundaryAsync(step, type, Describe(boundary));
        if (!reached) return false;
        if (type == BoundaryType.RoomEnter && ModState?.CheckRoomEntry(boundary, _consumedBoundaries[type] - 1) is { } modStateDiff)
            Diverge(step, Describe(boundary), modStateDiff, pause: false);
        if (snapshot == null) return true;
        // An abandon kills every player, so an abandoned tape's run end records 0 HP; the replay checks the run as it is.
        bool abandonedEnd = type == BoundaryType.RunEnd && RecordedResult == 2;
        Func<ulong, string>? label = Script.IsCoop ? PlayerLabel : null;
        var diffs = StateCheck.Compare(boundary, snapshot, label, abandonedEnd);
        // Given up right after a move: the player had seen its effects (an event option's gold), the replay may not have yet.
        if (diffs.Count > 0 && abandonedEnd)
            await WaitUntilAsync(() =>
            {
                if (StateSnapshot.Capture(RunManager.Instance.DebugOnlyGetState(), Me) is { } now) diffs = StateCheck.Compare(boundary, now, label, abandonedEnd);
                return diffs.Count == 0;
            }, 5);
        if (diffs.Count > 0 && type == BoundaryType.RoomEnter && ReferenceEquals(snapshot, _enteredBeforeFirstTurn))
        {
            SetWaiting($"Waiting for the combat's first turn after {Describe(boundary)}");
            // Not when that turn start is held for a command typed in it, which comes only after this check (0.50.12: 30 s).
            await WaitUntilAsync(() => !ReferenceEquals(snapshot, _enteredBeforeFirstTurn) || TurnStartConsole.Holding, TimeoutFor(BoundaryType.TurnStart));
        }
        if (diffs.Count > 0)
            foreach (var (other, note) in snapshot.Alternatives)
                if (StateCheck.Compare(boundary, other, label, abandonedEnd).Count == 0)
                {
                    Log.Line($"#{boundary.Index}: {Describe(boundary)} matches {note}.");
                    return true;
                }
        // Done here by others before the recording player came: in the recorded state already, maybe not yet in this one.
        if (diffs.Count > 0 && type == BoundaryType.RoomEnter && Script.AheadAt(step) is { Count: > 0 } ahead
            && StateCheck.Compare(boundary, snapshot, label, abandonedEnd, ahead).Count == 0)
        {
            Log.Line($"#{boundary.Index}: {Describe(boundary)} matches but for what was done here before the recording player came ({string.Join("; ", diffs)}); the next boundary compares it.");
            return true;
        }
        // A shop the game itself buys from as it is entered: how much each player had by then is the tape's.
        if (diffs.Count > 0 && type == BoundaryType.RoomEnter && Cairn.Mods.GameHas.ShopSync && Me is { } shopper
            && await AutomaticPurchases.EntryAsRecordedAsync(this, snapshot, Script.BoughtBeforeEntry(step, shopper.NetId), boundary.RunRng) is { } asRecorded
            && StateCheck.Compare(boundary, asRecorded, label, abandonedEnd).Count == 0)
        {
            Log.Line($"#{boundary.Index}: {Describe(boundary)} matches the state with as much bought by the game itself as in the recording ({string.Join("; ", diffs)}).");
            return true;
        }
        // A loaded fight, entered between two of its first rolls or combat-start relics: the recording's values
        // lie between the two states above.
        if (diffs.Count > 0 && type == BoundaryType.RoomEnter && snapshot.Alternatives.Count > 0 && snapshot.Alternatives.Any(a => ReferenceEquals(a.Snapshot, _combatSetUp))
            && StateCheck.Compare(boundary, snapshot.Between(_combatSetUp!, boundary), label, abandonedEnd).Count == 0)
        {
            Log.Line($"#{boundary.Index}: {Describe(boundary)} lies between the loaded fight's set-up and its room entry ({string.Join("; ", diffs)}).");
            return true;
        }
        foreach (string diff in diffs)
            Diverge(step, Describe(boundary), diff, pause: false);
        return true;
    }

    /// <summary>
    /// Waits until the game has raised the next boundary of this type and returns the state captured inside that event.
    /// The run end is captured once the run has ended (for a death or a win) or as it is now (abandoned or in progress).
    /// </summary>
    internal async Task<(bool Reached, StateSnapshot? Snapshot)> ReachBoundaryAsync(ReplayStep step, BoundaryType type, string description)
    {
        int wanted = _consumedBoundaries.GetValueOrDefault(type) + 1;
        bool played = RecordedResult is 0 or 1;
        if (type == BoundaryType.RunEnd && played)
        {
            SetWaiting($"Waiting for the game to reach {description}");
            if (!await WaitUntilAsync(() => GameBuild.HasRunEnded, TimeoutFor(type)))
            {
                Diverge(step, description, "the run did not end");
                return (false, null);
            }
        }
        else if (type != BoundaryType.RunEnd)
        {
            SetWaiting($"Waiting for the game to reach {description}");
            if (!await WaitUntilAsync(() =>
                {
                    if (type == BoundaryType.CombatEnd) EndWonCombatWithoutEndedEvent();
                    return _observedBoundaries.GetValueOrDefault(type) >= wanted;
                }, TimeoutFor(type)))
            {
                Diverge(step, description, "the game did not reach this point");
                return (false, null);
            }
        }
        _consumedBoundaries[type] = wanted;
        // After a win the game takes the players to 0 HP once the run has ended (0VSKKWZQY9D2): the run end is checked
        // as it was when RunManager.OnEnded ran, where the recorders write it.
        var snapshot = type == BoundaryType.RunEnd
            ? (played ? _runEndSnapshot : null) ?? StateSnapshot.Capture(RunManager.Instance.DebugOnlyGetState(), Me)
            : _snapshots.GetValueOrDefault(type)?.ElementAtOrDefault(wanted - 1);
        return (true, snapshot);
    }

    private static string Describe(BoundaryRecord b) =>
        $"{b.Type} floor {b.TotalFloor}" + (b.Room is { Length: > 0 } r ? $" {r}" : "") + (b.Data is { Length: > 0 } d ? $" {d}" : "");

    private static double TimeoutFor(BoundaryType type) => type switch
    {
        BoundaryType.TurnStart => 30,
        BoundaryType.CombatEnd => 30,
        _ => 20,
    };

    // ---------------------------------------------------------------- actions

    private void Issue(GameAction action)
    {
        _issuing++;
        try { RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue(action); }
        finally { _issuing--; }
    }

    private async Task<bool> ExpectedAsync(ReplayStep step)
    {
        // A teammate's Lord's Parasol purchases happen in their own shop; only the local shop is checked.
        if (step.Record is ShopBuyRecord teammates && Script.IsTeammates(teammates))
        {
            CoopView.TeammateBoughtByItself(this, step, teammates);
            return true;
        }
        // The claim of a reward that asked for a pick: taken now.
        if (step.Record is RewardClaimRecord { Skipped: false, Owner: { } taker }) await AwaitRewardTakenAsync(taker);
        if (step.Record is ShopBuyRecord buy) return await UiDriver.WaitForAutomaticPurchaseAsync(this, step, buy);
        if (step.Record is not ActionRecord record) return true;
        SetWaiting($"Waiting for the game to issue {record.TypeName}");
        if (await WaitForObservedActionAsync(step, record.TypeName, 8)) return true;
        // Fall back to issuing it ourselves, the way the game's own combat replay does.
        if (_actions.TryGetValue(record.Index, out var decoded) && decoded.Ok && Me is { } me)
        {
            Log.Line($"#{record.Index}: the game did not issue {record.TypeName} by itself; enqueuing the recorded one.");
            Issue(decoded.Action!.ToGameAction(me));
            if (await WaitForObservedActionAsync(step, record.TypeName, 10)) return true;
        }
        Diverge(step, record.TypeName, "the game never executed this action");
        return false;
    }

    /// <summary>The reward each player selected last, until it is taken.</summary>
    private readonly Dictionary<ulong, MegaCrit.Sts2.Core.Rewards.Reward> _openedRewards = new();

    internal void RewardOpened(ulong owner, MegaCrit.Sts2.Core.Rewards.Reward reward) => _openedRewards[owner] = reward;

    /// <summary>Teammates whose reward taken last asks them for a pick that is still to come on the tape: it is taken only then.</summary>
    private readonly HashSet<ulong> _rewardsAwaitingPick = new();

    /// <summary>
    /// A teammate's reward taken at <paramref name="step"/> is waited for, unless it asks for a pick (a relic that offers cards):
    /// that is a later record, perhaps with other players' moves before it, and the reward is waited for after it.
    /// </summary>
    internal async Task AwaitTeammatesRewardAsync(ReplayStep step, ulong owner)
    {
        if (Script.PickFollows(step, owner)) { _rewardsAwaitingPick.Add(owner); return; }
        _rewardsAwaitingPick.Remove(owner);
        await AwaitRewardTakenAsync(owner);
    }

    /// <summary>
    /// The reward <paramref name="owner"/> selected last is waited for until taken (at most 5 s): the game takes it after the
    /// pick, and what comes next must find it done (the room left at once, the card not in the deck yet; a Blitz merchant's
    /// second card reward opened over the first, UKZK8EKNGQ67 floor 4).
    /// </summary>
    internal async Task AwaitRewardTakenAsync(ulong owner)
    {
        if (!_openedRewards.Remove(owner, out var reward) || reward.SuccessfullySelected) return;
        string who = Script.IsCoop ? PlayerLabel(owner) : "the player";
        SetWaiting($"Waiting for {who}'s reward to be taken");
        if (!await WaitUntilAsync(() => reward.SuccessfullySelected, 5))
            Log.Line($"{who}'s {reward.GetType().Name} was not taken within 5 s; going on.");
    }

    private async Task<bool> InputAsync(ReplayStep step)
    {
        switch (step.Record)
        {
            case ActionRecord action:
                return await InputActionAsync(step, action);
            case AuxRecord { AuxType: AuxRecord.EventOption } when CoopView.IsLateVote(this, step):
                return true;
            case AuxRecord { AuxType: AuxRecord.EventOption } aux:
                return await UiDriver.ChooseEventOptionAsync(this, step, aux);
            case OpenedRecord opened:
                return await UiDriver.OpenAsync(this, step, opened);
            case AuxRecord { AuxType: AuxRecord.CrystalSphereClick } aux:
                return await UiDriver.CrystalSphereClickAsync(this, step, aux);
            case AuxRecord { AuxType: AuxRecord.EndTurn } aux:
                return await DirectEndTurnAsync(step, aux);
            case RewardClaimRecord claim:
                return await UiDriver.ClaimRewardAsync(this, step, claim);
            case ConsoleCommandRecord command:
                return await ConsoleReplay.IssueAsync(this, step, command);
            default:
                Diverge(step, step.Record.Describe(), "the replayer cannot perform this decision");
                return false;
        }
    }

    /// <summary>A co-op console command this game may not run (<see cref="ConsoleGate"/>): said, and never put in the game's queue.</summary>
    private bool IsBarredCommand(ReplayStep step, INetAction action)
    {
        if (action is not MegaCrit.Sts2.Core.DevConsole.NetConsoleCmdGameAction command || ConsoleGate.WhyNot(command.cmd) is not { } why) return false;
        ConsoleReplay.NotRun(this, step, command.cmd ?? "", why);
        return true;
    }

    private async Task<bool> InputActionAsync(ReplayStep step, ActionRecord record)
    {
        if (!_actions.TryGetValue(record.Index, out var decoded) || !decoded.Ok)
        {
            Diverge(step, record.TypeName, $"payload does not decode in this build: {decoded?.Error}");
            return false;
        }
        var me = Me;
        if (me == null) return false;
        var action = decoded.Action!;
        if (IsBarredCommand(step, action)) return true;
        SetWaiting($"Waiting until the game accepts {record.TypeName}");
        switch (action)
        {
            case NetVoteForMapCoordAction vote:
                await UiDriver.AdvanceToMapAsync(this);
                action = OnLiveMap(vote);
                break;
            // A console command that leaves the room (`room`), typed after the awards: the relics are obtained at their end.
            case MegaCrit.Sts2.Core.DevConsole.NetConsoleCmdGameAction:
            case NetPickRelicAction:
                await WaitForTreasureAwardsAsync(record.Index);
                break;
            case NetVoteToMoveToNextActAction:
            {
                // After an act boss, the rewards screen's proceed button casts this player's vote itself
                // (ActChangeSynchronizer). Sending the recorded one as well would be counted twice (0VSKKWZQY9D2).
                ulong mine = me.NetId;
                bool Voted() => FindObserved(nameof(NetVoteToMoveToNextActAction), mine) >= 0;
                await UiDriver.AdvanceToMapAsync(this, Voted);
                if (Voted() || await WaitUntilAsync(Voted, 2))
                {
                    Log.Line($"#{record.Index} step {step.Number}: {action} (cast by the proceed button)");
                    return await WaitForObservedActionAsync(step, record.TypeName, 10);
                }
                break;
            }
        }
        var gameAction = action.ToGameAction(me);
        if (gameAction.ActionType == GameActionType.CombatPlayPhaseOnly || action is NetEndPlayerTurnAction)
        {
            // Ending the turn disables the local player's actions until the undo re-enables them, so an undo cannot
            // wait for them to be enabled.
            bool undo = action is NetUndoEndPlayerTurnAction;
            if (!await WaitUntilAsync(() => PlayerCanAct(ignoreEndedTurn: undo), 30))
            {
                Diverge(step, record.TypeName, "combat never returned to the player's turn");
                return false;
            }
        }
        else if (!await WaitUntilAsync(() => !RunManager.Instance.ActionExecutor.IsRunning, 10))
        {
            Diverge(step, record.TypeName, "the game stayed busy");
            return false;
        }
        // A mod screen can open while the input was being prepared, so look again right before the action is issued.
        if (!await NoScreenWaitingAsync(step)) return false;
        BackBeforeFightAction(step);
        SkipSpentActionIds(step, record);
        Log.Line($"#{record.Index} step {step.Number}: {action}");
        Issue(gameAction);
        if (await WaitForObservedActionAsync(step, record.TypeName, 10)) return true;
        Diverge(step, record.TypeName, "the game did not execute it");
        return false;
    }

    /// <summary>Where the recorded party moved after the votes under way: the next recorded map move's room, or null.</summary>
    internal MapCoord? NextRecordedMove()
    {
        for (int i = Cursor; i < Script.Steps.Count; i++)
        {
            var s = Script.Steps[i];
            if (s.Role is StepRole.Discarded or StepRole.ResumeEcho || s.Record is not ActionRecord { TypeName: nameof(NetMoveToMapCoordAction) } move) continue;
            return _actions.TryGetValue(move.Index, out var decoded) && decoded is { Ok: true, Action: NetMoveToMapCoordAction to } ? to.destination : null;
        }
        return null;
    }

    /// <summary>The page a recorded message votes on in a shared event, or null when it is no vote.</summary>
    internal uint? SharedVotePage(NetMessageRecord message) =>
        _messages.TryGetValue(message.Index, out var decoded) && decoded.Ok
        && decoded.Message is MegaCrit.Sts2.Core.Multiplayer.Messages.Game.Sync.VotedForSharedEventOptionMessage vote ? vote.pageIndex : null;

    /// <summary>The option the recorded party's shared event took on <paramref name="page"/> after the votes under way, or null
    /// when the tape does not hold it (a host's tape from before Cairn Recorder 1.20.0).</summary>
    internal uint? NextRecordedSharedOption(uint page)
    {
        for (int i = Cursor; i < Script.Steps.Count; i++)
        {
            var s = Script.Steps[i];
            if (s.Role is StepRole.Discarded or StepRole.ResumeEcho) continue;
            if (s.Record is BoundaryRecord { Type: BoundaryType.RoomExit or BoundaryType.RoomEnter }) return null;
            if (s.Record is NetMessageRecord message && _messages.TryGetValue(message.Index, out var decoded) && decoded.Ok
                && decoded.Message is SharedEventOptionChosenMessage chosen && chosen.pageIndex == page)
                return chosen.optionIndex;
        }
        return null;
    }

    /// <summary>
    /// A recorded map vote, any player's, with the live map's generation count. The game counts the maps it generates from
    /// the run's start or load, so after a seek, a Back by load or a resume a vote can carry another count than the
    /// replay's; the game drops a vote with a lower count, and moves only once every player's vote has exactly its own.
    /// Until 0.36.0 only the watched player's vote was changed: in co-op a load in act 2 (the game's count 1, the tape's
    /// 2) left the teammate's vote uncounted, and each map move waited out 8 s (UKZK8EKNGQ67 floor 9). A vote for a map
    /// that was replaced before the party moved (its count lower than that of the last vote before the move) stays
    /// behind the live map, as it was: counted, it could move the party early.
    /// </summary>
    private NetVoteForMapCoordAction OnLiveMap(NetVoteForMapCoordAction vote)
    {
        if (vote.destination is not { } destination) return vote;
        int live = RunManager.Instance.MapSelectionSynchronizer.MapGenerationCount;
        int last = destination.mapGenerationCount;
        for (int i = Cursor + 1; i < Script.Steps.Count; i++)
        {
            var s = Script.Steps[i];
            if (s.Role is StepRole.Discarded or StepRole.ResumeEcho || s.Record is not ActionRecord later) continue;
            if (later.TypeName == nameof(NetMoveToMapCoordAction)) break;
            if (_actions.TryGetValue(later.Index, out var decoded) && decoded.Ok
                && decoded.Action is NetVoteForMapCoordAction { destination: { } next } other && other.source == vote.source)
                last = next.mapGenerationCount;
        }
        destination.mapGenerationCount = destination.mapGenerationCount < last ? live - 1 : live;
        vote.destination = destination;
        return vote;
    }

    /// <summary>
    /// An <c>end_turn</c> Aux (Cairn Recorder 1.14.0): the turn was ended by a direct <c>PlayerCmd.EndTurn</c> with no
    /// game action running, so no Action record holds it and no game action ID was spent. It is made the same way, once
    /// the player can act in the recorded turn. Tapes recorded while the game's AutoSlay or a tool drove the run end
    /// their turns so; before 1.14.0 they had no record there and the replay waited for the turn's end at the first turn.
    /// A turn already ended (a hook made the same call in the replay) is not ended twice: the call changes nothing then.
    /// </summary>
    private async Task<bool> DirectEndTurnAsync(ReplayStep step, AuxRecord aux)
    {
        var me = Me;
        if (me == null) return false;
        SetWaiting("Waiting until the game accepts the end of the turn");
        var combat = CombatManager.Instance;
        if (!await WaitUntilAsync(() => combat.IsPlayerReadyToEndTurn(me) || PlayerCanAct(), 30))
        {
            Diverge(step, "end turn", "combat never returned to the player's turn");
            return false;
        }
        if (combat.IsPlayerReadyToEndTurn(me))
        {
            Log.Line($"#{aux.Index} step {step.Number}: end turn (the turn has already ended)");
            return true;
        }
        int live = me.PlayerCombatState?.TurnNumber ?? 0;
        if (aux.OptionIndex is { } recorded && recorded != live)
        {
            Diverge(step, "end turn", $"recorded in turn {recorded}, the game is in turn {live}");
            return false;
        }
        if (!await NoScreenWaitingAsync(step)) return false;
        BackBeforeFightAction(step);
        bool canBackOut = aux.DataText != "cannot_back_out";
        Log.Line($"#{aux.Index} step {step.Number}: end turn {live} directly (can back out: {canBackOut})");
        _issuing++;
        try { PlayerCmd.EndTurn(me, canBackOut); }
        finally { _issuing--; }
        return true;
    }

    /// <summary>The largest gap of action IDs <see cref="SkipSpentActionIds"/> closes; a larger one is left to the checks.</summary>
    private const uint MaxSkippedActionIds = 8;

    /// <summary>
    /// Before an input action is issued with the game idle: when the tape's game action ID (Action key 6) is ahead of the
    /// game's next one, the recording's game spent the IDs between on actions the tape has no record of, so the replay
    /// moves its counter on to the recorded ID (only forward, at most <see cref="MaxSkippedActionIds"/>). A route-A
    /// re-record shows it: the old Playback skipped the IDs its source tape's game gave to actions it cancelled
    /// (`action_cancelled`), the new Recorder saw only the jump (L865GRZWSP5A: 77 and 78 before the discard #286, then
    /// every state checksum of the next fight differed). The old Playback's cancelled-ID skipping, from the recorded IDs
    /// alone; the next checkpoint's counters (key 5) say the same.
    /// </summary>
    private void SkipSpentActionIds(ReplayStep step, ActionRecord record)
    {
        if (record.GameActionId is not { } recorded || recorded <= 0 || recorded > uint.MaxValue) return;
        var queues = RunManager.Instance.ActionQueueSet;
        uint next = queues.NextActionId;
        if ((uint)recorded <= next || (uint)recorded - next > MaxSkippedActionIds) return;
        if (RunManager.Instance.ActionExecutor.IsRunning || GameQueues.QueuedActions().Any()) return;
        queues.FastForwardNextActionId((uint)recorded);
        Log.Line($"#{record.Index} step {step.Number}: action IDs {next}..{recorded - 1} skipped: the recording's game spent them on actions the tape has no record of");
    }

    internal static bool PlayerCanAct() => PlayerCanAct(ignoreEndedTurn: false);

    /// <param name="ignoreEndedTurn">For an undo of the end turn: the end turn disabled the local player's actions.</param>
    internal static bool PlayerCanAct(bool ignoreEndedTurn)
    {
        var cm = CombatManager.Instance;
        if (!cm.IsInProgress || cm.EndingPlayerTurnPhaseOne || cm.EndingPlayerTurnPhaseTwo) return false;
        if (cm.PlayerActionsDisabled && !ignoreEndedTurn) return false;
        var state = cm.DebugOnlyGetState();
        return state != null && state.CurrentSide == CombatSide.Player && !RunManager.Instance.ActionExecutor.IsRunning
            && Me is { } me && !AwaitingResume(me.NetId);
    }

    /// <summary>
    /// True while one of the player's actions is paused for a choice or has been resumed but not run again. The game
    /// drops any card that player plays meanwhile, so a card play waits for this to clear (0VSKKWZQY9D2 step 352).
    /// </summary>
    internal static bool AwaitingResume(ulong owner) =>
        GameQueues.QueuedActions().Any(a => a.OwnerId == owner
            && a.State is MegaCrit.Sts2.Core.Entities.Actions.GameActionState.GatheringPlayerChoice
                or MegaCrit.Sts2.Core.Entities.Actions.GameActionState.ReadyToResumeExecuting);

    /// <summary>Any player's action is paused for a choice or not yet run again after it (<see cref="AwaitingResume"/>).</summary>
    internal static bool AnyAwaitingChoice =>
        GameQueues.QueuedActions().Append(RunManager.Instance.ActionExecutor.CurrentlyRunningAction).Any(a => a?.State
            is MegaCrit.Sts2.Core.Entities.Actions.GameActionState.GatheringPlayerChoice
            or MegaCrit.Sts2.Core.Entities.Actions.GameActionState.ReadyToResumeExecuting);

    /// <summary>The first executed action not yet checked with this type and owner, or -1.</summary>
    private int FindObserved(string typeName, ulong owner)
    {
        for (int j = _observedActionCursor; j < _observedActions.Count; j++)
            if (_observedActions[j] == typeName && _observedOwners[j] == owner) return j;
        return -1;
    }

    /// <summary>Consumes the next observed action and checks it has the recorded type.</summary>
    internal async Task<bool> WaitForObservedActionAsync(ReplayStep step, string typeName, double timeoutSeconds)
    {
        if (!await WaitUntilAsync(() => _observedActionCursor < _observedActions.Count, timeoutSeconds)) return false;
        string got = _observedActions[_observedActionCursor];
        if (got == typeName)
        {
            // In co-op, also check whose action it was. The map move is the host's, whoever recorded it.
            ulong gotOwner = _observedOwners[_observedActionCursor];
            if (Script.IsCoop && step.Record is ActionRecord recorded && recorded.TypeName != nameof(NetMoveToMapCoordAction)
                && recorded.Owner != gotOwner)
            {
                // The ready-to-begin-enemy-turn signals only mark players ready; the enemy turn starts with the last.
                // The replaying game is the host and queues its own player's signal as soon as their turn ends, so on
                // a joiner's tape (where the real host's came first) the pair runs in the other order. Accept the
                // recorded player's signal later in the same batch (0HMKWXD21573 joiner tape).
                int later = -1;
                if (typeName == nameof(NetReadyToBeginEnemyTurnAction))
                {
                    int cursor = _observedActionCursor;
                    int Find()
                    {
                        for (int j = cursor + 1; j < _observedActions.Count && _observedActions[j] == typeName; j++)
                            if (_observedOwners[j] == recorded.Owner) return j;
                        return -1;
                    }
                    await WaitUntilAsync(() => Find() >= 0, 10);
                    later = Find();
                }
                if (later >= 0)
                {
                    (_observedOwners[_observedActionCursor], _observedOwners[later]) = (_observedOwners[later], _observedOwners[_observedActionCursor]);
                    Log.Line($"#{step.Record.Index}: the ready-to-begin-enemy-turn signals ran in the other order (no effect on the state).");
                }
                else
                    Diverge(step, typeName, $"the game executed it for {PlayerLabel(gotOwner)}, the tape has {PlayerLabel(recorded.Owner)}", pause: false);
            }
            _observedActionCursor++;
            return true;
        }
        // Resynchronise: look ahead in what the game executed for the recorded type.
        int found = _observedActions.FindIndex(_observedActionCursor, n => n == typeName);
        Diverge(step, typeName, $"the game executed {got} where the tape has {typeName}", pause: false);
        if (found >= 0)
        {
            _observedActionCursor = found + 1;
            return true;
        }
        _observedActionCursor++;
        return false;
    }

    // ---------------------------------------------------------------- choices

    private async Task<bool> ChoiceAsync(ReplayStep step)
    {
        if (!_choices.TryGetValue(step.Record.Index, out var decoded) || !decoded.Ok)
        {
            Diverge(step, "choice", $"payload does not decode in this build: {decoded?.Error}");
            return false;
        }
        var recorded = decoded.Result!.Value;
        SetWaiting("Waiting for the game to ask for this choice");

        // What asks for it was performed at its own step, before this one; its screen may still be on its way (Brain Leech's
        // card reward appears after its damage).
        if (!await WaitUntilAsync(IsAskingForChoice, 10))
        {
            Diverge(step, "choice", $"the tape has a choice ({Summarize(recorded)}) but the game is not asking for one");
            return false;
        }
        string? error;
        string what;
        if (PlayerTarget.IsAsking)
        {
            // A co-op Mend: the game's targeting arrow asks whom to heal (0.39.0).
            what = "player target";
            error = await PlayerTarget.AnswerAsync(this, recorded);
        }
        else if (_broker.HasPending)
        {
            var request = _broker.Dequeue();
            what = request.Description;
            error = request.Fulfil(recorded);
        }
        else if (UiDriver.FindPendingCardReward() is { } cardReward)
        {
            what = "card reward";
            error = UiDriver.ResolveCardReward(cardReward, recorded);
        }
        else if (UiDriver.FindPendingBundleSelection() is { } bundles)
        {
            what = "bundle choice";
            error = UiDriver.ResolveBundleSelection(bundles, recorded);
        }
        else if (UiDriver.FindPendingRelicSelection() is { } relics)
        {
            what = "relic choice";
            error = UiDriver.ResolveRelicSelection(relics, recorded);
        }
        else
        {
            // A card screen shown without asking the card selector.
            var screen = ScreenAnswer.FindPending()!;
            what = $"{screen.GetType().Name}, shown without asking the card selector";
            error = Me is { } me ? await ScreenAnswer.AnswerAsync(this, screen, me, recorded) : "no local player";
        }
        Log.Line($"#{step.Record.Index} step {step.Number}: choice {Summarize(recorded)} for {what}" + (error != null ? $" FAILED: {error}" : ""));
        if (error != null)
        {
            Diverge(step, "choice for " + what, error);
            return false;
        }
        // Outside a fight what asked goes on a frame later, and nothing may wait for it: a relic the console gave enchanted its
        // card after the next command had left the room (0.40.4).
        if (!CombatManager.Instance.IsInProgress)
            for (int i = 0; i < 2; i++) await NextFrameAsync();
        return true;
    }

    private string Summarize(NetPlayerChoiceResult r) => r.type switch
    {
        // Never the net ID: on Steam runs that is a Steam ID.
        PlayerChoiceType.Player => r.playerId is { } id ? PlayerLabel(id) : "no player",
        PlayerChoiceType.Index => $"index [{string.Join(",", r.indexes ?? new List<int>())}]",
        _ => r.ToString(),
    };

    /// <summary>The game asks for a choice now: a selector's request, a card reward's pick, a relic or bundle choice, a
    /// card screen shown without the selector.</summary>
    internal bool AsksForChoice => IsAskingForChoice();

    /// <summary>The game has asked the replay's selector for cards and waits for the answer.</summary>
    internal bool SelectionAsked => _broker.HasPending;
    private bool IsAskingForChoice() => _broker.HasPending || PlayerTarget.IsAsking || UiDriver.FindPendingCardReward() != null || UiDriver.FindPendingRelicSelection() != null
        || UiDriver.FindPendingBundleSelection() != null || ScreenAnswer.FindPending() != null;

    /// <summary>A choice with nothing chosen: how a cancelled selection is recorded.</summary>
    private static bool IsEmpty(NetPlayerChoiceResult r) =>
        r.indexes is not { Count: > 0 } && r.deckCards is not { Count: > 0 } && r.combatCards is not { Count: > 0 }
        && r.mutableCards is not { Count: > 0 } && r.canonicalCards is not { Count: > 0 } && r.playerId == null;

    /// <summary>The selection the replay waits at can be closed without a card, as the player's back arrow (or a Mend's
    /// cancel) does.</summary>
    internal bool CanCloseAsked => !_stopped && !CombatManager.Instance.IsInProgress && (_broker.Peek() is { Close: not null } || PlayerTarget.IsAsking);

    /// <summary>
    /// Closes that selection: what asked for it (a Smith, a purchase) ends unused, so the room is idle and a copy from before
    /// it can be written back, which also takes back the choice ID it reserved.
    /// </summary>
    internal void CloseAsked()
    {
        DeckSelectView.Close();
        if (PlayerTarget.IsAsking) PlayerTarget.CallOff();
        else _broker.Dequeue().Close!();
    }

    // ---------------------------------------------------------------- teammates (co-op)

    /// <summary>"player 2" (slot 1), for co-op divergences. Never a net ID: on Steam runs those are Steam IDs.</summary>
    internal string PlayerLabel(ulong netId)
    {
        int slot = Script.SlotOf(netId);
        string label = slot >= 0 ? $"player {slot + 1}" : "an unknown player";
        return netId == Script.RecordingPlayerId ? label + " (recording player)" : label;
    }

    /// <summary>
    /// Hands a teammate's input to the game as the message the recording machine received from that teammate
    /// (<see cref="ReplayHostService"/>): an action request, a player choice, a resume or hook-action request, or one of
    /// the teammate's own messages (kind 13: reward picks, purchases, event and rest-site options, votes).
    /// </summary>
    private async Task<bool> TeammateInputAsync(ReplayStep step)
    {
        if (ReplayHostService.Current is not { } host)
        {
            Diverge(step, step.Record.Describe(), "the replay is not running as a co-op host");
            return false;
        }
        var location = RunManager.Instance.RunLocationTargetedBuffer.CurrentLocation;
        switch (step.Record)
        {
            case ActionRecord action:
                return await TeammateActionAsync(step, action, host);
            case ChoiceRecord choice:
                return await TeammateChoiceAsync(step, choice, host);
            case AuxRecord { AuxType: AuxRecord.ActionResumed } resume:
            {
                if (IsEarlyResume(Cursor)) return true; // sent with its action, later on the tape
                SetWaiting($"Waiting for {PlayerLabel(resume.Owner)}'s action to pause for their choice");
                await WaitUntilAsync(() => CoopQueues.PausedForChoice(resume.Owner) != null, 10);
                uint? id = CoopQueues.PausedForChoice(resume.Owner)?.Id;
                if (id == null)
                {
                    Diverge(step, "action resume", $"no action of {PlayerLabel(resume.Owner)} is waiting for a choice; resuming the recorded action ID", pause: false);
                    id = (uint?)resume.GameActionId;
                }
                if (id == null) return false;
                // Two players choosing at once: each resumed action gets the next action ID, which the state checksum reads,
                // so the resumes run in the recorded order (0.39.0; before, the watched player's own could come second).
                await WaitForEarlierResumesAsync(step);
                Log.Line($"#{step.Record.Index} step {step.Number}: {PlayerLabel(resume.Owner)} resumes action {id}");
                host.Deliver(new RequestResumeActionAfterPlayerChoiceMessage { actionId = id.Value, location = location }, resume.Owner);
                return true;
            }
            case AuxRecord { AuxType: AuxRecord.HookAction } hook:
                return await TeammateHookAsync(step, hook, host, location);
            case NetMessageRecord { Mod: not null } modMessage:
                return await TeammateModMessageAsync(step, modMessage, host);
            case NetMessageRecord message:
            {
                if (!_messages.TryGetValue(message.Index, out var decoded) || !decoded.Ok)
                {
                    Diverge(step, message.TypeName, $"payload does not decode in this build: {decoded?.Error}");
                    return false;
                }
                // Messages arrive between actions in the live game; let a running action finish first.
                // Not the skip of a rest site or the leaving of a shop: the action that leaves the room runs until every player's has come.
                // Nor what the recording game held until it was in the message's room: that is the move still running, and this game
                // holds the message the same way, until just before its own room entry.
                if (!message.Deferred && !GameBuild.IsLeavingRoom(decoded.Message))
                    // Rewards a player left open are skipped by their game as it leaves the room, and the room change here can wait for
                    // that word (0.50.5: BACKTAPE1, the console's `room` with an event's rewards open).
                    await WaitUntilAsync(() => !RunManager.Instance.ActionExecutor.IsRunning
                        || decoded.Message is MegaCrit.Sts2.Core.Multiplayer.Messages.Game.Sync.RewardSetSkippedMessage && GameBuild.IsChangingRooms, 10);
                Log.Line($"#{step.Record.Index} step {step.Number}: {PlayerLabel(message.Sender)} sends {message.TypeName}");
                if (host.Deliver(RecordedSharedEventPick.OnLivePage(MessageToSend(decoded)), message.Sender)) return true;
                Diverge(step, message.TypeName, "nothing in the game handles this message now");
                return false;
            }
            default:
                if (Script.IsRecordingPlayersAsTeammate(step.Record))
                    return await CoopView.SendRecordingPlayersDecisionAsync(this, step, host);
                Diverge(step, step.Record.Describe(), "the replayer cannot perform this teammate decision");
                return false;
        }
    }

    /// <summary>
    /// A teammate's action, requested the way their client did (<c>RequestEnqueueActionMessage</c>). It waits as the
    /// game's own replay loop does: never while a player turn is ending, and for play-phase actions until it is the
    /// players' side's turn.
    /// </summary>
    private async Task<bool> TeammateActionAsync(ReplayStep step, ActionRecord record, ReplayHostService host)
    {
        if (!_actions.TryGetValue(record.Index, out var decoded) || !decoded.Ok)
        {
            Diverge(step, record.TypeName, $"payload does not decode in this build: {decoded?.Error}");
            return false;
        }
        var player = RunManager.Instance.DebugOnlyGetState()?.GetPlayer(record.Owner);
        if (player == null)
        {
            Diverge(step, record.TypeName, $"{PlayerLabel(record.Owner)} is not in the replayed run");
            return false;
        }
        var action = decoded.Action!;
        if (IsBarredCommand(step, action)) return true;
        if (action is NetPickRelicAction or MegaCrit.Sts2.Core.DevConsole.NetConsoleCmdGameAction) await WaitForTreasureAwardsAsync(record.Index);
        if (action is NetVoteForMapCoordAction vote) action = OnLiveMap(vote);
        string who = PlayerLabel(record.Owner);
        SetWaiting($"Waiting until the game accepts {who}'s {record.TypeName}");
        var cm = CombatManager.Instance;
        if (!await WaitUntilAsync(() => !cm.EndingPlayerTurnPhaseOne && !cm.EndingPlayerTurnPhaseTwo, 30))
        {
            Diverge(step, record.TypeName, "the player turn never finished ending");
            return false;
        }
        if (action.ToGameAction(player).ActionType == GameActionType.CombatPlayPhaseOnly
            && !await WaitUntilAsync(() => !cm.IsInProgress || (cm.DebugOnlyGetState()?.CurrentSide != CombatSide.Enemy && !AwaitingResume(record.Owner)), 30))
        {
            Diverge(step, record.TypeName, "combat never returned to the players' turn");
            return false;
        }
        await WaitForEarlierResumesAsync(step);
        BackBeforeFightAction(step);
        Log.Line($"#{record.Index} step {step.Number}: {who}: {action}");
        host.Deliver(new RequestEnqueueActionMessage
        {
            action = action,
            location = RunManager.Instance.RunLocationTargetedBuffer.CurrentLocation,
        }, record.Owner);
        if (await WaitForObservedActionAsync(step, record.TypeName, 30))
        {
            if (HasEarlyResume(record)) await ResumeEarlyAsync(record, host);
            return true;
        }
        Diverge(step, record.TypeName, $"the game did not execute {who}'s action");
        return false;
    }

    // A joiner's tape from a Cairn Recorder before 1.21.2 (0.39.1): the host's game was ahead, and its resume of an action came
    // before that action ran on the joiner's machine. The tape has the resume first, as the joiner's own.
    private const int EarlyResumeReach = 40;

    /// <summary>The resume at step <paramref name="at"/> is of an action whose record comes after it.</summary>
    internal bool IsEarlyResume(int at)
    {
        if (Script.Steps[at].Record is not AuxRecord { AuxType: AuxRecord.ActionResumed, GameActionId: { } id }) return false;
        for (int i = at + 1; i < Script.Steps.Count && i <= at + EarlyResumeReach; i++)
        {
            if (Script.Steps[i].Record is SessionRecord or BoundaryRecord) return false;
            if (Script.Steps[i].Record is ActionRecord { GameActionId: { } other } && other == id) return true;
        }
        return false;
    }

    private bool HasEarlyResume(ActionRecord action)
    {
        for (int i = Cursor - 1; i >= 0 && i >= Cursor - EarlyResumeReach; i--)
            if (Script.Steps[i].Record is AuxRecord { AuxType: AuxRecord.ActionResumed, GameActionId: { } id } && id == action.GameActionId)
                return IsEarlyResume(i);
        return false;
    }

    private async Task ResumeEarlyAsync(ActionRecord action, ReplayHostService host)
    {
        if (!await WaitUntilAsync(() => CoopQueues.PausedForChoice(action.Owner) != null, 5)) return;
        uint id = CoopQueues.PausedForChoice(action.Owner)!.Id!.Value;
        Log.Line($"#{action.Index}: {PlayerLabel(action.Owner)} resumes action {id} (its resume is before it on the tape)");
        host.Deliver(new RequestResumeActionAfterPlayerChoiceMessage { actionId = id, location = RunManager.Instance.RunLocationTargetedBuffer.CurrentLocation }, action.Owner);
        await WaitUntilAsync(() => CoopQueues.PausedForChoice(action.Owner) == null, 5);
    }

    /// <summary>
    /// Waits until every action resume the tape records between the replay's start and this step has run in the game.
    /// A player's action paused for a choice runs again only after the choice and a resume request; another player's
    /// action delivered meanwhile can run first, which the recording did not do (743C77T9VBXN from the joiner's side).
    /// Counted per player from the game's own resumed actions; it does not wait for resumes that never come (logged).
    /// </summary>
    private async Task WaitForEarlierResumesAsync(ReplayStep step)
    {
        var expected = new Dictionary<ulong, int>();
        for (int i = 0; i < Cursor && i < Script.Steps.Count; i++)
        {
            var s = Script.Steps[i];
            if (s.Role is StepRole.Discarded or StepRole.ResumeEcho) continue;
            if (s.Record is AuxRecord { AuxType: AuxRecord.ActionResumed } r && !IsEarlyResume(i))
                expected[r.Owner] = expected.GetValueOrDefault(r.Owner) + 1;
        }
        bool Done() => expected.All(e => _liveResumes.GetValueOrDefault(e.Key) + ResumeOrder.HeldOf(this, e.Key) >= e.Value);
        if (Done()) return;
        if (await WaitUntilAsync(Done, 5)) return;
        Log.Line($"#{step.Record.Index}: an earlier recorded action resume has not run in the game; going on.");
        // Not waited for again at every later action.
        foreach (var (owner, count) in expected) _liveResumes[owner] = Math.Max(count, _liveResumes.GetValueOrDefault(owner));
    }

    /// <summary>
    /// A teammate's choice, as their <c>PlayerChoiceMessage</c>, with the recorded ID once the game has reserved it.
    /// Otherwise (the recording's IDs restarted): the game also reserves an ID for a choice it settles by itself
    /// (<c>CardSelectCmd.FromHand</c> with no more cards than must be picked), which no tape records (743C77T9VBXN), so
    /// the replay waits until the game has reserved an ID for this player that has not been answered yet and answers the
    /// latest one; if none comes, the next unanswered ID.
    /// </summary>
    private async Task<bool> TeammateChoiceAsync(ReplayStep step, ChoiceRecord record, ReplayHostService host)
    {
        if (!_choices.TryGetValue(record.Index, out var decoded) || !decoded.Ok)
        {
            Diverge(step, "choice", $"payload does not decode in this build: {decoded?.Error}");
            return false;
        }
        uint next = _teammateChoices.GetValueOrDefault(record.Owner);
        uint Reserved()
        {
            var state = RunManager.Instance.DebugOnlyGetState();
            var player = state?.GetPlayer(record.Owner);
            if (state == null || player == null) return 0;
            int slot = state.GetPlayerSlotIndex(player);
            var ids = RunManager.Instance.PlayerChoiceSynchronizer.ChoiceIds;
            return slot >= 0 && slot < ids.Count ? ids[slot] : 0;
        }
        // A seek sets the choice IDs from the checkpoint (key 5), so up to a resume the recorded ID is the live one. It may
        // not be reserved yet: a teammate's card pick can arrive before their message that opens the card reward
        // (UKZK8EKNGQ67 floor 8, the host's seat), and the game keeps a choice that comes before its reservation. The
        // latest reserved ID is then one the game settled by itself, not this one. A recorded ID behind the replay's
        // count (the recording's counters restarted at a resume) falls back to the latest reserved one.
        uint id;
        if (record.ChoiceId >= next)
        {
            if (!Script.IsForHeldOption(step)) await WaitUntilAsync(() => Reserved() > record.ChoiceId, 1);
            id = record.ChoiceId;
        }
        else
        {
            await WaitUntilAsync(() => Reserved() > next, 3);
            uint reserved = Reserved();
            id = reserved > next ? reserved - 1 : next;
        }
        if (id > next)
            Log.Line($"#{record.Index}: the game reserved {id - next} choice ID(s) of {PlayerLabel(record.Owner)} that it settled by itself.");
        _teammateChoices[record.Owner] = id + 1;
        Log.Line($"#{record.Index} step {step.Number}: {PlayerLabel(record.Owner)} chooses {Summarize(decoded.Result!.Value)} (choice {id}, recorded as {record.ChoiceId})");
        host.Deliver(new PlayerChoiceMessage { choiceId = id, result = decoded.Result!.Value }, record.Owner);
        if (_rewardsAwaitingPick.Contains(record.Owner)) await AwaitTeammatesRewardAsync(step, record.Owner);
        return true;
    }

    /// <summary>A teammate's hook action: the game generated it on every machine and waits for its owner to request it.</summary>
    private async Task<bool> TeammateHookAsync(ReplayStep step, AuxRecord hook, ReplayHostService host, RunLocation location)
    {
        GameActionType? type = Enum.TryParse<GameActionType>(hook.ActionType, out var t) ? t : null;
        bool Matches(GenericHookGameAction h) => type == null || h.ActionType == type;
        SetWaiting($"Waiting for the game to generate {PlayerLabel(hook.Owner)}'s hook action");
        await WaitUntilAsync(() => CoopQueues.PendingHooks(hook.Owner).Any(Matches), 10);
        var pending = CoopQueues.PendingHooks(hook.Owner).FirstOrDefault(Matches);
        uint? id = pending?.HookId ?? (uint?)hook.HookId;
        var actionType = pending?.ActionType ?? type;
        if (id == null || actionType == null)
        {
            Diverge(step, "hook action", $"no hook action of {PlayerLabel(hook.Owner)} is waiting, and the tape does not name one");
            return false;
        }
        if (pending == null)
            Diverge(step, "hook action", $"the game has no hook action of {PlayerLabel(hook.Owner)} waiting; requesting the recorded hook ID {id}", pause: false);
        Log.Line($"#{step.Record.Index} step {step.Number}: {PlayerLabel(hook.Owner)} requests hook action {id} ({actionType})");
        host.Deliver(new RequestEnqueueHookActionMessage { hookActionId = id.Value, location = location, gameActionType = actionType.Value }, hook.Owner);
        return true;
    }

    /// <summary>
    /// A teammate's message of a type a mod declares (kind 13 key 7), handed to the handlers the mod registered, as the
    /// recording game's message bus did: a generic mechanism, no mod named. It is the mod's own information, not a game
    /// decision Playback can check, so a message that does not decode or that nothing handles is reported and the
    /// replay goes on.
    /// </summary>
    private async Task<bool> TeammateModMessageAsync(ReplayStep step, NetMessageRecord message, ReplayHostService host)
    {
        string mod = message.Mod is { Length: > 0 } m ? m : "an unknown mod";
        string where = $"{message.TypeName} ({mod})";
        if (!_messages.TryGetValue(message.Index, out var decoded) || !decoded.Ok)
        {
            Diverge(step, where, $"not replayed: {decoded?.Error ?? "not decoded"}; the mod's own state may differ from the recording", pause: false);
            return true;
        }
        await WaitUntilAsync(() => !RunManager.Instance.ActionExecutor.IsRunning, 10);
        Log.Line($"#{step.Record.Index} step {step.Number}: {PlayerLabel(message.Sender)} sends {where}"
            + (message.BeforeRun ? ", which the recording game handled before the run started" : ""));
        // The mod's own handlers, on a message a stranger may have written: what they throw is the mod's trouble, not the replay's.
        try
        {
            if (!host.Deliver(MessageToSend(decoded), message.Sender))
                Diverge(step, where, "nothing handles this mod message now; the mod's own state may differ from the recording", pause: false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ModEntry.LogError($"{where}: the mod's handler threw: {ex}");
            Diverge(step, where, $"the mod's handler threw {ex.GetType().Name}; the mod's own state may differ from the recording", pause: false);
        }
        return true;
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>
    /// The last console command the game refused in the replay while the tape keeps no result for it (so the replay went
    /// on), until a boundary passes its checks. A divergence before then names it as the likely cause.
    /// </summary>
    internal string? RefusedConsole { get; set; }

    private async Task<bool> CheckBoundaryAfterConsoleAsync(ReplayStep step, BoundaryRecord boundary)
    {
        int before = Divergences.Count;
        bool ok = await CheckBoundaryAsync(step, boundary);
        if (ok && Divergences.Count == before) RefusedConsole = null;
        return ok;
    }

    internal void Diverge(ReplayStep step, string where, string what, bool pause = true)
    {
        if (RefusedConsole != null) what += $" (earlier, {RefusedConsole})";
        var d = new Divergence(step.Record.Index, step.Number, where, what);
        Divergences.Add(d);
        Log.Line((Divergences.Count == 1 ? "FIRST DIVERGENCE " : "Divergence ") + d);
        // Each flush writes the whole log: a tape that diverges at every step must not make that quadratic.
        if (Divergences.Count <= 100 || Divergences.Count % 1000 == 0) Log.Flush();
        if (pause) Waiting = $"Stuck: {what}";
    }

    internal void SetWaiting(string text) => Waiting = text;

    /// <summary>
    /// Before a treasure pick: waits until the room's last award animation has obtained its relics and set up the
    /// next round (<see cref="TreasureAwards"/>), as a player waits before picking again.
    /// </summary>
    private async Task WaitForTreasureAwardsAsync(int recordIndex)
    {
        if (!TreasureAwards.InProgress) return;
        SetWaiting("Waiting for the treasure room's awards");
        if (!await WaitUntilAsync(() => !TreasureAwards.InProgress, 20))
            Log.Line($"#{recordIndex}: the treasure room's awards still animating after 20 s; picking anyway.");
    }

    /// <summary>Polls a condition every frame until it holds or the timeout passes. While it waits, <see cref="WaitWatch"/>
    /// knows where (the caller's file and line, and what the replay says it waits for); a wait that holds only after
    /// <see cref="WaitWatch.SlowSeconds"/> or times out is logged (0.21.1).</summary>
    /// <summary>The watched player's next claim on the tape is a reward left behind: its rewards were still up at this step.</summary>
    internal bool LeavesRewardsBehindNext()
    {
        for (int i = Cursor + 1; i < Script.Steps.Count; i++)
            switch (Script.Steps[i].Record)
            {
                case RewardClaimRecord claim when !Script.IsTeammates(claim): return claim.Skipped;
                case BoundaryRecord { Type: BoundaryType.RoomEnter }: return false;
            }
        return false;
    }

    /// <param name="mayTimeOut">Running out is an answer here, not a fault (a thing that may not come at all).</param>
    internal async Task<bool> WaitUntilAsync(Func<bool> condition, double timeoutSeconds, bool mayTimeOut = false,
        [System.Runtime.CompilerServices.CallerFilePath] string file = "", [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        ulong start = Time.GetTicksMsec();
        var deadline = start + (ulong)(timeoutSeconds * 1000);
        string what = WaitWatch.Place(file, line) + (Waiting is { } w ? $" ({w})" : "");
        int frames = 0;
        bool held = false;
        using (WaitWatch.Begin(what))
        {
            while (!_stopped)
            {
                bool ok;
                try { ok = condition(); }
                catch { ok = false; }
                if (ok) { held = true; break; }
                if (Time.GetTicksMsec() > deadline) break;
                await NextFrameAsync();
                frames++;
            }
        }
        if (frames > 0 && !_stopped
            && WaitWatch.Report(what, held, (Time.GetTicksMsec() - start) / 1000.0, frames, timeoutSeconds) is { } report)
        {
            Log.Line(report + (held ? "" : " Game: " + WaitWatch.GameState()));
            // A wait that outlives its replay (a co-op room left at the tape's end) holds nobody up.
            if (!held && !mayTimeOut && Active == this) WaitWatch.TimedOut.Add($"#{Current?.Record.Index.ToString() ?? "end"}: {report}");
        }
        return held;
    }

    internal async Task SleepAsync(double seconds)
    {
        // A fast-forward does not wait in real time: the game does not either.
        if (Seeking) seconds = Math.Min(seconds, 0.02);
        var until = Time.GetTicksMsec() + (ulong)(seconds * 1000);
        while (!_stopped && Time.GetTicksMsec() < until) await NextFrameAsync();
    }

    internal async Task NextFrameAsync()
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        ResumeOrder.Release(this);
    }
}

/// <summary>Writes a plain-text replay log to Playback's <c>logs/</c> folder.</summary>
internal sealed class ReplayLog
{
    private readonly List<string> _lines = new();
    private readonly string _path;

    public ReplayLog(string tapePath)
    {
        _path = WorkDir.Name("logs", Path.GetFileNameWithoutExtension(tapePath), $"_{DateTime.Now:yyyyMMdd-HHmmss}.log");
    }

    public string FilePath => _path;

    public void Line(string text)
    {
        // A tape's text in a line: no line breaks of its own, which could pass for lines of the log.
        text = TapeText.Plain(text, 4000);
        _lines.Add($"{DateTime.Now:HH:mm:ss.fff} {text}");
        ModEntry.Log(text);
    }

    public void Flush()
    {
        try { WorkDir.Write(_path, string.Join(System.Environment.NewLine, _lines) + System.Environment.NewLine); }
        catch (IOException) { }
    }
}

/// <summary>The state the recorders write as the run end, taken where they take it (<c>RunManager.OnEnded</c>).</summary>
[HarmonyLib.HarmonyPatch(typeof(RunManager), nameof(RunManager.OnEnded))]
internal static class RunEndObserver
{
    [HarmonyLib.HarmonyPrefix]
    public static void Prefix()
    {
        if (!GameBuild.HasRunEnded) ReplayController.Active?.ObserveRunEnd();
    }
}

/// <summary>Reads the game's per-player action queues.</summary>
internal static class GameQueues
{
    private const System.Reflection.BindingFlags Instance = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
    private static readonly System.Reflection.FieldInfo? QueuesField = typeof(ActionQueueSet).GetField("_actionQueues", Instance);

    /// <summary>Every action waiting in the game's per-player queues.</summary>
    public static IEnumerable<GameAction> QueuedActions()
    {
        if (QueuesField?.GetValue(RunManager.Instance.ActionQueueSet) is not System.Collections.IEnumerable queues) yield break;
        foreach (var queue in queues)
        {
            if (queue?.GetType().GetField("actions", Instance)?.GetValue(queue) is not System.Collections.IEnumerable actions) continue;
            foreach (var a in actions)
                if (a is GameAction action) yield return action;
        }
    }
}
