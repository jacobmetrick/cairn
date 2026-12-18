#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace Cairn.Mods
{
    /// <summary>
    /// The mod's Harmony patch classes for the running game: those Harmony's own <c>PatchAll</c> takes (class- or method-level
    /// Harmony attributes), without those marked for other games (<see cref="GameHas.IsFor"/>). Such a class may name a type
    /// this game lacks in its <c>[HarmonyPatch]</c>, which throws before the class's own <c>Prepare</c> is asked.
    /// </summary>
    public static class GamePatches
    {
        public static List<Type> Of(Assembly mod) => mod.GetTypes().Where(t => GameHas.IsFor(t) && IsPatch(t)).ToList();

        private static bool IsPatch(Type type) => type.IsDefined(typeof(HarmonyAttribute), false)
            || type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Any(m => m.IsDefined(typeof(HarmonyAttribute), false));
    }
}
