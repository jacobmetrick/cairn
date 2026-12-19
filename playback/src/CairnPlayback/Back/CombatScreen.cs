using System.Reflection;
using Cairn.Mods;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace CairnPlayback;

/// <summary>
/// The combat screen made to follow the model after a fight copy is written back (<see cref="FightCopies"/>): creature
/// nodes added or removed, the hand's card nodes matched to the hand, pile counts and the end-turn button set, the top
/// bar refreshed. Ported from cairn-old-spgn <c>CombatLoader.RefreshScreen</c> (c32aeabb), without the engine loader.
/// The screen matters even headless: using a potion removes its belt node first, and one without a node ends the
/// potion's action before its effect (L865GRZWSP5A floor 9 there).
/// </summary>
internal static class CombatScreen
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly FieldInfo? PileShownCount = typeof(NCombatCardPile).GetField("_currentCount", Any);
    private static readonly FieldInfo? PileCountLabel = typeof(NCombatCardPile).GetField("_countLabel", Any);
    private static readonly MethodInfo? EndTurnUnended = typeof(NEndTurnButton).GetMethod("AfterPlayerUnendedTurn", Any);
    private static readonly MethodInfo? EndTurnEnded = typeof(NEndTurnButton).GetMethod("AfterPlayerEndedTurn", Any);
    private static readonly MethodInfo? PingUnended = typeof(NPingButton).GetMethod("AfterPlayerUnendedTurn", Any);
    private static readonly MethodInfo? PingEnded = typeof(NPingButton).GetMethod("AfterPlayerEndedTurn", Any);
    private static readonly MethodInfo? HandAside = typeof(NPlayerHand).GetMethod("UpdateHandDisabledState", Any);
    private static readonly PileType[] Piles = { PileType.Hand, PileType.Draw, PileType.Discard, PileType.Exhaust, PileType.Play };

    /// <summary>What changed between the live state and the copy written back.</summary>
    public sealed class Change
    {
        public List<CardModel> HandBefore = new();
        public readonly List<Creature> Spawned = new();
        public readonly List<Creature> Removed = new();
        /// <summary>Enemies that died or came back to life since the copy without leaving the fight (an illusion, a segment): their
        /// node shows the other.</summary>
        public readonly List<Creature> Turned = new();
        /// <summary>The enemies' nodes as the copy noted them.</summary>
        public Dictionary<Creature, EnemyNodes.Look>? Enemies;
    }

    private static void SetPileCount(NCombatCardPile button, Player player)
    {
        var pile = CardPile.Get(button switch
        {
            NDrawPileButton => PileType.Draw,
            NDiscardPileButton => PileType.Discard,
            _ => PileType.Exhaust,
        }, player);
        if (pile == null || PileShownCount == null || PileCountLabel?.GetValue(button) is not MegaLabel label)
            throw new MissingMemberException("NCombatCardPile count");
        PileShownCount.SetValue(button, pile.Cards.Count);
        label.SetTextAutoSize(pile.Cards.Count.ToString());
    }

    private static readonly FieldInfo? ShownAt = typeof(NCombatCardPile).GetField("_showPosition", Any);
    private static readonly FieldInfo? Sliding = typeof(NCombatCardPile).GetField("_positionTween", Any);

    private static readonly FieldInfo? LastUpdate = typeof(CombatStateTracker).GetField("_combatStateChangedDeferredTask", Any);
    private static readonly MethodInfo? Update = typeof(CombatStateTracker).GetMethod("NotifyCombatStateChanged", Any);
    private static readonly FieldInfo? EnergyLabel = typeof(NEnergyCounter).GetField("_label", Any);

    /// <summary>
    /// The game tells the screen of a change a frame after it, through the run's node, and drops that when the node just then left
    /// the tree: a load's old run. With nothing more changing while the replay waits, the energy stayed at 0 of 3 on turn 1 of a
    /// co-op fight (0.50.15; at a tape's end too since 0.50.17, as it is looked for each frame of a replay). A dropped update is asked for again; true when one was.
    /// </summary>
    public static bool RepeatLostUpdate()
    {
        if (!CombatManager.Instance.IsInProgress || CombatManager.Instance.StateTracker is not { } tracker || LastUpdate?.GetValue(tracker) is not Task { IsCompleted: true, IsCompletedSuccessfully: false } last) return false;
        // One that threw is tried again only once its cause is gone, or it would be each frame.
        if (last.IsFaulted && DropDeadListeners(tracker) == 0) return false;
        Update?.Invoke(tracker, new object[] { "dropped with the run before" });
        return true;
    }

    private static readonly FieldInfo? Listeners = typeof(CombatStateTracker).GetField("CombatStateChanged", Any);

    /// <summary>
    /// Takes the screen's parts of a run that is gone off the list of those told of a change. One the game left there (v0.114.0: the
    /// Fool's arrows and melodies) throws as it is told, and every part listed after it, the energy counter too, was never told again.
    /// </summary>
    private static int DropDeadListeners(CombatStateTracker tracker)
    {
        if (Listeners?.GetValue(tracker) is not Delegate all) return 0;
        var parts = all.GetInvocationList();
        var live = parts.Where(d => d.Target is not Godot.GodotObject o || Godot.GodotObject.IsInstanceValid(o)).ToArray();
        if (live.Length == parts.Length) return 0;
        Listeners.SetValue(tracker, Delegate.Combine(live));
        ModEntry.Log($"The fight's screen: {parts.Length - live.Length} part(s) of a run that is gone were still told of changes ({string.Join(", ", parts.Except(live).Select(d => d.Target!.GetType().Name).Distinct())}); taken off.");
        return parts.Length - live.Length;
    }

    /// <summary>For the UI check: what the energy counter shows when it is not the player's energy, or null.</summary>
    public static string? WrongEnergy()
    {
        if (!CombatManager.Instance.IsInProgress || NCombatRoom.Instance?.Ui is not { } ui || ReplayController.Me?.PlayerCombatState is not { } mine) return null;
        var counter = UiDriver.FindAll<NEnergyCounter>(ui).FirstOrDefault();
        string has = $"{mine.Energy}/{mine.MaxEnergy}";
        return counter != null && EnergyLabel?.GetValue(counter) is MegaLabel label && label.Text != has ? $"{label.Text}, the player has {has}" : null;
    }

    private static readonly FieldInfo? Stars = typeof(NCombatUi).GetField("_starCounter", Any);

    /// <summary>What comes on the screen the first time it is needed and stays for the fight: the exhaust pile with its first card, the
    /// star counter with a first star. The fight copy notes them, and a Back to before that moment takes them off (0.50.14).</summary>
    public static (bool Exhaust, bool Stars) Shown(NCombatRoom room) =>
        (room.Ui?.ExhaustPile?.Visible == true, (Stars?.GetValue(room.Ui) as Godot.CanvasItem)?.Visible == true);

    public static void Show(NCombatRoom room, (bool Exhaust, bool Stars) was)
    {
        if (room.Ui?.ExhaustPile is { } exhaust) ShowExhaust(exhaust, was.Exhaust);
        if (Stars?.GetValue(room.Ui) is Godot.CanvasItem stars) stars.Visible = was.Stars;
    }

    private static void ShowExhaust(NCombatCardPile button, bool show)
    {
        if (button.Visible == show) return;
        (Sliding?.GetValue(button) as Godot.Tween)?.Kill();
        button.Visible = show;
        if (!show) { button.Disable(); return; }
        if (ShownAt?.GetValue(button) is Godot.Vector2 at) button.Position = at;
        button.Enable();
    }

    /// <summary>Returns what failed.</summary>
    public static List<string> Refresh(Change change)
    {
        var fails = new List<string>();
        var player = ReplayController.Me ?? RunManager.Instance.DebugOnlyGetState()?.Players[0];
        var pcs = player?.PlayerCombatState;
        if (player == null || pcs == null) { fails.Add("no combat"); return fails; }
        var room = NCombatRoom.Instance;
        var hand = NPlayerHand.Instance;
        if (room == null || hand == null) { fails.Add("no combat room node"); return fails; }
        // The tracker that tells the screen of a creature's changes is told of one that goes and one that comes, as the game does
        // (CombatManager.RemoveCreature, AddCreature): its subscriptions are events, which a copy does not hold.
        var tracker = CombatManager.Instance.StateTracker;
        foreach (var cr in change.Removed)
            try
            {
                tracker.Unsubscribe(cr);
                if (EnemyNodes.Of(room, cr) is { } node) EnemyNodes.Drop(room, node);
            }
            catch (Exception ex) { fails.Add("remove-node:" + ex.GetType().Name); }
        foreach (var cr in change.Turned)
            try { if (room.GetCreatureNode(cr) is { } node) EnemyNodes.Drop(room, node); }
            catch (Exception ex) { fails.Add("turned-node:" + ex.GetType().Name); }
        try { EnemyNodes.DropDying(room); } catch (Exception ex) { fails.Add("dying-nodes:" + ex.GetType().Name); }
        foreach (var cr in change.Spawned)
            try { tracker.Unsubscribe(cr); tracker.Subscribe(cr); }
            catch (Exception ex) { fails.Add("spawn-tracker:" + ex.GetType().Name); }
        foreach (var cr in change.Spawned.Concat(change.Turned))
            try { EnemyNodes.Put(room, cr, change.Enemies?.GetValueOrDefault(cr)); }
            catch (Exception ex) { fails.Add("spawn-node:" + ex.GetType().Name); }
        if (change.Enemies != null)
            try { EnemyNodes.Arrange(room, change.Enemies); }
            catch (Exception ex) { fails.Add("enemies:" + ex.GetType().Name); }
        var now = pcs.Hand.Cards.ToList();
        foreach (var card in change.HandBefore.Where(c => !now.Contains(c)))
        {
            try
            {
                var node = hand.GetCard(card);
                hand.Remove(card);
                node?.QueueFree();
            }
            catch (Exception ex) { fails.Add("hand-remove:" + ex.GetType().Name); }
        }
        for (int i = 0; i < now.Count; i++)
        {
            var card = now[i];
            if (hand.GetCard(card) != null) continue;
            try
            {
                var node = NCard.Create(card);
                if (node == null) { fails.Add("hand-add:null"); continue; }
                room.Ui.AddChild(node);
                node.UpdateVisuals(PileType.Hand, CardPreviewMode.Normal);
                hand.Add(node, i);
            }
            catch (Exception ex) { fails.Add("hand-add:" + ex.GetType().Name); }
        }
        try { hand.ForceRefreshCardIndices(); } catch (Exception ex) { fails.Add("hand-indices:" + ex.GetType().Name); }
        foreach (var type in Piles)
        {
            try { CardPile.Get(type, player)?.InvokeContentsChanged(); } catch (Exception ex) { fails.Add("pile-" + type + ":" + ex.GetType().Name); }
        }
        // The pile buttons count cards one by one as the game's animations finish, and the end-turn label is set only
        // when a turn starts: neither sees a write-back, so both are set from the state here.
        foreach (var button in new NCombatCardPile?[] { room.Ui?.DrawPile, room.Ui?.DiscardPile, room.Ui?.ExhaustPile })
        {
            if (button == null) continue;
            try { SetPileCount(button, player); }
            catch (Exception ex) { fails.Add("pile-count:" + ex.GetType().Name); }
        }
        try { if (GameHas.Fool) FoolArrows.PutRow(room); } catch (Exception ex) { fails.Add("arrow-row:" + ex.GetType().Name); }
        try
        {
            // Co-op: while a teammate still plays, a player who ended their turn can take it back (the button says so) or ping, and
            // their hand is put aside (0.53.0; before, it looked as if they had not ended it).
            bool ended = CombatManager.Instance.IsPlayerReadyToEndTurn(player);
            if (room.Ui?.EndTurnButton is { } endTurn && EndTurnUnended != null && EndTurnEnded != null) (ended ? EndTurnEnded : EndTurnUnended).Invoke(endTurn, ended ? new object[] { player, true } : new object[] { player });
            else fails.Add("end-turn:missing");
            if (room.Ui is { } ui && UiDriver.FindAll<NPingButton>(ui).FirstOrDefault() is { } ping) (ended ? PingEnded : PingUnended)?.Invoke(ping, ended ? new object[] { player, true } : new object[] { player });
            if (player.Creature.CombatState is { } state) HandAside?.Invoke(hand, new object[] { state });
        }
        catch (Exception ex) { fails.Add("end-turn:" + (ex.InnerException ?? ex).GetType().Name); }
        fails.AddRange(RewardScreen.RefreshTopBar());
        return fails;
    }
}
