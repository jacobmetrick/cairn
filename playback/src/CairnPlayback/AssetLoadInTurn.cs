using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Nodes;

namespace CairnPlayback;

/// <summary>
/// A deadlock in the game's asset preloads that left a replay's first load waiting for ever (0.35.1;
/// <c>docs/ASSET-LOADER-STALL.md</c>). The game's <c>AssetLoadingSession</c> asks Godot's threaded loader for up to 128
/// assets at once. Two scenes with C# scripts loading on two worker threads can lock each other out: one holds Godot's
/// script bridge (<c>ScriptManagerBridge.UpdateScriptClassInfo</c>) and waits for a load, the other waits for the
/// bridge. Their assets stay <c>InProgress</c> for good, the session never completes, and every later preload (a run's,
/// an act's, a room's) queues behind it. Seen in the main menu's own "Common" preload on a busy machine, with no replay,
/// Back or seek under way. The same parallel loads also crashed the game (0xC0000005).
///
/// The game already loads its VFX scenes one at a time, after everything else, for a race of the same kind (shared
/// materials and textures). This puts a session's other assets that refer to further files (scenes, materials, shaders)
/// in that queue too, before the VFX ones; images, sounds and atlas sprites, most of a preload, load in parallel as
/// before. The same assets reach the same cache. Always on while Playback is loaded, like <see cref="AssetLoadKeepAlive"/>: the
/// preload that hangs is the main menu's, before any replay.
/// </summary>
[HarmonyPatch(typeof(AssetLoadingSession), MethodType.Constructor,
    typeof(string), typeof(IEnumerable<string>), typeof(ConcurrentDictionary<string, Resource>), typeof(AssetCache))]
internal static class AssetLoadInTurn
{
    [HarmonyPostfix]
    public static void Postfix(Queue<string> ____toLoad, Queue<string> ____vfxScenes)
    {
        var inTurn = ____toLoad.Where(RefersToOthers).ToList();
        if (inTurn.Count == 0) return;
        Refill(____toLoad, ____toLoad.Where(p => !RefersToOthers(p)).ToList());
        Refill(____vfxScenes, inTurn.Concat(____vfxScenes).ToList());
    }

    private static readonly string[] Referring = { ".tscn", ".scn", ".tres", ".res", ".material", ".gdshader" };

    /// <summary>A file that can load further files. An atlas sprite (<c>….sprites/NAME.tres</c>) is made by the game from an
    /// atlas already loaded, not read from a file.</summary>
    private static bool RefersToOthers(string path) =>
        Referring.Any(e => path.EndsWith(e, StringComparison.Ordinal)) && !path.Contains(".sprites/", StringComparison.Ordinal);

    private static void Refill(Queue<string> queue, List<string> paths)
    {
        queue.Clear();
        foreach (string p in paths) queue.Enqueue(p);
    }
}

/// <summary>
/// The loader takes one step a frame and needs two for each asset of the queue above, so the assets now in it would make a
/// preload longer. More steps of the session in the same frame, for <see cref="BudgetMs"/> at most, make up for it.
/// </summary>
[HarmonyPatch(typeof(NAssetLoader), nameof(NAssetLoader._Process))]
internal static class AssetLoadStepsPerFrame
{
    /// <summary>How long the loader goes on in one frame, in milliseconds.</summary>
    private const double BudgetMs = 6;

    private static readonly FieldInfo? Current = AccessTools.Field(typeof(NAssetLoader), "_currentSession");

    [HarmonyPostfix]
    public static void Postfix(NAssetLoader __instance)
    {
        if (Current?.GetValue(__instance) is not AssetLoadingSession session) return;
        long start = Stopwatch.GetTimestamp();
        while (!session.IsCompleted && Stopwatch.GetElapsedTime(start).TotalMilliseconds < BudgetMs)
        {
            session.Process();
            Thread.Yield();
        }
    }
}
