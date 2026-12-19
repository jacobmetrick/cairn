using System.Globalization;
using System.Reflection;
using Godot;
using HarmonyLib;

namespace CairnPlayback;

/// <summary>
/// <c>--cairn-check-slow-loads=MS</c>, for a test launch only: the assets of an act or a room take that much longer to load
/// during a replay, as on a slow or busy computer. What a Back or a seek does while the party is on its way (0.50.13,
/// <c>StepBack.MovesOverAsync</c>) then happens every time, not once in many runs. The loads a Back makes itself keep their time.
/// </summary>
[HarmonyPatch]
internal static class SlowLoads
{
    public const string Argument = "--cairn-check-slow-loads";

    private static readonly int Milliseconds = Read();

    private static int Read()
    {
        if (!CheckRun.TestLaunch) return 0;
        string? value = OS.GetCmdlineArgs().Concat(OS.GetCmdlineUserArgs()).FirstOrDefault(a => a.StartsWith(Argument + "=", StringComparison.Ordinal))?[(Argument.Length + 1)..];
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int ms) ? Math.Min(ms, 10_000) : 0;
    }

    private static IEnumerable<MethodBase> TargetMethods()
    {
        var t = typeof(MegaCrit.Sts2.Core.Assets.PreloadManager);
        foreach (string name in new[] { "LoadActAssets", "LoadRoomAssets" })
            if (AccessTools.Method(t, name) is { } m) yield return m;
    }

    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void Postfix(ref Task __result)
    {
        if (Milliseconds > 0 && !StepBack.Loading && ReplayController.Active != null) __result = After(__result);
    }

    private static async Task After(Task load)
    {
        await load;
        await Task.Delay(Milliseconds);
    }
}
