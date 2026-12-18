using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Runs;

namespace CairnPlayback;

/// <summary>
/// The game calls the replay's screen driving makes, from cairn-old-spgn <c>GameBuild.cs</c> (c32aeabb).
/// What differs between game versions is in <c>Game/</c> here and in <c>src/Cairn.Mods/Game/</c>.
/// </summary>
internal static partial class GameBuild
{
    /// <summary>The local player's shop inventory, or null outside a shop. The Fake Merchant event registers its
    /// inventory here too (<c>MerchantSynchronizer.SetMerchantInventory</c>).</summary>
    public static MerchantInventory? LocalInventory() => Cairn.Mods.Shops.Local();

    /// <summary>The Fake Merchant event's shop (an event room, not a merchant room), or null elsewhere.</summary>
    public static MerchantInventory? FakeMerchantInventory() => Cairn.Mods.Shops.FakeMerchants();

    /// <summary>Buys a shop entry for the local player, the way the shop's own buttons do.</summary>
    public static Task<bool> PurchaseLocal(MerchantEntry entry) => ShopPurchases.BuyLocal(entry);

    /// <summary>True while the local player's previous purchase is still running (a deck selection it opened is not done).</summary>
    public static bool PurchaseInFlight(MerchantInventory inventory) => ShopPurchases.InFlight(inventory);

    public static IReadOnlyList<MerchantEntry> BlitzEntries(MerchantInventory inventory) => BlitzShop.Entries(inventory);

    public static bool IsBlitzShop(MerchantInventory? inventory) => BlitzShop.Is(inventory);

    public static bool IsBlitz(RunState? state) => BlitzShop.IsRun(state);

    /// <summary>True once the current run has ended (<c>RunManager.OnEnded</c> ran for it).</summary>
    public static bool HasRunEnded => Cairn.Mods.RunEnd.HasEnded;

    /// <summary>What a room's proceed button does outside Blitz: opens the map with travel enabled.</summary>
    public static void OpenMap() => RoomFlow.OpenMap();

    /// <summary>Installs the replay's card selector as the local selector.</summary>
    public static IDisposable UseLocalSelector(MegaCrit.Sts2.Core.TestSupport.ICardSelector selector) =>
        RoomFlow.UseLocalSelector(selector);

    /// <summary>
    /// A message a player's game sends as it leaves a room, which the action leaving the room waits for: the skip of a rest
    /// site, and since v0.115 the leaving of a shop. It must reach the game while that action runs.
    /// </summary>
    public static bool IsLeavingRoom(MegaCrit.Sts2.Core.Multiplayer.Serialization.INetMessage? message) =>
        message is MegaCrit.Sts2.Core.Multiplayer.Messages.Game.Sync.RestSiteSkippedMessage
        || (Cairn.Mods.GameHas.ShopExitMessage && ShopExit.Is(message));

    private static readonly System.Reflection.FieldInfo? SphereOwnerField = HarmonyLib.AccessTools.Field(typeof(MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent.CrystalSphereMinigame), "_owner");

    /// <summary>Who a Crystal Sphere belongs to (its field: not every game has it public).</summary>
    public static Player? SphereOwner(MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent.CrystalSphereMinigame sphere) => SphereOwnerField?.GetValue(sphere) as Player;
}
