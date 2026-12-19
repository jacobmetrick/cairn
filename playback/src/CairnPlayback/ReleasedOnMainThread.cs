using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Godot;
using HarmonyLib;
using MethodInvoker = System.Reflection.MethodInvoker;

namespace CairnPlayback;

/// <summary>
/// Godot objects the garbage collector finalizes are released on the main thread, between two frames, and not on .NET's
/// finalizer thread (<c>docs/HEADLESS-CRASH.md</c>, "The second cause"). Releasing the last reference to an engine object
/// destroys it there and then, and a destroyed object disconnects its signals. Godot's signal lists are not made for two
/// threads: the main thread connects to the same sender meanwhile, the list breaks, and the game dies there or later.
/// The game's Spine animations do this all the time: each animation event hands the game a new track entry, connected to
/// its sprite, that nobody disposes (the game's own comments on <c>MegaSpineBinding</c> describe the fault and dispose the
/// wrappers it makes itself, not these). It also closes the other race of that document for calls the main thread
/// makes: what such a call still uses can't be freed under it.
/// Every wrapper type takes part for that reason: the game hands the engine temporary arrays, dictionaries, paths and names,
/// and each kind has been seen freed in the middle of its call.
///
/// For the engine nothing differs from a finalizer that came a little later, which may always happen. The same release
/// runs, with the same "from a finalizer" flag. Only while Playback drives a run (the user's rule): from before a tape's run
/// loads to the way back to the main menu. And through the whole of a test launch (<see cref="CheckRun.TestLaunch"/>), whose
/// start and main menus between two replays crashed too. The player's own games keep the finalizers the game has, with the same faults.
/// </summary>
internal static class ReleasedOnMainThread
{
    private static readonly ConcurrentQueue<(object Wrapper, MethodInvoker Release, bool Pin)> Waiting = new();
    private static readonly object BoxedFalse = false;

    private static bool _on;
    private static bool _failed;
    private static bool _testLaunch;

    /// <summary>Called once as the mod loads, on the main thread. Until then, and without a scene tree, finalizers run as ever.</summary>
    internal static void Start()
    {
        if (Engine.GetMainLoop() is not SceneTree tree)
        {
            ModEntry.LogError("No scene tree yet: finalized Godot objects are released on the finalizer thread, as without Playback.");
            return;
        }
        _testLaunch = CheckRun.TestLaunch;
        tree.ProcessFrame += ReleaseWaiting;
        Volatile.Write(ref _on, true);
    }

    /// <summary>From a finalizer: keeps the wrapper for the main thread. False when the finalizer should go on itself: no replay is open.</summary>
    internal static bool Keep(object wrapper, MethodInvoker release, bool pin = true)
    {
        if (!Volatile.Read(ref _on) || !(_testLaunch || PlaybackStatus.Guarded)) return false;
        Waiting.Enqueue((wrapper, release, pin));
        return true;
    }

    /// <summary>The wrapper type's own <c>Dispose(bool)</c>, which its finalizer calls with false.</summary>
    internal static MethodInvoker? ReleaseOf(Type? type) =>
        type == null ? null
        : AccessTools.DeclaredMethod(type, "Dispose", new[] { typeof(bool) }) is { } m ? MethodInvoker.Create(m) : null;

    internal static MethodBase? FinalizerOf(Type? type) => type == null ? null : AccessTools.DeclaredMethod(type, "Finalize");

    /// <summary>
    /// A release with the wrapper held where it is in memory. Godot's own finalizers leave this out: the engine is handed a bare
    /// pointer to the value inside an array's, path's or variant's wrapper and sets the value to null when it is destroyed. A
    /// collection on another thread that moves the wrapper during that call has the null written over whatever is there then,
    /// and the runtime dies at a later collection ("Internal CLR error").
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static unsafe void ReleasePinned(object wrapper, MethodInvoker release)
    {
        fixed (byte* _ = &Unsafe.As<FirstField>(wrapper).Value) release.Invoke(wrapper, BoxedFalse);
    }

    /// <summary>Any object seen as its first field, for the address to pin.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private sealed class FirstField { public byte Value = 0; }

