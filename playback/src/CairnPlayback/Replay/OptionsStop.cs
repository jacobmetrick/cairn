using CairnPlayback.Core;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.GameActions;

namespace CairnPlayback;

/// <summary>
/// The stop at the options (0.35.0, the user's wish of 2026-12-15): a decision whose wait opens a choice over the screen
/// the player chose it from waits there first. The tape has no record for it (a Smith's pick comes before its option, a
/// skipped card reward has no claim, nobody records opening a chest), so it is a wait of the overlay's alone, at the
/// decision that follows: the decision count, the records and the unattended check know nothing of it
/// (<see cref="ReplayController.UiWaitAsync"/>). One rule for all: whatever <see cref="ReplayController.OpenForWaitAsync"/>
/// would open itself for the wait, but for the map (leaving the room shows no options of its own).
/// </summary>
internal sealed partial class ReplayController
{
    /// <summary>The wait at <paramref name="step"/> would open its choice over the options the player had: the replay
    /// waits at them first. Opens and starts nothing.</summary>
    private async Task<bool> HasOptionsStopAsync(ReplayStep step)
    {
        if (CombatManager.Instance.IsInProgress) return false;
        try
        {
            // A closed chest, when nothing was waited at in this room before (in co-op a teammate's opened chest is such a
            // wait, and the Step from it opens this one).
            if (step.Record is ActionRecord { TypeName: nameof(NetPickRelicAction) })
                return UiDriver.IsTreasureChestClosed && IsFirstDecisionInRoom(step);
            if (step.Role != StepRole.Choice || Script.IsTeammates(step.Record) || IsAskingForChoice()) return false;
            if (CardRewardOpensForWait(step)) return true;
            return await SelectionAheadAsync(step) is { Show: not null };
        }
        catch (Exception ex)
        {
            // The choice opens for the wait, as before there was this stop.
            ModEntry.LogError($"The options before #{step.Record.Index} could not be worked out: {ex}");
            return false;
        }
    }

    private bool IsFirstDecisionInRoom(ReplayStep step)
    {
        var full = StepBack.Full(this);
        for (int k = full.Position(step.Record.Index) - 1; k >= 0; k--)
        {
            if (full.Steps[k].IsDecision) return false;
            if (full.Steps[k].Record is BoundaryRecord { Type: BoundaryType.RoomEnter }) return true;
        }
        return true;
    }

    /// <summary>A card reward on the rewards screen that <see cref="OpenCardRewardBeforeWaitAsync"/> would open for the
    /// wait at <paramref name="choiceStep"/>: the same look-ahead, with nothing opened.</summary>
    private bool CardRewardOpensForWait(ReplayStep choiceStep)
    {
        var offers = UiDriver.CardRewardOffers();
        if (offers.Count == 0 || !_choices.TryGetValue(choiceStep.Record.Index, out var decoded) || !decoded.Ok) return false;
        if (PlannedCardReward(offers) != null) return true;
        for (int i = Cursor + 1; i < Script.Steps.Count && i <= Cursor + 12; i++)
        {
            var s = Script.Steps[i];
            if (Script.IsTeammates(s.Record)) continue;
            if (s.Record is RestOptionRecord or AuxRecord { AuxType: AuxRecord.RestOption } or ShopBuyRecord) return false;
            if (s.Role is StepRole.Checkpoint or StepRole.Info or StepRole.Choice or StepRole.Discarded || s.Record is NetMessageRecord) continue;
            if (s.Record is RewardClaimRecord { Type: RewardType.Card }) return true;
            if (s.Role == StepRole.Input && s.Record is not ActionRecord) return false;
        }
        return true;
    }
}
