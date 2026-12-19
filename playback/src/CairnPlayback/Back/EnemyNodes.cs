using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Cairn.Mods;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Monsters;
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
    public sealed record Look(Vector2 Position, int Order, float Scale, float TempScale, float Hue, bool Interactable, string Intents,
        CreaturePose.Pose? Pose, List<ForgedBlades.Blade> Blades, (bool Exhaust, bool Stars)? Ui);

    private static bool IsEnemy(Creature c) => c.Side == CombatSide.Enemy;

    /// <summary>Enemies, since 0.50.10 the players (a fight can shrink or move them too: the Shrinker Beetle, The Insatiable), and
    /// since 0.50.14 their pets.</summary>
    private static bool IsNoted(Creature c) => IsEnemy(c) || c.IsPlayer || c.PetOwner != null;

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
        TempScale?.GetValue(node) is float t ? t : 1f, Hue?.GetValue(node.Visuals) is float h ? h : NoHue, node.IsInteractable, Intents(node),
        CreaturePose.Of(node), ForgedBlades.Of(node), LocalContext.IsMe(node.Entity) && NCombatRoom.Instance is { } room ? CombatScreen.Shown(room) : null);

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
        bool osty = node.Entity.Monster is Osty;
        if (now.Position != look.Position && !osty) node.Position = look.Position;
        if (node.Entity is { IsMonster: false } or { PetOwner: not null }) Wake(node, look);
        // A fallen enemy that stays in the fight and is made again.
        else if (!GameHas.FallenNotPointedAt && node.IsInteractable && !look.Interactable) PointedAt.Not(node);
        if (osty) Grow(node, look);
        if (GameHas.Fool) FoolArrows.Put(node);
        CreaturePose.Put(node, look.Pose);
        ForgedBlades.Put(node, look.Blades);
    }

    [GameLacks(nameof(GameHas.FallenNotPointedAt))]
    private static class PointedAt
    {
        private static readonly MethodInfo? Toggle = AccessTools.Method(typeof(NCreature), "ToggleIsInteractable");
        public static void Not(NCreature node) => Toggle?.Invoke(node, new object[] { false });
    }

    /// <summary>A player or a pet that fell keeps its node, lying down and without its health bar. (A fallen enemy's is made again.)</summary>
    private static void Wake(NCreature node, Look look)
    {
        if (node.IsInteractable == look.Interactable) return;
        if (look.Interactable && node.Entity.IsAlive) node.StartReviveAnim();
        else if (!look.Interactable && node.Entity.IsDead) 
        {
            node.DisableInteractionForDeath();
            // As the fall leaves it: there, but seen through. (A revival only draws it again.)
            if (StateDisplay?.GetValue(node) is CanvasItem bar) bar.Modulate = bar.Modulate with { A = 0 };
        }
    }

    private static readonly FieldInfo? StateDisplay = typeof(NCreature).GetField("_stateDisplay", Any);
    private static readonly FieldInfo? Scaling = typeof(NCreature).GetField("_scaleTween", Any);

    /// <summary>Osty is as large as its health, and stands further out the larger it is; fallen, it is at its smallest.</summary>
    private static void Grow(NCreature node, Look look)
    {
        (Scaling?.GetValue(node) as Tween)?.Kill();
        if (!LocalContext.IsMe(node.Entity.PetOwner)) node.Position = look.Position;
        float health = OstyHealth(node.Entity);
        if (GameHas.OstyPlacing) OstyPlaced.Put(node, health);
        else OstyScaled.Put(node, health);
    }

    [GameNeeds(nameof(GameHas.OstyPlacing))]
    private static class OstyPlaced
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Put(NCreature node, float health) => node.ScaleAndPositionOsty(health, 0);
    }

    [GameLacks(nameof(GameHas.OstyPlacing))]
    private static class OstyScaled
    {
        private static readonly MethodInfo? Scale = AccessTools.Method(typeof(NCreature), "OstyScaleToSize");
        public static void Put(NCreature node, float health) => Scale?.Invoke(node, new object[] { health, 0.0 });
    }

    private static float OstyHealth(Creature cr) => cr.IsDead ? 0 : cr.MaxHp;

    private static float OstyScale(Creature cr) => Mathf.Lerp(Osty.ScaleRange.X, Osty.ScaleRange.Y, Mathf.Clamp(OstyHealth(cr) / 150f, 0f, 1f));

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
            Wear(node, look);
            if (!IsEnemy(cr))
            {
                if (look.Ui is { } ui) CombatScreen.Show(room, ui);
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
        // At once: as it leaves the tree it would stop a sound its successor has just started.
        node.StopAllSfxLoops();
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
            bool osty = cr.Monster is Osty;
            var stood = osty && LocalContext.IsMe(cr.PetOwner) && room.GetCreatureNode(cr.PetOwner!.Creature) is { } owner ? owner.Position + NCreature.GetOstyOffsetFromPlayer(cr) : was.Position;
            if (now.Position.DistanceTo(stood) > 1f) found.Add($"{name} stands at {P(now.Position)}, stood at {P(stood)}");
            if (IsEnemy(cr) && now.Intents != was.Intents) found.Add($"{name} shows intent \"{now.Intents}\", showed \"{was.Intents}\"");
            if (Math.Abs(now.Scale * now.TempScale - was.Scale * was.TempScale) > 0.001f) found.Add($"{name} has scale {N(now.Scale * now.TempScale)}, had {N(was.Scale * was.TempScale)}");
            if (osty && room.SceneContainer.IsAncestorOf(node.Visuals) && Math.Abs(node.Visuals.Scale.X / node.Visuals.DefaultScale - OstyScale(cr)) > 0.01f)
                found.Add($"{name} is drawn at {N(node.Visuals.Scale.X / node.Visuals.DefaultScale)} for {cr.MaxHp} health{(cr.IsDead ? ", fallen" : "")}, not {N(OstyScale(cr))}");
            if (GameHas.Fool && FoolArrows.Count(node) is var (shown, held) && shown != held) found.Add($"{name} shows {shown} stuck arrow(s), has {held}");
            if (was.Ui is { } ui && now.Ui != ui) found.Add($"the exhaust pile and star counter are shown {now.Ui}, were {ui}");
            if (!IsEnemy(cr) && now.Interactable != was.Interactable) found.Add($"{name} is {(now.Interactable ? "up" : "down")}, was {(was.Interactable ? "up" : "down")}");
            if (!CreaturePose.Same(now.Pose, was.Pose)) found.Add($"{name} stands as \"{now.Pose}\", stood as \"{was.Pose}\"");
            if (!ForgedBlades.Same(now.Blades, was.Blades)) found.Add($"{name} has {now.Blades.Count} forged sword(s) beside it, had {was.Blades.Count}, or of another size");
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
