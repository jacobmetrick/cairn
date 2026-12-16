using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.AutoSlay.Handlers;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Random;

namespace CairnPlayback;

/// <summary>
/// Test runs for the Blitz merchant's stock (0.38.0): <c>blitztour[:TYPE+TYPE…][:SHOPS]</c> plays a taken-over Blitz run
/// through merchants (the console's <c>room Shop</c>, each with new stock) until it has bought every named entry type and
/// has opened and closed every type that asks for a card, once each. The purchases go the way a click's do, and the game's
/// own AutoSlay handlers answer the screens, so a Recorder with <c>record_take_over</c> on writes them as a player's.
/// </summary>
internal static partial class UiCheck
{
    /// <summary>The entry types whose card selection can be closed without a card.</summary>
    private static readonly string[] BlitzCancelable = { "CardUpgrade", "CardTransform", "CardRemoval", "CardEnchant", "Glam" };

    private static string TypeOf(BlitzMerchantEntry e) => e.MerchantEntryType.ToString();

    private static async Task<string?> BlitzTourAsync(string arg)
    {
        if (ReplaySession.Current is not { TakenOver: true }) return "no taken-over run";
        var parts = arg.Split(':');
        var wanted = parts[0].Length > 0 ? parts[0].Split('+').ToHashSet() : Enum.GetNames<BlitzMerchantEntryType>().ToHashSet();
        int shops = parts.Length > 1 ? int.Parse(parts[1]) : 40;
        var toCancel = BlitzCancelable.ToHashSet();
        for (int n = 1; n <= shops && (wanted.Count > 0 || toCancel.Count > 0); n++)
        {
            var before = NMerchantRoom.Instance;
            if (await ConsoleReplay.TypeAsync("room Shop") is { } refused) return $"shop {n}: {refused}";
            MerchantInventory? stock = null;
            if (!await WaitAsync(() => NMerchantRoom.Instance is { } room && room != before && GodotObject.IsInstanceValid(room) && room.IsInsideTree()
                    && (stock = room.Inventory?.Inventory) is { IsBlitzShop: true }, 20)) return $"shop {n}: no Blitz merchant";
            await Frames(20);
            Write($"  shop {n}: {string.Join(", ", stock!.BlitzEntries.Select(TypeOf))}");
            foreach (var e in stock.BlitzEntries.Where(e => toCancel.Contains(TypeOf(e))).ToList())
            {
                if (await PurchaseAsync(e, cancel: true) is { } wrong) return $"shop {n}: closing {TypeOf(e)}: {wrong}";
                if (!e.IsStocked) return $"shop {n}: {TypeOf(e)} was bought, not closed";
                toCancel.Remove(TypeOf(e));
                Write($"    closed {TypeOf(e)} without a card");
            }
            // More choices first: they pay for the rest.
            foreach (var e in stock.BlitzEntries.Where(e => wanted.Contains(TypeOf(e))).OrderByDescending(e => e.MerchantEntryType == BlitzMerchantEntryType.TwoMoreChoices).ToList())
            {
                if (!e.IsStocked) continue;
                if (await PurchaseAsync(e, cancel: false) is { } wrong) return $"shop {n}: buying {TypeOf(e)}: {wrong}";
                if (e.IsStocked) return $"shop {n}: {TypeOf(e)} was not bought";
                wanted.Remove(TypeOf(e));
                Write($"    bought {TypeOf(e)}, {stock.BlitzChoicesRemaining} choice(s) left");
            }
        }
        return wanted.Count + toCancel.Count == 0 ? null : $"after {shops} shops not bought: {string.Join(", ", wanted)}; not closed: {string.Join(", ", toCancel)}";
    }

    private static async Task<string?> PurchaseAsync(MerchantEntry entry, bool cancel)
    {
        var bought = GameBuild.PurchaseLocal(entry);
        for (int screens = 0; !bought.IsCompleted; screens++)
        {
            if (screens > 20) return "it keeps opening screens";
            if (!await WaitAsync(() => bought.IsCompleted || NOverlayStack.Instance?.Peek() is Node, 15)) return "nothing opened and it did not end";
            await Frames(30);
            if (bought.IsCompleted || NOverlayStack.Instance?.Peek() is not Node screen) continue;
            if (await AnswerScreenAsync(screen, cancel) is { } wrong) return wrong;
            if (cancel && !await WaitAsync(() => bought.IsCompleted, 10)) return "closing the screen did not end it";
            await Frames(10);
        }
        if (bought.IsFaulted) return bought.Exception!.GetBaseException().Message;
        await Frames(20);
        return null;
    }

    /// <summary>Closes a card selection by its Close button, or has the game's own AutoSlay handler for the screen answer it.</summary>
    private static async Task<string?> AnswerScreenAsync(Node screen, bool cancel)
    {
        if (cancel)
        {
            if (All(screen).OfType<NBackButton>().FirstOrDefault(b => b.Name == "Close" && b.IsEnabled) is not { } close) return $"{screen.GetType().Name} has no Close";
            close.ForceClick();
            return null;
        }
        var handler = typeof(IScreenHandler).Assembly.GetTypes().Where(t => !t.IsAbstract && typeof(IScreenHandler).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) != null)
            .Select(t => (IScreenHandler)Activator.CreateInstance(t)!).FirstOrDefault(h => h.ScreenType == screen.GetType());
        if (handler == null) return $"no handler for {screen.GetType().Name}";
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        try { await handler.HandleAsync(new Rng(1), stop.Token); }
        catch (Exception ex) { return $"{screen.GetType().Name}: {ex.Message}"; }
        return null;
    }
}
