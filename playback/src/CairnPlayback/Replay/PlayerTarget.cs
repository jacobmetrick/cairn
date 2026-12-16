using System.Reflection;
using Godot;
using HarmonyLib;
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
/// the viewer sees who was chosen. The option is started at the choice's step, like a Smith (<see cref="SelectionAhead"/>),
/// so the wait before it only shows the arrow, not yet aimed, as the player saw it.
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

    /// <summary>The unaimed arrow of a wait is up (the UI check writes it).</summary>
    public static bool ViewShown { get; private set; }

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
        // Hovered again last: the viewer's mouse may have passed over another player.
        if (target != null) Hover(target);
        Finish.Invoke(targets, new object[] { target == null });
        return null;
    }

    private static void Hover(NRestSiteCharacter target) => target.Hitbox.EmitSignal(Control.SignalName.MouseEntered);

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

    /// <summary>For a wait: the option's arrow, not aimed at anyone, with nothing started.</summary>
    public static ShownSelection ShowView(string optionId)
    {
        var button = Room?.Options.FirstOrDefault(o => o.OptionId == optionId) is RestSiteOption option ? Room.GetButtonForOption(option) : null;
        if (button == null || NTargetManager.Instance is not { } targets || Arrow?.GetValue(targets) is not NTargetingArrow arrow)
            throw new InvalidOperationException("no targeting arrow to show");
        var from = button.GlobalPosition + button.Size * 0.5f;
        arrow.StartDrawingFrom(from, usingController: true);
        // Towards the fire, between the players: at nobody.
        arrow.UpdateDrawingTo(arrow.GetViewportRect().Size * new Vector2(0.5f, 0.6f));
        ViewShown = true;
        return new ShownSelection(arrow, () =>
        {
            ViewShown = false;
            arrow.StopDrawing();
        });
    }
}

[HarmonyPatch(typeof(NTargetManager), nameof(NTargetManager._Input))]
internal static class PlayerTargetViewersInput
{
    [HarmonyPrefix]
    public static bool Prefix() => !PlayerTarget.IsReplays;
}

[HarmonyPatch(typeof(NTargetManager), nameof(NTargetManager.CancelTargeting))]
internal static class PlayerTargetInputDeviceChanged
{
    [HarmonyPrefix]
    public static bool Prefix() => !PlayerTarget.IsReplays;
}
