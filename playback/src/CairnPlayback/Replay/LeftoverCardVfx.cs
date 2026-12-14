using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Nodes.Vfx.Cards;

namespace CairnPlayback;

/// <summary>
/// A card transformed in the hand gets the game's shine (<see cref="NCardTransformShineVfx"/>, in the card node's
/// <c>CardVfxContainer</c>): a white overlay tweened in over the card, the card updated to its new self, the overlay
/// tweened out, the effect freed two seconds later. The effect kills its tween when it leaves the tree, and its frame
/// waits end the whole effect when it is outside the tree at a frame. During a fast-forward (a turn seek forward, a Back's
/// or a seek's replay to its target) a hand card's node can leave and re-enter the tree during the shine, and then the
/// overlay stays opaque on the card for good: a blank white card (0.20.3, the user's look: 0VSKKWZQY9D2 floor 48, turn 9
/// after a seek from turn 6, two cards). A plain replay at the player's speed does not show it.
/// <para>
/// When a fast-forward ends (<see cref="ReplaySession"/> turns its speed off), and again 1.5 s later, every shine whose
/// overlay shows but whose tween is not running is taken off as the game takes off an interrupted one: the overlay and
/// glow cleared, the card's scale back to 1, the effect freed; the card is not changed (a frozen shine can be from a
/// transform long before, on a card node the hand has since given another card: updating it showed a card the hand does
/// not hold). A shine under way always has its tween running, except in the short wait before the card's update (under
/// a second, the new card in the hand and the node still showing the old one), which only the later pass takes.
/// </para>
/// </summary>
internal static class LeftoverCardVfx
{
    private const BindingFlags Inst = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly FieldInfo? Overlay = typeof(NCardTransformShineVfx).GetField("_overlay", Inst);
    private static readonly FieldInfo? Glow = typeof(NCardTransformShineVfx).GetField("_borderGlow", Inst);
    private static readonly FieldInfo? TweenField = typeof(NCardTransformShineVfx).GetField("_tween", Inst);
    private static readonly FieldInfo? CardNode = typeof(NCardTransformShineVfx).GetField("_cardNode", Inst);
    private static readonly FieldInfo? EndCard = typeof(NCardTransformShineVfx).GetField("_endCard", Inst);

    /// <summary>A fast-forward ended: finish the shines left frozen now, and again in 1.5 s.</summary>
    public static void AfterFastForward()
    {
        Sweep(beforeUpdateToo: false);
        var tree = (SceneTree)Engine.GetMainLoop();
        tree.CreateTimer(1.5, processAlways: true, processInPhysics: false, ignoreTimeScale: true).Timeout += () => Sweep(beforeUpdateToo: true);
    }

    /// <param name="beforeUpdateToo">Also a shine whose card has not taken its new self yet (it may be in the wait before
    /// the update when the fast-forward has just ended, so only the later pass takes it).</param>
    private static void Sweep(bool beforeUpdateToo)
    {
        try { MerchantHandAtRest(); }
        catch (Exception ex) { ModEntry.LogError("merchant hand: " + ex.Message); }
        try
        {
            if (MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom.Instance is not { } room || !GodotObject.IsInstanceValid(room)) return;
            foreach (var shine in All(room).OfType<NCardTransformShineVfx>().ToList())
            {
                if (!GodotObject.IsInstanceValid(shine) || shine.IsQueuedForDeletion()) continue;
                if (Overlay?.GetValue(shine) is not CanvasItem overlay || overlay.SelfModulate.A < 0.01f) continue;
                if (TweenField?.GetValue(shine) is Tween t && GodotObject.IsInstanceValid(t) && t.IsValid() && t.IsRunning()) continue;
                var card = CardNode?.GetValue(shine) as NCard;
                var end = EndCard?.GetValue(shine) as CardModel;
                // Under way, before the card's update, a shine's new card is in the hand and its node still shows the old one.
                bool updated = card != null && end != null && (card.Model == end || end.Pile?.Type != MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand);
                if (!updated && !beforeUpdateToo) continue;
                overlay.SelfModulate = new Color(1, 1, 1, 0);
                if (Glow?.GetValue(shine) is CanvasItem glow) glow.SelfModulate = new Color(1, 1, 1, 0);
                if (card != null && GodotObject.IsInstanceValid(card)) card.Scale = Vector2.One;
                shine.QueueFree();
                ModEntry.Log($"a card's transform shine left frozen by the fast-forward was taken off ({end?.Id.ToString() ?? "?"}, on {card?.Model?.Id.ToString() ?? "?"})");
            }
        }
        catch (Exception ex) { ModEntry.LogError("leftover card vfx: " + ex.Message); }
        try { HandCardsAtRest(); }
        catch (Exception ex) { ModEntry.LogError("leftover card scale: " + ex.Message); }
    }

