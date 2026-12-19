using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;

namespace CairnPlayback;

/// <summary>A card selection on screen for a wait: what is shown (an overlay screen, or the hand in its selection
/// mode) and how it is taken down.</summary>
internal sealed record ShownSelection(GodotObject Screen, Action TakeDown);

/// <summary>
/// The game's own card selection, shown read-only while the replay waits at the pick: a deck selection's screen (a
/// transform, an upgrade, an enchantment, a deck pick; 0.33.2), and a fight's (a pile's cards, a choice of up to three
/// cards, a grid, or the hand in its selection mode; 0.34.0). The replay answers these choices through its local
/// selector (<see cref="ReplaySelector"/>), which the game asks in place of the screen, so the player never saw what was
/// offered. The prefixes below note which screen the game would have shown; the selector hands that to its request, and
/// the overlay's wait shows it. The screen answers nothing: the replay takes it down before the pick, a Back or a seek,
/// and refuses the player's clicks. In a fight the asking action stays paused under it, as it is without the screen.
/// </summary>
internal static class DeckSelectView
{
    /// <summary>The screen the selection being asked would show, for the selector's request; null outside one. It flows
    /// with the game's async call: a choice a hook asks in a fight waits for its action to start before the selector is
    /// asked, long after the postfix.</summary>
    private static readonly AsyncLocal<(Func<IReadOnlyList<CardModel>, ShownSelection>? Show, bool Closable)> Asked = new();

    private static ShownSelection? _shown;

    /// <param name="closable">The player can leave the screen without a card (<c>CardSelectorPrefs.Cancelable</c>).</param>
    internal static void Asking(Func<IReadOnlyList<CardModel>, ShownSelection> show, bool closable = false) => Asked.Value = (show, closable);

    /// <summary>The selection's call returned to its caller (asked or still to ask): the caller's own flow has none.</summary>
    internal static void Returned() => Asked.Value = default;

    /// <summary>The screen for the selection asking the selector now, bound to its options; null when none is known.</summary>
    internal static Func<ShownSelection>? Take(IReadOnlyList<CardModel> options, out bool closable)
    {
        (var show, closable) = Asked.Value;
        Asked.Value = default;
        return show == null ? null : () => show(options);
    }

    /// <summary>True for the read-only screen (or the hand) the replay shows.</summary>
    internal static bool IsView(object? screen) => screen != null && ReferenceEquals(screen, _shown?.Screen);

    /// <summary>The hand is in its selection mode for the replay's view (the UI check writes it).</summary>
    internal static bool HandShown => _shown?.Screen is NPlayerHand;

    /// <summary>Shows a selection; false when it could not be shown.</summary>
    internal static bool Show(Func<ShownSelection> show, string what)
    {
        if (NOverlayStack.Instance == null) return false;
        Close();
        try
        {
            _shown = show();
            return true;
        }
        catch (Exception ex)
        {
            _shown = null;
            ModEntry.LogError($"Could not show the card selection screen for {what}: {ex.Message}");
            return false;
        }
    }

    /// <summary>Takes the read-only screen down, if it is up.</summary>
    internal static void Close()
    {
        var shown = _shown;
        _shown = null;
        if (shown == null || !GodotObject.IsInstanceValid(shown.Screen)) return;
        try { shown.TakeDown(); }
        catch (Exception ex) { ModEntry.LogError($"Could not close the card selection screen: {ex.Message}"); }
    }

    /// <summary>An overlay screen, pushed already.</summary>
    internal static ShownSelection Overlay<T>(T screen) where T : Control, IOverlayScreen => new(screen, () =>
    {
        // Gone already: the game took its overlays down.
        if (screen.IsQueuedForDeletion()) return;
        if (NOverlayStack.Instance is { } stack && GodotObject.IsInstanceValid(stack)) stack.Remove(screen);
        else screen.QueueFree();
    });

    internal static ShownSelection Push<T>(T screen) where T : Control, IOverlayScreen
    {
        NOverlayStack.Instance!.Push(screen);
        return Overlay(screen);
    }

