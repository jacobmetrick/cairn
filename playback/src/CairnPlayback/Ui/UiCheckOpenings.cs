using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rewards;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Rewards;

namespace CairnPlayback;

/// <summary>
/// <c>openings</c> (0.40.0): a taken-over run of a normal game mode opens what asks for a card, closes it and takes it, once
/// each, through the game's own buttons, for a tape with every kind of Opened record (format spec 5.7): a fight's
/// card-removal rewards (Forbidden Grimoire's power by the console) and card reward, a Smith, a shop's card removal.
/// </summary>
internal static partial class UiCheck
{
    private static async Task<string?> OpeningsAsync()
    {
        if (ReplaySession.Current is not { TakenOver: true }) return "no taken-over run";
        if (await ConsoleReplay.TypeAsync("room Monster") is { } noFight) return noFight;
        if (!await WaitAsync(() => CombatManager.Instance.IsInProgress && ReplayController.Me?.PlayerCombatState?.Hand.Cards.Count > 0, 20)) return "no fight";
        await Frames(60);
        if (await ConsoleReplay.TypeAsync("power FORBIDDEN_GRIMOIRE_POWER 3 0") is { } noPower) return noPower;
        await Frames(30);
        if (await ConsoleReplay.TypeAsync("win") is { } noWin) return noWin;
        NRewardsScreen? rewards = null;
        if (!await WaitAsync(() => (rewards = NOverlayStack.Instance?.Peek() as NRewardsScreen) != null && Buttons<CardRemovalReward>().Count == 3, 30))
            return $"no rewards screen with three card removals ({Screen()})";
        await Frames(60);
        List<NRewardButton> Buttons<T>() where T : Reward => UiDriver.FindAll<NRewardButton>(rewards).Where(b => GodotObject.IsInstanceValid(b) && !b.IsQueuedForDeletion() && b.IsEnabled && b.Reward is T).ToList();
        bool Back() => NOverlayStack.Instance?.Peek() == rewards && !MegaCrit.Sts2.Core.Runs.RunManager.Instance.ActionExecutor.IsRunning;

        // The second of three closed, then taken; the first closed and left; the third taken.
        if (await AnswerAsync(() => Buttons<CardRemovalReward>()[1].ForceClick(), Back, cancel: true) is { } a) return "closing the second removal: " + a;
        if (Buttons<CardRemovalReward>().Count != 3) return "a closed removal reward is gone";
        if (await AnswerAsync(() => Buttons<CardRemovalReward>()[1].ForceClick(), Back, cancel: false) is { } b) return "taking the second removal: " + b;
        if (await AnswerAsync(() => Buttons<CardRemovalReward>()[0].ForceClick(), Back, cancel: true) is { } c) return "closing the first removal: " + c;
        if (await AnswerAsync(() => Buttons<CardRemovalReward>()[1].ForceClick(), Back, cancel: false) is { } d) return "taking the last removal: " + d;
        if (Buttons<CardRemovalReward>().Count != 1) return $"{Buttons<CardRemovalReward>().Count} removal rewards left, not 1";
        Write("    card-removal rewards: two taken, one of them closed first, one closed and left");
        // The card reward skipped, then taken.
        if (Buttons<CardReward>().Count != 1) return "no card reward";
        Buttons<CardReward>()[0].ForceClick();
        if (!await WaitAsync(() => UiDriver.FindPendingCardReward() != null, 10)) return "the card reward did not open";
        await Frames(30);
        UiDriver.ResolveCardReward(UiDriver.FindPendingCardReward()!, new() { type = MegaCrit.Sts2.Core.Entities.Models.PlayerChoiceType.Index, indexes = new List<int>() });
        if (!await WaitAsync(Back, 10)) return "the card reward did not close";
        await Frames(20);
        if (await AnswerAsync(() => Buttons<CardReward>()[0].ForceClick(), Back, cancel: false) is { } e) return "taking the card reward: " + e;
        Write("    card reward: closed, then taken");

        if (await ConsoleReplay.TypeAsync("room RestSite") is { } noRest) return noRest;
        NRestSiteButton? Smith() => NRestSiteRoom.Instance is { } r && GodotObject.IsInstanceValid(r)
            ? UiDriver.FindAll<NRestSiteButton>(r).FirstOrDefault(x => !x.IsQueuedForDeletion() && x.IsEnabled && x.Option is { IsEnabled: true, OptionId: "SMITH" }) : null;
        if (!await WaitAsync(() => Smith() != null, 20)) return "no Smith";
        await Frames(60);
        if (await AnswerAsync(() => Smith()!.ForceClick(), () => Smith() != null, cancel: true) is { } f) return "closing the Smith: " + f;
        if (await AnswerAsync(() => Smith()!.ForceClick(), () => NRestSiteRoom.Instance!.ProceedButton.IsEnabled, cancel: false) is { } g) return "smithing: " + g;
        Write("    Smith: closed, then used");

        if (await ConsoleReplay.TypeAsync("gold 500") is { } noGold) return noGold;
        if (await ConsoleReplay.TypeAsync("room Shop") is { } noShop) return noShop;
        MerchantInventory? stock = null;
        if (!await WaitAsync(() => (stock = NMerchantRoom.Instance?.Inventory?.Inventory) is { CardRemovalEntry: not null } && !BlitzShop.Is(stock), 20)) return "no shop";
        await Frames(60);
        if (await PurchaseAsync(stock!.CardRemovalEntry!, cancel: true) is { } h) return "closing the shop's removal: " + h;
        if (!stock.CardRemovalEntry!.IsStocked) return "the shop's removal was bought, not closed";
        if (await PurchaseAsync(stock.PotionEntries[0], cancel: false) is { } i) return "buying a potion: " + i;
        if (await PurchaseAsync(stock.CardRemovalEntry!, cancel: false) is { } j) return "buying the shop's removal: " + j;
        Write("    shop: the removal closed, a potion bought, the removal bought");
        return null;
    }

    /// <summary>Opens something and closes its screen, or has the game's AutoSlay answer it; done when <paramref name="over"/>.</summary>
    private static async Task<string?> AnswerAsync(Action open, Func<bool> over, bool cancel)
    {
        var below = NOverlayStack.Instance?.Peek();
        open();
        if (!await WaitAsync(() => NOverlayStack.Instance?.Peek() is { } top && top != below, 10)) return "nothing opened";
        await Frames(30);
        if (await AnswerScreenAsync((Node)NOverlayStack.Instance!.Peek()!, cancel) is { } wrong) return wrong;
        if (!await WaitAsync(() => NOverlayStack.Instance?.Peek() == below && over(), 15)) return $"it did not end ({Screen()})";
        await Frames(40);
        return null;
    }
}
