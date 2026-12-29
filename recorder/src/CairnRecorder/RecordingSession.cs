using System.Reflection;
using System.Text;
using Cairn.Tape;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Entities.TreasureRelicPicking;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace CairnRecorder;

/// <summary>
/// Records one play session of a run into a `.cairn` tape. Game events and Harmony hooks call in on the game thread;
/// records are built there (no game object leaves it) and written by the tape's <see cref="TapeSink"/> thread.
/// A failing handler writes a Fault record and stops this session's recording; the game is never affected.
/// Ported from cairn-old-spgn's RecordingSession (meaning-level records); new: checkpoints, counters, kinds 21 and 22,
/// sessions and segments (design 11.3 step 2).
/// </summary>
internal sealed partial class RecordingSession
{
    public static RecordingSession? Current { get; private set; }

    private static readonly FieldInfo? CardRewardCards = typeof(CardReward).GetField("_cards", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>The capability flags every tape of this recorder promises (registry 6; 14 from 1.23.0: stand-ins); 4, 8, 10 and 12 are per session.</summary>
    private static readonly int[] BaseCapabilities = { 1, 2, 3, 5, 7, 9, 11, TapeCatalog.OpenedCapability, (int)PlayerNumbers.Capability };

    private readonly RunState _state;
    private readonly TapeSink _sink;
    private readonly PacketWriter _packet = new();
    private readonly bool _incomplete;
    private long _tapeStart; // the header's run start time (run params key 9), 0 when it has none
    private bool _disarmed, _ended;
    private int _faults;

    // Checkpoints: the room's checkpoint (Boundary key 41), and whether counters could be read (capability 4).
    private long? _roomCheckpoint;
    private bool _countersOk = true;

    // Mod state (registry cap 11): from each checkpoint's save, through the ported walker.
    private readonly ModStateCapture? _modState = ModStateCapture.Create();
    private readonly ModStateChangeTracker _modStateChanges = new();
    private bool _modStateOff, _modStateStarted;
    private uint? _modStateDigest;
    private DeclaredState? _declared;
    private List<ModifierPropsInfo?> _e10 = new();

    // Choices the game reserved (kind 21): (owner, choice ID) → the action it was reserved in.
    private readonly Dictionary<(ulong Owner, uint Id), uint?> _reserved = new();

    private ActionExecutor? _executor;
    private ActionQueueSet? _queues;
    private PlayerChoiceSynchronizer? _choices;
    private RestSiteSynchronizer? _restSite;
    private TreasureRoomRelicSynchronizer? _treasure;
    private ChecksumTracker? _checksums;
    private Action<GameAction>? _onActionCancelled;

    // Decision context between records, per player net ID, cleared at room boundaries (ported as is).
    private readonly Dictionary<ulong, List<int>> _deckIndices = new();
    private readonly Dictionary<ulong, CardReward> _pendingCardRewards = new();
    private readonly Dictionary<ulong, Reward> _pendingDeckRewards = new();
    private readonly Dictionary<ulong, PendingShopBuy> _pendingShops = new();
    private readonly Dictionary<(ulong Owner, uint ChoiceId), NetPlayerChoiceResult> _earlyChoices = new();
    private readonly Dictionary<ulong, uint> _pendingChoiceIds = new();
    private readonly HashSet<Reward> _skippedRewards = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<uint, ulong> _actionOwners = new();

    // Decision timing (format spec 5.13): the clock, when each game action entered the local queue (its Action
    // record's lag), and the local player's action requests not yet executed, oldest first (their input moments).
    private readonly TapeClock _clock = new();
    private readonly Dictionary<uint, long> _enqueuedAt = new();
    private readonly List<(GameAction Action, Type Type, TapeClock.Input Input)> _requests = new();

    private sealed record PendingShopBuy(MerchantEntry Entry, int Kind, int Slot, string? Model, int Price, bool? Upgraded);

    // Player stand-ins (format spec 5.14): this session's map and last check, and the next session's while it starts.
    private PlayerIdMap _ids = PlayerIdMap.None;
    private IdScan? _scan;
    private static (PlayerIdMap Map, IdScan? Scan) _starting = (PlayerIdMap.None, null);

    private RecordingSession(RunState state, TapeSink sink, bool incomplete)
    {
        _state = state;
        _sink = sink;
        _incomplete = incomplete;
    }

    public string TapeName => _sink.Name;

    // ------------------------------------------------------------------ lifecycle

    /// <summary>The save the game last loaded (<c>RunState.FromSerializable</c>), as JSON; taken by the next run start.</summary>
    private static string? _loadedSave;

    /// <summary>
    /// A checkpoint's save as the game holds it once loaded: read as the main menu's Continue reads it, then written
    /// as <see cref="OnSaveLoaded"/> writes the loaded save, so a resume compares like with like.
    /// </summary>
    private static string AsLoaded(byte[] json)
    {
        var read = SaveManager.FromJson<SerializableRun>(Encoding.UTF8.GetString(json));
        if (!read.Success || read.SaveData is not { } save)
            throw new InvalidDataException($"this game cannot read the save ({read.Status})");
        return SaveManager.ToJson(save);
    }

    public static void OnSaveLoaded(SerializableRun save)
    {
        try { _loadedSave = SaveManager.ToJson(save); }
        catch (Exception ex) { ModEntry.LogError($"Could not read the loaded save (the session starts without it): {ex.Message}"); _loadedSave = null; }
    }

    public static void OnRunStarted(RunState state)
    {
        string? loaded = _loadedSave;
        _loadedSave = null;
        try
        {
            Current?.Detach("a new run started while a session was open");
            LinkPlayback();
            var config = RecorderConfig.Current;
            if (!config.Enabled) return;
            if (PlaybackLink.DrivesRun && !config.RecordReplays)
            {
                ModEntry.Log("Cairn Playback drives this run (a replay of a tape), so it is not recorded (record_replays is off).");
                return;
            }
            if (!RunManager.Instance.ShouldSave && !config.RecordUnsavedRuns)
            {
                ModEntry.Log("This run does not save (a replay, for example), so it is not recorded (record_unsaved_runs is off).");
                return;
            }
            bool resumed = state.VisitedMapCoords.Count > 0 || state.TotalFloor > 0;
            _starting = StandIns.For(state, GameFacts.LocalOwner(state));
            Current = resumed ? StartResumed(state, loaded) : StartNew(state);
            Current?.WriteHeldBeforeRun();
            if (Current != null) StandIns.SaveNames(state, Current._ids);
        }
        catch (Exception ex)
        {
            ModEntry.LogError($"Could not start recording; the run is unaffected. {ex}");
            Current = null;
        }
    }

    public static void OnRunCleanUp() => Current?.Detach("the run was left without ending; the tape stays in progress");

    // ------------------------------------------------------------------ take over (branched tapes, format spec 5.11)

    /// <summary>A branched tape: started from a replay's hand-off (Cairn Playback's Take over).</summary>
    private bool _branch;

    private static readonly Action<string, byte[], byte[]?, long, string> HandOffHandler = OnHandedOff;

    /// <summary>Listens for Cairn Playback's hand-offs once it is loaded (each run start until it is).</summary>
    private static void LinkPlayback()
    {
        if (_linked) return;
        _linked = PlaybackLink.ListenForHandOffs(HandOffHandler);
        if (_linked) ModEntry.Log("Cairn Playback found: a run its replay hands to the player (Take over) is recorded as a branch of the replayed tape.");
    }

    private static bool _linked;

    /// <summary>
    /// Cairn Playback handed its replayed run to the player (playback/docs/TAKE-OVER.md), on the game thread, before the
    /// player's first own move runs: the player's play is recorded into a new tape that starts with the replayed tape's
    /// records before <paramref name="copyEnd"/> (format spec 5.11). The source's bytes are handed over with the event.
    /// </summary>
    private static void OnHandedOff(string sourceName, byte[] file, byte[]? tail, long copyEnd, string reason)
    {
        try
        {
            var config = RecorderConfig.Current;
            if (!PlaybackLink.BranchOnHandOff(config.Enabled, config.RecordTakeOver, Current != null))
            {
                ModEntry.Log($"A replay handed its run to the player ({reason}); not recorded" +
                             (Current != null ? " because this run is already being recorded (record_replays)." : !config.Enabled ? " (recording is off)." : " (record_take_over is off)."));
                return;
            }
            if (RunManager.Instance.DebugOnlyGetState() is not { } state)
            {
                ModEntry.LogError("A replay handed its run to the player, but no run is up; nothing is recorded.");
                return;
            }
            Current = StartBranch(state, sourceName, file, tail, copyEnd, reason);
        }
        catch (Exception ex)
        {
            ModEntry.LogError($"Could not start recording the handed-over run; the run is unaffected. {ex}");
            Current = null;
        }
    }

    private static RecordingSession StartBranch(RunState state, string sourceName, byte[] file, byte[]? tail, long copyEnd, string reason)
    {
        // The player's own name goes on what they play from here; the source's stays on its records (format spec 5.16). A branch's header has no
        // last check for IDs, so the name is checked here against the player's own.
        string? playerName = NameInTapes.For(RecorderConfig.Current.PlayerName, replayed: false, PlayerIdMap.None, StandIns.OwnScan(), ModEntry.LogError);
        var start = TapeBranch.Build(file, tail, sourceName, copyEnd, reason, DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            GameFacts.RecorderName, GameFacts.RecorderVersion, playerName);
        string name = TapeCatalog.BranchName(GameFacts.Key(state), RecorderStorage.TapeNames());
        var modState = ModStateCapture.Create();
        DeclaredState? declared = null;
        if (modState != null)
        {
            try { declared = modState.ReadDeclared(); }
            catch (Exception ex) { ModEntry.LogError($"Could not read the mods' declared config (left out): {ex.Message}"); }
        }
        // A branch of a tape with stand-ins goes on with them (the replay's players are the stand-ins). A branch of an older tape
        // with real IDs keeps them: its copied records hold them, so it promises nothing (header key 141 is the source's).
        _starting = PlayerNumbers.Promised(start.Header) ? StandIns.For(state, GameFacts.LocalOwner(state)) : (PlayerIdMap.None, (IdScan?)null);
        var sink = TapeSink.CreateBranch(RecorderStorage.Tapes, name, start.Header, start.Records, ModEntry.LogError, _starting.Map, _starting.Scan);
        // From here on it is this player's run, whoever's the source was.
        NoteProfile(sink, GameFacts.OpenProfile(), resumed: false);
        var session = new RecordingSession(state, sink, incomplete: false)
        {
            _branch = true,
            _declared = declared,
            _ids = _starting.Map,
            _scan = _starting.Scan,
            _e10 = state.Modifiers.Select(GameFacts.ModifierProps).ToList(),
            // The copied records hold the run's mod state from its start: no run-start ModState again.
            _modStateStarted = true,
        };
        session.SeedModStateChanges(start.Records);
        // The copied records keep their times (the source's segments); the player's play is a segment of its own.
        session._clock.StartSegment();
        session.Subscribe();
        session.StartSideData();
        session.NoteLeftBehind(start, GameFacts.LocalOwner(state));
        ModEntry.Log($"Recording the handed-over run as a branch of {sourceName}: tapes/{name} starts with its {start.Records.Count} record(s) " +
                     $"before #{copyEnd} (of {start.Info.SourceRecords}); {reason}.");
        return session;
    }

    /// <summary>
    /// Cards clicked in the recording behind one that waits for a choice and keeps them (Headbutt), which the player who took
    /// over never played: their action IDs are spent, and that card's copied checksum counts them (1.27.3). Written as the
    /// game's own cancelled actions are: Playback passes over such IDs wherever in the stretch the record stands.
    /// </summary>
    private void NoteLeftBehind(BranchStart start, ulong owner) => Guarded("the cards left behind at the hand-off", () =>
    {
        foreach (var (id, type) in start.LeftBehind(RunManager.Instance.ActionQueueSet.NextActionId))
            Emit(Records.MakeAux(Records.AuxActionCancelled, owner, data: type, gameActionId: (uint)id));
    });

    /// <summary>
    /// A branch starts mid-run: mod state changes are counted from the state at the last copied checkpoint's save, which
    /// is what the source's recorder had built up there (a change made since, before the hand-off, is then written at
    /// the next save, as the source's recorder wrote it). Without a copied checkpoint: from the live run's state.
    /// </summary>
    private void SeedModStateChanges(IReadOnlyList<byte[]> copied) => Guarded("mod state at the hand-off", () =>
    {
        if (_modState == null || _modStateOff) return;
        string? json = null;
        for (int i = copied.Count - 1; i >= 0 && json == null; i--)
        {
            var r = CborDecoder.DecodeOne(copied[i]);
            if (r.GetUInt(0) != (ulong)Kind.Checkpoint || r.GetUInt(1) == Records.PointEventFightStart || (r.GetUInt(3) ?? 0) != 0) continue;
            if (r.Get(4) is { Type: CborType.Bytes } save) json = Encoding.UTF8.GetString(save.Bytes);
        }
        var snapshot = _modState.FromJson(json ?? Encoding.UTF8.GetString(Json(RunManager.Instance.ToSave(null))));
        _modStateDigest = snapshot.Digest;
        _modStateChanges.Reset(snapshot.Entries, snapshot.Omitted);
    });

    /// <summary>
    /// A branched run torn down without ending (Quit, or Save and Quit, which saves nothing here) or the game quitting:
    /// the game will never load it, so its tape is closed now, as abandoned (claims result 2), with no RunEnd.
    /// </summary>
    private bool CloseUnsavedBranch(string why)
    {
        bool saves;
        try { saves = RunManager.Instance.ShouldSave; }
        catch { saves = false; }
        if (!_branch || saves) return false;
        _ended = true;
        Unsubscribe();
        if (Current == this) Current = null;
        LogRoundTrips();
        var claims = CborValue.NewMap().Set(1, 2).Set(2, _state.TotalFloor).Set(3, 0).Set(4, _state.CurrentActIndex);
        _sink.Close(claims, RecorderConfig.Current.Repack);
        ModEntry.Log($"The handed-over run was left without ending ({why}); it is not saved, so tapes/{_sink.Name} is closed as abandoned.");
        return true;
    }

    private static RecordingSession StartNew(RunState state)
    {
        var key = GameFacts.Key(state);
        string name = TapeCatalog.NewName(key, RecorderStorage.TapeNames());
        var session = Open(state, name, startsMidRun: null, resume: null);
        session.WriteBoundary(BoundaryType.RunStart, includeRng: true);
        session.WriteCheckpoint(Records.PointStart, () => RunManager.Instance.ToSave(null), optional: true);
        ModEntry.Log($"Recording a new run to tapes/{name}.");
        return session;
    }

    private static RecordingSession StartResumed(RunState state, string? loaded)
    {
        var key = GameFacts.Key(state);
        // The loaded save holds the real IDs; the checkpoints it is compared with hold stand-ins: the same replacement first.
        byte[]? loadedJson = loaded != null ? _starting.Map.Bytes(Encoding.UTF8.GetBytes(loaded)) : null;
        var plan = loadedJson != null
            ? TapeCatalog.PlanResume(RecorderStorage.Tapes, RecorderStorage.TapeNames(), key, SaveHash.Of(loadedJson), AsLoaded,
                GameFacts.IsJoiner ? TapeCatalog.Clocks(loadedJson).Run : null)
            : new ResumePlan(ResumeAction.NewTape, null, null, "the loaded save could not be read");
        RecordingSession session;
        if (plan.Action == ResumeAction.NewTape || plan.TapeName == null)
        {
            string name = TapeCatalog.NewName(key, RecorderStorage.TapeNames());
            session = Open(state, name, startsMidRun: state.TotalFloor, resume: null);
            session.WriteBoundary(BoundaryType.RunStart, includeRng: true);
            ModEntry.Log($"Recording a resumed run to a new tape that starts mid-run at floor {state.TotalFloor} ({plan.Why}): tapes/{name}.");
        }
        else
        {
            try
            {
                session = Open(state, plan.TapeName, startsMidRun: null, resume: plan);
                ModEntry.Log($"Recording a resumed run into tapes/{plan.TapeName}: {plan.Action} ({plan.Why}).");
            }
            catch (Exception ex) when (ex is TapeFormatException or InvalidOperationException or IOException)
            {
                string name = TapeCatalog.NewName(key, RecorderStorage.TapeNames());
                ModEntry.LogError($"Could not continue tapes/{plan.TapeName} ({ex.Message}); a new tape starts mid-run: tapes/{name}.");
                session = Open(state, name, startsMidRun: state.TotalFloor, resume: null);
                session.WriteBoundary(BoundaryType.RunStart, includeRng: true);
            }
        }
        session.WriteCheckpoint(Records.PointStart, () => loadedJson ?? session.Json(RunManager.Instance.ToSave(null)), optional: false);
        return session;
    }

    /// <summary>Opens the tape: a new one with its header, or an in-progress one continued with a Session record.</summary>
    private static RecordingSession Open(RunState state, string name, int? startsMidRun, ResumePlan? resume)
    {
        var modState = ModStateCapture.Create();
        DeclaredState? declared = null;
        if (modState != null)
        {
            try { declared = modState.ReadDeclared(); }
            catch (Exception ex) { ModEntry.LogError($"Could not read the mods' declared config (left out): {ex.Message}"); }
        }
        var inventory = GameFacts.ModInventory();
        TapeSink sink;
        if (resume == null)
        {
            var caps = new List<int>(BaseCapabilities) { 4 };
            if (RecorderConfig.Current.DumpCombatStates) caps.Add(8);
            if (RecorderConfig.Current.RecordAttention) caps.Add(10);
            if (GameFacts.IsMultiplayer(state)) caps.Add(12);
            caps.Sort();
            // Read as the tape starts: the header is written once, so a resumed tape keeps the name it has (format spec 5.16).
            string? playerName = NameInTapes.For(RecorderConfig.Current.PlayerName, PlaybackLink.DrivesRun, _starting.Map, _starting.Scan, ModEntry.LogError);
            var header = GameFacts.Header(state, startsMidRun, caps, inventory, declared?.Config, playerName);
            sink = TapeSink.Create(RecorderStorage.Tapes, name, header, ModEntry.LogError, _starting.Map, _starting.Scan);
        }
        else
        {
            sink = TapeSink.Resume(RecorderStorage.Tapes, name, ModEntry.LogError, _starting.Map, _starting.Scan);
        }
        // Nobody plays a run that a replayer drives (record_replays), on this profile or any.
        NoteProfile(sink, PlaybackLink.DrivesRun ? null : GameFacts.OpenProfile(), resumed: resume != null);
        var session = new RecordingSession(state, sink, incomplete: startsMidRun != null || resume?.Action == ResumeAction.Gap)
        {
            _tapeStart = resume?.TapeStart ?? GameFacts.RunStartTime() ?? 0,
            _declared = declared,
            _ids = _starting.Map,
            _scan = _starting.Scan,
            _e10 = state.Modifiers.Select(GameFacts.ModifierProps).ToList(),
        };
        session._clock.StartSegment();
        if (resume != null)
        {
            int kind = resume.Action switch { ResumeAction.Rollback => 1, ResumeAction.Gap => 2, _ => 0 };
            session.Guarded("session", () => session.Emit(Records.MakeSession(DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                GameFacts.RunRng(state), GameFacts.PlayerRng(state), GameFacts.Acts(state), GameFacts.PlayerUnlocks(state),
                null, GameFacts.ConsoleState(state), kind, resume.Checkpoint)));
            // The resumed save's mod state is written as occasion 2 at its checkpoint.
        }
        session.Subscribe();
        session.StartSideData();
        return session;
    }

    /// <summary>Notes which of the game's profiles the tape is played on, in the Recorder's own <c>tape-profiles.json</c> (1.30.0), never in the tape.</summary>
    private static void NoteProfile(TapeSink sink, Cairn.Mods.GameProfile? profile, bool resumed) =>
        sink.Beside("Noting the tape's profile", () => Cairn.Mods.TapeProfiles.Note(RecorderStorage.Files, RecorderStorage.TapesFolder, sink.Name, profile, resumed, ModEntry.LogError));

    private void Subscribe()
    {
        var rm = RunManager.Instance;
        _executor = rm.ActionExecutor;
        _executor.BeforeActionExecuted += OnBeforeActionExecuted;
        _executor.AfterActionExecuted += OnAfterActionExecuted;
        _queues = rm.ActionQueueSet;
        if (_queues != null)
        {
            _queues.ActionResumed += OnActionResumed;
            _queues.ActionEnqueued += OnActionEnqueued;
        }
        _choices = rm.PlayerChoiceSynchronizer;
        _choices.PlayerChoiceReceived += OnPlayerChoiceReceived;
        _restSite = rm.RestSiteSynchronizer;
        _restSite.BeforePlayerOptionChosen += OnRestSiteOptionOpened;
        _restSite.AfterPlayerOptionChosen += OnRestSiteOptionChosen;
        _treasure = rm.TreasureRoomRelicSynchronizer;
        if (_treasure != null) _endRelicAwards = RelicAwards.Subscribe(_treasure, OnRelicsAwarded);
        rm.RoomEntered += OnRoomEntered;
        rm.RoomExited += OnRoomExited;
        rm.ActEntered += OnActEntered;
        var cm = CombatManager.Instance;
        cm.CombatSetUp += OnCombatSetUp;
        cm.CombatEnded += OnCombatEnded;
        cm.TurnStarted += OnTurnStarted;
        cm.TurnEnded += OnTurnEnded;
        if (RecorderConfig.Current.RecordChecksums && rm.ChecksumTracker is { IsEnabled: true } tracker)
        {
            _checksums = tracker;
            _checksums.ChecksumGenerated += OnChecksumGenerated;
        }
        try { _clock.SetPaused(rm.IsPaused); }
        catch { /* timing only */ }
        _onFocusChanged ??= OnFocusChanged;
        FocusWatch.Start(_onFocusChanged);
    }

    private Action<bool>? _onFocusChanged;
    private Action? _endRelicAwards;

    private void Unsubscribe()
    {
        try
        {
            var rm = RunManager.Instance;
            if (_executor != null)
            {
                _executor.BeforeActionExecuted -= OnBeforeActionExecuted;
                _executor.AfterActionExecuted -= OnAfterActionExecuted;
            }
            FocusWatch.Stop(_onFocusChanged);
            if (_queues != null)
            {
                _queues.ActionResumed -= OnActionResumed;
                _queues.ActionEnqueued -= OnActionEnqueued;
            }
            if (_choices != null) _choices.PlayerChoiceReceived -= OnPlayerChoiceReceived;
            if (_restSite != null)
            {
                _restSite.BeforePlayerOptionChosen -= OnRestSiteOptionOpened;
                _restSite.AfterPlayerOptionChosen -= OnRestSiteOptionChosen;
            }
            _endRelicAwards?.Invoke();
            _endRelicAwards = null;
            if (_checksums != null) _checksums.ChecksumGenerated -= OnChecksumGenerated;
            UnsubscribeSideData();
            rm.RoomEntered -= OnRoomEntered;
            rm.RoomExited -= OnRoomExited;
            rm.ActEntered -= OnActEntered;
            var cm = CombatManager.Instance;
            cm.CombatSetUp -= OnCombatSetUp;
            cm.CombatEnded -= OnCombatEnded;
            cm.TurnStarted -= OnTurnStarted;
            cm.TurnEnded -= OnTurnEnded;
        }
        catch (Exception ex)
        {
            ModEntry.LogError($"Unsubscribing failed (harmless): {ex.Message}");
        }
    }

    /// <summary>
    /// The dread streak <c>RunManager.OnEnded</c> passes to <c>CreateRunHistoryEntry</c> (v0.115 and later; read before
    /// OnEnded updates the progress save). Only for a run the game does not keep, whose entry the session has the game
    /// build (<see cref="RunHistoryCapture"/>). 0 on builds whose history has none.
    /// </summary>
    public int DreadStreakForHistory() =>
        Cairn.Mods.RunHistoryEntry.StreakNow(_state);

    private byte[]? _runHistory;

    /// <summary>The game wrote the run's history entry (its <c>.run</c>), or built it for <see cref="RunHistoryCapture"/>.</summary>
    public void OnRunHistory(RunHistory history)
    {
        if (_ended) return;
        try
        {
            // As RunHistorySaveManager.SaveHistory stamps it before writing the .run.
            history.SchemaVersion = SaveManager.Instance.GetLatestSchemaVersion<RunHistory>();
            _runHistory = Encoding.UTF8.GetBytes(SaveManager.ToJson(history));
        }
        catch (Exception ex) { ModEntry.LogError($"Run history entry not read: {ex.Message}"); }
    }

    /// <summary>
    /// The run ended (victory, defeat, abandon): the run-end boundary, the RunEnd record with the run's history entry
    /// (spec 5.9: the one the game wrote as its <c>.run</c>, or for a run it does not keep, the one it builds from
    /// <paramref name="finalSave"/>), then close and repack (spec 3.4).
    /// </summary>
    public void End(bool isVictory, int score, SerializableRun? finalSave = null, int dreadStreak = 0)
    {
        if (_ended) return;
        Guarded("mod choice", FlushModChoices);
        Guarded("fight-end checkpoint", FlushFightEnd);
        CloseSideViews();
        WriteBoundary(BoundaryType.RunEnd, includeRng: true);
        FlushReserved();
        bool abandoned = RunManager.Instance.IsAbandoned;
        int result = isVictory ? 0 : abandoned ? 2 : 1;
        if (_runHistory == null && finalSave != null)
            Guarded("run history entry", () => RunHistoryCapture.Build(finalSave, isVictory, abandoned, dreadStreak, this));
        if (_runHistory != null)
            Guarded("run end", () => Emit(Records.MakeRunEnd(result, _runHistory)));
        else
            ModEntry.Log("No run history entry to record (the RunEnd is left out).");
        StandIns.SaveNames(_state, _ids);
        _ended = true;
        Unsubscribe();
        if (Current == this) Current = null;
        var claims = CborValue.NewMap().Set(1, result).Set(2, _state.TotalFloor).Set(3, score).Set(4, _state.CurrentActIndex);
        // A joiner's tape that went on from the host's save: the game names the run's .run by the host's start time (spec 4).
        if (_tapeStart > 0 && GameFacts.RunStartTime() is { } start && start != _tapeStart) claims.Set(ReplayedRun.ClaimsStartTime, (ulong)start);
        _sink.Close(claims, RecorderConfig.Current.Repack);
        LogRoundTrips();
        ModEntry.Log($"Run ended ({(result == 0 ? "victory" : result == 1 ? "defeat" : "abandoned")}); closing tapes/{_sink.Name}" +
                     (_faults > 0 || _disarmed ? " (faults were recorded)." : "."));
    }

    /// <summary>The run is torn down without ending (save and quit): the tape stays in progress for the next session.</summary>
    public void Detach(string why)
    {
        if (_ended) return;
        StandIns.SaveNames(_state, _ids);
        Guarded("mod choice", FlushModChoices);
        Guarded("fight-end checkpoint", FlushFightEnd);
        if (CloseUnsavedBranch(why)) return;
        _ended = true;
        Unsubscribe();
        if (Current == this) Current = null;
        LogRoundTrips();
        _sink.Detach();
        ModEntry.Log($"Stopped recording tapes/{_sink.Name}: {why}.");
    }

    // ------------------------------------------------------------------ writing

    /// <param name="input">The local player's input this record stands for (think time and lag, spec 5.13).</param>
    /// <param name="inputAtMs">For other records, the clock time of the request the record stands for (lag only).</param>
    private long Emit(CborValue record, TapeClock.Input? input = null, long? inputAtMs = null)
    {
        // A pick on a mod's screen waits for a Choice that would cover it; any other record comes after it.
        FlushModChoices();
        ReadSpeed();
        var stamp = _clock.Take(input, inputAtMs);
        if (record.GetUInt(0) != (ulong)Records.Session) _inPlaceWritten = false;
        if (_heldFightEnd != null)
        {
            if (!SettlesFightEnd(record)) { _heldAfter.Add((record, stamp)); return -1; }
            FlushFightEnd();
        }
        return Append(record, stamp);
    }

    /// <summary>Writes a record, its timing keys added in tape order (<see cref="TapeClock.Apply"/>).</summary>
    private long Append(CborValue record, TapeClock.Stamp stamp)
    {
        if (_sink.Failed != null && !_disarmed)
        {
            _disarmed = true;
            ModEntry.LogError($"The tape writer stopped ({_sink.Failed}); nothing more is recorded this session.");
        }
        _clock.Apply(record, stamp);
        AttachSideData(record); // keys 33 and 34 ride on the next record written (format spec 5.12)
        return _sink.Append(record);
    }

    /// <summary>
    /// The game speed (key 28): the fast-mode setting, which the player can change mid-run, and the engine time scale
    /// (a debug control, open to other mods too, and Cairn Playback's seeks). Both change how long animations take.
    /// </summary>
    private void ReadSpeed()
    {
        try
        {
            string fastMode = SaveManager.Instance.PrefsSave.FastMode.ToString();
            _clock.SetSpeed(fastMode, (long)Math.Round(Godot.Engine.TimeScale * 1000));
        }
        catch { /* timing only: the last known speed stays */ }
    }

    // A fight-end checkpoint (point 2) waits for the fight's end to settle before its key 6 is read (1.6.0): the game
    // saves inside its combat end, and a fight won as the enemies' turn ends switches sides after that (CombatManager
    // EndEnemyTurn: its IsCombatEnding guard is false once the combat is over), counting the players' turn up. Its save,
    // counters and mod state are taken at the save; the records after it wait with it, in order, so the tape reads as
    // before. Written at the side switch (CombatManager.TurnEnded), else before the next record a player's input makes,
    // the next checkpoint or room change, or the session's end.
    private Func<CborValue>? _heldFightEnd;
    private TapeClock.Stamp _heldFightEndStamp;
    private readonly List<(CborValue Record, TapeClock.Stamp Stamp)> _heldAfter = new();

    private static bool SettlesFightEnd(CborValue record)
    {
        switch ((int)(record.GetUInt(0) ?? 0))
        {
            case Records.Action: case Records.Choice: case Records.Session: case Records.RewardClaim: case Records.ShopBuy: case Records.Opened:
            case Records.RestOption: case Records.NetMessage: case Records.ConsoleCommand: case Records.ModChoice:
            case Records.Checkpoint:
                return true;
            case Records.Boundary:
                return record.GetUInt(2) is not ((ulong)BoundaryType.CombatEnd or (ulong)BoundaryType.TurnStart);
            default:
                return false;
        }
    }

    /// <summary>Writes a held fight-end checkpoint, with the players' combat state as it stands now, and the records after it.</summary>
    private void FlushFightEnd()
    {
        if (_heldFightEnd is not { } make) return;
        _heldFightEnd = null;
        var held = _heldAfter.ToList();
        _heldAfter.Clear();
        Append(make(), _heldFightEndStamp);
        foreach (var (r, stamp) in held) Append(r, stamp);
    }

    /// <summary>The game switched sides (<c>CombatManager.TurnEnded</c>): after a fight's end, its last change to the turn.</summary>
    private void OnTurnEnded(CombatState _)
    {
        if (_heldFightEnd != null) Guarded("fight-end checkpoint", FlushFightEnd);
    }

    // A replayer's in-place reset (spec 5.6, Session key 42 = 3): one Session per reset, however many counters it sets.
    private bool _inPlaceWritten;

    /// <summary>
    /// A replayer set one of the run's ID counters lower than it stands (Patches.cs, <c>ActionIdLoweredPatch</c> and the
    /// next two): the replayed tape resumed here and the replayer resets the counters as the game's reload left them,
    /// without loading (cairn-old-spgn <c>ResumeReload</c>). Written now, before the next record, as a Session in place,
    /// so a replay of this tape makes the same reset at the same point.
    /// </summary>
    public void OnCountersLowered(string what) => Guarded("session in place", () =>
    {
        if (_inPlaceWritten) return;
        FlushReserved();
        Emit(Records.MakeSession(DateTimeOffset.UtcNow.ToUnixTimeSeconds(), GameFacts.RunRng(_state), GameFacts.PlayerRng(_state),
            null, null, null, null, Records.ResumeInPlace, null));
        _inPlaceWritten = true;
        ModEntry.Log($"The run's ID counters were reset in place ({what}): a replayed resume; Session in place written.");
    });

    private void Guarded(string what, Action body)
    {
        if (_disarmed || _ended) return;
        try
        {
            body();
        }
        catch (Exception ex)
        {
            _faults++;
            _disarmed = true;
            ModEntry.LogError($"Recorder fault in {what}; recording stops for this session and the tape is marked incomplete. {ex}");
            try { if (_heldFightEnd != null) FlushFightEnd(); }
            catch { /* the fault below still goes in */ }
            try
            {
                var fault = Records.MakeFault($"{what}: {ex.GetType().Name}: {ex.Message}");
                _clock.Apply(fault, _clock.Take());
                _sink.Append(fault);
            }
            catch { /* nothing more to do */ }
        }
    }

    private enum BoundaryType { RunStart = 0, RoomEnter = 1, RoomExit = 2, ActEnter = 3, CombatStart = 4, CombatEnd = 5, TurnStart = 6, RunEnd = 7 }

    private void WriteBoundary(BoundaryType type, bool includeRng, string? data = null, RngSnapshot? rng = null) => Guarded($"boundary {type}", () =>
    {
        var player = type == BoundaryType.TurnStart ? null : GameFacts.AnchorPlayer(_state);
        bool roomEnter = type == BoundaryType.RoomEnter, runEnd = type == BoundaryType.RunEnd;
        Emit(Records.MakeBoundary((int)type,
            includeRng ? rng?.Run ?? GameFacts.RunRng(_state) : null,
            includeRng ? rng?.Players ?? GameFacts.PlayerRng(_state) : null,
            _state.TotalFloor, _state.CurrentActIndex, GameFacts.RoomName(_state), data,
            player == null ? null : GameFacts.StateAnchor(player, includeRelics: runEnd),
            roomEnter ? GameFacts.CurrentEventId(_state) : null,
            roomEnter ? GameFacts.CurrentRestOptions(_state) : null,
            player == null ? null : GameFacts.PlayerStates(_state, includeRelics: runEnd),
            roomEnter && !_modStateOff ? _modStateDigest : null,
            roomEnter ? _roomCheckpoint : null));
        if (roomEnter) _roomCheckpoint = null;
        if (type is BoundaryType.RoomEnter or BoundaryType.RoomExit) ResetRoomContext();
        // A boundary changes what the player can do next (a turn, a room, rewards): the game waits on them from here.
        _clock.MarkReady();
    });

    /// <summary>A save as the tape holds it: the game's JSON with the players' stand-ins (format spec 5.14), so that the mod-state
    /// digests and a resume's hash are over what a replay sees.</summary>
    private byte[] Json(SerializableRun save) => _ids.Bytes(Encoding.UTF8.GetBytes(SaveManager.ToJson(save)));

    /// <summary>
    /// The game is about to save (<c>SaveManager.SaveRun</c>, called whether or not this run saves): a checkpoint of
    /// the same save (spec 5.4). A map move's save (no pre-finished room) is a room entry: the body chunk is cut first.
    /// </summary>
    public void OnGameSaving(AbstractRoom? preFinishedRoom)
    {
        int point = preFinishedRoom switch
        {
            null => Records.PointRoom,
            EventRoom => Records.PointEventEnd,
            _ => Records.PointFightEnd,
        };
        WriteCheckpoint(point, () => RunManager.Instance.ToSave(preFinishedRoom), optional: false);
    }

    /// <summary>
    /// A fight inside an event is about to be entered (<c>RunManager.EnterRoomInternal</c> with a combat room whose
    /// parent is the event): a checkpoint of point 4 (spec 5.4), so a seek or a Back into that fight loads it instead of
    /// replaying the event. The same rule as a fight's room entry: the save is made before the fight's room is entered,
    /// its monsters not yet made (their HP rolls are the run's), so the game builds the fight from the save as it did.
    /// The game has no save here (it refuses to serialize an unfinished event fight), so the save is the run's
    /// <c>ToSave(null)</c> with that combat room, unfinished, as its pre-finished room, written as the game writes a
    /// combat room. A fight whose monsters already stand in the event (a combat-layout event: the game's room has
    /// <c>ShouldCreateCombat</c> false and the combat state the event made at its start) rolled their HP at the event's
    /// start (<see cref="OnEventLayoutBuilt"/>); its save gets the RNG streams those rolls moved as they were before
    /// them, so a load that enters the event again (which makes the monsters again) rolls the same HP and leaves the
    /// RNG where the recording's fight started. Only when nothing drew from those streams since, and the rolls moved
    /// no player's RNG; else none, and a seek there loads the event's room entry as before 1.11.0. Any other fight whose
    /// monsters were made before its room was entered gets none either.
    /// </summary>
    public void OnEventFightStarting(CombatRoom room) => Guarded("event fight checkpoint", () =>
    {
        SerializableRun save;
        if (room.ShouldCreateCombat)
        {
            if (room.Encounter.HaveMonstersBeenGenerated) return;
            save = EventFightSave(room);
        }
        else
        {
            var layout = _layoutRolls;
            if (layout == null || !ReferenceEquals(layout.State, room.CombatState))
            {
                ModEntry.Log("Event fight in a combat-layout event: its monsters' rolls at the event's start were not seen; no event fight checkpoint.");
                return;
            }
            save = EventFightSave(room);
            if (!layout.RewindInto(save.SerializableRng, out string why))
            {
                ModEntry.Log($"Event fight in a combat-layout event: {why}; no event fight checkpoint.");
                return;
            }
        }
        var json = Json(save);
        FlushReserved();
        FlushFightEnd();
        var counters = ReadCounters();
        var modState = ModStateOf(json);
        long n = Emit(Records.MakeCheckpoint(Records.PointEventFightStart, _state.TotalFloor, json, SchemaVersion(), counters, modState, ReadLeftovers()));
        // The fight's room entry names it (Boundary key 41).
        if (n >= 0) _roomCheckpoint = n;
    });

    private LayoutRolls? _layoutRolls;

    /// <summary>
    /// The game readied an event's fight as the event was entered (<c>EventCombatSynchronizer.InitializeForEvent</c>):
    /// for a combat-layout event <paramref name="layout"/> is the combat state it made, monsters and all, and
    /// <paramref name="before"/> the RNG before it did. Kept for that event's fight checkpoint.
    /// </summary>
    public void OnEventLayoutBuilt(CombatState? layout, RunRngSnapshot? before) => Guarded("event layout", () =>
    {
        _layoutRolls = null;
        if (layout == null || before == null) return;
        var after = RunRngSnapshot.Take();
        if (after != null) _layoutRolls = new LayoutRolls(layout, before, after);
    });

    /// <summary>The run's save with <paramref name="room"/>, not finished, as its pre-finished room: the fields of the
    /// game's <c>CombatRoom.ToSerializable</c>, which throws for an unfinished fight inside an event.</summary>
    private static SerializableRun EventFightSave(CombatRoom room)
    {
        var save = RunManager.Instance.ToSave(null);
        var serializable = new SerializableRoom
        {
            RoomType = room.RoomType,
            EncounterId = room.Encounter.Id,
            IsPreFinished = false,
            GoldProportion = room.GoldProportion,
            ParentEventId = room.ParentEventId,
            ShouldResumeParentEvent = room.ShouldResumeParentEventAfterCombat,
            EncounterState = room.Encounter.SaveCustomState(),
        };
        foreach (var (player, rewards) in room.ExtraRewards)
            serializable.ExtraRewards[player.NetId] = rewards.Select(r => r.ToSerializable()).ToList();
        save.PreFinishedRoom = serializable;
        return save;
    }

    private void WriteCheckpoint(int point, Func<SerializableRun> save, bool optional) =>
        WriteCheckpoint(point, () => Json(save()), optional);

    private void WriteCheckpoint(int point, Func<byte[]> save, bool optional) => Guarded($"checkpoint {point}", () =>
    {
        byte[] json;
        try { json = save(); }
        catch (Exception ex) when (optional)
        {
            ModEntry.Log($"No start checkpoint ({ex.GetType().Name}: {ex.Message}); the first room's checkpoint stands in.");
            return;
        }
        FlushReserved();
        FlushFightEnd();
        if (point is Records.PointRoom) _sink.Cut();
        var counters = ReadCounters();
        var modState = ModStateAt(point, json);
        if (point == Records.PointFightEnd)
        {
            // Key 6 once the fight's end settles (_heldFightEnd above).
            FlushModChoices();
            _inPlaceWritten = false;
            int floor = _state.TotalFloor, schema = SchemaVersion();
            ReadSpeed();
            _heldFightEndStamp = _clock.Take();
            _heldFightEnd = () => Records.MakeCheckpoint(point, floor, json, schema, counters, modState, ReadLeftovers());
            _heldAfter.AddRange(_afterCheckpoint.Select(r => (r, _heldFightEndStamp)));
            _afterCheckpoint.Clear();
            return;
        }
        long n = Emit(Records.MakeCheckpoint(point, _state.TotalFloor, json, SchemaVersion(), counters, modState, ReadLeftovers()));
        foreach (var r in _afterCheckpoint) Emit(r);
        _afterCheckpoint.Clear();
        if (point is Records.PointStart or Records.PointRoom) _roomCheckpoint = n;
    });

    private static int SchemaVersion()
    {
        try { return SaveManager.Instance.GetLatestSchemaVersion<SerializableRun>(); }
        catch { return 0; }
    }

    /// <summary>
    /// Checkpoint key 6 (spec 5.4): each player's combat state as the last fight left it (turn number, phase, energy,
    /// stars), which the game keeps until the next fight and its state checksum reads, but its save does not hold. A
    /// player with no combat state yet is left out; null (key 6 absent) when none has one or it cannot be read.
    /// </summary>
    private List<CombatLeftovers>? ReadLeftovers()
    {
        try
        {
            var list = new List<CombatLeftovers>();
            foreach (var p in _state.Players)
                if (p.PlayerCombatState is { } pcs)
                    list.Add(new CombatLeftovers(p.NetId, pcs.TurnNumber, (int)pcs.Phase, pcs.Energy, pcs.Stars));
            return list.Count > 0 ? list : null;
        }
        catch (Exception ex)
        {
            ModEntry.LogError($"Could not read the players' combat state (checkpoint key 6 left out): {ex.Message}");
            return null;
        }
    }

    /// <summary>Checkpoint key 5 (design 5.3), from the game's public counters. Null (and the key left out) if unreadable.</summary>
    private Counters? ReadCounters()
    {
        try
        {
            var rm = RunManager.Instance;
            var choices = rm.PlayerChoiceSynchronizer.ChoiceIds;
            var rewards = rm.RewardsSetSynchronizer.GetNextRewardIds().ToList();
            var players = new List<(ulong, uint, int)>();
            for (int i = 0; i < _state.Players.Count; i++)
                players.Add((_state.Players[i].NetId, i < choices.Count ? choices[i] : 0u, i < rewards.Count ? rewards[i] : 0));
            return new Counters(rm.ActionQueueSet.NextActionId, rm.ActionQueueSynchronizer.NextHookId, players);
        }
        catch (Exception ex)
        {
            if (_countersOk) ModEntry.LogError($"Could not read the game's counters (checkpoints carry none from here): {ex.Message}");
            _countersOk = false;
            return null;
        }
    }

    private void ResetRoomContext()
    {
        _deckIndices.Clear();
        _pendingCardRewards.Clear();
        _pendingDeckRewards.Clear();
        _pendingChoiceIds.Clear();
        _pendingShops.Clear();
        _skippedRewards.Clear();
        _actionOwners.Clear();
        _earlyResumes.Clear();
    }

    private List<int> DeckIndices(ulong owner)
    {
        if (!_deckIndices.TryGetValue(owner, out var list)) _deckIndices[owner] = list = new List<int>();
        return list;
    }

    private static ulong? OwnerOf(Reward reward)
    {
        try { return reward.Player?.NetId; }
        catch { return null; }
    }

    private ulong RewardOwner(Reward reward) => OwnerOf(reward) ?? GameFacts.LocalOwner(_state);

    private ulong EntryOwner(MerchantEntry entry)
    {
        try { if (Cairn.Mods.Shops.Buyer(entry) is { } p) return p.NetId; }
        catch { /* fall back to the local player */ }
        return GameFacts.LocalOwner(_state);
    }

    private byte[] Serialize(IPacketSerializable value)
    {
        _packet.Reset();
        value.Serialize(_packet);
        return _packet.Buffer.AsSpan(0, _packet.BytePosition).ToArray();
    }

    private void WriteAux(string type, ulong owner, string? data = null, string? data2 = null, int? index = null, int? gold = null,
        TapeClock.Input? input = null) =>
        Emit(Records.MakeAux(type, owner, data, data2, index, gold), input);

    /// <summary>The input of a decision by <paramref name="owner"/>, when that is the local player (spec 5.13 think time).</summary>
    private TapeClock.Input? LocalInput(ulong owner) => owner == GameFacts.LocalOwner(_state) ? _clock.TakeInput() : null;
}
