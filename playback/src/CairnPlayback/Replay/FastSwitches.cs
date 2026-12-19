using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;

namespace CairnPlayback;

/// <summary>
/// The speed switches of an unattended replay, beside <see cref="SeekSpeed"/>'s fast mode, time scale and frame rate:
/// the game's own non-interactive mode, no hit stop, no combat replay files and no combat asset preload. They are the
/// defaults the old Playback measured for its headless checks (cairn-old-spgn <c>FastCheckOptions</c>, c32aeabb, and
/// its docs/FAST-HEADLESS.md), and the old fast-forward's cover-ups below (cairn-old-spgn <c>FastSeek.cs</c>: card trails,
/// hand cards, Punch Off's show, the background frame cap, the room fade-in); since 0.15.0 also awaited tweens finished
/// at once (<see cref="AwaitedTweensAtOnce"/>, new in the new world). None changes game logic or a random draw.
/// On while <see cref="On"/> is set (a replay, from before its checkpoint loads; a seek alone keeps the game's own).
/// </summary>
internal static class FastSwitches
{
    public static bool On { get; set; }
}

/// <summary>
/// Turns the game's non-interactive mode on while a fast-forward asks for it, by wrapping
/// <c>NonInteractiveMode.AutoSlayerCheck</c> (the AutoSlayer sets that delegate in its static constructor, so the wrap
/// is renewed at each fast-forward). Written from the v0.114.0 code; UndoAndRedo (luojiesi/SLS2Mods) wraps the same
/// delegate while it replays a room.
/// </summary>
internal static class NonInteractiveSwitch
{
    private static Func<bool>? _wrapper;

    public static bool Wanted => FastSwitches.On;

    public static void Install()
    {
        if (_wrapper != null && NonInteractiveMode.AutoSlayerCheck == _wrapper) return;
        var previous = NonInteractiveMode.AutoSlayerCheck;
        _wrapper = () => Wanted || previous();
        NonInteractiveMode.AutoSlayerCheck = _wrapper;
    }

    private static readonly Action<ActionExecutor, GameAction>? JustBeforeFinished =
        AccessTools.Method(typeof(ActionExecutor), "JustBeforeActionFinished") is { } m
            ? (Action<ActionExecutor, GameAction>)Delegate.CreateDelegate(typeof(Action<ActionExecutor, GameAction>), m)
            : null;

    /// <summary>
    /// In non-interactive mode <c>ActionExecutor.ExecuteActions</c> does not subscribe to the action's
    /// <c>JustBeforeFinished</c>, so <c>JustBeforeActionFinishedExecuting</c> never fires and the game makes no
    /// post-action checksum (<c>RunManager.SendPostActionChecksum</c>), which <see cref="ChecksumCheck"/> compares.
    /// Called just before an action runs: subscribes as the interactive path would. An action paused for a player
    /// choice runs through the executor again when it resumes; it keeps the one subscription it already has (a second
    /// one made the game send that action's checksum twice).
    /// </summary>
    public static void BeforeAction(ActionExecutor executor, GameAction action)
    {
        if (JustBeforeFinished == null || !Wanted || !NonInteractiveMode.IsActive) return;
        if (Subscribed.TryGetValue(action, out _)) return;
        void Handler(GameAction a)
        {
            a.JustBeforeFinished -= Handler;
            Subscribed.Remove(a);
            JustBeforeFinished!(executor, a);
        }
        Subscribed.Add(action, Handler);
        action.JustBeforeFinished += Handler;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GameAction, Action<GameAction>> Subscribed = new();
}

[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Vfx.Utilities.NHitStop), nameof(MegaCrit.Sts2.Core.Nodes.Vfx.Utilities.NHitStop.DoHitStop))]
internal static class NoHitStopWhileSeeking
{
    [HarmonyPrefix]
    public static bool Prefix() => !FastSwitches.On;
}

