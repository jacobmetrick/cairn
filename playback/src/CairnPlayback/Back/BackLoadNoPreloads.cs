using System.Reflection;
using HarmonyLib;

namespace CairnPlayback;

/// <summary>
/// Skips the game's asset preloads (run, act, room: each ends in a full garbage collection) while a Back loads a
/// checkpoint (<see cref="StepBack.ReloadAsync"/>): the run is the same and its assets mostly cached; anything else loads
/// when it is first used. The act's asset set is still recorded (<c>AssetSets.Act</c>), so the next room's own preload
/// keeps the right act's assets. Ported from cairn-old-spgn <c>BackLoadNoPreloads</c> (c32aeabb; UNDO-VIA-SIMULATOR.md
/// §8.38 there: −17% on a Back's room load), one of the cover-ups design 11.4 keeps.
/// </summary>
[HarmonyPatch]
internal static class BackLoadNoPreloads
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        var t = typeof(MegaCrit.Sts2.Core.Assets.PreloadManager);
        foreach (string name in new[] { "LoadRunAssets", "LoadActAssets", "LoadRoomAssets" })
            if (AccessTools.Method(t, name) is { } m) yield return m;
    }

    [HarmonyPrefix]
    public static bool Prefix(MethodBase __originalMethod, object[] __args, ref Task __result)
    {
        if (!StepBack.Loading) return true;
        if (__originalMethod.Name == "LoadActAssets" && __args.Length > 0 && __args[0] is MegaCrit.Sts2.Core.Models.ActModel act)
            MegaCrit.Sts2.Core.Assets.AssetSets.Act = new HashSet<string>(act.AssetPaths);
        __result = Task.CompletedTask;
        return false;
    }
}
