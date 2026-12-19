using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Vfx;

namespace CairnPlayback;

/// <summary>
/// The swords that float beside a character who forged (0.50.14): a node a Sovereign Blade card, made as the card is forged and
/// removed as it is exhausted or transformed. A Back wrote back the cards only, so a sword forged later stayed, and the next
/// forging added another. The fight copy notes them, and a Back removes and makes them to match.
/// </summary>
internal static class ForgedBlades
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Type Vfx = typeof(NSovereignBladeVfx);
    private static readonly FieldInfo? Size = Vfx.GetField("_bladeSize", Any);
    private static readonly FieldInfo? Forging = Vfx.GetField("_isForging", Any);
    private static readonly FieldInfo? ScaleTween = Vfx.GetField("_scaleTween", Any);
    private static readonly FieldInfo? Spine = Vfx.GetField("_spineNode", Any);
    private static readonly FieldInfo? Glow = Vfx.GetField("_bladeGlow", Any);
    private static readonly MethodInfo? EndForge = Vfx.GetMethod("CleanupForge", Any);

    /// <summary>The damage the game draws the largest sword for.</summary>
    private const float FullSize = 200f;

    public sealed record Blade(CardModel Card, float Size, double Orbit);

    private static IEnumerable<NSovereignBladeVfx> Nodes(NCreature node) =>
        node.GetChildren().OfType<NSovereignBladeVfx>().Where(b => GodotObject.IsInstanceValid(b) && !b.IsQueuedForDeletion());

    /// <summary>Shrinking away: its scale moves, and not by forging.</summary>
    private static bool Going(NSovereignBladeVfx b) =>
        b.Card.Pile is not { } pile || pile.Type == PileType.Exhaust
        || (ScaleTween?.GetValue(b) is Tween t && GodotObject.IsInstanceValid(t) && t.IsRunning() && Forging?.GetValue(b) is false);

    private static float SizeOf(NSovereignBladeVfx b) => Size?.GetValue(b) is float s ? s : 0f;

    public static List<Blade> Of(NCreature node) =>
        Nodes(node).Where(b => !Going(b)).Select(b => new Blade(b.Card, SizeOf(b), b.OrbitProgress)).ToList();

    private static bool Like(Blade a, Blade b) => ReferenceEquals(a.Card, b.Card) && Math.Abs(a.Size - b.Size) < 0.001f;

    public static bool Same(List<Blade> a, List<Blade> b) => a.Count == b.Count && a.All(x => b.Any(y => Like(x, y)));

    public static void Put(NCreature node, List<Blade> was)
    {
        var kept = new List<Blade>();
        foreach (var b in Nodes(node).ToList())
        {
            if (!Going(b) && was.FirstOrDefault(w => Like(w, new Blade(b.Card, SizeOf(b), 0))) is { } same && !kept.Contains(same)) { kept.Add(same); continue; }
            if (b.GetNodeOrNull<Control>("%Hitbox") is { } hitbox) NHoverTipSet.Remove(hitbox);
            b.Visible = false;
            b.QueueFreeSafely();
        }
        foreach (var blade in was.Where(w => !kept.Contains(w)))
        {
            if (NSovereignBladeVfx.Create(blade.Card) is not { } made) return;
            node.AddChildSafely(made);
            made.Position = Vector2.Zero;
            made.OrbitProgress = blade.Orbit;
            // The game's own call sets what a sword of this size looks like; its flash and growth are ended, as nothing is forged.
            made.Forge(blade.Size * FullSize);
            EndForge?.Invoke(made, null);
            if (Glow?.GetValue(made) is CanvasItem glow) glow.Visible = false;
            if (Spine?.GetValue(made) is Node2D spine) spine.Scale = Vector2.One * Mathf.Lerp(0.9f, 2f, blade.Size);
        }
    }
}
