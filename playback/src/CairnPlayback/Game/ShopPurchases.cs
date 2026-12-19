using System.Reflection;
using System.Runtime.CompilerServices;
using Cairn.Mods;
using CairnPlayback.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Game.Sync;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;

namespace CairnPlayback;

/// <summary>Buying from a shop, the way its own buttons do, on each game version.</summary>
internal static class ShopPurchases
{
    /// <summary>Buys an entry for the local player.</summary>
    public static Task<bool> BuyLocal(MerchantEntry entry) => GameHas.ShopSync ? Synced.BuyLocal(entry) : LocalPurchases.Buy(entry);

    /// <summary>True while the local player's previous purchase is still running (a deck selection it opened is not done).</summary>
    public static bool InFlight(MerchantInventory inventory) => GameHas.ShopSync ? Synced.InFlight(inventory) : LocalPurchases.InFlight;

    /// <summary>What another player's game sends as it buys an entry, delivered; false for an entry that can't be bought that way.</summary>
    public static bool Deliver(ReplayHostService host, MerchantEntry entry, ulong buyer) =>
        GameHas.ShopSync ? Synced.Deliver(host, entry, buyer) : BuyersMessages.Deliver(host, entry, buyer);

    /// <summary>What the game bought by itself and the tape's records have not come to yet: kept with a Back's copy and put back
    /// with it, as the steps after the Back go over those records again.</summary>
    public static object? SaveForBack() => GameHas.ShopSync ? null : LocalPurchases.ByTheGame.ToArray();

    public static void RestoreForBack(object? saved)
    {
        if (GameHas.ShopSync) return;
        LocalPurchases.ByTheGame.Clear();
        if (saved is (MerchantInventory, MegaCrit.Sts2.Core.Models.ModelId?)[] bought) LocalPurchases.ByTheGame.AddRange(bought);
    }

    [GameNeeds(nameof(GameHas.ShopSync))]
    private static class Synced
    {
        private static readonly FieldInfo? InFlightField = typeof(MerchantInventory).GetField("_purchaseInFlight", BindingFlags.Instance | BindingFlags.NonPublic);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Task<bool> BuyLocal(MerchantEntry entry) => RunManager.Instance.MerchantSynchronizer.PurchaseLocalEntry(entry);

        public static bool InFlight(MerchantInventory inventory) => InFlightField?.GetValue(inventory) is true;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool Deliver(ReplayHostService host, MerchantEntry entry, ulong buyer)
        {
            if (entry.Id is not { } id) return false;
            host.Deliver(new MerchantEntryPurchasedMessage { id = id, Location = RunManager.Instance.RunLocationTargetedBuffer.CurrentLocation }, buyer);
            return true;
        }
    }
}

/// <summary>
/// Where shops are not synchronized, a buyer's game tells the others what the purchase cost and gave (each entry's
/// <c>OnTryPurchase</c>), and of a card removal that one is bought, whose card is a choice of its own. They go through the
/// game's serializer, as over the network: the item must be a copy, not the one in the stock.
/// </summary>
[GameLacks(nameof(GameHas.ShopSync))]
internal static class BuyersMessages
{
    private static readonly Type? Removal = AccessTools.TypeByName("MegaCrit.Sts2.Core.Multiplayer.Messages.Game.MerchantCardRemovalMessage");

    internal static bool HasParasol(Player? player) => player?.Relics.Any(r => r is MegaCrit.Sts2.Core.Models.Relics.LordsParasol) == true;

    /// <param name="free">Lord's Parasol bought it: nothing was paid.</param>
    public static bool Deliver(ReplayHostService host, MerchantEntry entry, ulong buyer, bool free = false)
    {
        var at = RunManager.Instance.RunLocationTargetedBuffer.CurrentLocation;
        if (entry is MerchantCardRemovalEntry)
        {
            var removal = (INetMessage)Activator.CreateInstance(Removal ?? throw new MissingMemberException("MerchantCardRemovalMessage"))!;
            AccessTools.Field(Removal, "goldCost").SetValue(removal, free ? 0 : entry.Cost);
            AccessTools.Property(Removal, "Location").SetValue(removal, at);
            host.Deliver(removal, buyer);
            return true;
        }
        RewardObtainedMessage? gives = entry switch
        {
            MerchantCardEntry { CreationResult.Card: { } card } => new() { rewardType = MegaCrit.Sts2.Core.Rewards.RewardType.Card, cardModel = card, wasSkipped = false, location = at },
            MerchantRelicEntry { Model: { } relic } => new() { rewardType = MegaCrit.Sts2.Core.Rewards.RewardType.Relic, relicModel = relic, wasSkipped = false, location = at },
            MerchantPotionEntry { Model: { } potion } => new() { rewardType = MegaCrit.Sts2.Core.Rewards.RewardType.Potion, potionModel = potion, wasSkipped = false, location = at },
            _ => null,
        };
        if (gives is not { } message) return false;
        if (!free) host.Deliver(new GoldLostMessage { goldLost = entry.Cost, location = at }, buyer);
        host.Deliver(OverTheWire(message), buyer);
        return true;
    }