    private static readonly FieldInfo? HandTarget = typeof(NMerchantHand).GetField("_targetPos", Inst);
    private static readonly FieldInfo? HandTargetNode = typeof(NMerchantHand).GetField("_targetNode", Inst);

    /// <summary>
    /// The merchant's hand put at its resting place with the table closed (0.33.3). The hand eases toward its place every
    /// frame (<c>NMerchantHand._Process</c>) from where the room's scene put it, so after a seek or a Back's load into a
    /// merchant room it slid from the middle of the screen to the upper left as the cover came off, with the table not
    /// open (the user's look of 2026-12-14; a player entering the room sees that slide under the map's transition).
    /// </summary>
    private static void MerchantHandAtRest()
    {
        if (MegaCrit.Sts2.Core.Nodes.Rooms.NMerchantRoom.Instance is not { } shop || !GodotObject.IsInstanceValid(shop) || !shop.IsInsideTree()) return;
        if (shop.Inventory is not { IsOpen: false } rug || rug.MerchantHand is not { } hand || !GodotObject.IsInstanceValid(hand)) return;
        if (HandTargetNode?.GetValue(hand) != null || HandTarget?.GetValue(hand) is not Vector2 rest || hand.GetParent() is not Node2D body) return;
        if (body.GlobalPosition.DistanceTo(rest) < 150f) return;
        ModEntry.Log($"the merchant's hand, at {body.GlobalPosition} after the fast-forward, was put at its place {rest}");
        body.GlobalPosition = rest;
    }
    /// <summary>
    /// A hand card's node left small and away by a teammate's card intent (0.32.1). When a teammate's played card waits
    /// for their choice, the game moves its node into the teammate's intent and shrinks it with a tween bound to that node
    /// (<c>NMultiplayerPlayerIntentHandler</c>: position to the intent's global position, scale to 0.25, in 0.2-0.3 s). In a
    /// fast-forward the choice is made, the card played and its node freed to the game's node pool before that tween ends;
    /// a bound tween only pauses while its node is out of the tree, so when the pool gave the node to a card drawn into the
    /// watched player's hand the tween went on, and that card sat at a quarter of its size and far off the screen (the
    /// intent's global position taken as a place inside the holder): a hand with a card missing (UKZK8EKNGQ67 watched as
    /// player 2, a turn seek to floor 3's turn 6: the second card, at (-23231, 13587)). A hand card at rest is at scale 1
    /// and at its holder's origin (the holder itself takes the hand's place and scale), so after a fast-forward one that is
    /// not, with no card effect on it, is put back there.
    /// </summary>
    private static void HandCardsAtRest()
    {
        if (MegaCrit.Sts2.Core.Nodes.Combat.NPlayerHand.Instance is not { } hand || !GodotObject.IsInstanceValid(hand)) return;
        foreach (var holder in hand.CardHolderContainer.GetChildren().OfType<MegaCrit.Sts2.Core.Nodes.Cards.Holders.NHandCardHolder>())
        {
            if (holder.CardNode is not { } card || !GodotObject.IsInstanceValid(card) || AtRest(card)) continue;
            if (card.CardVfxContainer is { } vfx && vfx.GetChildCount() > 0) continue; // a shine under way scales its card
            ModEntry.Log($"a hand card left at scale {card.Scale}, at {card.Position} in its holder by the fast-forward was put back ({card.Model?.Id.ToString() ?? "?"})");
            card.Scale = Vector2.One;
            card.Position = Vector2.Zero;
        }
    }

    /// <summary>A hand card's node as its holder keeps it at rest: scale 1, at the holder's origin.</summary>
    internal static bool AtRest(NCard card) => card.Scale.IsEqualApprox(Vector2.One) && card.Position.Length() < 1f;


    private static IEnumerable<Node> All(Node n)
    {
        yield return n;
        foreach (var child in n.GetChildren()) foreach (var d in All(child)) yield return d;
    }
}
