using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.PeerInput;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Game.Flavor;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.InspectScreens;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;

namespace CairnRecorder;

// Format spec 5.12 (attention and offers), ported from cairn-old-spgn SidePatches.cs. Every hook only observes: it is
// found by name and left out when the game lacks it (Prepare), and its body never throws into the game (the session's
// SideData catches; the few lines here are guarded).

internal static class SideHook
{
    public static MethodBase? Find(Type type, string name, params Type[]? args) =>
        args == null || args.Length == 0 ? AccessTools.Method(type, name) : AccessTools.Method(type, name, args);

    public static void Run(Action body)
    {
        try { if (RecordingSession.Current != null) body(); }
        catch (Exception ex) { ModEntry.LogError($"An attention hook failed (harmless): {ex.Message}"); }
    }
}

// ---- The recording player's screens ----

[HarmonyPatch]
internal static class PileScreenPatch
{
    /// <summary>The pile of the pile screen being opened, read when the capstone opens.</summary>
    internal static PileType? Showing;
    private static MethodBase? TargetMethod() => SideHook.Find(typeof(NCardPileScreen), nameof(NCardPileScreen.ShowScreen));
    private static bool Prepare() => TargetMethod() != null;
    private static void Prefix(CardPile pile) { try { Showing = pile?.Type; } catch { Showing = null; } }
    private static void Postfix() => Showing = null;
}

[HarmonyPatch]
internal static class PlayerStateScreenPatch
{
    internal static Player? Showing;
    private static MethodBase? TargetMethod() => SideHook.Find(typeof(NMultiplayerPlayerExpandedState), nameof(NMultiplayerPlayerExpandedState.Create));
    private static bool Prepare() => TargetMethod() != null;
    private static void Prefix(Player player) => Showing = player;
}

[HarmonyPatch]
internal static class CapstoneOpenPatch
{
    private static MethodBase? TargetMethod() => SideHook.Find(typeof(NCapstoneContainer), nameof(NCapstoneContainer.Open));
    private static bool Prepare() => TargetMethod() != null;
    private static void Postfix(ICapstoneScreen screen) => SideHook.Run(() =>
    {
        var session = RecordingSession.Current!;
        object? detail = null;
        if (screen is NCardPileScreen && PileScreenPatch.Showing is { } pile) detail = SideCodes.Code(SideCodes.Piles, pile.ToString());
        else if (screen is NMultiplayerPlayerExpandedState) detail = session.PlayerDetail(PlayerStateScreenPatch.Showing);
        PlayerStateScreenPatch.Showing = null;
        session.OnCapstoneOpened(screen, detail);
    });
}

[HarmonyPatch]
internal static class CapstoneClosePatch
{
    private static MethodBase? TargetMethod() => SideHook.Find(typeof(NCapstoneContainer), nameof(NCapstoneContainer.Close));
    private static bool Prepare() => TargetMethod() != null;
    private static void Postfix() => SideHook.Run(() => RecordingSession.Current!.OnCapstoneClosed());
}

[HarmonyPatch]
internal static class MapOpenPatch
{
    private static MethodBase? TargetMethod() => SideHook.Find(typeof(NMapScreen), nameof(NMapScreen.Open));
    private static bool Prepare() => TargetMethod() != null;
    private static void Postfix() => SideHook.Run(() => RecordingSession.Current!.OnMapVisible(true));
}

[HarmonyPatch]
internal static class MapClosePatch
{
    private static MethodBase? TargetMethod() => SideHook.Find(typeof(NMapScreen), nameof(NMapScreen.Close));
    private static bool Prepare() => TargetMethod() != null;
    private static void Postfix() => SideHook.Run(() => RecordingSession.Current!.OnMapVisible(false));
}

[HarmonyPatch]
internal static class InspectCardOpenPatch
{
    private static MethodBase? TargetMethod() => SideHook.Find(typeof(NInspectCardScreen), nameof(NInspectCardScreen.Open));
    private static bool Prepare() => TargetMethod() != null;
    private static void Postfix(List<CardModel> cards, int index) => SideHook.Run(() =>
        RecordingSession.Current!.OnInspect(SideCodes.InspectCard, cards != null && index >= 0 && index < cards.Count ? cards[index] : null));
}

[HarmonyPatch]
internal static class InspectCardClosePatch
{
    private static MethodBase? TargetMethod() => SideHook.Find(typeof(NInspectCardScreen), nameof(NInspectCardScreen.Close));
    private static bool Prepare() => TargetMethod() != null;
    private static void Postfix() => SideHook.Run(() => RecordingSession.Current!.OnInspect(SideCodes.InspectCard, null));
}

[HarmonyPatch]
internal static class InspectRelicOpenPatch
{
    private static MethodBase? TargetMethod() => SideHook.Find(typeof(NInspectRelicScreen), nameof(NInspectRelicScreen.Open));
    private static bool Prepare() => TargetMethod() != null;
    private static void Postfix(RelicModel relic) => SideHook.Run(() => RecordingSession.Current!.OnInspect(SideCodes.InspectRelic, relic));
}

[HarmonyPatch]
internal static class InspectRelicClosePatch
{
    private static MethodBase? TargetMethod() => SideHook.Find(typeof(NInspectRelicScreen), nameof(NInspectRelicScreen.Close));
    private static bool Prepare() => TargetMethod() != null;
    private static void Postfix() => SideHook.Run(() => RecordingSession.Current!.OnInspect(SideCodes.InspectRelic, null));
}

// ---- Emotes and pings ----