/// <summary>
/// No screen shake during a fast-forward (0.50.10). At game time x25 a shake threw the fight's whole scene thousands of pixels
/// away for some frames, and what reads a place on the screen then keeps it: The Insatiable's Sandpit notes the player's as it is
/// applied, and placed them off the screen for the rest of the fight (ER0ZY92QYFGU floor 33, opened at turn 3). Shakes and
/// trauma that begin now are left out; a rumble is kept, as one may go on after the seek, and the scene is held still.
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Vfx.Utilities.NScreenShake))]
internal static class NoScreenShakeWhileSeeking
{
    private static readonly System.Reflection.FieldInfo? Rest =
        AccessTools.Field(typeof(MegaCrit.Sts2.Core.Nodes.Vfx.Utilities.NScreenShake), "_originalTargetPosition");

    [HarmonyPrefix, HarmonyPatch(nameof(MegaCrit.Sts2.Core.Nodes.Vfx.Utilities.NScreenShake.Shake))]
    public static bool Shake() => !FastSwitches.On;

    [HarmonyPrefix, HarmonyPatch(nameof(MegaCrit.Sts2.Core.Nodes.Vfx.Utilities.NScreenShake.AddTrauma))]
    public static bool AddTrauma() => !FastSwitches.On;

    /// <summary>After the game's own step, which still counts down what runs: the target back at its place.</summary>
    [HarmonyPostfix, HarmonyPatch(nameof(MegaCrit.Sts2.Core.Nodes.Vfx.Utilities.NScreenShake._Process))]
    public static void Still(MegaCrit.Sts2.Core.Nodes.Vfx.Utilities.NScreenShake __instance)
    {
        if (FastSwitches.On && __instance.ShakeTarget is { } target && GodotObject.IsInstanceValid(target) && Rest?.GetValue(__instance) is Vector2 rest)
            target.Position = rest;
    }
}

[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Assets.PreloadManager), nameof(MegaCrit.Sts2.Core.Assets.PreloadManager.LoadRoomCombatAssets))]
internal static class NoCombatPreloadWhileSeeking
{
    [HarmonyPrefix]
    public static bool Prefix(ref Task __result)
    {
        if (!FastSwitches.On) return true;
        __result = Task.CompletedTask;
        return false;
    }
}

/// <summary>Turns the run's combat replay writer off while a fast-forward asks for it; on again when it ends.</summary>
internal static class CombatReplaySwitch
{
    private static MegaCrit.Sts2.Core.Multiplayer.Replay.CombatReplayWriter? _off;

    /// <summary>Called at each replay step (the writer is created with the run).</summary>
    public static void Apply()
    {
        if (!FastSwitches.On) { Restore(); return; }
        var writer = RunManager.Instance?.CombatReplayWriter;
        if (writer == null || writer == _off) return;
        Restore();
        if (!writer.IsEnabled) return;
        writer.IsEnabled = false;
        _off = writer;
    }

    /// <summary>
    /// On again, once no fight is in progress. A writer turned off before a fight started never recorded the fight's
    /// initial state, and turned on inside that fight it throws at the next action's checksum
    /// (<c>RecordInitialState must be called first</c>): a fast-forward paused by a Back during autoplay lost the
    /// End Turn it was issuing that way (back-cases <c>autoplay</c>, 2026-12-10). Inside a fight it stays off, and the
    /// next replay step after the fight turns it on (<see cref="Apply"/>).
    /// </summary>
    public static void Restore()
    {
        if (_off == null) return;
        if (MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.IsInProgress == true && RunManager.Instance?.CombatReplayWriter == _off) return;
        _off.IsEnabled = true;
        _off = null;
    }
}

