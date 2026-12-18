using System.Reflection;
using System.Runtime.CompilerServices;
using Cairn.Mods;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;

namespace CairnPlayback;

/// <summary>Going from room to room, and the selector that answers the local player's card choices, on each game version.</summary>
internal static class RoomFlow
{
    /// <summary>The game is between rooms (map travel, a room loading).</summary>
    public static bool IsChangingRooms => GameHas.RoomFlow ? Typed.IsChangingRooms : RoomChanges.InProgress;

    /// <summary>What a room's proceed button does outside Blitz: opens the map with travel enabled.</summary>
    public static void OpenMap()
    {
        if (GameHas.RoomFlow) { Typed.OpenMap(); return; }
        NMapScreen.Instance?.SetTravelEnabled(enabled: true);
        NMapScreen.Instance?.Open();
    }

    /// <summary>What a terminal rewards screen's proceed does: back to the event a fight came from, or the map.</summary>
    public static Task ProceedFromRewardsAsync() => GameHas.RoomFlow ? Typed.ProceedFromRewardsAsync() : ByName.ProceedFromRewardsAsync();

    /// <summary>Installs the replay's card selector as the local selector.</summary>
    public static IDisposable UseLocalSelector(ICardSelector selector) =>
        GameHas.RoomFlow ? Typed.UseLocalSelector(selector) : ByName.UseLocalSelector(selector);

    [GameNeeds(nameof(GameHas.RoomFlow))]
    private static class Typed
    {
        public static bool IsChangingRooms
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            get => RunManager.Instance.IsChangingRooms;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void OpenMap() => RunManager.Instance.Proceed();

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Task ProceedFromRewardsAsync() => RunManager.Instance.ProceedFromTerminalRewardsScreenAsync();

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static IDisposable UseLocalSelector(ICardSelector selector) => RunManager.Instance.CardSelectorStack.UseLocalSelector(selector);
    }

    [GameLacks(nameof(GameHas.RoomFlow))]
    private static class ByName
    {
        private static readonly MethodInfo? Proceed = typeof(RunManager).GetMethod("ProceedFromTerminalRewardsScreen");
        private static readonly MethodInfo? UseSelector = typeof(CardSelectCmd).GetMethod("UseSelector");

        public static Task ProceedFromRewardsAsync() =>
            Proceed?.Invoke(RunManager.Instance, BindingFlags.DoNotWrapExceptions, null, null, null) as Task
            ?? throw new MissingMethodException(nameof(RunManager), "ProceedFromTerminalRewardsScreen");

        public static IDisposable UseLocalSelector(ICardSelector selector) =>
            UseSelector?.Invoke(null, BindingFlags.DoNotWrapExceptions, null, new object[] { selector, true }, null) as IDisposable
            ?? throw new MissingMethodException(nameof(CardSelectCmd), "UseSelector");
    }
}

/// <summary>
/// Whether the rooms are changing, where the game does not say: newer games hold a flag from the start to the end of the
/// three methods that enter a room, so those are watched here.
/// </summary>
[HarmonyPatch]
[GameLacks(nameof(GameHas.RoomFlow))]
internal static class RoomChanges
{
    private static readonly List<Task> Running = new();
    private static int _entering;

    public static bool InProgress
    {
        get
        {
            Running.RemoveAll(t => t.IsCompleted);
            return _entering > 0 || Running.Count > 0;
        }
    }

    private static IEnumerable<MethodBase> TargetMethods() => new MethodBase[]
    {
        AccessTools.Method(typeof(RunManager), nameof(RunManager.EnterMapPointInternal)),
        AccessTools.Method(typeof(RunManager), nameof(RunManager.EnterRoomDebug)),
        AccessTools.Method(typeof(RunManager), nameof(RunManager.EnterRoomWithoutExitingCurrentRoom)),
    };

    private static void Prefix() => _entering++;

    private static void Postfix(Task __result)
    {
        if (__result is { IsCompleted: false }) Running.Add(__result);
    }

    private static void Finalizer() => _entering--;

    /// <summary>The run is cleared away: a change it left unfinished is over.</summary>
    [HarmonyPatch(typeof(RunManager), nameof(RunManager.CleanUp))]
    [GameLacks(nameof(GameHas.RoomFlow))]
    private static class OverWithTheRun
    {
        private static void Postfix() => Running.Clear();
    }
}
