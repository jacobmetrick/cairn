using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Godot;

namespace CairnPlayback;

/// <summary>
/// A use-after-free in the game's asset loader that killed long headless checks (0xC0000005 in coreclr, or heap
/// corruption 0xC0000374, about once per sweep; <c>docs/HEADLESS-CRASH.md</c>). The game's <c>AssetLoadingSession</c>
/// polls each loading asset every frame with <c>ResourceLoader.LoadThreadedGetStatus(path)</c>, leaving out the
/// progress array. Godot's C# binding then hands the native call <c>(progress ?? new Array()).NativeValue</c>: the
/// temporary <c>Array</c> is unreachable as soon as its native value is read (the JIT inlines the binding into the
/// caller), so a garbage collection started by another thread before the engine takes its own reference lets the
/// finalizer thread free the array the engine then references and writes the progress into. The engine logs
/// <c>Condition "!success" is true</c> at <c>_ref (core/variant/array.cpp:63)</c> under
/// <c>AssetLoadingSession.CheckLoadingStatus</c> when it notices, and otherwise writes into freed memory; the game dies
/// there or later in an unrelated place (a Spine call, a finalizer, the next load).
///
/// The game's own code and nothing to do with a replay, but a fast replay starts many more preloads an hour than play
/// does and polls them at an uncapped frame rate. This patch passes the call an array that stays alive until the call
/// returns: every call to <c>LoadThreadedGetStatus</c> in the session's methods goes through <see cref="Status"/>. It
/// changes nothing else (the status is the same; the progress written into the array is unused, as before). Always on
/// while Playback is loaded, replay or not: the bug is the same in play.
/// </summary>
[HarmonyPatch]
internal static class AssetLoadKeepAlive
{
    private static readonly MethodInfo? GetStatus = AccessTools.Method(typeof(ResourceLoader), nameof(ResourceLoader.LoadThreadedGetStatus),
        new[] { typeof(string), typeof(Godot.Collections.Array) });

    private static List<MethodBase>? _targets;

    /// <summary>The loader's methods that call <c>LoadThreadedGetStatus</c>; none (another game build) patches nothing.</summary>
    private static List<MethodBase> Targets()
    {
        if (_targets != null) return _targets;
        var t = AccessTools.TypeByName("MegaCrit.Sts2.Core.Assets.AssetLoadingSession");
        _targets = t == null || GetStatus == null ? new List<MethodBase>()
            : AccessTools.GetDeclaredMethods(t).Where(m => !m.IsAbstract && Calls(m)).Cast<MethodBase>().ToList();
        ModEntry.Log($"Asset loader keep-alive: {_targets.Count} method(s) of the game's loader patched ({string.Join(", ", _targets.Select(m => m.Name))}).");
        return _targets;
    }

    private static bool Prepare() => Targets().Count > 0;

    private static IEnumerable<MethodBase> TargetMethods() => Targets();

    /// <summary>Whether the method's body calls <c>LoadThreadedGetStatus</c> (a game build may move the calls).</summary>
    private static bool Calls(MethodBase m)
    {
        try { return PatchProcessor.ReadMethodBody(m).Any(i => i.Value is MethodInfo mi && mi == GetStatus); }
        catch (Exception) { return false; }
    }

    [HarmonyTranspiler]
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var status = AccessTools.Method(typeof(AssetLoadKeepAlive), nameof(Status));
        foreach (var i in instructions)
        {
            if ((i.opcode == OpCodes.Call || i.opcode == OpCodes.Callvirt) && i.operand is MethodInfo mi && mi == GetStatus)
                yield return new CodeInstruction(OpCodes.Call, status).MoveLabelsFrom(i).MoveBlocksFrom(i);
            else
                yield return i;
        }
    }

    /// <summary>
    /// <c>ResourceLoader.LoadThreadedGetStatus</c> with a progress array the caller's stack keeps alive through the
    /// native call; one the game passed is used as is. The temporary is freed at once afterwards, not left to the
    /// finalizer thread.
    /// </summary>
    public static ResourceLoader.ThreadLoadStatus Status(string path, Godot.Collections.Array? progress)
    {
        if (progress != null) return ResourceLoader.LoadThreadedGetStatus(path, progress);
        var held = new Godot.Collections.Array();
        try { return ResourceLoader.LoadThreadedGetStatus(path, held); }
        finally
        {
            GC.KeepAlive(held);
            held.Dispose();
        }
    }
}

/// <summary>
/// The same use-after-free in <c>Tween.TweenProperty(object, "property", ...)</c>, which the game calls with a string
/// for every card, creature and screen it animates: the binding hands the native call the value of a temporary
/// <c>NodePath</c>. Under the GC stress probe the game died there (<c>Index p_index = 0 is out of bounds</c> at
/// <c>cowdata.h:187</c> under <c>CardPileCmd.AppendPileLerpTween</c> and <c>NCardSmithVfx.PlayAnimation</c>). A
/// postfix that reads the argument keeps it alive until the native call has returned; nothing else changes.
/// </summary>
[HarmonyPatch(typeof(Tween), nameof(Tween.TweenProperty))]
internal static class TweenPropertyKeepAlive
{
    [HarmonyPostfix]
    public static void Postfix(NodePath property) => GC.KeepAlive(property);
}
