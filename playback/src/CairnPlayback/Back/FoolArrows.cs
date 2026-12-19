using System.Collections;
using System.Reflection;
using Godot;
using HarmonyLib;
using Cairn.Mods;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace CairnPlayback;

/// <summary>
/// The Fool's arrows on the screen after a Back (0.50.14): the row of arrows over the hand, which follows events a write-back does
/// not raise, and the arrows stuck in an enemy, each a node made as it hits and removed as its slot's status is set. Both follow
/// the cards' state here: an enemy shows the arrows its Impaled powers hold.
/// </summary>
[GameNeeds(nameof(GameHas.Fool))]
internal static class FoolArrows
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Type? Stuck = AccessTools.TypeByName("MegaCrit.Sts2.Core.Nodes.Vfx.NImpaledArrowVfx");
    private static readonly Type? Impaled = AccessTools.TypeByName("MegaCrit.Sts2.Core.Models.Powers.ImpaledPower");
    private static readonly Type? RowArrow = AccessTools.TypeByName("MegaCrit.Sts2.Core.Nodes.Combat.NFoolArrowUi");
    private static readonly FieldInfo? SlotOf = Stuck?.GetField("_arrowSlot", Any);
    private static readonly FieldInfo? Flying = Stuck?.GetField("_retrieveTween", Any);
    private static readonly MethodInfo? Make = Stuck?.GetMethod("Create", Any);
    private static readonly PropertyInfo? Held = Impaled?.GetProperty("Arrows", Any);
    private static readonly FieldInfo? RowUi = typeof(NCombatUi).GetField("_foolCombatUi", Any);
    private static readonly MethodInfo? RowUpdate = RowUi?.FieldType.GetMethod("UpdateArrows", Any);
    private static readonly MethodInfo? ArrowUpdate = RowArrow?.GetMethod("UpdateVisuals", Any);

    private static List<Node> StuckIn(NCreature node) => Stuck == null ? new() :
        node.Visuals.GetChildren().Where(n => Stuck.IsInstanceOfType(n) && !n.IsQueuedForDeletion()).ToList();

    private static List<object> HeldBy(Creature cr) => Impaled == null ? new() :
        cr.Powers.Where(p => Impaled.IsInstanceOfType(p)).SelectMany(p => (Held?.GetValue(p) as IEnumerable)?.Cast<object>() ?? Array.Empty<object>()).ToList();

    /// <summary>An arrow in a creature.</summary>
    public static bool IsStuck(Node n) => Stuck?.IsInstanceOfType(n) == true;

    public static void Put(NCreature node)
    {
        if (Stuck == null) return;
        var missing = node.Entity.IsAlive ? HeldBy(node.Entity) : new List<object>();
        foreach (var arrow in StuckIn(node))
        {
            if (Flying?.GetValue(arrow) == null && SlotOf?.GetValue(arrow) is { } slot && missing.Remove(slot)) continue;
            if (arrow is CanvasItem drawn) drawn.Visible = false;
            arrow.QueueFreeSafely();
        }
        foreach (var slot in missing)
            if (Make?.Invoke(null, new[] { node.Entity, slot }) is Node made) node.Visuals.AddChildSafely(made);
    }

    /// <summary>The row over the hand: an arrow a slot, drawn as there or away.</summary>
    public static void PutRow(NCombatRoom room)
    {
        if (RowUi?.GetValue(room.Ui) is not Node row || RowArrow == null) return;
        RowUpdate?.Invoke(row, null);
        foreach (var arrow in UiDriver.FindAll<Control>(row).Where(n => RowArrow.IsInstanceOfType(n) && !n.IsQueuedForDeletion())) ArrowUpdate?.Invoke(arrow, null);
    }

    /// <summary>Arrows seen in a creature, and arrows its powers hold.</summary>
    public static (int Shown, int Held) Count(NCreature node) =>
        (StuckIn(node).Count(n => Flying?.GetValue(n) == null), node.Entity.IsAlive ? HeldBy(node.Entity).Count : 0);
}
