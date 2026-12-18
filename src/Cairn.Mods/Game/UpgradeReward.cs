#nullable disable
using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Rewards;

namespace Cairn.Mods
{
    /// <summary>The reward that upgrades a card of the deck, on games that have one.</summary>
    public static class UpgradeReward
    {
        public static bool Is(Reward reward) => GameHas.UpgradeRewards && Typed.Is(reward);

        [GameNeeds(nameof(GameHas.UpgradeRewards))]
        private static class Typed
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            public static bool Is(Reward reward) => reward is CardUpgradeReward;
        }
    }
}
