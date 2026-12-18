#nullable disable
using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace Cairn.Mods
{
    /// <summary>
    /// Whether a run is a custom one. Before <see cref="GameHas.CustomRunFlag"/> that was a game mode of its own, numbered 3,
    /// which is Dread's number since. The mods are compiled with the newest numbers, so nothing may compare a mode with
    /// <c>GameMode.Dread</c> without asking here first.
    /// </summary>
    public static class CustomRun
    {
        private const int OldCustomMode = 3;

        public static bool Is(RunState run) => GameHas.CustomRunFlag ? Flag.Of(run) : (int)run.GameMode == OldCustomMode;

        public static bool Is(SerializableRun run) => GameHas.CustomRunFlag ? Flag.Of(run) : (int)run.GameMode == OldCustomMode;

        /// <summary>Marks a history entry as a custom run's, where its game mode does not say so already.</summary>
        public static void Set(RunHistory entry, bool custom)
        {
            if (GameHas.CustomRunFlag) Flag.Set(entry, custom);
        }

        /// <summary>A Dread run that counts for the streak (not a custom one).</summary>
        public static bool IsDread(SerializableRun run) => GameHas.CustomRunFlag && run.GameMode == GameMode.Dread && !Flag.Of(run);

        [GameNeeds(nameof(GameHas.CustomRunFlag))]
        private static class Flag
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            public static bool Of(RunState run) => run.IsCustomGame;

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static bool Of(SerializableRun run) => run.IsCustomGame;

            /// <summary>By name: the property can be set only as an entry is made, and making one that names it needs the fact.</summary>
            private static readonly System.Reflection.PropertyInfo InEntry = typeof(RunHistory).GetProperty("IsCustomGame");

            public static void Set(RunHistory entry, bool custom) => InEntry.SetValue(entry, custom);
        }
    }
}