    /// <summary>One of the messages a purchase sends.</summary>
    public static bool Is(INetMessage message) => message is GoldLostMessage or RewardObtainedMessage { wasSkipped: false } || message.GetType() == Removal;

    internal static MegaCrit.Sts2.Core.Models.ModelId? ModelOf(MerchantEntry entry) => entry switch
    {
        MerchantCardEntry card => card.CreationResult?.Card.Id,
        MerchantRelicEntry relic => relic.Model?.Id,
        MerchantPotionEntry potion => potion.Model?.Id,
        _ => null,
    };

    /// <summary>The watched player's own purchase, which another player's tape has only as these messages: bought here as a click
    /// on the entry does. What it cost comes first and says which of two like entries it was.</summary>
    public static async Task<bool> PerformAsync(ReplayController c, ReplayStep step, INetMessage message)
    {
        if (message is GoldLostMessage) return true;
        var stock = UiDriver.Inventory()!;
        var model = message is RewardObtainedMessage got ? got.cardModel?.Id ?? got.relicModel?.Id ?? got.potionModel?.Id : null;
        // Lord's Parasol: this game buys it all too, after a moment, and their game told of each.
        if (HasParasol(ReplayController.Me))
        {
            c.SetWaiting($"Waiting for the game to buy {model?.ToString() ?? "a card removal"} by itself");
            if (await c.WaitUntilAsync(() => LocalPurchases.ByTheGame.Remove((stock, model)), 15)) return true;
        }
        if (!await UiDriver.WaitForPurchaseSlotAsync(c, step)) return false;
        MerchantEntry? entry = null;
        string what = "a card removal";
        if (message is RewardObtainedMessage)
        {
            what = model?.ToString() ?? "nothing";
            var like = stock.CardEntries.Cast<MerchantEntry>().Concat(stock.RelicEntries).Concat(stock.PotionEntries).Where(e => e.IsStocked && ModelOf(e) == model).ToList();
            int? paid = c.Script.PaymentFor((NetMessageRecord)step.Record) is { } payment && c.MessageOf(payment) is GoldLostMessage lost ? lost.goldLost : null;
            entry = like.FirstOrDefault(e => e.Cost == paid) ?? like.FirstOrDefault();
        }
        else entry = stock.CardRemovalEntry;
        if (entry is not { IsStocked: true }) { c.Diverge(step, "shop", $"{what} is not for sale"); return false; }
        c.Log.Line($"#{step.Record.Index} step {step.Number}: buy {what}, as their game said");
        _ = MegaCrit.Sts2.Core.Helpers.TaskHelper.RunSafely(LocalPurchases.Buy(entry));
        return true;
    }

    private static RewardObtainedMessage OverTheWire(RewardObtainedMessage message)
    {
        var writer = new PacketWriter();
        message.Serialize(writer);
        var reader = new PacketReader();
        reader.Reset(writer.Buffer);
        var copy = default(RewardObtainedMessage);
        copy.Deserialize(reader);
        return copy;
    }
}

/// <summary>The player's own purchase, refused while a replay holds the run.</summary>
[HarmonyPatch(typeof(MerchantSynchronizer), nameof(MerchantSynchronizer.PurchaseLocalEntry))]
[GameNeeds(nameof(GameHas.ShopSync))]
internal static class ReplayInputGuardPurchase
{
    [HarmonyPrefix]
    public static bool BeforePurchase(ref Task<bool> __result)
    {
        if (!ReplayInputGuard.Refuse("buy something", "guard.buy", replayUsesThisPath: true)) return true;
        __result = Task.FromResult(false);
        return false;
    }
}

