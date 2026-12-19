using System.Diagnostics;
using System.Reflection;
using System.Text.Json.Nodes;
using CairnPlayback.Core;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace CairnPlayback;

/// <summary>
/// Loads a run from a checkpoint's save, without saving (design 11.1: "seek by checkpoint as the only seek"). The steps
/// are the main menu's Continue (<c>NMainMenu.OnContinueButtonPressedAsync</c>): <c>SaveManager.FromJson</c>,
/// <c>RunState.FromSerializable</c>, <c>RunManager.SetUpSavedSingleplayer</c>, <c>InitializeNetworking</c>,
/// <c>NGame.LoadRun</c>, with <see cref="SavedRun"/> in place of <c>SetUpSavedSingleplayer</c> so the player's
/// <c>current_run.save</c> is never written. Then the counters a save does not hold, from the checkpoint (registry 3.9
/// key 5). Ported from cairn-old-spgn <c>RunSetup.StartFromSave</c> (c32aeabb); the save is the recorded run's own, so
/// unlocks, acts and modifiers come with it and no run plan or run-history lookup is needed.
/// </summary>
internal static class CheckpointLoad
{
    /// <summary>Net ID of the player in a single-player run (<c>NetSingleplayerGameService.NetId</c>).</summary>
    public const ulong SingleplayerNetId = 1;

    /// <summary>Checkpoint key 1 of an event fight's start (registry 3.9; Cairn Recorder 1.10.0).</summary>
    public const long EventFightStartPoint = 4;

    public sealed class Timings
    {
        public double ReadSaveMs, SetUpMs, LoadRunMs;
        /// <summary>The run's facts as set up from the save, before its room is entered (whose entry hooks can change
        /// them: Lord's Parasol buys a shop's stock on entry).</summary>
        public SaveFacts? BeforeRoom;
    }

    /// <param name="afterSetUp">Called once the run is set up and before its room loads (a replay attaches its checks
    /// there, so it sees the checksums and boundaries the load raises).</param>
    /// <param name="localNetId">Co-op: the seat to watch (<see cref="SeatChoice"/>; by default the one that recorded the
    /// tape, header key 142). The run loads as the host of
    /// an empty lobby (<see cref="ReplayHostService"/>), that seat its local player.</param>
    public static async Task<RunState> LoadAsync(Checkpoint cp, Timings t, Action<string> log, Action? afterSetUp = null, ulong? localNetId = null, int roomsEntered = 0)
    {
        var sw = Stopwatch.StartNew();
        // As the game's Continue does: the main menu's music stops before a saved run loads.
        MegaCrit.Sts2.Core.Nodes.Audio.NAudioManager.Instance?.StopMusic();
        if (SaveCheck.Problem(cp.SaveJson) is { } bad) throw new InvalidDataException(bad);
        foreach (var (_, (turn, _, energy, stars)) in cp.Leftovers)
            if (turn is < 0 or > 100_000 || Math.Abs((long)energy) > 1_000_000 || Math.Abs((long)stars) > 1_000_000) throw new InvalidDataException("the last fight's state beside the save is out of bounds");
        var read = SaveManager.FromJson<SerializableRun>(cp.SaveJson);
        if (!read.Success || read.SaveData is not { } save)
            throw new InvalidDataException($"this game cannot read the checkpoint's save ({read.Status} {read.ErrorMessage})");
        if (SaveModels.Require(save) is { Count: > 0 } dropped)
            log($"the save sets {dropped.Count} propert{(dropped.Count == 1 ? "y" : "ies")} that are not saved ones; left out: {string.Join(", ", dropped.Distinct().Take(10))}");
        if (DropPlaceholderMap(save)) log($"checkpoint #{cp.Record} was saved before the act's map was made: the game makes it, as it did in the recording.");
        bool coop = save.Players.Count > 1;
        if (coop && (localNetId is not { } local || !save.Players.Any(p => p.NetId == local)))
            throw new NotSupportedException($"the save has {save.Players.Count} players and the tape does not name one of them as its seat (header key 142)");
        var state = RunState.FromSerializable(save);
        t.ReadSaveMs = sw.Elapsed.TotalMilliseconds;
        sw.Restart();

        INetGameService service = coop ? new ReplayHostService(localNetId!.Value) : new NetSingleplayerGameService();
        SavedRun.SetUp(state, save, service, disableCombatStateSync: coop);
        ApplyCounters(state, cp, log);
        ApplyRoomNumber(state, cp, save, roomsEntered, log);
        NGame.Instance!.ReactionContainer.InitializeNetworking(service);
        afterSetUp?.Invoke();
        t.SetUpMs = sw.Elapsed.TotalMilliseconds;
        sw.Restart();

        RestoreCombatLeftovers(state, cp);
        t.BeforeRoom = LiveFacts(state);
        // An event fight's start (point 4): its save holds the fight unfinished, which the game's load would enter
        // alone; EventFightLoad enters the event under it, as the recording had it.
        // An event fight's end (point 2, the fight's parent the event): the game's load puts the event under it itself.
        EventFightLoad.Loading = cp.Point == EventFightStartPoint;
        EventFightLoad.LoadingFightEnd = save.PreFinishedRoom is { IsPreFinished: true, ParentEventId: not null };
        try
        {
            using (WaitWatch.Begin($"the game's LoadRun of checkpoint #{cp.Record} (point {cp.Point})"))
                await WithinAsync(NGame.Instance.LoadRun(state, save.PreFinishedRoom), LoadTimeoutSeconds, "the game's load of the run");
        }
        finally { EventFightLoad.Loading = false; EventFightLoad.LoadingFightEnd = false; }
        // A save with its fight finished (a fight-end checkpoint): entering that room set the player's combat state up
        // again, so the last fight's values go back after it. An event fight's start has its fight under way.
        if (save.PreFinishedRoom is { IsPreFinished: true }) RestoreCombatLeftovers(state, cp);
        t.LoadRunMs = sw.Elapsed.TotalMilliseconds;
        return state;
    }

