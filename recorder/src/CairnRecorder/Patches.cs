using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Save;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Game.Sync;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace CairnRecorder;

// Every hook only observes and catches its own exceptions, so the game never sees them. Ported from cairn-old-spgn
// recorder/src/CairnRecorder/Patches.cs (v0.113+ branches only); new here: the save, load, choice-reservation and
// reward-set hooks (checkpoints and counters, design 5).

/// <summary>The game loads a save (<c>RunState.FromSerializable</c>): the next run start is a resume of it.</summary>
[HarmonyPatch(typeof(RunState), nameof(RunState.FromSerializable))]
internal static class SaveLoadedPatch
{
    private static void Prefix(SerializableRun save)
    {
        if (save != null) RecordingSession.OnSaveLoaded(save);
    }
}

/// <summary>
/// The game saves the run: at a map move (no pre-finished room), at a fight's end, when an event ends. Called whether
/// or not the run saves (<c>RunSaveManager</c> checks <c>ShouldSave</c> inside), so a replay gets the same checkpoints.
/// </summary>
[HarmonyPatch(typeof(SaveManager), nameof(SaveManager.SaveRun), typeof(AbstractRoom), typeof(bool))]
internal static class GameSavingPatch
{
    private static void Prefix(AbstractRoom? preFinishedRoom)
    {
        try { RecordingSession.Current?.OnGameSaving(preFinishedRoom); }
        catch (Exception ex) { ModEntry.LogError($"Save hook failed (game unaffected): {ex}"); }
    }
}

/// <summary>
/// A room is entered (the game's private <c>RunManager.EnterRoomInternal</c>, before its hooks): a fight pushed on top
/// of an event (<c>EnterRoomWithoutExitingCurrentRoom</c>), its monsters made now or (a combat-layout event) at the
/// event's start, gets an event fight checkpoint (point 4). A load's rebuild of
/// the room stack (<c>isRestoringRoomStackBase</c>) and a finished fight (its reward screen loading) are not one.
/// </summary>
[HarmonyPatch(typeof(RunManager), "EnterRoomInternal")]
internal static class RoomEnteringPatch
{
    private static void Prefix(AbstractRoom room, bool isRestoringRoomStackBase)
    {
        try
        {
            if (isRestoringRoomStackBase || room is not CombatRoom { ParentEventId: not null, IsPreFinished: false } fight) return;
            if (RunManager.Instance.DebugOnlyGetState() is not { CurrentRoom: EventRoom, CurrentRoomCount: 1 }) return;
            RecordingSession.Current?.OnEventFightStarting(fight);
        }
        catch (Exception ex) { ModEntry.LogError($"Room-entry hook failed (game unaffected): {ex}"); }
    }
}

/// <summary>
/// An event is entered and the game readies its fight (<c>EventCombatSynchronizer.InitializeForEvent</c>): for an event
/// with a combat layout it makes the fight's monsters here, at the event's start, rolling their HP from the run's RNG.
/// The RNG before and after is noted, so the event fight checkpoint (point 4) can give its save the RNG from before
/// those rolls (<see cref="RecordingSession.OnEventFightStarting"/>).
/// </summary>
[HarmonyPatch(typeof(EventCombatSynchronizer), nameof(EventCombatSynchronizer.InitializeForEvent))]
internal static class EventLayoutBuiltPatch
{
    private static void Prefix(out RunRngSnapshot? __state)
    {
        __state = null;
        try { if (RecordingSession.Current != null) __state = RunRngSnapshot.Take(); }
        catch (Exception ex) { ModEntry.LogError($"Event layout hook failed (game unaffected): {ex}"); }
    }

    private static void Postfix(EventCombatSynchronizer __instance, RunRngSnapshot? __state)
    {
        try { RecordingSession.Current?.OnEventLayoutBuilt(__instance.CombatStateForLayout, __state); }
        catch (Exception ex) { ModEntry.LogError($"Event layout hook failed (game unaffected): {ex}"); }
    }
}

[HarmonyPatch(typeof(PlayerChoiceSynchronizer), nameof(PlayerChoiceSynchronizer.ReserveChoiceId))]
internal static class ChoiceReservedPatch
{
    private static void Postfix(Player player, uint __result)
    {
        if (player != null) RecordingSession.Current?.OnChoiceReserved(player, __result);
    }
}

