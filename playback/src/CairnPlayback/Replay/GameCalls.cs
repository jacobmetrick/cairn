using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Runs;

namespace CairnPlayback;

/// <summary>
/// The game calls the replay's screen driving makes, from cairn-old-spgn <c>GameBuild.cs</c> (c32aeabb), v0.114 paths
/// only: the new Playback builds for v0.114 and later.
/// </summary>
internal static partial class GameBuild
{
    /// <summary>The local player's shop inventory, or null outside a shop. The Fake Merchant event registers its
    /// inventory here too (<c>MerchantSynchronizer.SetMerchantInventory</c>).</summary>
    public static MerchantInventory? LocalInventory() => RunManager.Instance.MerchantSynchronizer.GetLocalInventory();

    /// <summary>The Fake Merchant event's shop (an event room, not a merchant room), or null elsewhere.</summary>
    public static MerchantInventory? FakeMerchantInventory()
    {
        try
        {
            return RunManager.Instance.DebugOnlyGetState()?.CurrentRoom is MegaCrit.Sts2.Core.Rooms.EventRoom room
                && room.LocalMutableEvent is MegaCrit.Sts2.Core.Models.Events.FakeMerchant fake
                ? fake.Inventory : null;
        }
        catch { return null; }
    }

    /// <summary>Buys a shop entry for the local player, the way the shop's own buttons do.</summary>
    public static Task<bool> PurchaseLocal(MerchantEntry entry) => RunManager.Instance.MerchantSynchronizer.PurchaseLocalEntry(entry);

    private static readonly System.Reflection.FieldInfo? PurchaseInFlightField = typeof(MerchantInventory).GetField(
        "_purchaseInFlight", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

    /// <summary>True while the local player's previous purchase is still running (a deck selection it opened is not done).</summary>
    public static bool PurchaseInFlight(MerchantInventory inventory) => PurchaseInFlightField?.GetValue(inventory) is true;

    public static uint? EntryId(MerchantEntry entry) => entry.Id;

    public static IReadOnlyList<MerchantEntry> BlitzEntries(MerchantInventory inventory) => inventory.BlitzEntries;

    public static bool IsBlitzShop(MerchantInventory? inventory) => inventory is { IsBlitzShop: true };

    public static bool IsBlitz(RunState? state) => state?.GameMode == GameMode.Blitz;

    /// <summary>True once the current run has ended (<c>RunManager.OnEnded</c> ran for it).</summary>
    public static bool HasRunEnded => RunManager.Instance.HasRunEnded;

    /// <summary>What a room's proceed button does outside Blitz: opens the map with travel enabled.</summary>
    public static void OpenMap() => RunManager.Instance.Proceed();

    /// <summary>Installs the replay's card selector as the local selector.</summary>
    public static IDisposable UseLocalSelector(MegaCrit.Sts2.Core.TestSupport.ICardSelector selector) =>
        RunManager.Instance.CardSelectorStack.UseLocalSelector(selector);

    /// <summary>
    /// A treasure relic pick for its round (a Blitz chest has several): the recorded round, as the recording's game
    /// cast it; the live round only for a tape from before v0.114, which records none
    /// (<see cref="TapeDecoder.UnrecordedTreasureRound"/>). The game buffers a pick for a later round and discards one
    /// for an earlier round, so a pick read with the live round depended on when it was sent.
    /// </summary>
    public static MegaCrit.Sts2.Core.GameActions.NetPickRelicAction WithTreasureRound(
        MegaCrit.Sts2.Core.GameActions.NetPickRelicAction pick, Func<int> round)
    {
        if (pick.roundIndex == TapeDecoder.UnrecordedTreasureRound) pick.roundIndex = round();
        return pick;
    }

    /// <summary>
    /// A message a player's game sends as it leaves a room, which the action leaving the room waits for: the skip of a rest
    /// site, and since v0.115 the leaving of a shop. It must reach the game while that action runs.
    /// </summary>
    public static bool IsLeavingRoom(MegaCrit.Sts2.Core.Multiplayer.Serialization.INetMessage? message) =>
#if STS2_0_115_OR_GREATER
        message is MegaCrit.Sts2.Core.Multiplayer.Messages.Game.Sync.ExitingMerchantRoomMessage ||
#endif
        message is MegaCrit.Sts2.Core.Multiplayer.Messages.Game.Sync.RestSiteSkippedMessage;

    /// <summary>Who a Crystal Sphere belongs to.</summary>
    public static Player? SphereOwner(MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent.CrystalSphereMinigame sphere) => sphere.Owner;
}