/// <summary>
/// No card trails during a replay. <c>NCardTrail</c> adds points along the distance its card moved since the last
/// frame; when that distance is huge it never stops adding them. An unattended check at game time x10 with an uncapped
/// frame rate ran the game out of memory this way (0VSKKWZQY9D2, step 583). Trails are only drawn, so a fast-forward
/// skips them.
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Vfx.NCardTrail), nameof(MegaCrit.Sts2.Core.Nodes.Vfx.NCardTrail._Process))]
internal static class NoTrailsWhileSeeking
{
    [HarmonyPrefix]
    public static bool Prefix(MegaCrit.Sts2.Core.Nodes.Vfx.NCardTrail __instance)
    {
        if (!FastSwitches.On) return true;
        if (__instance.GetPointCount() > 0) __instance.ClearPoints();
        return false;
    }
}

/// <summary>
/// No punching show at the Punch Off event during a replay. <c>PunchOff.AfterEventStarted</c> starts
/// <c>PunchEachOther</c>, a loop of attack animations, hit sparks and waits that runs until an option is chosen or the
/// room is left; it changes no game state (confirmed in the decompiled v0.111.0 and v0.114.0 code). In Instant fast mode
/// its <c>Cmd.Wait</c> calls return at once, so it spawns effects as fast as frames allow. An unattended v0.111 check
/// logged "Handle is not initialized" from this loop 15 times and then died with an access violation (0xC0000005) in
/// GXJ8RA5EJAU1; that the loop caused the crash is inferred from the log, not proven.
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Models.Events.PunchOff), "PunchEachOther")]
internal static class NoPunchOffShowWhileSeeking
{
    [HarmonyPrefix]
    public static bool Prefix(ref Task __result)
    {
        if (!FastSwitches.On) return true;
        __result = Task.CompletedTask;
        return false;
    }
}

/// <summary>
/// Keeps the frame rate uncapped during a replay. When the window loses focus, <c>NBackgroundModeHandler</c> caps
/// the game at 30 frames a second (and restores its own saved cap when focus returns); the replay advances a frame at a
/// time, so a fast-forward in a background window ran at about half speed (first windowed check, 0.9.4). The handler
/// does nothing in a headless game.
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.NBackgroundModeHandler), nameof(MegaCrit.Sts2.Core.Nodes.NBackgroundModeHandler._Notification))]
internal static class UncappedWhileSeeking
{
    [HarmonyPostfix]
    public static void Postfix()
    {
        if (FastSwitches.On) Engine.MaxFps = 0;
    }
}

/// <summary>
/// Hand cards jump straight to their place during a replay. <c>NHandCardHolder</c> moves, turns and scales a card
/// each frame by <c>Lerp(target, delta * k)</c> (k = 7, 10, 8) with no limit on the weight: once game-time delta * k
/// passes 2, every frame overshoots further than the last and the card flies off towards infinity. At game time x10 that
/// happens on ordinary frames, and the card trail behind such a card ran the game out of memory (0VSKKWZQY9D2). The
/// UndoAndRedo mod (luojiesi/SLS2Mods) snaps hand cards the same way while replaying; this is written independently from
/// the v0.114.0 code. On arrival the position animation also enables the card's hitbox, so does this.
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Cards.Holders.NHandCardHolder))]
internal static class SnapHandCardsWhileSeeking
{
    private static readonly System.Reflection.FieldInfo? TargetAngle =
        AccessTools.Field(typeof(MegaCrit.Sts2.Core.Nodes.Cards.Holders.NHandCardHolder), "_targetAngle");
    private static readonly System.Reflection.FieldInfo? TargetScale =
        AccessTools.Field(typeof(MegaCrit.Sts2.Core.Nodes.Cards.Holders.NHandCardHolder), "_targetScale");

    [HarmonyPatch("AnimPosition")]
    [HarmonyPrefix]
    public static bool Position(MegaCrit.Sts2.Core.Nodes.Cards.Holders.NHandCardHolder __instance, ref Task __result)
    {
        if (!FastSwitches.On) return true;
        __instance.Position = __instance.TargetPosition;
        if (!__instance.Hitbox.IsEnabled) __instance.Hitbox.SetEnabled(enabled: true);
        __result = Task.CompletedTask;
        return false;
    }

