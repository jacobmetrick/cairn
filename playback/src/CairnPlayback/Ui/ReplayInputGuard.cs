using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Potions;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Rewards;

namespace CairnPlayback;

/// <summary>
/// While a replay from the overlay (<see cref="ReplaySession"/>) runs or waits at a decision, the player's own moves
/// are refused: the replay performs every move from the tape. Ported from cairn-old-spgn's <c>ReplayInputGuard</c>
/// (c32aeabb), with its Take over (0.27.0, docs/TAKE-OVER.md: once armed, the first own move hands the run over and goes
/// through). Moves go through while the replay is stuck on a step it could not perform (do it
/// by hand, then Skip). At the tape's end they go through too, and the first one takes the run over (0.36.0). The
/// unattended check has no session and no guard.
/// <para>
/// Each move is refused where the game starts it, before anything changes: playing a card, using or discarding a
/// potion, End Turn, a map vote, a relic pick, taking a reward, leaving the rewards screen, an event option, a rest-site
/// option, a purchase, opening the chest, a card reward's pick. The replay makes its own out-of-combat moves through
/// some of the same entry points, so those are refused only when the replay is not performing a step or a Back
/// (<see cref="ReplayController.IsOwnMove"/>). As a last guard, an action of the local player queued neither inside a
/// step nor by the game itself (ready to begin the enemy turn, the map move) is dropped.
/// </para>
/// </summary>
[HarmonyPatch]
internal static class ReplayInputGuard
{
    /// <summary>The replay the guard holds to now, or null (no session, stuck, at the end).</summary>
    internal static ReplayController? Guarding =>
        ReplayController.Active is { Session: { Ended: false } } c && c.Stuck == null && !c.AtEnd ? c : null;

    /// <summary>True when a move of the player's own must be refused now; tells the player why.</summary>
    internal static bool Refuse(string what, bool replayUsesThisPath = false)
    {
        // Take over (docs/TAKE-OVER.md): once armed, the player's first own move hands the run over, before it runs, and
        // goes through. The replay is paused, so only a move inside a step is still its own (no grace period).
        if (ReplayController.Active is { Session: { TakeOverPending: true } s } armed && !(replayUsesThisPath && armed.IsPerformingStep))
        {
            if (s.HandOff(what)) return false;
            // Not handed over (the game still finishing the last move, or a place Take over cannot be): refused, with why.
            ModEntry.Log($"input guard: \"{what}\" not handed over: {s.Notice}");
            if (Guarding != null) return true;
            return false;
        }
        // The tape's end (0.36.0): the first own move takes the run over without the button. Until the game has finished the
        // replay's last step a move waits; in the first moment one through a path the replay uses can still be the replay's.
        if (ReplayController.Active is { AtEnd: true, Session: { Ended: false, TakenOver: false } end } done)
        {
            if (done.IsPerformingStep) return false;
            // A Back, a seek or a turn seek asked for at the end is under way: its own moves pass, the player's are refused.
            if (end.Busy != null)
            {
                if (replayUsesThisPath && done.IsOwnMove) return false;
                end.Refused(what);
                return true;
            }
            if (!done.EndSettled)
            {
                if (replayUsesThisPath && done.EndJustReached) return false;
                end.Refused(what, ReplayController.StillFinishingText);
                return true;
            }
            if (!end.HandOff(what)) ModEntry.Log($"input guard: \"{what}\" at the tape's end did not take the run over: {end.CannotTakeOver}");
            return false;
        }
        if (Guarding is not { } c) return false;
        if (replayUsesThisPath && c.IsOwnMove) return false;
        c.Session!.Refused(what);
        ModEntry.Log($"input guard: refused \"{what}\"");
        return true;
    }

    private static readonly HashSet<string> GameQueued = new(StringComparer.Ordinal)
    {
        nameof(ReadyToBeginEnemyTurnAction), nameof(MoveToMapCoordAction),
    };

    [HarmonyPatch(typeof(ActionQueueSynchronizer), nameof(ActionQueueSynchronizer.RequestEnqueue))]
    [HarmonyPrefix]
    public static bool BeforeEnqueue(GameAction action)
    {
        // Guarded, or Take over armed at a stuck step, or the tape's end (then the move hands the run over: Refuse).
        var c = Guarding ?? (ReplayController.Active is { Session: not null } a && (a.Session.TakeOverPending || a.EndSettled) ? a : null);
        if (c == null || c.IsIssuing || c.IsPerformingStep) return true;
        if (ReplayController.Me is not { } me || action.OwnerId != me.NetId) return true;
        string name = action.GetType().Name;
        if (GameQueued.Contains(name)) return true;
        return !Refuse(name, replayUsesThisPath: name == nameof(VoteToMoveToNextActAction));
    }

