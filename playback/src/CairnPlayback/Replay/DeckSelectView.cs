using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;

namespace CairnPlayback;

/// <summary>
/// The game's own deck selection screen (a transform, an upgrade, an enchantment, a plain deck pick), shown read-only
/// while the replay waits at the pick (0.33.2). The replay answers these choices through its local selector
/// (<see cref="ReplaySelector"/>), which the game asks in place of the screen, so the player never saw what was offered:
/// a Blitz merchant's transform (UKZK8EKNGQ67 floor 4, watched as player 2) went by unseen. The prefixes below note
/// which screen the game would have shown; the selector hands that to its request, and the overlay's wait shows it.
/// The screen answers nothing: the replay closes it before the pick, a Back or a seek, and refuses the player's clicks.
/// </summary>
internal static class DeckSelectView
{
    /// <summary>The screen the game's current deck selection would show, for the selector's request; null outside one.</summary>
    private static Func<IReadOnlyList<CardModel>, NCardGridSelectionScreen>? _asking;

    private static NCardGridSelectionScreen? _shown;

    internal static void Asking(Func<IReadOnlyList<CardModel>, NCardGridSelectionScreen> show) => _asking = show;

    internal static void Asked() => _asking = null;

    /// <summary>The screen for the selection asking the selector now, bound to its options; null when none is known.</summary>
    internal static Func<NCardGridSelectionScreen>? Take(IReadOnlyList<CardModel> options)
    {
        var show = _asking;
        _asking = null;
        return show == null ? null : () => show(options);
    }

    /// <summary>True for the read-only screen the replay shows.</summary>
    internal static bool IsView(object? screen) => screen != null && ReferenceEquals(screen, _shown);

    /// <summary>Shows <paramref name="request"/>'s screen; false when it has none or it could not be shown.</summary>
    internal static bool Show(ChoiceRequest request)
    {
        if (request.Show is not { } show || NOverlayStack.Instance == null) return false;
        Close();
        try
        {
            _shown = show();
            return true;
        }
        catch (Exception ex)
        {
            _shown = null;
            ModEntry.LogError($"Could not show the card selection screen for {request.Description}: {ex.Message}");
            return false;
        }
    }

    /// <summary>Takes the read-only screen down, if it is up.</summary>
    internal static void Close()
    {
        var screen = _shown;
        _shown = null;
        // Gone already: the player closed it with its back arrow (the screen removes itself; nothing waits on it).
        if (screen == null || !GodotObject.IsInstanceValid(screen) || screen.IsQueuedForDeletion()) return;
        try
        {
            if (NOverlayStack.Instance is { } stack && GodotObject.IsInstanceValid(stack)) stack.Remove(screen);
            else screen.QueueFree();
        }
        catch (Exception ex)
        {
            ModEntry.LogError($"Could not close the card selection screen: {ex.Message}");
        }
    }
}

[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromDeckForTransformation))]
internal static class DeckSelectViewTransform
{
    [HarmonyPrefix]
    public static void Before(CardSelectorPrefs prefs, Func<CardModel, CardTransformation>? cardToTransformation) =>
        DeckSelectView.Asking(cards => NDeckTransformSelectScreen.ShowScreen(cards, cardToTransformation ?? (c => new CardTransformation(c)), prefs));

    [HarmonyPostfix]
    public static void After() => DeckSelectView.Asked();
}

[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromDeckForUpgrade))]
internal static class DeckSelectViewUpgrade
{
    [HarmonyPrefix]
    public static void Before(Player player, CardSelectorPrefs prefs) =>
        DeckSelectView.Asking(cards => NDeckUpgradeSelectScreen.ShowScreen(cards, prefs, player.RunState));

    [HarmonyPostfix]
    public static void After() => DeckSelectView.Asked();
}

[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromDeckForEnchantment),
    new[] { typeof(IReadOnlyList<CardModel>), typeof(EnchantmentModel), typeof(int), typeof(CardSelectorPrefs) })]
internal static class DeckSelectViewEnchant
{
    [HarmonyPrefix]
    public static void Before(EnchantmentModel enchantment, int amount, CardSelectorPrefs prefs) =>
        DeckSelectView.Asking(cards => NDeckEnchantSelectScreen.ShowScreen(cards, enchantment, amount, prefs));

    [HarmonyPostfix]
    public static void After() => DeckSelectView.Asked();
}

[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromDeckGeneric))]
internal static class DeckSelectViewGeneric
{
    [HarmonyPrefix]
    public static void Before(CardSelectorPrefs prefs) => DeckSelectView.Asking(cards =>
    {
        var screen = NDeckCardSelectScreen.Create(cards, prefs);
        NOverlayStack.Instance!.Push(screen);
        return screen;
    });

    [HarmonyPostfix]
    public static void After() => DeckSelectView.Asked();
}

// The read-only screen's cards: a click is the player's (the replay answers through its selector).
[HarmonyPatch]
internal static class DeckSelectViewGuard
{
    static IEnumerable<System.Reflection.MethodBase> TargetMethods() =>
        new[] { typeof(NDeckTransformSelectScreen), typeof(NDeckUpgradeSelectScreen), typeof(NDeckEnchantSelectScreen), typeof(NDeckCardSelectScreen) }
            .Select(t => (System.Reflection.MethodBase)AccessTools.DeclaredMethod(t, "OnCardClicked"));

    [HarmonyPrefix]
    public static bool BeforeClick(object __instance)
    {
        if (!DeckSelectView.IsView(__instance)) return true;
        ReplayInputGuard.Refuse("pick a card");
        return false;
    }
}
