using System.Globalization;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using MegaCrit.Sts2.Core.Random;

namespace CairnPlayback;

/// <summary>
/// The enemies' nodes over a fight copy (0.43.2). The game places a fight's enemies once, as the combat room is made
/// (<c>NCombatRoom.CreateEnemyNodes</c>: its private <c>PositionEnemies</c> lays them out side by side, and
/// <c>RandomizeEnemyScalesAndHues</c> tells twins apart); <c>NCombatRoom.AddCreature</c> alone, which a write-back calls for an
/// enemy killed after the copy, places only a creature with a slot, and shows no intent (the game's turn does that). So an
/// enemy a Back brought back stood in the middle of the screen with no intent. The copy now notes each enemy node's place
/// and look (<see cref="Note"/>), a node made again gets them back (<see cref="Put"/>), and after the Back the screen is
/// compared with the note (<see cref="Differences"/>), which the checks fail on.
/// </summary>
internal static class EnemyNodes
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly FieldInfo? TempScale = typeof(NCreature).GetField("_tempScale", Any);
    private static readonly FieldInfo? Hue = typeof(NCreatureVisuals).GetField("_hue", Any);
    private static readonly FieldInfo? IntentOf = typeof(NIntent).GetField("_intent", Any);

    /// <summary>The hue of visuals the game never recoloured.</summary>
    private const float NoHue = 1f;

    /// <summary>One enemy's node as the copy saw it. <see cref="Order"/>: its place among its siblings (which is drawn over
    /// which).</summary>
    public sealed record Look(Vector2 Position, int Order, float Scale, float TempScale, float Hue, bool Interactable, string Intents);

    private static bool IsEnemy(Creature c) => c.Side == CombatSide.Enemy;

    /// <summary>Enemies, and since 0.50.10 the players: a fight can shrink or move them too (the Shrinker Beetle, The Insatiable).</summary>
    private static bool IsNoted(Creature c) => IsEnemy(c) || c.IsPlayer;

    private static string NameOf(Creature c) => c.IsPlayer ? "the player's character" : $"{c.Monster?.Id.Entry ?? "enemy"} {c.CombatId}";

    /// <summary>Every enemy's and player's node now, by its creature; null without a combat room.</summary>
    public static Dictionary<Creature, Look>? Note()
    {
        if (NCombatRoom.Instance is not { } room) return null;
        var looks = new Dictionary<Creature, Look>(ReferenceEqualityComparer.Instance);
        foreach (var node in room.CreatureNodes)
            if (GodotObject.IsInstanceValid(node) && IsNoted(node.Entity)) looks[node.Entity] = Of(node);
        return looks;
    }

    private static Look Of(NCreature node) => new(node.Position, node.GetIndex(), node.Visuals.DefaultScale,
        TempScale?.GetValue(node) is float t ? t : 1f, Hue?.GetValue(node.Visuals) is float h ? h : NoHue, node.IsInteractable, Intents(node));

    /// <summary>
    /// A node for an enemy the write-back brought back, made by the game's <c>AddCreature</c>, with the place and look the copy
    /// noted. Its intent is shown by the caller with every other enemy's. Building the node rolls the monster's own RNG for
    /// some skins (a tough egg's colour): that RNG is model state the copy has just put back, so a throwaway stands in for it.
    /// </summary>
    public static void Put(NCombatRoom room, Creature cr, Look? look)
    {
        var rng = cr.Monster?.Rng;
        if (cr.Monster != null) cr.Monster.Rng = new Rng(cr.CombatId ?? 0);
        try { room.AddCreature(cr); }
        finally { if (cr.Monster != null && rng != null) cr.Monster.Rng = rng; }
        if (look != null && room.GetCreatureNode(cr) is { } node) Wear(node, look);
    }

    /// <summary>The node stands and looks as noted. The scales go through the game's own calls, which end a scaling under way.</summary>
    private static void Wear(NCreature node, Look look)
    {
        var now = Of(node);
        if (now.Hue != look.Hue && look.Hue != NoHue) node.SetScaleAndHue(look.Scale, look.Hue);
        if (node.Visuals.DefaultScale != look.Scale) node.SetDefaultScaleTo(look.Scale, 0);
        if (now.TempScale != look.TempScale) node.ScaleTo(look.TempScale, 0);
        if (now.Position != look.Position) node.Position = look.Position;
    }

    /// <summary>A creature's node, also while it plays its death.</summary>
    public static NCreature? Of(NCombatRoom room, Creature cr) => room.GetCreatureNode(cr) ?? room.RemovingCreatureNodes.FirstOrDefault(n => n.Entity == cr);

    /// <summary>By name: not every game lets others call it.</summary>
    private static readonly System.Reflection.MethodInfo? UpdateNavigation = HarmonyLib.AccessTools.Method(typeof(NCombatRoom), "UpdateCreatureNavigation");

    /// <summary>Every enemy and player as the copy noted them: an enemy that stayed in the fight too (some change their size as it goes on), drawn over
    /// each other in the noted order, and the keys' and a controller's way between them (the game links them by where they stand).</summary>
    public static void Arrange(NCombatRoom room, Dictionary<Creature, Look> noted)
    {
        foreach (var (cr, look) in noted.OrderBy(kv => kv.Value.Order))
        {
            if (room.GetCreatureNode(cr) is not { } node) continue;
            var was = node.Position;
            Wear(node, look);
            if (cr.IsPlayer)
            {
                // A pet stands by its player, and what moves the one moves the other.
                if (node.Position != was)
                    foreach (var pet in cr.Pets)
                        if (room.GetCreatureNode(pet) is { } by) by.Position += node.Position - was;
                continue;
            }
            if (node.GetIndex() != look.Order && node.GetParent() is { } parent) parent.MoveChild(node, Math.Min(look.Order, parent.GetChildCount() - 1));
        }
        UpdateNavigation?.Invoke(room, null);
    }

    /// <summary>
    /// Takes a creature's node off the screen at once. <c>RemoveCreatureNode</c> alone only takes it off the room's list: the
    /// game frees a node as its death animation ends, so one that is not dying (a summon the Back undid) stayed drawn.
    /// </summary>
    public static void Drop(NCombatRoom room, NCreature node)
    {
        if (room.CreatureNodes.Contains(node)) room.RemoveCreatureNode(node);
        node.Visible = false;
        node.QueueFreeSafely();
    }

    /// <summary>Deaths still being played belong to what the Back undid: the dying nodes and the fades the game puts in their
    /// place go, or they are seen for a moment beside the enemy that is back.</summary>
    public static void DropDying(NCombatRoom room)
    {
        foreach (var node in room.RemovingCreatureNodes.ToList()) Drop(room, node);
        foreach (var fade in UiDriver.FindAll<NMonsterDeathVfx>(room)) fade.QueueFreeSafely();
    }

    private static string Intents(NCreature node) =>
        string.Join("+", node.IntentContainer.GetChildren().OfType<NIntent>().Select(i => (IntentOf?.GetValue(i) as AbstractIntent)?.GetType().Name ?? "?"));

    /// <summary>
    /// What differs between the enemies on the screen and the note taken with the copy, or nothing: an enemy without a node, at
    /// another place, with another scale, hue or intent, or one the player can no longer point at; and a creature's node that
    /// is still drawn for an enemy the fight does not have.
    /// </summary>
    public static List<string> Differences(Dictionary<Creature, Look> noted)
    {
        var found = new List<string>();
        if (NCombatRoom.Instance is not { } room) return found;
        string N(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        string P(Vector2 v) => $"({N(v.X)}, {N(v.Y)})";
        foreach (var (cr, was) in noted)
        {
            string name = NameOf(cr);
            if (room.GetCreatureNode(cr) is not { } node || !GodotObject.IsInstanceValid(node)) { found.Add($"{name} has no node"); continue; }
            var now = Of(node);
            if (now.Position.DistanceTo(was.Position) > 1f) found.Add($"{name} stands at {P(now.Position)}, stood at {P(was.Position)}");
            if (IsEnemy(cr) && now.Intents != was.Intents) found.Add($"{name} shows intent \"{now.Intents}\", showed \"{was.Intents}\"");
            if (Math.Abs(now.Scale * now.TempScale - was.Scale * was.TempScale) > 0.001f) found.Add($"{name} has scale {N(now.Scale * now.TempScale)}, had {N(was.Scale * was.TempScale)}");
            if (Math.Abs(now.Hue - was.Hue) > 0.001f) found.Add($"{name} has another hue");
            if (IsEnemy(cr) && now.Interactable != was.Interactable) found.Add($"{name} can{(now.Interactable ? "" : "not")} be pointed at, could{(was.Interactable ? "" : " not")}");
        }
        var live = room.CreatureNodes.ToHashSet();
        foreach (var node in live.Where(n => IsEnemy(n.Entity) && !noted.ContainsKey(n.Entity)))
            found.Add($"{node.Entity.Monster?.Id.Entry ?? "enemy"} {node.Entity.CombatId} was not there");
        foreach (var node in UiDriver.FindAll<NCreature>(room).Where(n => !live.Contains(n) && !n.IsQueuedForDeletion() && n.IsVisibleInTree()))
            found.Add($"a node of {node.Entity.Monster?.Id.Entry ?? "a creature"} {node.Entity.CombatId} is left over");
        return found;
    }
}