[HarmonyPatch(typeof(RewardsSetSynchronizer), nameof(RewardsSetSynchronizer.BeginRewardsSet))]
internal static class RewardSetBegunPatch
{
    // A prefix, so the record comes before whatever the set's completion (an empty set completes at once) records. The
    // ID the method is about to give the set is the player's next reward set ID.
    private static void Prefix(RewardsSetSynchronizer __instance, RewardsSet set)
    {
        if (set != null) RecordingSession.Current?.OnRewardSetBegun(__instance, set);
    }
}

[HarmonyPatch(typeof(RunManager), nameof(RunManager.OnEnded))]
internal static class RunEndedPatch
{
    // The dread streak the game passes to CreateRunHistoryEntry (v0.115 and later) comes from the progress save before
    // OnEnded updates it, so it is read here, before the method runs, for a run whose entry the session has the game
    // build (RunHistoryCapture). A second call (HasRunEnded) the game ignores.
    private static void Prefix(RunManager __instance, out int __state)
    {
        __state = 0;
        try
        {
            if (RecordingSession.Current is not { } session || __instance.HasRunEnded) return;
            __state = session.DreadStreakForHistory();
        }
        catch (Exception ex)
        {
            ModEntry.LogError($"Run-end dread streak not read (game unaffected): {ex.Message}");
        }
    }

    private static void Postfix(bool isVictory, PostRunProgressUpdateResult __result, int __state)
    {
        var session = RecordingSession.Current;
        if (session == null) return;
        try
        {
            int score = 0;
            if (__result.run is { } run)
            {
                try { score = ScoreUtility.CalculateScore(run, isVictory); }
                catch { score = 0; }
            }
            // __result.run is the SerializableRun OnEnded made and handed to CreateRunHistoryEntry (spec 5.9): for a run
            // the game does not keep, the session has the game build the entry from it.
            session.End(isVictory, score, __result.run, __state);
        }
        catch (Exception ex)
        {
            ModEntry.LogError($"Run-end hook failed (game unaffected): {ex}");
        }
    }
}

/// <summary>
/// The game writes a run's history entry, its <c>.run</c> (<c>RunHistoryUtilities.CreateRunHistoryEntry</c> at the run's
/// end): the session keeps it for the RunEnd record (spec 5.9). While <see cref="RunHistoryCapture"/> has the game build
/// an entry for a run it does not keep, the write is skipped: nothing is written into the game's history (rule R5).
/// </summary>
[HarmonyPatch(typeof(SaveManager), nameof(SaveManager.SaveRunHistory))]
internal static class RunHistoryWritePatch
{
    // First among the prefixes (1.15.0): Cairn Playback skips this write while it drives a run or after Take over
    // (its DrivenRunGuards), and a prefix that skips the original runs before ours otherwise, so the entry was never
    // built: re-records since Playback 0.25.1, and branched tapes, had no RunEnd.
    [HarmonyPriority(Priority.First)]
    private static bool Prefix(RunHistory history)
    {
        if (!RunHistoryCapture.Building) return true;
        RunHistoryCapture.Built = history;
        return false;
    }

    private static void Postfix(RunHistory history)
    {
        if (RunHistoryCapture.Building || history == null) return;
        try { RecordingSession.Current?.OnRunHistory(history); }
        catch (Exception ex) { ModEntry.LogError($"Run history hook failed (game unaffected): {ex.Message}"); }
    }
}

/// <summary>
/// For a run the game does not keep (a replay, an unsaved run: <c>OnEnded</c> skips its history), the session has the
/// game build the same entry from the run's final save with the game's own <c>CreateRunHistoryEntry</c>, the write
/// skipped (<see cref="RunHistoryWritePatch"/>) and the run's <c>History</c> put back as it was.
/// </summary>
internal static class RunHistoryCapture
{
    public static bool Building;
    public static RunHistory? Built;

