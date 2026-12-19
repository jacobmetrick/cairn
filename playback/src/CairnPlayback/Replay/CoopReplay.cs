using System.Collections;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Actions;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Multiplayer.Quality;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Runs;

namespace CairnPlayback;

/// <summary>
/// The net service of a co-op replay: the replaying game is the host of a lobby whose other players are the tape
/// (design 8: each seat's tape replays that seat's view). Ported from cairn-old-spgn <c>CoopReplay.cs</c> (c32aeabb).
/// <para>
/// The game's own <c>NetReplayGameService</c> (<c>NetGameType.Replay</c>) is not used: in Replay mode
/// <c>ActionQueueSynchronizer.RequestEnqueue</c>, <c>RequestEnqueueHookAction</c> and
/// <c>RequestResumeActionAfterPlayerChoice</c> do nothing for anyone, the ready-to-begin-enemy-turn action is never
/// requested, and no handler receives a message. As a host, the recording player plays through the same paths as a
/// single-player replay, the game issues its own hook actions, resumes and map moves, and each teammate's input reaches
/// the game as the message the recording machine received from that teammate (<see cref="Deliver"/>). Nothing is sent
/// anywhere; <see cref="SendMessage{T}(T)"/> drops everything.
/// </para>
/// </summary>
internal sealed class ReplayHostService : INetGameService
{
    private readonly Dictionary<Type, List<Delegate>> _handlers = new();
    private bool _isLoading;

    public ReplayHostService(ulong netId) => NetId = netId;

    public ulong NetId { get; }
    public bool IsConnected => true;
    public bool IsGameLoading => _isLoading;
    public NetGameType Type => NetGameType.Host;
    public PlatformType Platform => PlatformType.None;
    public PeerVersionInfo LocalVersion { get; } = PeerVersionInfo.LocalDefault();

    // Never raised: a replay has no connection to lose.
    public event Action<NetErrorInfo>? Disconnected { add { } remove { } }

    public void SendMessage<T>(T message, ulong playerId) where T : INetMessage { }

    public void SendMessage<T>(T message) where T : INetMessage { }

    public void RegisterMessageHandler<T>(MessageHandlerDelegate<T> handler) where T : INetMessage
    {
        if (!_handlers.TryGetValue(typeof(T), out var list)) _handlers[typeof(T)] = list = new List<Delegate>();
        list.Add(handler);
    }

    public void UnregisterMessageHandler<T>(MessageHandlerDelegate<T> handler) where T : INetMessage
    {
        if (_handlers.TryGetValue(typeof(T), out var list)) list.Remove(handler);
    }

    /// <summary>
    /// Hands a teammate's message to every handler registered for its type, as the game's message bus does when a
    /// message arrives. Location-targeted messages go through <c>RunLocationTargetedMessageBuffer</c>, which holds
    /// them until the run reaches their location. False when nothing handles the type.
    /// </summary>
    public bool Deliver(INetMessage message, ulong senderId)
    {
        if (!_handlers.TryGetValue(message.GetType(), out var list) || list.Count == 0) return false;
        foreach (var handler in list.ToArray())
        {
            try { handler.DynamicInvoke(message, senderId); }
            catch (TargetInvocationException ex) when (ex.InnerException != null) { throw ex.InnerException; }
        }
        return true;
    }

    public void Update() { }

    public void Disconnect(NetError reason, bool now = false) { }

    public ConnectionStats? GetStatsForPeer(ulong peerId) => new ConnectionStats(peerId);

    public void SetGameLoading(bool isLoading) => _isLoading = isLoading;

    public void SetBufferMessages(bool bufferMessages) { }

    public string? GetRawLobbyIdentifier() => null;

    public static ReplayHostService? Current => RunManager.Instance.NetService as ReplayHostService;
}

