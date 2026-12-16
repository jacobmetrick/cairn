using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Models;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace CairnPlayback;

/// <summary>
/// A rest site's option that asks for a player (a co-op Mend: whom to heal; 0.39.0). The game asks with its targeting
/// arrow (<see cref="NTargetManager"/>), no card selector and no screen, and the tape holds a choice of type Player: the
/// target's net ID, or none when the targeting was called off.
/// <para>
/// The answer goes the way the player's hover and click do: the target's character is hovered (its reticle, the option's
/// text naming them), then the targeting finishes. From the overlay it is held for a moment, the arrow on the target, so
/// the viewer sees who was chosen. The option was opened at the step before (<see cref="Core.OpenedRecord"/>), so at the wait
/// the game's own arrow is up, held aimed at nobody from its start (0.40.5): a teammate's decision can come before the answer.
/// Cards and potions need none of this: their target is in the recorded action, and the replay puts up no arrow.
/// </para>
/// </summary>
internal static class PlayerTarget
{
    private const double HoldSeconds = 0.8;
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly MethodInfo? Finish = typeof(NTargetManager).GetMethod("FinishTargeting", Private);
    private static readonly FieldInfo? ExitEarly = typeof(NTargetManager).GetField("_exitEarlyCondition", Private);
    private static readonly FieldInfo? Arrow = typeof(NTargetManager).GetField("_targetingArrow", Private);

    private static readonly PropertyInfo? ArrowFrom = typeof(NTargetingArrow).GetProperty("From", Private | BindingFlags.Public);

    private static NRestSiteRoom? Room => NRestSiteRoom.Instance is { } r && GodotObject.IsInstanceValid(r) && r.IsInsideTree() ? r : null;

    /// <summary>The game waits for the local player to target a player in a rest site.</summary>
    public static bool IsAsking => Room != null && NTargetManager.Instance is { } t && GodotObject.IsInstanceValid(t) && t.IsInSelection;

    /// <summary>While the replay holds the run the targeting is its own: the viewer's click, cancel key or change of input
    /// device neither aims nor ends it.</summary>
    internal static bool IsReplays => IsAsking && ReplayController.Active is { } c && (c.Session == null || ReplayInputGuard.Guarding != null);

    /// <summary>Answers the targeting as recorded. Null, or why not.</summary>
    public static async Task<string?> AnswerAsync(ReplayController c, NetPlayerChoiceResult recorded)
    {
        if (recorded.type != PlayerChoiceType.Player) return $"the tape has a choice of type {recorded.type}";
        if (Room is not { } room || NTargetManager.Instance is not { } targets || Finish == null) return "no targeting to answer";
        // An overlay screen or the deck opened by the viewer meanwhile would call the targeting off.
        ExitEarly?.SetValue(targets, null);
        NRestSiteCharacter? target = null;
        if (recorded.playerId is { } id)
        {
            target = room.Characters.FirstOrDefault(p => p.Player.NetId == id);
            if (target == null) return $"{c.PlayerLabel(id)} is not at this rest site";
            if (!targets.AllowedToTargetNode(target)) return $"{c.PlayerLabel(id)} cannot be targeted";
            AimAt(targets, target);
        }
        if (c.Session != null) await c.SleepAsync(HoldSeconds);
        if (!IsAsking) return "the targeting ended by itself";
        Finish.Invoke(targets, new object[] { target == null });
        return null;
    }

    private static bool _hovering;

    /// <summary>A hover that is the viewer's, over the replay's targeting: it would light the arrow and name that player.</summary>
    internal static bool IsViewersHover => !_hovering && IsReplays;

    private static void Hover(NRestSiteCharacter target)
    {
        _hovering = true;
        try { target.Hitbox.EmitSignal(Control.SignalName.MouseEntered); }
        finally { _hovering = false; }
    }

    private static void AimAt(NTargetManager targets, NRestSiteCharacter target)
    {
        // The arrow follows the viewer's mouse otherwise.
        if (Arrow?.GetValue(targets) is NTargetingArrow arrow && arrow.Visible)
        {
            var from = ArrowFrom?.GetValue(arrow) is Vector2 at ? at : arrow.GlobalPosition;
            arrow.StopDrawing();
            arrow.StartDrawingFrom(from, usingController: true);
            // Every other character is mirrored, its hitbox with it.
            arrow.UpdateDrawingTo(target.Hitbox.GetGlobalTransform() * (target.Hitbox.Size * 0.5f));
        }
        Hover(target);
    }