    [HarmonyPatch("AnimAngle")]
    [HarmonyPrefix]
    public static bool Angle(MegaCrit.Sts2.Core.Nodes.Cards.Holders.NHandCardHolder __instance, ref Task __result)
    {
        if (!FastSwitches.On || TargetAngle?.GetValue(__instance) is not float angle) return true;
        __instance.RotationDegrees = angle;
        __result = Task.CompletedTask;
        return false;
    }

    [HarmonyPatch("AnimScale")]
    [HarmonyPrefix]
    public static bool Scale(MegaCrit.Sts2.Core.Nodes.Cards.Holders.NHandCardHolder __instance, ref Task __result)
    {
        if (!FastSwitches.On || TargetScale?.GetValue(__instance) is not Vector2 scale) return true;
        __instance.Scale = scale;
        __result = Task.CompletedTask;
        return false;
    }
}

/// <summary>
/// The room fade-in takes the game's own Fast path during a replay. With fast mode Instant, <c>NTransition.RoomFadeIn</c>
/// still plays its full 0.8 s fade plus a 0.2 s delay (only Fast shortens it to 0.3 s), and room entry waits for it.
/// The method reads the fast mode once, before its first wait, so it sees Fast and the seek's Instant comes back as soon
/// as it returns its task. Its end state (transition hidden, input released) is the game's own.
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.NTransition), nameof(MegaCrit.Sts2.Core.Nodes.NTransition.RoomFadeIn))]
internal static class QuickRoomFadeIn
{
    [HarmonyPrefix]
    public static void Prefix(out bool __state)
    {
        __state = FastSwitches.On;
        if (__state) SaveManager.Instance.PrefsSave.FastMode = FastModeType.Fast;
    }

    [HarmonyPostfix]
    public static void Postfix(bool __state)
    {
        if (__state && FastSwitches.On) SaveManager.Instance.PrefsSave.FastMode = FastModeType.Instant;
    }
}

/// <summary>
/// A tween the game awaits during a replay runs to its end at once, through the game's own
/// <c>TweenHelper.FastForwardToCompletion</c> (<c>Tween.CustomStep</c>; the game calls it itself on card, transition
/// and Vantom tweens), so the await does not wait a frame for it: <c>TweenWait</c> completes at entry for a tween that
/// is no longer running. The game awaits a tween for each card moved between piles (draws, discards, plays), and each
/// such await took at least one frame at any game speed: a fight's fast-forward ran about 70 frames, now about 9, and
/// took about 22% less time (docs/REPLAY-SPEED.md). The tween's steps and callbacks run in their own order and end where
/// they would have; only the frame in between is gone. Infinitely looping tweens are left alone (a custom step would
/// never end). On while <see cref="FastSwitches.On"/>.
/// </summary>
[HarmonyPatch]
internal static class AwaitedTweensAtOnce
{
    /// <summary>The one that takes the tween's owner. v0.111 has another, which waits for the tween's signal and would miss it.</summary>
    private static System.Reflection.MethodBase TargetMethod() => AccessTools.GetDeclaredMethods(typeof(MegaCrit.Sts2.Core.Nodes.GodotExtensions.TweenHelper))
        .Single(m => m.Name == nameof(MegaCrit.Sts2.Core.Nodes.GodotExtensions.TweenHelper.AwaitFinished) && m.GetParameters() is { Length: >= 2 } p && p[1].ParameterType == typeof(Node));

    [HarmonyPrefix]
    public static void Prefix(Tween tween)
    {
        if (!FastSwitches.On) return;
        if (tween == null || !GodotObject.IsInstanceValid(tween) || !tween.IsValid() || !tween.IsRunning()) return;
        if (tween.GetLoopsLeft() < 0) return;
        MegaCrit.Sts2.Core.Nodes.GodotExtensions.TweenHelper.FastForwardToCompletion(tween);
    }
}
