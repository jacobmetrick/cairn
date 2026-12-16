using CairnPlayback.Core;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;

namespace CairnPlayback;

/// <summary>
/// The card selection of a rest site's Smith or Cook, or of a shop's card removal, known before the option is started
/// (0.34.0). The tape writes the pick before the option (the option's record is made once it ends), so the replay waits at
/// the pick with the option not started; the option itself starts at the pick's step, as before.
/// <para>
/// Only the selection is asked, never the option: the same <c>CardSelectCmd</c> call the option makes, with a selector of
/// its own for the player. With such a selector the game works out the cards as it would for the player, but reserves no
/// choice ID, pauses nothing and reports nothing, and it is answered "none" at once. So nothing is under way at the wait,
/// the room's copy stays good, and a Back, a seek or Take over there is what it was before.
/// </para>
/// </summary>
internal sealed class SelectionAhead : ICardSelector
{
    public IReadOnlyList<CardModel> Cards { get; private set; } = Array.Empty<CardModel>();
    public Func<ShownSelection>? Show { get; private set; }
    public string? What { get; private set; }

    /// <summary>The selection <paramref name="player"/>'s rest option would ask for; null for an option that asks for none
    /// or one this does not know (a mod's: its step starts it, as before).</summary>
    public static SelectionAhead? RestOption(Player player, string optionId) => optionId switch
    {
        "SMITH" => Ask(player, () => CardSelectCmd.FromDeckForUpgrade(player, Prefs(CardSelectorPrefs.UpgradeSelectionPrompt, 1))),
        // A co-op Mend asks for a player, with the targeting arrow (0.39.0).
        "MEND" => new SelectionAhead { Show = () => PlayerTarget.ShowView(optionId), What = "a player to heal, its option not started yet" },
        "COOK" => Ask(player, () => CardSelectCmd.FromDeckForRemoval(player, Prefs(CardSelectorPrefs.RemoveSelectionPrompt, 2))),
        _ => null,
    };

    /// <summary>The selection a shop's card removal would ask for.</summary>
    public static SelectionAhead? ShopRemoval(Player player) =>
        Ask(player, () => CardSelectCmd.FromDeckForRemoval(player, Prefs(CardSelectorPrefs.RemoveSelectionPrompt, 1)));

    /// <summary>As the game's <c>SmithRestSiteOption</c>, <c>CookRestSiteOption</c> and <c>MerchantCardRemovalEntry</c> ask.</summary>
    private static CardSelectorPrefs Prefs(MegaCrit.Sts2.Core.Localization.LocString prompt, int count) =>
        new(prompt, count) { Cancelable = true, RequireManualConfirmation = true };

    private static SelectionAhead? Ask(Player player, Func<Task> ask)
    {
        var ahead = new SelectionAhead();
        using (RunManager.Instance.CardSelectorStack.PushSelector(player, ahead)) _ = TaskHelper.RunSafely(ask());
        return ahead.Show != null ? ahead : null;
    }

    public Task<IEnumerable<CardModel>> GetSelectedCards(IEnumerable<CardModel> options, int minSelect, int maxSelect)
    {
        Cards = options.ToList();
        Show = DeckSelectView.Take(Cards);
        return Task.FromResult(Enumerable.Empty<CardModel>());
    }

    public CardRewardSelection GetSelectedCardReward(IReadOnlyList<CardCreationResult> options, IReadOnlyList<CardRewardAlternative> alternatives) =>
        throw new InvalidOperationException("Cairn Playback: a deck selection does not ask for a card reward.");
}

internal sealed partial class ReplayController
{
    /// <summary>The cards shown before the option was started, by the pick's record: compared with what the game offers.</summary>
    private (int Record, IReadOnlyList<CardModel> Cards)? _shownAhead;

