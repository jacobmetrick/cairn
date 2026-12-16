using System.Reflection;
using HarmonyLib;

namespace CairnPlayback;

/// <summary>
/// Nothing leaves the machine and no run history is written while Playback drives a run (<see cref="PlaybackStatus"/>):
/// the check and a replay from Run History alike. The run loads with saving off (<see cref="SavedRun"/>), which keeps
/// <c>RunManager.OnEnded</c> from writing progress, history, metrics and stats, but its daily score upload stands
/// outside that guard and the run keeps the save's <c>DailyTime</c>: a replay of a daily tape to its end would post a
/// leaderboard score under the viewer's account (once per daily: the game posts only a player's first). So the upload
/// is skipped, and with it, should another path reach them, the run's metrics, the stats and the history write.
/// An explicit list of game methods, each patched only if this game has it (docs/research/JIANTA-REPLAY-TECHNIQUES.md
/// section 3).
/// </summary>
internal static class DrivenRunGuards
{
    private static readonly (string Type, string Method)[] Targets =
    {
        ("MegaCrit.Sts2.Core.Daily.DailyRunUtility", "UploadScore"),
        ("MegaCrit.Sts2.Core.Runs.Metrics.MetricUtilities", "UploadRunMetrics"),
        ("MegaCrit.Sts2.Core.Runs.Metrics.MetricUtilities", "UploadSettingsMetric"),
        ("MegaCrit.Sts2.Core.Runs.Metrics.MetricUtilities", "UploadAchievementMetric"),
        ("MegaCrit.Sts2.Core.Runs.Metrics.MetricUtilities", "UploadEpochMetric"),
        ("MegaCrit.Sts2.Core.Platform.StatsManager", "IncrementArchitectDamage"),
        ("MegaCrit.Sts2.Core.Platform.Steam.SteamStatsManager", "IncrementArchitectDamage"),
        ("MegaCrit.Sts2.Core.Saves.SaveManager", "SaveRunHistory"),
        // 0.43.0, for a stranger's tape (docs/SAFE-TO-OPEN.md section 6): the game reaches these only for a run it saves, or from its
        // menus and console, and a driven run is neither. Should a tape or a mod find a way, the player's own run, profile
        // and Steam account are not what it reaches.
        // SaveRun is left alone: it returns at once for a run that does not save, and the Recorder and ModStateReplay follow it.
        ("MegaCrit.Sts2.Core.Saves.SaveManager", "IncrementNumReloads"),
        ("MegaCrit.Sts2.Core.Saves.SaveManager", "DeleteCurrentRun"),
        ("MegaCrit.Sts2.Core.Saves.SaveManager", "DeleteCurrentMultiplayerRun"),
        ("MegaCrit.Sts2.Core.Saves.SaveManager", "DeleteProfile"),
        ("MegaCrit.Sts2.Core.Saves.SaveManager", "UnlockSlot"),
        ("MegaCrit.Sts2.Core.Platform.AchievementsUtil", "Revoke"),
        // The player's last fight as the game records it for its own bug reports (replays/latest.mcr): each replayed fight
        // at the player's speed wrote over it.
        ("MegaCrit.Sts2.Core.Runs.RunManager", "WriteReplay"),
    };

    /// <summary>Patches each listed method this game has, each on its own (one that fails is logged and left).</summary>
    internal static void Install(Harmony harmony)
    {
        int done = 0;
        foreach (var (type, name) in Targets)
        {
            if (AccessTools.TypeByName(type) is not { } t) { ModEntry.Log($"Driven-run guard: {type} is not in this game."); continue; }
            foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (m.Name != name || m.IsAbstract) continue;
                string prefix = m.ReturnType == typeof(void) ? nameof(VoidPrefix) : m.ReturnType == typeof(Task) ? nameof(TaskPrefix) : "";
                if (prefix.Length == 0) { ModEntry.Log($"Driven-run guard: {t.Name}.{name} returns {m.ReturnType.Name}; not guarded."); continue; }
                try
                {
                    harmony.Patch(m, prefix: new HarmonyMethod(typeof(DrivenRunGuards), prefix));
                    done++;
                }
                catch (Exception ex) { ModEntry.LogError($"Driven-run guard: {t.Name}.{name} not patched: {ex.Message}"); }
            }
        }
        ModEntry.Log($"Driven-run guards: {done} game methods skipped while Playback drives a run.");
    }

    private static bool Skip(MethodBase original)
    {
        if (!PlaybackStatus.Guarded && !GameOverHistory.Building) return false;
        ModEntry.Log($"Playback drives the run: {original.DeclaringType?.Name}.{original.Name} skipped.");
        return true;
    }

    private static bool VoidPrefix(MethodBase __originalMethod) => !Skip(__originalMethod);

    private static bool TaskPrefix(MethodBase __originalMethod, ref Task __result)
    {
        if (!Skip(__originalMethod)) return true;
        __result = Task.CompletedTask;
        return false;
    }
}
