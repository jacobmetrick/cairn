using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;

namespace CairnPlayback;

/// <summary>
/// The merchant's hand points at a slot when its purchase completes (<c>NMerchantSlot.TriggerMerchantHandToPointHere</c>).
/// A player buys with the merchant's table open; a replay buys through the model with it closed, its slots parked off
/// screen above, so the hand swung up to the window's upper left and back after each purchase, with the table not shown
/// (the user's look of 2026-12-14, a fast-forward into a Blitz merchant; 0.33.3). During a replay the hand points only
/// while the table is open.
/// </summary>
[HarmonyPatch(typeof(NMerchantHand), nameof(NMerchantHand.PointAtTarget))]
internal static class MerchantHandGuard
{
    [HarmonyPrefix]
    public static bool BeforePointing(NMerchantHand __instance)
    {
        if (ReplayController.Active == null) return true;
        for (Node? n = __instance; n != null; n = n.GetParent())
            if (n is NMerchantInventory rug) return rug.IsOpen;
        return true;
    }
}