    private static void ReleaseWaiting()
    {
        // Those waiting now: one that arrives meanwhile has its turn in the next frame.
        for (int n = Waiting.Count; n > 0 && Waiting.TryDequeue(out var w); n--)
        {
            try
            {
                if (w.Pin) ReleasePinned(w.Wrapper, w.Release);
                else w.Release.Invoke(w.Wrapper, BoxedFalse);
            }
            catch (Exception ex)
            {
                if (_failed) continue;
                _failed = true;
                ModEntry.LogError($"Releasing a finalized {w.Wrapper.GetType().Name} failed (logged once): {ex}");
            }
        }
    }
}

/// <summary>Every engine object's wrapper: nodes, resources and the Spine objects.</summary>
[HarmonyPatch]
internal static class ReleasedGodotObject
{
    private static readonly MethodInvoker? Release = ReleasedOnMainThread.ReleaseOf(typeof(GodotObject));

    private static bool Prepare() => Release != null && TargetMethod() != null;

    private static MethodBase? TargetMethod() => ReleasedOnMainThread.FinalizerOf(typeof(GodotObject));

    [HarmonyPrefix]
    public static bool Prefix(object __instance) => !ReleasedOnMainThread.Keep(__instance, Release!, pin: false);
}

/// <summary>A <c>Variant</c> nobody disposed: it can hold an object's last reference.</summary>
[HarmonyPatch]
internal static class ReleasedVariant
{
    private static readonly Type? Disposer = AccessTools.Inner(typeof(Variant), "Disposer");
    private static readonly MethodInvoker? Release = ReleasedOnMainThread.ReleaseOf(Disposer);

    private static bool Prepare() => Release != null && TargetMethod() != null;

    private static MethodBase? TargetMethod() => ReleasedOnMainThread.FinalizerOf(Disposer);

    [HarmonyPrefix]
    public static bool Prefix(object __instance) => !ReleasedOnMainThread.Keep(__instance, Release!);
}

/// <summary>An engine array, whose elements can be such objects.</summary>
[HarmonyPatch]
internal static class ReleasedArray
{
    private static readonly MethodInvoker? Release = ReleasedOnMainThread.ReleaseOf(typeof(Godot.Collections.Array));

    private static bool Prepare() => Release != null && TargetMethod() != null;

    private static MethodBase? TargetMethod() => ReleasedOnMainThread.FinalizerOf(typeof(Godot.Collections.Array));

    [HarmonyPrefix]
    public static bool Prefix(object __instance) => !ReleasedOnMainThread.Keep(__instance, Release!);
}

/// <summary>An engine dictionary, as <see cref="ReleasedArray"/>.</summary>
[HarmonyPatch]
internal static class ReleasedDictionary
{
    private static readonly MethodInvoker? Release = ReleasedOnMainThread.ReleaseOf(typeof(Godot.Collections.Dictionary));

    private static bool Prepare() => Release != null && TargetMethod() != null;

    private static MethodBase? TargetMethod() => ReleasedOnMainThread.FinalizerOf(typeof(Godot.Collections.Dictionary));

    [HarmonyPrefix]
    public static bool Prefix(object __instance) => !ReleasedOnMainThread.Keep(__instance, Release!);
}

/// <summary>A path made from a string for one call (<c>GetNode("%Title")</c>): freed under the call, it finds nothing or another node.</summary>
[HarmonyPatch]
internal static class ReleasedNodePath
{
    private static readonly MethodInvoker? Release = ReleasedOnMainThread.ReleaseOf(typeof(NodePath));

    private static bool Prepare() => Release != null && TargetMethod() != null;

    private static MethodBase? TargetMethod() => ReleasedOnMainThread.FinalizerOf(typeof(NodePath));

    [HarmonyPrefix]
    public static bool Prefix(object __instance) => !ReleasedOnMainThread.Keep(__instance, Release!);
}

/// <summary>A name made from a string for one call, as <see cref="ReleasedNodePath"/>.</summary>
[HarmonyPatch]
internal static class ReleasedStringName
{
    private static readonly MethodInvoker? Release = ReleasedOnMainThread.ReleaseOf(typeof(StringName));

    private static bool Prepare() => Release != null && TargetMethod() != null;

    private static MethodBase? TargetMethod() => ReleasedOnMainThread.FinalizerOf(typeof(StringName));

    [HarmonyPrefix]
    public static bool Prefix(object __instance) => !ReleasedOnMainThread.Keep(__instance, Release!);
}