    [HarmonyPatch(typeof(CardModel), nameof(CardModel.TryManualPlay))]
    [HarmonyPrefix]
    public static bool BeforeCardPlay(Creature? target, ref bool __result)
    {
        if (!Refuse("play a card")) return true;
        __result = false;
        return false;
    }

    [HarmonyPatch(typeof(PotionModel), nameof(PotionModel.EnqueueManualUse))]
    [HarmonyPrefix]
    public static bool BeforePotion() => !Refuse("use a potion");

    [HarmonyPatch(typeof(NEndTurnButton), nameof(NEndTurnButton.CallReleaseLogic))]
    [HarmonyPrefix]
    public static bool BeforeEndTurn() => !Refuse("end the turn");

    [HarmonyPatch(typeof(MapSelectionSynchronizer), nameof(MapSelectionSynchronizer.OnLocalPlayerVotedFor))]
    [HarmonyPrefix]
    public static bool BeforeMapVote() => !Refuse("choose a room on the map", replayUsesThisPath: true);

    /// <summary>The replay queues its recorded picks itself and comes this way only for a skip (the proceed button), so a
    /// relic picked here is always the player's, right after a step too (else its vote showed, though never queued).</summary>
    [HarmonyPatch(typeof(TreasureRoomRelicSynchronizer), nameof(TreasureRoomRelicSynchronizer.PickRelicLocally))]
    [HarmonyPrefix]
    public static bool BeforeRelicPick(int? index) => !Refuse("pick a relic", replayUsesThisPath: index == null);

    [HarmonyPatch(typeof(RewardsSetSynchronizer), nameof(RewardsSetSynchronizer.SelectLocalReward))]
    [HarmonyPrefix]
    public static bool BeforeReward(Reward reward, ref Task<bool> __result)
    {
        if (!Refuse("take a reward", replayUsesThisPath: true)) return true;
        __result = Task.FromResult(false);
        return false;
    }

    [HarmonyPatch(typeof(NEventRoom), nameof(NEventRoom.OptionButtonClicked))]
    [HarmonyPrefix]
    public static bool BeforeEventOption() => !Refuse("choose an event option", replayUsesThisPath: true);

    [HarmonyPatch(typeof(RestSiteSynchronizer), nameof(RestSiteSynchronizer.ChooseLocalOption))]
    [HarmonyPrefix]
    public static bool BeforeRestOption(int index, ref Task<bool> __result)
    {
        if (!Refuse("choose a rest site option", replayUsesThisPath: true)) return true;
        __result = Task.FromResult(false);
        return false;
    }

    [HarmonyPatch(typeof(MerchantSynchronizer), nameof(MerchantSynchronizer.PurchaseLocalEntry))]
    [HarmonyPrefix]
    public static bool BeforePurchase(MerchantEntry entry, ref Task<bool> __result)
    {
        if (!Refuse("buy something", replayUsesThisPath: true)) return true;
        __result = Task.FromResult(false);
        return false;
    }
}

// The guards on the game's private methods, each a class of its own: ModEntry patches class by class, so one the game
// has renamed is logged and left out without taking the others with it.

[HarmonyPatch(typeof(NPotionPopup), "OnDiscardButtonPressed")]
internal static class ReplayInputGuardDiscard
{
    [HarmonyPrefix]
    public static bool BeforeDiscard() => !ReplayInputGuard.Refuse("discard a potion");
}

// A card reward's screen: the replay answers it through the screen's completion source (UiDriver), never through these
// two, so any call is the player's.
[HarmonyPatch(typeof(NCardRewardSelectionScreen), "SelectCard")]
internal static class ReplayInputGuardCardPick
{
    [HarmonyPrefix]
    public static bool BeforeCardRewardPick() => !ReplayInputGuard.Refuse("pick a card");
}

[HarmonyPatch(typeof(NCardRewardSelectionScreen), "OnAlternateRewardSelected")]
internal static class ReplayInputGuardCardAlternative
{
    [HarmonyPrefix]
    public static bool BeforeCardRewardAlternative() => !ReplayInputGuard.Refuse("pick a card reward option");
}

[HarmonyPatch(typeof(NRewardsScreen), "OnProceedButtonPressed")]
internal static class ReplayInputGuardLeaveRewards
{
    [HarmonyPrefix]
    public static bool BeforeLeavingRewards() => !ReplayInputGuard.Refuse("leave the rewards", replayUsesThisPath: true);
}

[HarmonyPatch(typeof(NTreasureRoom), "OnChestButtonReleased")]
internal static class ReplayInputGuardChest
{
    [HarmonyPrefix]
    public static bool BeforeChest() => !ReplayInputGuard.Refuse("open the chest", replayUsesThisPath: true);
}