    private static readonly FieldInfo? HandSelection =
        typeof(NPlayerHand).GetField("_selectionCompletionSource", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>
    /// The hand in the game's own selection mode: its cards that can be chosen, the prompt, the confirm button. The
    /// result is the view's alone: taken down by completing it with no card, as a selection with none ends, which puts
    /// the hand back in its play mode. No source model is given, so nothing waits for the asking card to finish.
    /// </summary>
    internal static ShownSelection Hand(CardSelectorPrefs prefs, Func<CardModel, bool>? filter, NPlayerHand.Mode mode)
    {
        if (NCombatRoom.Instance?.Ui.Hand is not { } hand || HandSelection == null)
            throw new InvalidOperationException("no hand on screen");
        _ = WatchAsync(hand.SelectCards(prefs, filter, null, mode));
        var completion = HandSelection.GetValue(hand) as TaskCompletionSource<IEnumerable<CardModel>>;
        return new(hand, () => completion?.TrySetResult(Array.Empty<CardModel>()));
    }

    private static async Task WatchAsync(Task selection)
    {
        try { await selection; }
        catch (OperationCanceledException) { } // the fight's hand went away with the selection open
        catch (Exception ex) { ModEntry.LogError($"The hand's read-only selection failed: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromDeckForTransformation))]
internal static class DeckSelectViewTransform
{
    [HarmonyPrefix]
    public static void Before(CardSelectorPrefs prefs, Func<CardModel, CardTransformation>? cardToTransformation) =>
        DeckSelectView.Asking(cards => DeckSelectView.Overlay(NDeckTransformSelectScreen.ShowScreen(cards, cardToTransformation ?? (c => new CardTransformation(c)), prefs)), prefs.Cancelable);

    [HarmonyPostfix]
    public static void After() => DeckSelectView.Returned();
}

[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromDeckForUpgrade))]
internal static class DeckSelectViewUpgrade
{
    [HarmonyPrefix]
    public static void Before(Player player, CardSelectorPrefs prefs) =>
        DeckSelectView.Asking(cards => DeckSelectView.Overlay(NDeckUpgradeSelectScreen.ShowScreen(cards, prefs, player.RunState)), prefs.Cancelable);

    [HarmonyPostfix]
    public static void After() => DeckSelectView.Returned();
}

[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromDeckForEnchantment),
    new[] { typeof(IReadOnlyList<CardModel>), typeof(EnchantmentModel), typeof(int), typeof(CardSelectorPrefs) })]
internal static class DeckSelectViewEnchant
{
    [HarmonyPrefix]
    public static void Before(EnchantmentModel enchantment, int amount, CardSelectorPrefs prefs) =>
        DeckSelectView.Asking(cards => DeckSelectView.Overlay(NDeckEnchantSelectScreen.ShowScreen(cards, enchantment, amount, prefs)), prefs.Cancelable);

    [HarmonyPostfix]
    public static void After() => DeckSelectView.Returned();
}

[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromDeckGeneric))]
internal static class DeckSelectViewGeneric
{
    [HarmonyPrefix]
    public static void Before(CardSelectorPrefs prefs) =>
        DeckSelectView.Asking(cards => DeckSelectView.Push(NDeckCardSelectScreen.Create(cards, prefs)), prefs.Cancelable);

    [HarmonyPostfix]
    public static void After() => DeckSelectView.Returned();
}

// ---------------------------------------------------------------- a fight's selections (0.34.0)

[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromChooseACardScreen))]
internal static class DeckSelectViewChooseACard
{
    [HarmonyPrefix]
    public static void Before(bool canSkip) => DeckSelectView.Asking(cards =>
        DeckSelectView.Overlay(NChooseACardSelectionScreen.ShowScreen(cards, canSkip) ?? throw new InvalidOperationException("no screen")));

    [HarmonyPostfix]
    public static void After() => DeckSelectView.Returned();
}

[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromSimpleGrid))]
internal static class DeckSelectViewGrid
{
    [HarmonyPrefix]
    public static void Before(CardSelectorPrefs prefs) =>
        DeckSelectView.Asking(cards => DeckSelectView.Push(NSimpleCardSelectScreen.Create(cards, prefs)));

    [HarmonyPostfix]
    public static void After() => DeckSelectView.Returned();
}

