using System.Reflection;
using Cairn.Mods;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;

namespace CairnRecorder;

/// <summary>
/// The seed the console's <c>fight</c> gives an encounter (<see cref="EncounterSeedPatch"/>), where
/// <c>EncounterModel.DebugRandomizeRng</c> does not return it: it is the clock's second, so the one that makes the generator
/// the encounter now has. None is noted when no second does.
/// </summary>
[HarmonyPatch(typeof(EncounterModel), nameof(EncounterModel.DebugRandomizeRng))]
[GameLacks(nameof(GameHas.EncounterSeedReturned))]
internal static class EncounterSeedByClock
{
    private static readonly FieldInfo? EncounterRng = AccessTools.Field(typeof(EncounterModel), "_rng");
    private static readonly FieldInfo? Generator = AccessTools.Field(typeof(Rng), "_random");
    private static readonly FieldInfo?[] State = new[] { "_s0", "_s1", "_s2", "_s3" }.Select(n => Generator?.FieldType.GetField(n, BindingFlags.Instance | BindingFlags.NonPublic)).ToArray();

    private static ulong Now => (ulong)(DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds;

    private static void Prefix(out ulong __state) => __state = Now;

    private static void Postfix(EncounterModel __instance, ulong __state)
    {
        try
        {
            if (EncounterRng?.GetValue(__instance) is not Rng made) return;
            for (ulong seed = __state, last = Now; seed <= last; seed++)
                if (Same(made, new Rng(seed))) { EncounterSeedPatch.Note(seed); return; }
        }
        catch (Exception ex) { ModEntry.LogError($"The console fight's seed was not read: {ex.Message}"); }
    }

    private static bool Same(Rng a, Rng b) =>
        State.All(f => f != null && Equals(f.GetValue(Generator!.GetValue(a)), f.GetValue(Generator.GetValue(b))));
}