/// <summary>
/// Where shops are not synchronized, a purchase is the entry's own wrapper (a card removal has one of its own), and nothing
/// says one is running: the running ones are noted here, and the player's own refused while a replay holds the run. One the
/// game makes itself (Lord's Parasol, which pays nothing) is left alone.
/// </summary>
[HarmonyPatch]
[GameLacks(nameof(GameHas.ShopSync))]
internal static class LocalPurchases
{
    private static readonly MethodInfo? Wrapper = AccessTools.DeclaredMethod(typeof(MerchantEntry), "OnTryPurchaseWrapper");
    private static readonly MethodInfo? RemovalWrapper = AccessTools.DeclaredMethod(typeof(MerchantCardRemovalEntry), "OnTryPurchaseWrapper");
    private static readonly List<Task> Running = new();

    /// <summary>What the game itself started to buy for the player, and from which stock (null: the card removal).</summary>
    internal static readonly List<(MerchantInventory Stock, MegaCrit.Sts2.Core.Models.ModelId? Model)> ByTheGame = new();

    private static IEnumerable<MethodBase> TargetMethods() => new MethodBase?[] { Wrapper, RemovalWrapper }
        .Select(m => m ?? throw new MissingMethodException(nameof(MerchantEntry), "OnTryPurchaseWrapper"));

    public static Task<bool> Buy(MerchantEntry entry)
    {
        var stock = Shops.Local();
        var bought = entry is MerchantCardRemovalEntry
            ? RemovalWrapper?.Invoke(entry, BindingFlags.DoNotWrapExceptions, null, new object?[] { stock, false, true }, null)
            : Wrapper?.Invoke(entry, BindingFlags.DoNotWrapExceptions, null, new object?[] { stock, false }, null);
        return bought as Task<bool> ?? throw new MissingMethodException(nameof(MerchantEntry), "OnTryPurchaseWrapper");
    }

    public static bool InFlight
    {
        get
        {
            Running.RemoveAll(t => t.IsCompleted);
            return Running.Count > 0;
        }
    }

    [HarmonyPrefix]
    private static bool Before(MerchantEntry __instance, MerchantInventory? inventory, bool ignoreCost, ref Task<bool> __result)
    {
        if (ignoreCost) { if (inventory != null) ByTheGame.Add((inventory, BuyersMessages.ModelOf(__instance))); return true; }
        if (!ReplayInputGuard.Refuse("buy something", "guard.buy", replayUsesThisPath: true)) return true;
        __result = Task.FromResult(false);
        return false;
    }

    [HarmonyPostfix]
    private static void After(Task<bool> __result)
    {
        if (__result is { IsCompleted: false }) Running.Add(__result);
    }

    /// <summary>The run is cleared away: a purchase it left open is over.</summary>
    [HarmonyPatch(typeof(RunManager), nameof(RunManager.CleanUp))]
    [GameLacks(nameof(GameHas.ShopSync))]
    private static class OverWithTheRun
    {
        private static void Postfix()
        {
            Running.Clear();
            ByTheGame.Clear();
        }
    }
}

/// <summary>
/// v0.111 tells the others the full price of what Lord's Parasol took for nothing, so a teammate's gold is wrong on every
/// other machine until the next room, where the players' states are sent round (<c>CombatStateSynchronizer</c>). A replay has
/// nobody to send them, so the teammate's gold comes from the tape there: the room entry has it as it was after that.
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Multiplayer.CombatStateSynchronizer), nameof(MegaCrit.Sts2.Core.Multiplayer.CombatStateSynchronizer.WaitForSync))]
[GameLacks(nameof(GameHas.ShopSync))]
internal static class GoldAfterParasol
{
    private static void Prefix()
    {
        if (ReplayHostService.Current == null || ReplayController.Active is not { } replay || RunManager.Instance.DebugOnlyGetState() is not { } run
            || run.CurrentMapPointHistoryEntry?.Rooms.LastOrDefault()?.RoomType != MegaCrit.Sts2.Core.Rooms.RoomType.Shop) return;
        var entry = replay.Script.NextRoomEntry(replay.Cursor);
        foreach (var player in run.Players)
            if (player != ReplayController.Me && BuyersMessages.HasParasol(player) && entry?.PlayerStates?.GetValueOrDefault(player.NetId)?.Gold is { } gold && gold != player.Gold)
            {
                replay.Log.Line($"{replay.PlayerLabel(player.NetId)}'s gold {player.Gold} -> {gold}, as their game sent it round: Lord's Parasol paid nothing.");
                player.Gold = gold;
            }
    }
}
