using System.Reflection;
using System.Runtime.CompilerServices;
using Cairn.Mods;
using HarmonyLib;
using MegaCrit.Fake;

namespace SeededMod;

// --- faults on the older game ---

internal static class PrivateThere { public static void Call(Shop s) => s.Open(); }

internal static class UntakenBranch { public static int Call(Shop s, bool newer) => newer ? new Receipt().Total : s.Buy(1); }

internal static class InGenericCode { public static int Call<T>(T _) => new Receipt().Total; }

internal static class AsyncOverMissing { public static async Task Call() => await Shop.Receipts(); }

internal static class FieldByName { public static FieldInfo? Field = typeof(Shop).GetField("_inFlight", BindingFlags.NonPublic | BindingFlags.Instance); }

internal static class RefByName { public static object Ref() => AccessTools.FieldRefAccess<Shop, int>("_inFlight"); }

internal static class TypeName { public static Type? Type = AccessTools.TypeByName("MegaCrit.Fake.Receipt"); }

[HarmonyPatch(typeof(Shop), nameof(Shop.Buy))]
internal static class ParameterRenamed { private static void Prefix(int entry) { } }

[HarmonyPatch(typeof(Receipt), MethodType.Constructor)]
internal static class PatchOfMissing { private static bool Prepare() => false; private static void Postfix() { } }

// --- no faults ---

[GameNeeds(nameof(GameHas.ModStorage))]
internal static class Guarded
{
    [MethodImpl(MethodImplOptions.NoInlining)] public static int Call() => new Receipt().Total;
    public static FieldInfo? Field = typeof(Shop).GetField("_inFlight", BindingFlags.NonPublic | BindingFlags.Instance);
}

internal static class BehindTheFact { public static int Call(bool has) => has ? Guarded.Call() : 0; }

[HarmonyPatch(typeof(Receipt), MethodType.Constructor), GameNeeds(nameof(GameHas.ModStorage))]
internal static class MarkedPatch { private static void Postfix() { } }

[GameNeeds(nameof(GameHas.ModStorage))]
internal static class GuardedManualInstall
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Install(Harmony harmony) =>
        harmony.Patch(typeof(Receipt).GetConstructor(Type.EmptyTypes), postfix: new HarmonyMethod(typeof(GuardedManualInstall), nameof(After)));

    private static void After() { }
}

internal static class Renumbered { public static bool Call(Shop s) => s.Mode == ShopMode.Dread; }

internal static class NestedRenumbered { public static bool Call(Shop s, Other o) => s.EntryKind == Shop.Kind.Potion && o.Tag == Other.Kind.Alpha; }

[HarmonyPatch(typeof(Shop), nameof(Shop.Leave))]
internal static class GoodPatch { private static void Postfix(ref int __result) { } }
