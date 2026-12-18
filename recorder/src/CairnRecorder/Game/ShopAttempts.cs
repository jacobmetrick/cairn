using System.Reflection;
using Cairn.Mods;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Merchant;

namespace CairnRecorder;

/// <summary>A purchase starts, with or without the gold or the stock for it: the game's method for it, per version.</summary>
[HarmonyPatch]
internal static class ShopAttemptPatch
{
    private static IEnumerable<MethodBase> TargetMethods() => GameHas.ShopSync ? Synced.Starts() : OnItsOwn.Starts();

    private static void Prefix(MerchantEntry __instance, MerchantInventory? inventory, bool ignoreCost) =>
        RecordingSession.Current?.RecordShopAttempt(__instance, inventory, ignoreCost,
            opens: !ignoreCost && __instance.IsStocked && __instance.EnoughGold);

    [GameNeeds(nameof(GameHas.ShopSync))]
    private static class Synced
    {
        public static MethodBase[] Starts() => new MethodBase[] { AccessTools.Method(typeof(MerchantEntry), "OnTryPurchaseUnsynchronized") };
    }

    /// <summary>A purchase is the entry's own wrapper, and a card removal has one of its own.</summary>
    [GameLacks(nameof(GameHas.ShopSync))]
    private static class OnItsOwn
    {
        public static MethodBase[] Starts() => new MethodBase[]
        {
            AccessTools.DeclaredMethod(typeof(MerchantEntry), "OnTryPurchaseWrapper"),
            AccessTools.DeclaredMethod(typeof(MerchantCardRemovalEntry), "OnTryPurchaseWrapper"),
        };
    }
}