    /// <summary>
    /// The card selection to show for the wait at the local player's pick <paramref name="step"/>, or null: the one the
    /// game has asked the replay's selector for (in a fight, waited for: the asking card's animation or a turn start's
    /// hook comes first), else the one of the rest option or shop removal the pick's step will start
    /// (<see cref="SelectionAhead"/>).
    /// </summary>
    private async Task<(Func<ShownSelection> Show, string What, bool Ahead)?> SelectionForWaitAsync(ReplayStep step)
    {
        if (step.Role != StepRole.Choice || Script.IsTeammates(step.Record)) return null;
        bool inFight = MegaCrit.Sts2.Core.Combat.CombatManager.Instance.IsInProgress;
        if (inFight && !IsAskingForChoice())
        {
            SetWaiting("Waiting for the game to ask for this choice");
            // A Back or a seek asked for meanwhile leaves this wait: not waited out, and no view for it (0.34.5).
            await WaitUntilAsync(() => IsAskingForChoice() || Session?.LeavesNextWait == true, 10);
            Waiting = null;
        }
        if (Session?.LeavesNextWait == true) return null;
        if (_broker.Peek() is { } asked) return asked.Show is { } show ? (show, asked.Description, false) : null;
        if (_stopped || inFight || IsAskingForChoice()) return null;
        try
        {
            if (await SelectionAheadAsync(step) is not { Show: { } view } ahead) return null;
            if (ahead.What == null) _shownAhead = (step.Record.Index, ahead.Cards);
            return (view, ahead.What ?? $"one of {ahead.Cards.Count} cards, its option not started yet", true);
        }
        catch (Exception ex)
        {
            // The step starts the option and answers it, as without the view.
            ModEntry.LogError($"The card selection before the wait at #{step.Record.Index} could not be worked out: {ex}");
            return null;
        }
    }

    /// <summary>The selection of the input <paramref name="choiceStep"/> belongs to, found as its step finds it
    /// (<see cref="StartInputThatAsksForChoiceAsync"/>), with nothing started.</summary>
    private async Task<SelectionAhead?> SelectionAheadAsync(ReplayStep choiceStep)
    {
        if (Me is not { } me) return null;
        if (UiDriver.IsInShop)
        {
            bool removal = IsCancelledShopRemoval(choiceStep) || NextInputOf(choiceStep) is ShopBuyRecord { EntryKind: ShopEntryKind.CardRemoval };
            return removal && await UiDriver.CardRemovalReadyAsync(this) ? SelectionAhead.ShopRemoval(me) : null;
        }
        if (!UiDriver.IsInRestSite) return null;
        string? option = NextInputOf(choiceStep) switch
        {
            RestOptionRecord opened => opened.Option,
            AuxRecord { AuxType: AuxRecord.RestOption } aux => aux.DataText,
            _ => null,
        };
        return option != null && await UiDriver.RestOptionReadyAsync(this, option) ? SelectionAhead.RestOption(me, option) : null;
    }

    /// <summary>The local player's next rest option or purchase after a choice, when nothing else of theirs but actions
    /// comes between: what the choice's look-ahead would start.</summary>
    private TapeRecord? NextInputOf(ReplayStep choiceStep)
    {
        for (int i = Cursor + 1; i < Script.Steps.Count && i <= Cursor + 12; i++)
        {
            var s = Script.Steps[i];
            if (Script.IsTeammates(s.Record)) continue;
            if (s.Record is RestOptionRecord) return s.Record;
            if (s.Role is StepRole.Checkpoint or StepRole.Info or StepRole.Choice or StepRole.Discarded || s.Record is NetMessageRecord) continue;
            if (s.Record is ShopBuyRecord) return s.Role == StepRole.Expected ? null : s.Record;
            if (s.Record is AuxRecord { AuxType: AuxRecord.RestOption }) return s.Record;
            if (s.Role == StepRole.Input && s.Record is not ActionRecord) return null;
        }
        return null;
    }

    /// <summary>The game asks now, at the pick's step: what it offers must be what the wait showed.</summary>
    private void CheckShownAhead(ReplayStep step, ChoiceRequest request)
    {
        if (_shownAhead is not { } shown || shown.Record != step.Record.Index) return;
        _shownAhead = null;
        if (shown.Cards.SequenceEqual(request.Options)) return;
        string line = $"#{step.Record.Index}: the wait showed {shown.Cards.Count} cards to choose from, the game offers {request.Options.Count} others.";
        Log.Line(line);
        ModEntry.LogError(line);
    }
}
