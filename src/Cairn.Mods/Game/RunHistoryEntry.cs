#nullable disable
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace Cairn.Mods
{
    /// <summary>The game's own <c>RunHistoryUtilities.CreateRunHistoryEntry</c>, which builds a run's history entry from its
    /// final save, on each game version.</summary>
    public static class RunHistoryEntry
    {
        /// <param name="dreadStreak">Used only where the game's history has one (<see cref="GameHas.DreadStreakInHistory"/>).</param>
        public static void Create(SerializableRun finalSave, bool victory, bool abandoned, int dreadStreak, PlatformType platform)
        {
            if (GameHas.DreadStreakInHistory) WithDreadStreak.Create(finalSave, victory, abandoned, dreadStreak, platform);
            else WithoutDreadStreak.Create(finalSave, victory, abandoned, platform);
        }

        /// <summary>The Dread streak the progress save has now, which the entry of a run that ends takes; 0 where entries have none.</summary>
        public static int StreakNow(IRunState run) => GameHas.DreadStreakInHistory ? WithDreadStreak.Streak(run) : 0;

        /// <summary>Sets an entry's Dread streak where entries have one.</summary>
        public static void SetDreadStreak(RunHistory entry, int dreadStreak)
        {
            if (GameHas.DreadStreakInHistory) WithDreadStreak.Set(entry, dreadStreak);
        }

        [GameNeeds(nameof(GameHas.DreadStreakInHistory))]
        private static class WithDreadStreak
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            public static void Create(SerializableRun finalSave, bool victory, bool abandoned, int dreadStreak, PlatformType platform) =>
                RunHistoryUtilities.CreateRunHistoryEntry(finalSave, victory, abandoned, dreadStreak, platform);

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static int Streak(IRunState run) => MegaCrit.Sts2.Core.Helpers.AscensionHelper.GetDreadStreak(run);

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static void Set(RunHistory entry, int dreadStreak) => entry.DreadStreak = dreadStreak;
        }

        [GameLacks(nameof(GameHas.DreadStreakInHistory))]
        private static class WithoutDreadStreak
        {
            private static readonly MethodInfo Method = typeof(RunHistoryUtilities).GetMethod("CreateRunHistoryEntry",
                BindingFlags.Public | BindingFlags.Static, null,
                new[] { typeof(SerializableRun), typeof(bool), typeof(bool), typeof(PlatformType) }, null);

            public static void Create(SerializableRun finalSave, bool victory, bool abandoned, PlatformType platform)
            {
                if (Method == null) throw new MissingMethodException("RunHistoryUtilities.CreateRunHistoryEntry(save, victory, abandoned, platform)");
                Method.Invoke(null, BindingFlags.DoNotWrapExceptions, null, new object[] { finalSave, victory, abandoned, platform }, null);
            }
        }
    }
}
