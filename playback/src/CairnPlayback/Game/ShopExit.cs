using System.Runtime.CompilerServices;
using Cairn.Mods;
using HarmonyLib;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Game.Sync;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Runs;

namespace CairnPlayback;

/// <summary>The message a player's game sends as they leave a shop, on games that have it.</summary>
[GameNeeds(nameof(GameHas.ShopExitMessage))]
internal static class ShopExit
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool Is(INetMessage? message) => message is ExitingMerchantRoomMessage;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Deliver(ReplayHostService host, ulong sender) =>
        host.Deliver(new ExitingMerchantRoomMessage { Location = RunManager.Instance.RunLocationTargetedBuffer.CurrentLocation }, sender);
}

/// <summary>
/// The local player leaves a shop: the game waits until every player has said they are leaving. The recording player's own
/// word is on no record (their game sent it), so when another player is watched it goes with the local one's. What they
/// bought comes before the move on the tape, so it is sent already.
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Multiplayer.Game.MerchantSynchronizer), "BeforeLocalMerchantExited")]
[GameNeeds(nameof(GameHas.ShopExitMessage))]
internal static class RecordingPlayersShopExit
{
    private static bool Prepare() => GameHas.ShopExitMessage;

    private static void Postfix()
    {
        RoomLeaving.Said();
        if (ReplayHostService.Current is not { } host || ReplayController.Active is not { Script.ViewsAnotherPlayer: true } replay
            || replay.Script.RecordingPlayerId is not { } owner) return;
        replay.Log.Line($"{replay.PlayerLabel(owner)} leaves the shop, as their game said.");
        ShopExit.Deliver(host, owner);
    }
}
