using HarmonyLib;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;
using MegaCrit.Sts2.Core.Saves.Validation;

namespace CairnPlayback;

/// <summary>
/// Keeps a replay from the tape browser out of the player's profile (<c>progress.save</c>), ported from cairn-old-spgn
/// <c>ReplayProgress</c> (c32aeabb). A replay's run is loaded with no run save, but the game still records along the
/// way: each won fight adds to <c>encounter_stats</c> and <c>enemy_stats</c> and writes the progress file, and what is shown
/// is marked seen. So the player's progress is kept as the game serializes it when the replay starts, the progress file
/// is not written while the replay lasts, and the kept progress goes back in memory when it ends (back at the main
/// menu). The unattended check has no session; it keeps the progress from its first tape until it quits (0.43.0), so a check
/// leaves the profile as it was too.
/// </summary>
internal static class ReplayProgress
{
    internal static readonly ProgressGuard Guard = new(Capture, Restore, ModEntry.Log);

    /// <summary>The player's progress is not the replay's to write: a replay from Run History, a check, or a run Playback drives.</summary>
    internal static bool Holding => ReplaySession.Current != null || Guard.Guarding || PlaybackStatus.Guarded;

    private static string Capture() => JsonSerializationUtility.ToJson(SaveManager.Instance.Progress.ToSerializable());

    private static void Restore(string json)
    {
        var read = JsonSerializationUtility.FromJson<SerializableProgress>(json);
        if (!read.Success || read.SaveData == null)
            throw new InvalidDataException($"the kept progress could not be read back ({read.Status} {read.ErrorMessage})");
        SaveManager.Instance.Progress = ProgressState.FromSerializable(read.SaveData, new DeserializationContext());
    }
}

/// <summary>What <see cref="ReplayProgress"/> keeps and when it goes back, apart from the game.</summary>
internal sealed class ProgressGuard
{
    private readonly Func<string> _capture;
    private readonly Action<string> _restore;
    private readonly Action<string> _log;
    private string? _kept;

    internal ProgressGuard(Func<string> capture, Action<string> restore, Action<string> log)
    {
        _capture = capture;
        _restore = restore;
        _log = log;
    }

    internal bool Guarding => _kept != null;

    internal void Begin()
    {
        if (_kept != null) return;
        try { _kept = _capture(); }
        catch (Exception ex) { _log($"replay progress: could not keep the profile's progress, so the replay may change it: {ex.Message}"); }
    }

    internal void Release(string why)
    {
        if (_kept is not { } kept) return;
        _kept = null;
        try
        {
            _restore(kept);
            _log($"replay progress: the profile's progress is back as before the replay ({why}).");
        }
        catch (Exception ex) { _log($"replay progress: could not put the profile's progress back ({why}): {ex.Message}"); }
    }
}

/// <summary>The progress file is not written while a replay from the tape browser lasts.</summary>
[HarmonyPatch(typeof(ProgressSaveManager), nameof(ProgressSaveManager.SaveProgress))]
internal static class ReplayProgressSave
{
    [HarmonyPrefix]
    public static bool Prefix() => !ReplayProgress.Holding;
}

/// <summary>No achievements and no "seen" marks while a replay from the tape browser lasts (old <c>ProfileGuards</c>).</summary>
[HarmonyPatch]
internal static class ProfileGuards
{
    [HarmonyPatch(typeof(MegaCrit.Sts2.Core.Platform.AchievementsUtil), nameof(MegaCrit.Sts2.Core.Platform.AchievementsUtil.Unlock))]
    [HarmonyPrefix]
    public static bool BlockAchievements() => !ReplayProgress.Holding;

    [HarmonyPatch(typeof(SaveManager), nameof(SaveManager.MarkCardAsSeen))]
    [HarmonyPrefix]
    public static bool BlockCardSeen() => !ReplayProgress.Holding;

    [HarmonyPatch(typeof(SaveManager), nameof(SaveManager.MarkRelicAsSeen))]
    [HarmonyPrefix]
    public static bool BlockRelicSeen() => !ReplayProgress.Holding;

    [HarmonyPatch(typeof(SaveManager), nameof(SaveManager.MarkPotionAsSeen))]
    [HarmonyPrefix]
    public static bool BlockPotionSeen() => !ReplayProgress.Holding;
}
