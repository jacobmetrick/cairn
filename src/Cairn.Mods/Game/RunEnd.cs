#nullable disable
using System.Reflection;
using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Entities.Save;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace Cairn.Mods
{
    /// <summary>What <c>RunManager.OnEnded</c> leaves behind, on each game version.</summary>
    public static class RunEnd
    {
        /// <summary>The run's final save in what <c>OnEnded</c> returns (a patch takes it as <c>object __result</c>) and the
        /// game-over screen keeps; null when there is none. v0.111 returns the save itself.</summary>
        public static SerializableRun FinalSave(object result) =>
            result is SerializableRun run ? run : GameHas.RunEndResult ? Result.Run(result) : null;

        /// <summary><c>OnEnded</c> ran for the current run; a second call the game ignores.</summary>
        public static bool HasEnded => GameHas.RunEndResult ? Result.HasEnded : Uploaded.HasEnded;

        [GameNeeds(nameof(GameHas.RunEndResult))]
        private static class Result
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            public static SerializableRun Run(object result) => result is PostRunProgressUpdateResult r ? r.run : null;

            public static bool HasEnded
            {
                [MethodImpl(MethodImplOptions.NoInlining)]
                get => RunManager.Instance.HasRunEnded;
            }
        }

        /// <summary>The flag with which <c>OnEnded</c> itself tells a second call; cleared as the run is.</summary>
        [GameLacks(nameof(GameHas.RunEndResult))]
        private static class Uploaded
        {
            private static readonly FieldInfo Flag = typeof(RunManager).GetField("_runHistoryWasUploaded", BindingFlags.Instance | BindingFlags.NonPublic);

            public static bool HasEnded => Flag?.GetValue(RunManager.Instance) is true;
        }
    }
}
