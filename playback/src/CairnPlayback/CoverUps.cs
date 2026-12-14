using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;
using MegaCrit.Sts2.Core.Settings;

namespace CairnPlayback;

/// <summary>True while Playback drives a run it loaded (a seek, and later its replay).</summary>
public static class PlaybackStatus
{
    internal static bool Driving { get; set; }

    /// <summary>
    /// The Recorder's contract (its <c>PlaybackLink</c>, by reflection): true while Playback loads or replays a run, set
    /// before the run's <c>RunStarted</c>. The Recorder records nothing then. Keep the name and type.
    /// </summary>
    public static bool DrivesRun => Driving;

    /// <summary>
    /// The Recorder's contract (its <c>PlaybackLink</c>, by reflection; Cairn Recorder 1.19.0): the start time of the run
    /// the tape Playback drives is of, Unix seconds (header key 146 key 1, else run params key 9; 0 when unknown), and
    /// that tape's file name. Set before the run's <c>RunStarted</c>, kept until the next replay. A recording of a run
    /// Playback drives (a re-record) writes them as header key 146, so the original start is kept beside the replay's
    /// (format spec 5.13). Keep the names and types.
    /// </summary>
    public static long ReplayedStartTime { get; private set; }

    /// <summary>See <see cref="ReplayedStartTime"/>.</summary>
    public static string? ReplayedTape { get; private set; }

    internal static void SetReplayed(Cairn.Tape.CborValue header, string tapeName)
    {
        ReplayedStartTime = Cairn.Tape.ReplayedRun.OriginalStartTime(header);
        ReplayedTape = tapeName;
    }

    /// <summary>
    /// The run was handed to the player (Take over, docs/TAKE-OVER.md): Playback no longer drives it, but it is still a
    /// replayed run, so <see cref="DrivenRunGuards"/> and the profile guard hold until the main menu.
    /// </summary>
    internal static bool TakenOver { get; set; }

    /// <summary>The driven-run guards hold: Playback drives the run, or drove it and handed it over.</summary>
    internal static bool Guarded => Driving || TakenOver;

    /// <summary>
    /// The Recorder's contract (its <c>PlaybackLink</c>, by reflection; Cairn Recorder 1.15.0): the replay handed its run to
    /// the player. Arguments: the tape's file name, the tape's bytes, its tail sidecar's bytes or null, the copy end (the
    /// tape's records before it describe the run so far; format spec 5.11) and the reason. Raised on the game thread
    /// before the player's first own move runs. Keep the name and the type.
    /// </summary>
    public static event Action<string, byte[], byte[]?, long, string>? HandedOff;

    /// <summary>Someone listens to <see cref="HandedOff"/> (the Recorder is loaded and enabled to branch).</summary>
    internal static bool Recorded => HandedOff != null;

    internal static int RaiseHandedOff(string name, byte[] file, byte[]? tail, long copyEnd, string reason)
    {
        int heard = 0;
        foreach (var handler in HandedOff?.GetInvocationList() ?? Array.Empty<Delegate>())
        {
            try { ((Action<string, byte[], byte[]?, long, string>)handler)(name, file, tail, copyEnd, reason); heard++; }
            catch (Exception ex) { ModEntry.LogError($"A hand-off listener failed: {ex}"); }
        }
        return heard;
    }
}

/// <summary>
/// The game's speed while a seek loads its room: fast mode Instant (<c>Cmd.Wait</c> and the other waits return at
/// once; timing and effects only, never game logic or a random draw), game time x25 and an uncapped frame rate, as the
/// old Playback's unattended fast-forward (cairn-old-spgn <c>FastSeek</c>). The player's settings come back when the
/// seek ends, however it ends; should the game save its preferences meanwhile, it saves the player's own fast mode
/// (<see cref="PrefsGuard"/>).
/// </summary>
internal sealed class SeekSpeed : IDisposable
{
    public const double TimeScale = 25;

    public static SeekSpeed? Current { get; private set; }

    private readonly FastModeType _fastMode;
    private readonly double _timeScale;
    private readonly int _maxFps;
    private readonly DisplayServer.VSyncMode? _vsync;

    public FastModeType PlayersFastMode => _fastMode;