    public static void Build(SerializableRun finalSave, bool victory, bool abandoned, int dreadStreak, RecordingSession session)
    {
        var before = RunManager.Instance.History;
        Building = true;
        Built = null;
        try
        {
            var platform = RunManager.Instance.NetService.Platform;
#if STS2_0_115_OR_GREATER
            RunHistoryUtilities.CreateRunHistoryEntry(finalSave, victory, abandoned, dreadStreak, platform);
#else
            RunHistoryUtilities.CreateRunHistoryEntry(finalSave, victory, abandoned, platform);
#endif
        }
        finally
        {
            Building = false;
            RunManager.Instance.History = before;
        }
        if (Built != null) session.OnRunHistory(Built);
        Built = null;
    }
}

[HarmonyPatch(typeof(RunManager), nameof(RunManager.CleanUp))]
internal static class RunCleanUpPatch
{
    // A prefix, so the session unsubscribes before cleanup tears down combat and fires its events.
    private static void Prefix()
    {
        try { RecordingSession.OnRunCleanUp(); }
        catch (Exception ex) { ModEntry.LogError($"Cleanup hook failed (game unaffected): {ex}"); }
    }
}

[HarmonyPatch(typeof(EventSynchronizer), nameof(EventSynchronizer.ChooseLocalOption))]
internal static class EventOptionPatch
{
    private static void Prefix(EventSynchronizer __instance, int index) => RecordingSession.Current?.RecordEventOption(__instance, index);
}

/// <summary>
/// The option a shared event takes when every player has voted: the host picks one of the votes with an RNG no save holds
/// and tells the others. A joiner records that message as it arrives (<see cref="NetMessagePatch"/>); the host sends it and
/// receives none, so its own pick is recorded here, as the same message (1.20.0, format spec 5.7), before its effects.
/// </summary>
[HarmonyPatch(typeof(EventSynchronizer), "ChooseOptionForSharedEvent")]
internal static class SharedEventPickPatch
{
    private static readonly AccessTools.FieldRef<EventSynchronizer, INetGameService> NetServiceOf =
        AccessTools.FieldRefAccess<EventSynchronizer, INetGameService>("_netService");
    private static readonly AccessTools.FieldRef<EventSynchronizer, uint> PageOf =
        AccessTools.FieldRefAccess<EventSynchronizer, uint>("_pageIndex");