    /// <summary>
    /// A recording's start (point 0 at the run's start) is saved before the game makes the first act's map, so the save holds the
    /// game's empty placeholder (<c>NullActMap</c>: no points), and a load would take that for the map. A run that starts
    /// at Neow never loads this save (its floor 1 has its own), but a profile's first run starts on the map itself: a Back to its first map
    /// vote loaded it, and the move threw as its room was not on the map (FIRSTTAPE1 `12:1`). Without the placeholder the game makes
    /// the map from the run's seed as it did then, a first run's starting fight with it (<c>RunManager.GenerateMap</c>).
    /// </summary>
    private static bool DropPlaceholderMap(SerializableRun save)
    {
        if (save.CurrentActIndex < 0 || save.CurrentActIndex >= save.Acts.Count) return false;
        var act = save.Acts[save.CurrentActIndex];
        if (act.SavedMap is not { Points.Count: 0 }) return false;
        act.SavedMap = null;
        return true;
    }

    /// <summary>A load the game never finishes is given up: the replay then goes back to the main menu. Real loads take a few seconds.</summary>
    private const double LoadTimeoutSeconds = 120;

    private static async Task WithinAsync(Task task, double seconds, string what)
    {
        if (await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(seconds))) != task)
        {
            _ = task.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            throw new TimeoutException($"{what} did not finish within {seconds:0} s");
        }
        await task;
    }

    /// <summary>
    /// The run-wide ID counters a save does not hold (design 5.3), as the recording had them at the checkpoint: next
    /// action and hook IDs, and per player the next choice and reward set IDs. All are in the game's state checksum.
    /// One the checkpoint leaves out stays as the load leaves it (0, as after the game's own reload).
    /// </summary>
    private static void ApplyCounters(RunState state, Checkpoint cp, Action<string> log)
    {
        var rm = RunManager.Instance;
        if (cp.NextActionId is uint action) rm.ActionQueueSet.FastForwardNextActionId(action);
        if (cp.NextHookId is uint hook) rm.ActionQueueSynchronizer.FastForwardHookId(hook);
        if (cp.PerPlayer.Count > 0)
        {
            var choices = new List<uint>();
            var rewards = new List<int>();
            foreach (var (netId, (choice, rewardSet)) in cp.PerPlayer)
            {
                int slot = state.Players.Count == 1 ? 0 : state.GetPlayer(netId) is { } p ? state.GetPlayerSlotIndex(p) : -1;
                if (slot < 0) continue;
                while (choices.Count <= slot) { choices.Add(0); rewards.Add(0); }
                choices[slot] = choice;
                rewards[slot] = (int)rewardSet;
            }
            // A run that has reserved no choice yet keeps an empty list (NetFullCombatState.nextChoiceIds is [] in the
            // recording, and [0] after a fast-forward to 0, which changes every state checksum: 5GA605Z88E8V from
            // floor 1). So the choice IDs are set only once one was reserved; the reward set IDs are listed from the start.
            // The game's list grows only up to the slot of the player who reserved (PlayerChoiceSynchronizer.ReserveChoiceId),
            // so it never ends in a 0: trailing slots that reserved none are left out too (co-op 743C77T9VBXN floor 2,
            // after only player 1's Neow choice: [1], not [1, 0], else every checksum of the fight after a load differs).
            while (choices.Count > 0 && choices[^1] == 0) choices.RemoveAt(choices.Count - 1);
            if (choices.Count > 0) rm.PlayerChoiceSynchronizer.FastForwardChoiceIds(choices);
            rm.RewardsSetSynchronizer.FastForwardRewardIds(rewards);
        }
        log($"counters from checkpoint #{cp.Record}: action {Show(cp.NextActionId)}, hook {Show(cp.NextHookId)}, "
            + (cp.PerPlayer.Count > 0 ? string.Join(", ", cp.PerPlayer.Select(kv => $"player {(state.GetPlayer(kv.Key) is { } p ? state.GetPlayerSlotIndex(p) + 1 : 0)} choice {kv.Value.Choice} reward set {kv.Value.RewardSet}")) : "no per-player counters"));
    }

    private static readonly PropertyInfo? NextRoomId = typeof(RunState).GetProperty(nameof(RunState.NextRoomId));

    /// <summary>
    /// The game numbers the rooms it enters at one map point from 0, a load starts again at 0, and a co-op message is held
    /// until its game has been in the room it names. So a load after several rooms at one map point (the console's
    /// <c>room</c>, <c>event</c> and <c>fight</c>) goes on from the recorded number: else every later message of a teammate in that
    /// room was held for good (0.39.0). The rooms the load itself enters again (an event under its fight) are counted off.
    /// </summary>
    private static void ApplyRoomNumber(RunState state, Checkpoint cp, SerializableRun save, int roomsEntered, Action<string> log)
    {
        int entersAgain = save.PreFinishedRoom == null ? 0 : cp.Point != EventFightStartPoint && save.PreFinishedRoom.ParentEventId != null ? 2 : 1;
        int next = roomsEntered - entersAgain;
        if (next <= 0 || NextRoomId?.GetSetMethod(nonPublic: true) is not { } set) return;
        set.Invoke(state, new object[] { next });
        log($"checkpoint #{cp.Record} is in room number {next} of its map point.");
    }

    private static string Show(uint? v) => v?.ToString() ?? "not recorded";

    private static readonly FieldInfo? StarsField =
        typeof(PlayerCombatState).GetField("_stars", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>
    /// The player's combat state as the last fight left it, which the state checksum reads before the next fight and a
    /// loaded run does not have: from the checkpoint's key 6 (registry 3.9, the new Recorder), else from the save's own
    /// <c>cairn_player_combat</c> key (a key the game skips) when it carries it, as the saves the old Playback kept do
    /// (cairn-old-spgn <c>RunSetup.RestoreCombatLeftovers</c>). Without either, the replay's first checksum out of a
    /// fight settles them (<see cref="CombatLeftovers"/>).
    /// </summary>
    private static void RestoreCombatLeftovers(RunState state, Checkpoint cp)
    {
        if (cp.Leftovers.Count > 0)
        {
            foreach (var (netId, (turn, phase, energy, stars)) in cp.Leftovers)
            {
                var player = state.Players.Count == 1 ? state.Players[0] : state.GetPlayer(netId);
                if (player != null) CombatLeftovers.Apply(player, new CombatLeftovers.Values(turn, (PlayerTurnPhase)phase, energy, stars));
            }
            return;
        }
        if (JsonNode.Parse(cp.SaveJson)?["cairn_player_combat"] is not JsonArray list) return;
        foreach (var node in list)
        {
            if (node is not JsonObject o) continue;
            ulong netId = o["net_id"]?.GetValue<ulong>() ?? 0;
            var player = state.Players.Count == 1 ? state.Players[0] : state.GetPlayer(netId);
            if (player == null) continue;
            player.ResetCombatState();
            var pcs = player.PlayerCombatState!;
            pcs.AfterCombatEnd();
            for (int turn = o["turn_number"]?.GetValue<int>() ?? 1; turn > 1; turn--) pcs.IncrementTurnNumber();
            pcs.Energy = o["energy"]?.GetValue<int>() ?? 0;
            StarsField?.SetValue(pcs, o["stars"]?.GetValue<int>() ?? 0);
        }
    }

    /// <summary>The live run's facts, to compare with the checkpoint's save (<see cref="SaveFacts"/>).</summary>
    public static SaveFacts LiveFacts(RunState state)
    {
        var f = new SaveFacts();
        foreach (var p in state.Players)
            f.Players.Add(new SaveFacts.PlayerFacts
            {
                NetId = p.NetId,
                CurrentHp = p.Creature.CurrentHp,
                MaxHp = p.Creature.MaxHp,
                Gold = p.Gold,
                Deck = p.Deck.Cards.Count,
                Relics = p.Relics.Count,
                Potions = p.Potions.Count(x => x != null),
            });
        return f;
    }
}