    public SeekSpeed()
    {
        Current?.Dispose();
        _fastMode = SaveManager.Instance.PrefsSave.FastMode;
        _timeScale = Engine.TimeScale;
        _maxFps = Engine.MaxFps;
        Current = this;
        SaveManager.Instance.PrefsSave.FastMode = FastModeType.Instant;
        Engine.TimeScale = TimeScale;
        Engine.MaxFps = 0;
        // Vsync off too, as the old FastSeek did (cairn-old-spgn 0.9.4, "frame rate uncapped and vsync off"): with the
        // game's default (Adaptive) or On, each frame of a fast-forward in a window waits for the monitor's refresh. A
        // headless game has no vsync; there the call does nothing.
        try
        {
            _vsync = DisplayServer.WindowGetVsyncMode();
            if (_vsync != DisplayServer.VSyncMode.Disabled) DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        }
        catch (Exception) { _vsync = null; }
    }

    public void Dispose()
    {
        if (Current != this) return;
        Current = null;
        SaveManager.Instance.PrefsSave.FastMode = _fastMode;
        Engine.TimeScale = _timeScale;
        Engine.MaxFps = _maxFps;
        try
        {
            if (_vsync is { } v && v != DisplayServer.VSyncMode.Disabled) DisplayServer.WindowSetVsyncMode(v);
        }
        catch (Exception) { }
    }
}

/// <summary>Saves the player's own fast mode, never a seek's Instant, if the game writes its preferences during a seek.</summary>
[HarmonyPatch(typeof(PrefsSaveManager), nameof(PrefsSaveManager.SavePrefs))]
internal static class PrefsGuard
{
    [HarmonyPrefix]
    public static void Prefix(PrefsSaveManager __instance, out FastModeType? __state)
    {
        __state = null;
        if (SeekSpeed.Current is not { } seek) return;
        __state = __instance.Prefs.FastMode;
        __instance.Prefs.FastMode = seek.PlayersFastMode;
    }

    [HarmonyPostfix]
    public static void Postfix(PrefsSaveManager __instance, FastModeType? __state)
    {
        if (__state is { } during) __instance.Prefs.FastMode = during;
    }
}

/// <summary>
/// Tutorial popups (FTUE) do not show while Playback drives a run: every popup counts as seen (the game takes its own
/// "seen" path, with no list of popups), and nothing is written to the profile. Popups change no run state and draw no
/// random numbers. A popup waiting for a click would stop a headless check. Ported from cairn-old-spgn
/// <c>TutorialPopups</c>.
/// </summary>
[HarmonyPatch(typeof(SaveManager), nameof(SaveManager.SeenFtue))]
internal static class TutorialPopups
{
    private static bool Prefix(ref bool __result)
    {
        if (!PlaybackStatus.Driving) return true;
        __result = true;
        return false;
    }
}


/// <summary>
/// The main menu's settle before a check's first seek. The game goes on loading its common assets for about 3 s after
/// the main menu shows (<c>PreloadManager</c>'s "Common" set; its loads finish on worker threads after the task that
/// starts them returns, so there is nothing to wait on). A seek started at once would share the machine with that
/// load and time the game's start-up too. A player picks a tape some seconds after the menu is up, so the first seek of
/// a launch waits <see cref="DefaultSeconds"/> (<c>--cairn-check-settle=SECONDS</c>) after the main menu is ready.
/// </summary>
internal static class MenuSettle
{
    public const double DefaultSeconds = 6;
    public const string Argument = "--cairn-check-settle";
    private static bool _settled;

    public static double Seconds =>
        OS.GetCmdlineArgs().Concat(OS.GetCmdlineUserArgs())
            .Where(a => a.StartsWith(Argument + "=", StringComparison.Ordinal))
            .Select(a => double.TryParse(a[(Argument.Length + 1)..], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double s) ? s : (double?)null)
            .FirstOrDefault(s => s != null) ?? DefaultSeconds;

    /// <summary>Once per launch, on the main thread: waits <see cref="Seconds"/> at the main menu; returns the seconds waited.</summary>
    public static async Task<double> WaitOnceAsync()
    {
        if (_settled) return 0;
        _settled = true;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var tree = (SceneTree)Engine.GetMainLoop();
        double wait = Seconds;
        while (sw.Elapsed.TotalSeconds < wait) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        return sw.Elapsed.TotalSeconds;
    }
}