    private static void Prefix(EventSynchronizer __instance, uint __0)
    {
        if (RecordingSession.Current is not { } session) return;
        try
        {
            if (NetServiceOf(__instance) is not { Type: NetGameType.Host } host) return;
            session.RecordNetMessage(new SharedEventOptionChosenMessage
            {
                optionIndex = __0,
                pageIndex = PageOf(__instance),
                location = RunManager.Instance.RunLocationTargetedBuffer.CurrentLocation,
            }, host.NetId, deferred: false);
        }
        catch (Exception ex) { ModEntry.LogError($"Could not record the shared event's chosen option: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromChooseACardScreen))]
internal static class ChooseACardPatch
{
    private static void Postfix(ref Task<CardModel?> __result, IReadOnlyList<CardModel> cards, Player player)
    {
        if (RecordingSession.Current == null || __result == null || cards == null) return;
        try { __result = RecordAfter(__result, cards.ToList(), player); }
        catch (Exception ex) { ModEntry.LogError($"Card-select hook failed (game unaffected): {ex.Message}"); }
    }

    private static async Task<CardModel?> RecordAfter(Task<CardModel?> inner, List<CardModel> offer, Player player)
    {
        var chosen = await inner;
        RecordingSession.Current?.RecordCardSelect(offer, player, chosen);
        return chosen;
    }
}

/// <summary>A won combat, just before <c>CombatWon</c> is raised (see <c>RecordingSession.OnCombatWinning</c>).</summary>
[HarmonyPatch(typeof(SaveManager), nameof(SaveManager.UpdateProgressAfterCombatWon))]
internal static class CombatWinningPatch
{
    private static void Prefix() => RecordingSession.Current?.OnCombatWinning();
}

/// <summary>
/// Only when <see cref="RewardSelectedPatch"/> has no target: the local player's reward picks, without their slot
/// (RewardClaim keys 10 and 11 left out).
/// </summary>
[HarmonyPatch(typeof(RewardsSetSynchronizer), nameof(RewardsSetSynchronizer.SelectLocalReward))]
internal static class SelectRewardPatch
{
    private static bool Prepare() => RewardSelectedPatch.Target() == null;

    private static void Prefix(Reward reward)
    {
        if (reward != null) RecordingSession.Current?.RecordRewardSelected(reward);
    }
}

/// <summary>
/// Every player's reward pick, applied locally (private <c>SelectRewardForPlayer(RewardsSetState state, Reward
/// reward)</c>: the local player's from <c>SelectLocalReward</c>, a teammate's from their message), with the set it is in.
/// </summary>
[HarmonyPatch]
internal static class RewardSelectedPatch
{
    internal static MethodBase? Target() => AccessTools.GetDeclaredMethods(typeof(RewardsSetSynchronizer))
        .FirstOrDefault(m => m.Name == "SelectRewardForPlayer" && m.GetParameters() is { Length: 2 } p && p[1].ParameterType == typeof(Reward));

    private static FieldInfo? _setField;

    private static bool Prepare()
    {
        if (Target() is { } target)
        {
            _setField = AccessTools.Field(target.GetParameters()[0].ParameterType, "set");
            if (_setField == null) ModEntry.LogError("RewardsSetState.set not found; reward claims leave out their set ID and position.");
            return true;
        }
        ModEntry.LogError("RewardsSetSynchronizer.SelectRewardForPlayer(state, reward) not found; teammates' reward claims are not recorded.");
        return false;
    }

    private static MethodBase TargetMethod() => Target()!;

    private static void Prefix(object __0, Reward reward)
    {
        if (reward != null) RecordingSession.Current?.OnRewardSelecting(reward, _setField?.GetValue(__0) as RewardsSet);
    }
}

/// <summary>Every message from another player that targets a run location reaches its handlers here.</summary>
[HarmonyPatch]
internal static class NetMessagePatch
{
    [ThreadStatic] internal static int ReleasingHeld;

    private static MethodBase? Target() =>
        AccessTools.Method(typeof(RunLocationTargetedMessageBuffer), "CallHandlersOfType", new[] { typeof(Type), typeof(INetMessage), typeof(ulong) });

    private static bool Prepare()
    {
        if (Target() != null) return true;
        ModEntry.LogError("RunLocationTargetedMessageBuffer.CallHandlersOfType not found; teammates' messages are not recorded.");
        return false;
    }

    private static MethodBase TargetMethod() => Target()!;

    private static void Prefix(INetMessage? message, ulong senderId)
    {
        if (message != null) RecordingSession.Current?.RecordNetMessage(message, senderId, ReleasingHeld > 0);
    }
}

/// <summary>A mod's own message type from another player (E1 key 7), through the game's message bus.</summary>
[HarmonyPatch(typeof(NetMessageBus), nameof(NetMessageBus.SendMessageToAllHandlers))]
internal static class ModNetMessagePatch
{
    private static bool Prepare()
    {
        if (ModNetMessages.Available) return true;
        ModEntry.LogError("NetMessageBus's handler table not found; mods' own network messages are not recorded.");
        return false;
    }

    private static void Prefix(NetMessageBus __instance, INetMessage? message, ulong senderId)
    {
        if (message == null || !ModNetMessages.IsModType(message.GetType())) return;
        try
        {
            if (ModNetMessages.Classify(__instance, message) != ModNetMessages.Verdict.Record) return;
            if (LaunchPatch.Launching > 0) RecordingSession.HoldBeforeRun(message, senderId);
            else RecordingSession.Current?.RecordModNetMessage(message, senderId);
        }
        catch (Exception ex)
        {
            ModEntry.LogError($"Could not record a mod's network message {message.GetType().Name}: {ex.Message}");
        }
    }
}

[HarmonyPatch(typeof(RunLocationTargetedMessageBuffer), nameof(RunLocationTargetedMessageBuffer.OnLocationChanged))]
internal static class HeldMessagesReleasedPatch
{
    private static void Prefix() => NetMessagePatch.ReleasingHeld++;

    private static void Finalizer()
    {
        if (NetMessagePatch.ReleasingHeld > 0) NetMessagePatch.ReleasingHeld--;
    }
}

[HarmonyPatch]
internal static class RewardSkippedPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        foreach (var type in new[] { typeof(Reward), typeof(CardReward), typeof(RelicReward), typeof(PotionReward), typeof(SpecialCardReward) })
            if (AccessTools.DeclaredMethod(type, nameof(Reward.OnSkipped)) is { } method)
                yield return method;
    }

    private static void Postfix(Reward __instance)
    {
        if (__instance != null) RecordingSession.Current?.RecordRewardSkipped(__instance);
    }
}

[HarmonyPatch(typeof(RewardSynchronizer))]
internal static class RewardModelPatches
{
    [HarmonyPostfix, HarmonyPatch(nameof(RewardSynchronizer.SyncLocalObtainedRelic))]
    private static void ObtainedRelic(RelicModel relic) => RecordingSession.Current?.RecordRewardModel(relic?.Id.ToString(), "relic", true);

    [HarmonyPostfix, HarmonyPatch(nameof(RewardSynchronizer.SyncLocalSkippedRelic))]
    private static void SkippedRelic(RelicModel relic) => RecordingSession.Current?.RecordRewardModel(relic?.Id.ToString(), "relic", false);

    [HarmonyPostfix, HarmonyPatch(nameof(RewardSynchronizer.SyncLocalObtainedPotion))]
    private static void ObtainedPotion(PotionModel potion) => RecordingSession.Current?.RecordRewardModel(potion?.Id.ToString(), "potion", true);

    [HarmonyPostfix, HarmonyPatch(nameof(RewardSynchronizer.SyncLocalSkippedPotion))]
    private static void SkippedPotion(PotionModel potion) => RecordingSession.Current?.RecordRewardModel(potion?.Id.ToString(), "potion", false);
}

/// <summary>A player's chest opens: the local player's from the room's button, a teammate's from their message.</summary>
[HarmonyPatch]
internal static class ChestOpeningPatch
{
    private static MethodBase? Target() => AccessTools.Method(typeof(OneOffSynchronizer), "DoTreasureRoomRewards", new[] { typeof(Player) });

    private static bool Prepare()
    {
        if (Target() != null) return true;
        ModEntry.LogError("OneOffSynchronizer.DoTreasureRoomRewards(player) not found; a chest's opening is not recorded.");
        return false;
    }

    private static MethodBase TargetMethod() => Target()!;

    private static void Prefix(Player player)
    {
        if (player != null) RecordingSession.Current?.OnChestOpening(player);
    }
}

[HarmonyPatch(typeof(MerchantEntry))]
internal static class ShopPatches
{
    [HarmonyPrefix, HarmonyPatch(nameof(MerchantEntry.OnTryPurchaseUnsynchronized))]
    private static void Attempt(MerchantEntry __instance, MerchantInventory? inventory, bool ignoreCost) =>
        RecordingSession.Current?.RecordShopAttempt(__instance, inventory, ignoreCost,
            opens: !ignoreCost && __instance.IsStocked && __instance.EnoughGold);

    [HarmonyPostfix, HarmonyPatch(nameof(MerchantEntry.InvokePurchaseCompleted))]
    private static void Completed(MerchantEntry __instance) => RecordingSession.Current?.RecordShopPurchase(__instance);
}

[HarmonyPatch(typeof(CardPileCmd), nameof(CardPileCmd.RemoveFromDeck), typeof(IReadOnlyList<CardModel>), typeof(bool))]
internal static class RemoveFromDeckPatch
{
    private static void Prefix(IReadOnlyList<CardModel> cards)
    {
        if (cards != null) RecordingSession.Current?.RecordDeckRemoval(cards);
    }
}

[HarmonyPatch(typeof(CardCmd), nameof(CardCmd.AutoPlay))]
internal static class AutoPlayPatch
{
    private static void Prefix(PlayerChoiceContext choiceContext, CardModel card, Creature? target, AutoPlayType type) =>
        RecordingSession.Current?.RecordAutoPlay(choiceContext, card, target, type);

    private static void Postfix(ref Task __result, PlayerChoiceContext choiceContext, CardModel card, AutoPlayType type)
    {
        if (RecordingSession.Current == null || __result == null) return;
        __result = ResolveAfter(__result, choiceContext, card, type);
    }

    private static async Task ResolveAfter(Task inner, PlayerChoiceContext context, CardModel card, AutoPlayType type)
    {
        await inner;
        RecordingSession.Current?.RecordAutoPlayResolved(context, card, type);
    }
}

/// <summary>
/// The game's own command that ends a player's turn. The end-turn button reaches it through an
/// <c>EndPlayerTurnAction</c> (an Action record); a card such as Void Form and a player's death call it from inside a
/// running action. A call with no action running is an input of its own (the game's AutoSlay makes one, and so can a
/// mod or tool that drives the game), recorded as an <c>end_turn</c> Aux.
/// </summary>
[HarmonyPatch(typeof(PlayerCmd), nameof(PlayerCmd.EndTurn))]
internal static class DirectEndTurnPatch
{
    private static void Prefix(Player player, bool canBackOut) => RecordingSession.Current?.RecordDirectEndTurn(player, canBackOut);
}

[HarmonyPatch(typeof(CrystalSphereMinigame))]
internal static class CrystalSpherePatches
{
    [HarmonyPostfix, HarmonyPatch(MethodType.Constructor, typeof(Player), typeof(MegaCrit.Sts2.Core.Random.Rng), typeof(int))]
    private static void Board(CrystalSphereMinigame __instance) => RecordingSession.Current?.RecordCrystalSphereBoard(__instance);

    [HarmonyPrefix, HarmonyPatch(nameof(CrystalSphereMinigame.CellClicked))]
    private static void Click(CrystalSphereMinigame __instance, CrystalSphereCell clickedCell)
    {
        if (clickedCell != null) RecordingSession.Current?.RecordCrystalSphereClick(__instance, clickedCell);
    }
}

// A replayer resets the run's ID counters where they stand (spec 5.6, Session key 42 = 3): the old Playback does it at
// an old tape's resume (cairn-old-spgn ResumeReload), as the game's reload would have, without loading anything. The game
// itself calls these fast-forwards only from its multiplayer test scene, and a replayer's load sets them on fresh
// synchronizers, upwards; a counter set lower than it stands during a recorded run is that in-place reset.

[HarmonyPatch(typeof(ActionQueueSet), nameof(ActionQueueSet.FastForwardNextActionId))]
internal static class ActionIdLoweredPatch
{
    private static void Prefix(ActionQueueSet __instance, uint nextId)
    {
        try
        {
            if (nextId < __instance.NextActionId && ReferenceEquals(__instance, RunManager.Instance.ActionQueueSet))
                RecordingSession.Current?.OnCountersLowered($"next action ID {__instance.NextActionId} -> {nextId}");
        }
        catch (Exception ex) { ModEntry.LogError($"Counter hook failed (game unaffected): {ex}"); }
    }
}

[HarmonyPatch(typeof(ActionQueueSynchronizer), nameof(ActionQueueSynchronizer.FastForwardHookId))]
internal static class HookIdLoweredPatch
{
    private static void Prefix(ActionQueueSynchronizer __instance, uint hookId)
    {
        try
        {
            if (hookId < __instance.NextHookId && ReferenceEquals(__instance, RunManager.Instance.ActionQueueSynchronizer))
                RecordingSession.Current?.OnCountersLowered($"next hook ID {__instance.NextHookId} -> {hookId}");
        }
        catch (Exception ex) { ModEntry.LogError($"Counter hook failed (game unaffected): {ex}"); }
    }
}

[HarmonyPatch(typeof(PlayerChoiceSynchronizer), nameof(PlayerChoiceSynchronizer.FastForwardChoiceIds))]
internal static class ChoiceIdsLoweredPatch
{
    private static void Prefix(PlayerChoiceSynchronizer __instance, List<uint> choiceIds)
    {
        try
        {
            if (choiceIds == null || !ReferenceEquals(__instance, RunManager.Instance.PlayerChoiceSynchronizer)) return;
            var now = __instance.ChoiceIds;
            for (int i = 0; i < now.Count; i++)
            {
                uint next = i < choiceIds.Count ? choiceIds[i] : 0;
                if (next >= now[i]) continue;
                RecordingSession.Current?.OnCountersLowered($"next choice IDs [{string.Join(",", now)}] -> [{string.Join(",", choiceIds)}]");
                return;
            }
        }
        catch (Exception ex) { ModEntry.LogError($"Counter hook failed (game unaffected): {ex}"); }
    }
}