/// <summary>Reads the game's queues for the teammate inputs that name an action or hook by its live ID.</summary>
internal static class CoopQueues
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static readonly FieldInfo? HookActionsField = typeof(ActionQueueSynchronizer).GetField("_hookActions", Instance);

    /// <summary>The player's action paused for their choice (the one a resume request names), or null.</summary>
    public static GameAction? PausedForChoice(ulong owner)
    {
        var running = RunManager.Instance.ActionExecutor.CurrentlyRunningAction;
        if (running is { State: GameActionState.GatheringPlayerChoice } && running.OwnerId == owner) return running;
        return GameQueues.QueuedActions().FirstOrDefault(a => a.OwnerId == owner && a.State == GameActionState.GatheringPlayerChoice);
    }

    /// <summary>The game waits for another player: a choice of theirs that has not come
    /// (<c>PlayerChoiceSynchronizer.WaitForRemoteChoice</c>), or rewards offered to them and not all taken or left.</summary>
    public static bool AnyOtherPlayersChoiceOpen => OtherPlayersWithChoiceOpen > 0;

    /// <summary>How many other players the game waits for so.</summary>
    public static int OtherPlayersWithChoiceOpen
    {
        get
        {
            var open = new HashSet<ulong>();
            if (RunManager.Instance.DebugOnlyGetState() is { } run)
                foreach (var p in run.Players)
                    if (!LocalContext.IsMe(p) && CoopView.CurrentRewardsSet(p) != null) open.Add(p.NetId);
            if (RunManager.Instance.PlayerChoiceSynchronizer is not { } sync
                || sync.GetType().GetField("_receivedChoices", Instance)?.GetValue(sync) is not IEnumerable choices) return open.Count;
            foreach (object? c in choices)
                if (c?.GetType().GetField("completionSource", Instance)?.GetValue(c) is TaskCompletionSource<NetPlayerChoiceResult> { Task.IsCompleted: false }
                    && c.GetType().GetField("senderId", Instance)?.GetValue(c) is ulong sender) open.Add(sender);
            return open.Count;
        }
    }

    /// <summary>Co-op: a hook action is made and waits for its player's request.</summary>
    public static bool AnyPendingHook => ReplayHostService.Current != null
        && HookActionsField?.GetValue(RunManager.Instance.ActionQueueSynchronizer) is ICollection { Count: > 0 };

    /// <summary>Hook actions the game generated for this owner and is waiting for that player to request.</summary>
    public static IEnumerable<GenericHookGameAction> PendingHooks(ulong owner)
    {
        if (HookActionsField?.GetValue(RunManager.Instance.ActionQueueSynchronizer) is not IEnumerable hooks) yield break;
        foreach (var h in hooks)
            if (h is GenericHookGameAction hook && hook.OwnerId == owner) yield return hook;
    }
}

/// <summary>
/// Player names in a co-op replay. The replay's host is on no platform, so the game would show each player's net ID
/// as their name. A co-op replay shows "Player N" by slot, or on one's own run the real name (PlayerNames, format spec 5.14).
/// </summary>
[HarmonyPatch(typeof(PlatformUtil), nameof(PlatformUtil.GetPlayerNameRaw))]
internal static class ReplayPlayerNames
{
    [HarmonyPrefix]
    public static bool Prefix(ulong playerId, ref string __result)
    {
        // PlayerNames asking the platform for a real ID: the game's own lookup.
        if (PlayerNames.Asking) return true;
        // Run History's page of a tape with stand-ins (no .run): "Player N", not the stand-in's number.
        if (ReplayHostService.Current == null && RunHistoryTapes.TapePageName(playerId) is { } page) { __result = page; return false; }
        if (ReplayHostService.Current == null || RunManager.Instance.DebugOnlyGetState() is not { } state) return true;
        int slot = state.Players.ToList().FindIndex(p => p.NetId == playerId);
        if (slot < 0) return true;
        // One's own run: the real name from its .run (PlayerNames), else the slot.
        __result = PlayerNames.Of(playerId) ?? Texts.Get("player.name", slot + 1);
        return false;
    }
}

/// <summary>
/// The game's <c>RunLobby.AbandonRun</c> casts the net service to the Steam host service to tell clients. In a co-op
/// replay there are no clients: abandon the way a client does when the host says so.
/// </summary>
[HarmonyPatch(typeof(RunLobby), nameof(RunLobby.AbandonRun))]
internal static class ReplayAbandon
{
    [HarmonyPrefix]
    public static bool Prefix()
    {
        if (ReplayHostService.Current == null) return true;
        ((IRunLobbyListener)RunManager.Instance).RunAbandoned();
        return false;
    }
}