[HarmonyPatch]
internal static class LocalReactionPatch
{
    private static readonly FieldInfo? Container = AccessTools.Field(typeof(ReactionSynchronizer), "_container");
    private static MethodBase? TargetMethod() => SideHook.Find(typeof(ReactionSynchronizer), nameof(ReactionSynchronizer.SendLocalReaction));
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(ReactionSynchronizer __instance, ReactionType type, Vector2 mouseScreenPos) => SideHook.Run(() =>
    {
        Vector2 normalized;
        try { normalized = NetCursorHelper.GetNormalizedPosition(mouseScreenPos, Container?.GetValue(__instance) as Control); }
        catch { normalized = Vector2.Zero; }
        RecordingSession.Current!.OnReaction(null, type, normalized);
    });
}

[HarmonyPatch]
internal static class RemoteReactionPatch
{
    private static MethodBase? TargetMethod() => SideHook.Find(typeof(ReactionSynchronizer), "HandleReactionMessage");
    private static bool Prepare() => TargetMethod() != null;
    private static void Postfix(ReactionMessage message, ulong senderId) => SideHook.Run(() =>
        RecordingSession.Current!.OnReaction(senderId, message.type, message.normalizedPosition));
}

[HarmonyPatch]
internal static class LocalEndTurnPingPatch
{
    private static readonly FieldInfo? NextAllowed = AccessTools.Field(typeof(FlavorSynchronizer), "_nextAllowedPingTime");
    private static MethodBase? TargetMethod() => SideHook.Find(typeof(FlavorSynchronizer), nameof(FlavorSynchronizer.SendEndTurnPing));
    private static bool Prepare() => TargetMethod() != null;

    // The game drops a ping sent within a second of the last; only a ping it sends is recorded.
    private static void Prefix(FlavorSynchronizer __instance, out ulong __state)
    {
        try { __state = NextAllowed?.GetValue(__instance) is ulong v ? v : 0; }
        catch { __state = 0; }
    }

    private static void Postfix(FlavorSynchronizer __instance, ulong __state) => SideHook.Run(() =>
    {
        if (NextAllowed?.GetValue(__instance) is ulong after && after != __state) RecordingSession.Current!.OnLocalEndTurnPing();
    });
}

// ---- Offers ----

[HarmonyPatch]
internal static class CardRewardOfferPatch
{
    private static MethodBase? TargetMethod() => SideHook.Find(typeof(NCardRewardSelectionScreen), nameof(NCardRewardSelectionScreen.ShowScreen));
    private static bool Prepare() => TargetMethod() != null;
    private static void Postfix(IReadOnlyList<CardCreationResult> options) => SideHook.Run(() =>
        RecordingSession.Current!.OfferCards(OfferType.CardReward, options?.Select(o => o?.Card) ?? Enumerable.Empty<CardModel?>()));
}

[HarmonyPatch]
internal static class ChooseACardOfferPatch
{
    private static MethodBase? TargetMethod() => SideHook.Find(typeof(NChooseACardSelectionScreen), nameof(NChooseACardSelectionScreen.ShowScreen));
    private static bool Prepare() => TargetMethod() != null;
    private static void Postfix(IReadOnlyList<CardModel> cards, bool canSkip) => SideHook.Run(() =>
        RecordingSession.Current!.OfferCards(OfferType.ChooseACard, cards ?? (IReadOnlyList<CardModel?>)Array.Empty<CardModel?>(), canSkip));
}

[HarmonyPatch]
internal static class ChooseARelicOfferPatch
{
    private static MethodBase? TargetMethod() => SideHook.Find(typeof(NChooseARelicSelection), nameof(NChooseARelicSelection.ShowScreen));
    private static bool Prepare() => TargetMethod() != null;
    private static void Postfix(IReadOnlyList<RelicModel> relics) => SideHook.Run(() =>
        RecordingSession.Current!.OfferRelics(OfferType.ChooseARelic, relics));
}

[HarmonyPatch]
internal static class TreasureOfferPatch
{
    private static MethodBase? TargetMethod() => SideHook.Find(typeof(NTreasureRoomRelicCollection), nameof(NTreasureRoomRelicCollection.InitializeRelics));
    private static bool Prepare() => TargetMethod() != null;
    private static void Postfix() => SideHook.Run(() =>
        RecordingSession.Current!.OfferRelics(OfferType.TreasureRelics, RunManager.Instance.TreasureRoomRelicSynchronizer?.CurrentRelics));
}

[HarmonyPatch]
internal static class RewardsOfferPatch
{
    private static MethodBase? TargetMethod() => SideHook.Find(typeof(NRewardsScreen), nameof(NRewardsScreen.ShowScreen));
    private static bool Prepare() => TargetMethod() != null;
    private static void Postfix(RewardsSet set) => SideHook.Run(() => { if (set != null) RecordingSession.Current!.OfferRewards(set); });
}

[HarmonyPatch]
internal static class ShopOfferPatch
{
    private static MethodBase? TargetMethod() => SideHook.Find(typeof(NMerchantInventory), nameof(NMerchantInventory.Initialize));
    private static bool Prepare() => TargetMethod() != null;
    private static void Postfix(MerchantInventory inventory) => SideHook.Run(() => { if (inventory != null) RecordingSession.Current!.OfferShop(inventory); });
}

[HarmonyPatch]
internal static class EventOptionsOfferPatch
{
    private static MethodBase? TargetMethod() => SideHook.Find(typeof(EventModel), "SetEventState", typeof(LocString), typeof(IEnumerable<EventOption>));
    private static bool Prepare() => TargetMethod() != null;
    private static void Postfix(EventModel __instance, IEnumerable<EventOption> eventOptions) => SideHook.Run(() =>
        RecordingSession.Current!.OfferEventOptions(__instance, eventOptions?.ToList()));
}
