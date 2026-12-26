using System.Runtime.CompilerServices;
using Cairn.Mods;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Runs;

namespace CairnPlayback;

/// <summary>
/// What the game buys by itself as a shop is entered (it pays nothing). Where shops are synchronized every machine buys for
/// every player, inside the room's entry hooks: another player's first item before the room-entered event and the rest after
/// it, a moment apart, and the local player's only once the shop has opened. So how much each player has bought at that event
/// depends on whose machine it is and on how fast its waits run, and a replay's room entry differs from the recording's
/// though both buy the same. The tape says how much each had (<see cref="Core.ReplayScript.BoughtBeforeEntry"/>), and here is
/// the state before each such purchase, so the entry is compared with the state the recording had.
/// </summary>
[HarmonyPatch(typeof(MerchantEntry), nameof(MerchantEntry.OnTryPurchaseUnsynchronized))]
[GameNeeds(nameof(GameHas.ShopSync))]
internal static class AutomaticPurchases
{
    // By the stock itself: each shop entered has a new one, so nothing is left over from another room or run.
    private static readonly ConditionalWeakTable<MerchantInventory, List<StateSnapshot>> Before = new();

    [HarmonyPrefix]
    private static void OnPurchase(MerchantInventory? inventory, bool ignoreCost)
    {
        if (!ignoreCost || inventory == null || ReplayController.Active == null) return;
        try
        {
            if (StateSnapshot.Capture(RunManager.Instance.DebugOnlyGetState(), ReplayController.Me) is { } state) Before.GetOrCreateValue(inventory).Add(state);
        }
        catch (Exception ex) { ModEntry.LogError($"Snapshot before a purchase of the game's own failed: {ex.Message}"); }
    }

    private static readonly List<StateSnapshot> None = new();

    /// <summary>The state before each item the game bought from this stock so far.</summary>
    private static List<StateSnapshot> StatesOf(MerchantInventory stock) => Before.TryGetValue(stock, out var states) ? states : None;

    /// <summary>
    /// The room entry <paramref name="entered"/> as it was with each player having bought what they had in the recording, or null
    /// when the game bought nothing by itself or not as much. Everything of a player's must match then: only the run's RNG
    /// counters, which the players share, are taken as recorded where they lie within these purchases.
    /// </summary>
    public static async Task<StateSnapshot?> EntryAsRecordedAsync(ReplayController c, StateSnapshot entered, IReadOnlyDictionary<ulong, int> bought, IReadOnlyDictionary<int, long>? runRng)
    {
        if (RunManager.Instance.DebugOnlyGetState() is not { } run) return null;
        var players = new Dictionary<ulong, PlayerSnapshot>(entered.Players);
        var first = new List<StateSnapshot>();
        foreach (var player in run.Players.ToList())
        {
            int count = bought.GetValueOrDefault(player.NetId);
            if (Shops.InventoryFor(player) is not { } stock)
            {
                if (count > 0) return null;
                continue;
            }
            // The state after the last one of them is the one before the next, or, with nothing left to buy, the state now.
            if (count > 0) await c.WaitUntilAsync(() => StatesOf(stock).Count > count, 3, mayTimeOut: true);
            var states = StatesOf(stock);
            if (states.Count < count) return null;
            if (states.Count == 0) continue;
            first.Add(states[0]);
            var state = states.Count > count ? states[count] : StateSnapshot.Capture(run, ReplayController.Me);
            if (state == null || !state.Players.TryGetValue(player.NetId, out var then)) return null;
            players[player.NetId] = then;
        }
        if (first.Count == 0 || StateSnapshot.Capture(run, ReplayController.Me) is not { } now) return null;
        var result = new StateSnapshot { Local = players.GetValueOrDefault(entered.PlayerNetId) ?? entered.Local, Floor = entered.Floor };
        foreach (var (id, p) in players) result.Players[id] = p;
        foreach (var (key, counter) in entered.RunRng)
        {
            var earliest = new Dictionary<int, long> { [key] = Math.Min(counter, first.Min(s => s.RunRng.GetValueOrDefault(key))) };
            long latest = Math.Max(counter, now.RunRng.GetValueOrDefault(key));
            result.RunRng[key] = runRng != null && runRng.TryGetValue(key, out long r) && StateSnapshot.CounterBetween(key, earliest, latest, runRng) == r ? r : counter;
        }
        return result;
    }
}