[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromSimpleGridForRewards))]
internal static class DeckSelectViewRewardGrid
{
    [HarmonyPrefix]
    public static void Before(List<CardCreationResult> cards, CardSelectorPrefs prefs) =>
        DeckSelectView.Asking(_ => DeckSelectView.Push(NSimpleCardSelectScreen.Create(cards, prefs)));

    [HarmonyPostfix]
    public static void After() => DeckSelectView.Returned();
}

[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromCombatPile),
    new[] { typeof(MegaCrit.Sts2.Core.GameActions.Multiplayer.PlayerChoiceContext), typeof(CardPile), typeof(Player), typeof(CardSelectorPrefs), typeof(Func<CardModel, bool>) })]
internal static class DeckSelectViewPile
{
    [HarmonyPrefix]
    public static void Before(CardPile pile, CardSelectorPrefs prefs, Func<CardModel, bool>? filter) =>
        DeckSelectView.Asking(_ => DeckSelectView.Push(NCombatPileCardSelectScreen.Create(pile, prefs, filter)));

    [HarmonyPostfix]
    public static void After() => DeckSelectView.Returned();
}

[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromHand))]
internal static class DeckSelectViewHand
{
    [HarmonyPrefix]
    public static void Before(CardSelectorPrefs prefs, Func<CardModel, bool>? filter) =>
        DeckSelectView.Asking(_ => DeckSelectView.Hand(prefs, filter, NPlayerHand.Mode.SimpleSelect));

    [HarmonyPostfix]
    public static void After() => DeckSelectView.Returned();
}

[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromHandForUpgrade))]
internal static class DeckSelectViewHandUpgrade
{
    // The prompt and the filter are the game's own in this method.
    [HarmonyPrefix]
    public static void Before() => DeckSelectView.Asking(_ => DeckSelectView.Hand(
        new CardSelectorPrefs(new LocString("gameplay_ui", "CHOOSE_CARD_UPGRADE_HEADER"), 1), c => c.IsUpgradable, NPlayerHand.Mode.UpgradeSelect));

    [HarmonyPostfix]
    public static void After() => DeckSelectView.Returned();
}

/// <summary>
/// The view's cards and buttons: a click is the player's (the replay answers through its selector), and refused: picking a
/// card, confirming, skipping, and leaving by the back arrow (0.34.0: it closed the view for the rest of the wait). Looking
/// is left alone: the peek button, a card's details, the upgrade tick box.
/// </summary>
[HarmonyPatch]
internal static class DeckSelectViewGuard
{
    private static readonly Dictionary<Type, string[]> Moves = new()
    {
        [typeof(NDeckTransformSelectScreen)] = new[] { "OnCardClicked", "CloseSelection" },
        [typeof(NDeckUpgradeSelectScreen)] = new[] { "OnCardClicked", "CloseSelection" },
        [typeof(NDeckEnchantSelectScreen)] = new[] { "OnCardClicked", "CloseSelection" },
        [typeof(NDeckCardSelectScreen)] = new[] { "OnCardClicked", "CloseSelection", "ConfirmSelection" },
        [typeof(NSimpleCardSelectScreen)] = new[] { "OnCardClicked", "CompleteSelection" },
        [typeof(NCombatPileCardSelectScreen)] = new[] { "OnCardClicked", "CompleteSelection" },
        [typeof(NChooseACardSelectionScreen)] = new[] { "SelectHolder", "OnSkipButtonReleased" },
        [typeof(NPlayerHand)] = new[] { "SelectCardInSimpleMode", "SelectCardInUpgradeMode", "OnSelectModeConfirmButtonPressed" },
    };

    static IEnumerable<MethodBase> TargetMethods()
    {
        foreach (var (type, names) in Moves)
            foreach (string name in names)
            {
                if (AccessTools.GetDeclaredMethods(type).FirstOrDefault(m => m.Name == name) is { } method) yield return method;
                else ModEntry.LogError($"The card selection view cannot refuse {type.Name}.{name}: this game has no such method.");
            }
    }

    [HarmonyPrefix]
    public static bool BeforeMove(object __instance)
    {
        if (!DeckSelectView.IsView(__instance)) return true;
        ReplayInputGuard.Refuse("pick a card", "guard.card_pick");
        return false;
    }
}