    /// <summary>The arrow up and aimed at nobody, towards the fire between the players. The game has it follow the viewer's mouse,
    /// with the cursor hidden, which the viewer needs for the overlay; this shows the cursor again.</summary>
    public static void AimAtNobody()
    {
        if (!IsAsking || Arrow?.GetValue(NTargetManager.Instance) is not NTargetingArrow { Visible: true } arrow) return;
        var from = ArrowFrom?.GetValue(arrow) is Vector2 at ? at : arrow.GlobalPosition;
        arrow.StopDrawing();
        arrow.StartDrawingFrom(from, usingController: true);
        arrow.UpdateDrawingTo(arrow.GetViewportRect().Size * new Vector2(0.5f, 0.6f));
    }

    private static readonly FieldInfo? FollowMouse = typeof(NTargetingArrow).GetField("_followMouse", Private);
    private static readonly PropertyInfo? HoveredNode = typeof(NTargetManager).GetProperty("HoveredNode", Private);
    private static readonly FieldInfo? AimedAt = typeof(NTargetingArrow).GetField("_toPosition", Private);

    /// <summary>For <c>--cairn-ui</c>'s <c>target</c>: the arrow and the mouse cursor in one line, where the arrow aims, whether on a player;
    /// null when no player is asked for.</summary>
    internal static string? Describe(out Vector2 aim, out bool cursor, out bool onPlayer)
    {
        aim = default;
        onPlayer = HoveredNode?.GetValue(NTargetManager.Instance) != null;
        cursor = Input.MouseMode == Input.MouseModeEnum.Visible;
        if (!IsAsking || Arrow?.GetValue(NTargetManager.Instance) is not NTargetingArrow arrow) return null;
        aim = AimedAt?.GetValue(arrow) is Vector2 to ? to : default;
        return $"arrow shown {arrow.Visible}, follows the mouse {FollowMouse?.GetValue(arrow)}, aims at {aim}{(onPlayer ? ", a player lit" : "")}, mouse mode {Input.MouseMode}";
    }

    /// <summary>Calls the targeting off, as the player's cancel does: the option ends unused (a Back from the wait).</summary>
    public static void CallOff() => Finish?.Invoke(NTargetManager.Instance, new object[] { true });
}

/// <summary>The replay opened the option (0.40.5): the arrow lets go of the viewer's mouse at once, whatever the next stop is.</summary>
[HarmonyPatch(typeof(NTargetManager), nameof(NTargetManager.StartTargeting), typeof(TargetType), typeof(Vector2), typeof(TargetMode), typeof(Func<bool>), typeof(Func<Node, bool>))]
internal static class PlayerTargetStarted
{
    [HarmonyPostfix]
    public static void Postfix()
    {
        if (ReplayInputGuard.Guarding != null) PlayerTarget.AimAtNobody();
    }
}

[HarmonyPatch(typeof(NTargetManager), nameof(NTargetManager._Input))]
internal static class PlayerTargetViewersInput
{
    [HarmonyPrefix]
    public static bool Prefix() => !PlayerTarget.IsReplays;
}

[HarmonyPatch(typeof(NTargetManager), nameof(NTargetManager.OnNodeHovered))]
internal static class PlayerTargetViewersHover
{
    [HarmonyPrefix]
    public static bool Prefix() => !PlayerTarget.IsViewersHover;
}

[HarmonyPatch(typeof(NTargetManager), nameof(NTargetManager.OnNodeUnhovered))]
internal static class PlayerTargetViewersUnhover
{
    [HarmonyPrefix]
    public static bool Prefix() => !PlayerTarget.IsViewersHover;
}

[HarmonyPatch(typeof(NTargetManager), nameof(NTargetManager.CancelTargeting))]
internal static class PlayerTargetInputDeviceChanged
{
    [HarmonyPrefix]
    public static bool Prefix() => !PlayerTarget.IsReplays;
}
