using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Save;
using MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
#if STS2_0_115_OR_GREATER
using MegaCrit.Sts2.Core.Helpers;
#endif

namespace CairnPlayback;

/// <summary>
/// The game-over screen of a run Playback drove (a replay to its end, a taken-over run the player gives up or dies in)
/// shows the game's own quote, not its debug fallback (0.31.1). The game builds the run's history entry in
/// <c>RunManager.OnEnded</c> only for a run it saves. Playback's runs load with saving off, so <c>RunManager.History</c>
/// stays null (or, since the game never clears it, holds an earlier saved run's entry), and <c>NGameOverScreen._Ready</c>
/// takes a blank entry (not abandoned, no killed-by): "How did the game end??" and the debug quote. Here, before the
/// screen reads it, the game builds the entry it would have built, with its own <c>CreateRunHistoryEntry</c>, from the
/// screen's final save (<c>OnEnded</c>'s, the one the game would have used). The <c>.run</c> write is skipped
/// (<see cref="DrivenRunGuards"/>, rule R5), and the game makes the entry the run's <c>History</c>, as for a saved run.
/// Needs nothing of Cairn Recorder, whose own capture is over by then (its session ended in <c>OnEnded</c>).
/// </summary>
[HarmonyPatch(typeof(NGameOverScreen), nameof(NGameOverScreen._Ready))]
internal static class GameOverHistory
{
    /// <summary>The entry is being built: the game's <c>SaveRunHistory</c> is skipped whatever the guards say.</summary>
    internal static bool Building { get; private set; }

    private static readonly AccessTools.FieldRef<NGameOverScreen, RunState> RunStateOf =
        AccessTools.FieldRefAccess<NGameOverScreen, RunState>("_runState");

    private static readonly AccessTools.FieldRef<NGameOverScreen, PostRunProgressUpdateResult> ResultOf =
        AccessTools.FieldRefAccess<NGameOverScreen, PostRunProgressUpdateResult>("_result");

    private static void Prefix(NGameOverScreen __instance)
    {
        var runs = RunManager.Instance;
        RunHistory? before = null;
        try
        {
            if (!PlaybackStatus.Guarded || runs.ShouldSave) return;
            before = runs.History;
            if (ResultOf(__instance).run is not { } finalSave) { ModEntry.Log("Game over: no final save, the screen's entry is the game's own."); return; }
            var state = RunStateOf(__instance);
            // As the screen itself reads it.
            bool victory = state?.CurrentRoom?.IsVictoryRoom ?? false;
            bool abandoned = runs.IsAbandoned;
            runs.History = null;
            Building = true;
            try
            {
#if STS2_0_115_OR_GREATER
                // OnEnded reads it from the progress before its update; a driven run's progress is not updated.
                int dreadStreak = 0;
                try { if (state != null) dreadStreak = AscensionHelper.GetDreadStreak(state); }
                catch (Exception ex) { ModEntry.Log("Game over: dread streak not read: " + ex.Message); }
                RunHistoryUtilities.CreateRunHistoryEntry(finalSave, victory, abandoned, dreadStreak, runs.NetService.Platform);
#else
                RunHistoryUtilities.CreateRunHistoryEntry(finalSave, victory, abandoned, runs.NetService.Platform);
#endif
            }
            finally { Building = false; }
            if (runs.History is not { } built)
            {
                runs.History = before;
                ModEntry.Log("Game over: the game kept no entry (the run is not in progress); the screen's entry is the game's own.");
                return;
            }
            ModEntry.Log($"Game over: the run's history entry was built for the screen (win {built.Win}, abandoned {built.WasAbandoned}, " +
                         $"killed by encounter {built.KilledByEncounter}, event {built.KilledByEvent}); no .run written.");
        }
        catch (Exception ex)
        {
            Building = false;
            if (runs.History == null) runs.History = before;
            ModEntry.LogError("Game over: the run's history entry was not built (the screen's entry is the game's own): " + ex.Message);
        }
    }
}