/// <summary>
/// Players who vote for different rooms: the host's game picks one of the votes with an RNG of its own
/// (<c>map_point_selection</c>), which no save holds, so it starts again at a load, and after a seek or a Back by load the
/// pick could be the other room (GF3JAA623YPV floor 6 to 7, from floors 2 to 4: a fight for the event). The tape holds the
/// recorded host's pick (the map move), so while the game picks, every vote is for that room; the RNG is read as ever.
/// Left alone when no vote is for the recorded room, and past the tape's end.
/// </summary>
[HarmonyPatch(typeof(MapSelectionSynchronizer), "MoveToMapCoord")]
internal static class RecordedMapPick
{
    private static readonly AccessTools.FieldRef<MapSelectionSynchronizer, List<MapVote?>> VotesOf =
        AccessTools.FieldRefAccess<MapSelectionSynchronizer, List<MapVote?>>("_votes");

    [HarmonyPrefix]
    public static void Prefix(MapSelectionSynchronizer __instance, out List<MapVote?>? __state)
    {
        __state = null;
        if (ReplayHostService.Current == null || ReplayController.Active is not { } replay || replay.NextRecordedMove() is not { } recorded) return;
        var votes = VotesOf(__instance);
        if (votes.All(v => v?.coord == recorded) || votes.FirstOrDefault(v => v?.coord == recorded) is not { } chosen) return;
        __state = votes.ToList();
        for (int i = 0; i < votes.Count; i++) votes[i] = chosen;
        replay.Log.Line($"The players voted for different rooms: the recorded pick is {recorded}.");
    }

    [HarmonyFinalizer]
    public static void Finalizer(MapSelectionSynchronizer __instance, List<MapVote?>? __state)
    {
        if (__state == null) return;
        var votes = VotesOf(__instance);
        for (int i = 0; i < votes.Count && i < __state.Count; i++) votes[i] = __state[i];
    }
}

/// <summary>
/// A shared event whose players vote for different options: as <see cref="RecordedMapPick"/>, the host's game picks one of
/// the votes with an RNG no save holds (<c>event_synchronizer</c>). The recorded pick is the host's message on the tape
/// (a joiner's tape always, a host's from Cairn Recorder 1.20.0 on); an older host's tape leaves the game its own pick.
/// </summary>
[HarmonyPatch(typeof(EventSynchronizer), "ChooseSharedEventOption")]
internal static class RecordedSharedEventPick
{
    private static readonly AccessTools.FieldRef<EventSynchronizer, List<uint?>> VotesOf =
        AccessTools.FieldRefAccess<EventSynchronizer, List<uint?>>("_playerVotes");
    private static readonly AccessTools.FieldRef<EventSynchronizer, uint> PageOf =
        AccessTools.FieldRefAccess<EventSynchronizer, uint>("_pageIndex");

    /// <summary>
    /// A teammate's vote, for the page being voted on. The host's game sends its own vote only after counting it, and the last
    /// vote turns the page, so a host who voted last sends the next page's number (v0.114: <c>ChooseLocalOption</c>). The
    /// recording joiner had the outcome by then and dropped the vote; the replay is the host and waits for it (0.39.1).
    /// </summary>
    internal static MegaCrit.Sts2.Core.Multiplayer.Serialization.INetMessage OnLivePage(MegaCrit.Sts2.Core.Multiplayer.Serialization.INetMessage message)
    {
        if (message is not MegaCrit.Sts2.Core.Multiplayer.Messages.Game.Sync.VotedForSharedEventOptionMessage vote) return message;
        uint page = PageOf(RunManager.Instance.EventSynchronizer);
        if (vote.pageIndex > page) vote.pageIndex = page;
        return vote;
    }

    [HarmonyPrefix]
    public static void Prefix(EventSynchronizer __instance)
    {
        if (ReplayHostService.Current == null || ReplayController.Active is not { } replay) return;
        var votes = VotesOf(__instance);
        if (votes.Distinct().Count() < 2) return;
        if (replay.NextRecordedSharedOption(PageOf(__instance)) is not { } recorded)
        {
            replay.Log.Line("The players voted for different options of a shared event, and the tape does not hold the option it took: the game picks.");
            return;
        }
        if (!votes.Contains(recorded)) return;
        // The game clears the votes once the option is taken, so they are not put back.
        for (int i = 0; i < votes.Count; i++) votes[i] = recorded;
        replay.Log.Line($"The players voted for different options of a shared event: the recorded one is {recorded}.");
    }
}
