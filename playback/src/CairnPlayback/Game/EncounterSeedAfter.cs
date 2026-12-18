using System.Reflection;
using Cairn.Mods;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;

namespace CairnPlayback;

/// <summary><see cref="EncounterSeedReplay"/> where the game has no call to set an encounter's seed: the generator it just rolled
/// is replaced with the recorded seed's.</summary>
[HarmonyPatch(typeof(EncounterModel), nameof(EncounterModel.DebugRandomizeRng))]
[GameLacks(nameof(GameHas.EncounterSeedReturned))]
internal static class EncounterSeedAfter
{
    private static readonly FieldInfo? EncounterRng = AccessTools.Field(typeof(EncounterModel), "_rng");

    private static void Postfix(EncounterModel __instance)
    {
        if (EncounterSeedReplay.Pinned is not { } seed) return;
        EncounterSeedReplay.Pinned = null;
        EncounterRng?.SetValue(__instance, new Rng(seed));
    }
}
