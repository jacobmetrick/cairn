#nullable disable
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace Cairn.Mods
{
    /// <summary>Who a shop belongs to and what is in it, on each game version.</summary>
    public static class Shops
    {
        /// <summary>The player an entry is for sale to; null when the game does not say.</summary>
        public static Player Buyer(MerchantEntry entry) => GameHas.ShopSync ? Synced.Buyer(entry) : PerRoom.Buyer(entry);

        /// <summary>A player's stock; null where there is none.</summary>
        public static MerchantInventory InventoryFor(Player player)
        {
            try { return GameHas.ShopSync ? Synced.InventoryFor(player) : PerRoom.InventoryFor(player); }
            catch (InvalidOperationException) { return null; }
            catch (ArgumentOutOfRangeException) { return null; } // v0.114+: outside a shop the game's list of stocks is empty
        }

        /// <summary>The local player's stock, a Fake Merchant's too; null (or the game's own exception) where there is none.</summary>
        public static MerchantInventory Local() => GameHas.ShopSync ? Synced.Local() : PerRoom.Local();

        /// <summary>The Fake Merchant event's stock (an event room, not a merchant room), or null elsewhere.</summary>
        public static MerchantInventory FakeMerchants()
        {
            try
            {
                return RunManager.Instance.DebugOnlyGetState()?.CurrentRoom is EventRoom room
                    && room.LocalMutableEvent is MegaCrit.Sts2.Core.Models.Events.FakeMerchant fake ? fake.Inventory : null;
            }
            catch { return null; }
        }

        [GameNeeds(nameof(GameHas.ShopSync))]
        private static class Synced
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            public static Player Buyer(MerchantEntry entry) => entry.Player;

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static MerchantInventory InventoryFor(Player player) => RunManager.Instance.MerchantSynchronizer.GetInventoryFor(player);

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static MerchantInventory Local() => RunManager.Instance.MerchantSynchronizer.GetLocalInventory();
        }

        /// <summary>The merchant's room holds each player's stock, in the players' order.</summary>
        [GameLacks(nameof(GameHas.ShopSync))]
        private static class PerRoom
        {
            private static readonly FieldInfo EntryPlayer = typeof(MerchantEntry).GetField("_player", BindingFlags.Instance | BindingFlags.NonPublic);
            private static readonly PropertyInfo Stocks = typeof(MerchantRoom).GetProperty("Inventories");

            public static Player Buyer(MerchantEntry entry) => EntryPlayer?.GetValue(entry) as Player;

            public static MerchantInventory InventoryFor(Player player)
            {
                if (RunManager.Instance.DebugOnlyGetState()?.CurrentRoom is not MerchantRoom room) return null;
                foreach (object stock in (System.Collections.IEnumerable)Stocks.GetValue(room))
                    if (stock is MerchantInventory inventory && inventory.Player == player) return inventory;
                return null;
            }

            public static MerchantInventory Local() =>
                MegaCrit.Sts2.Core.Context.LocalContext.GetMe(RunManager.Instance.DebugOnlyGetState()) is { } me
                    ? InventoryFor(me) ?? FakeMerchants() : null;
        }
    }
}
