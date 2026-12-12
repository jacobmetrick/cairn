using System.Reflection;

namespace CairnRecorder;

/// <summary>
/// Whether Cairn Playback drives the run now, read by reflection so the Recorder needs no reference to that mod and works
/// without it. The contract (Cairn Playback 0.13.0): a public static bool property <c>DrivesRun</c> on
/// <c>CairnPlayback.PlaybackStatus</c>, true while Playback loads or replays a run (already true when the run's
/// <c>RunStarted</c> fires). A run Playback drives is not recorded, whatever <c>record_unsaved_runs</c> says: a replay
/// would only record a second copy of its tape, and a Back's load in place looked to the Recorder like a gap (2026-12-12:
/// a recorded replay claimed floor 25's rewards twice). The old Playback (SPGN, cairn-old-spgn) has no <c>DrivesRun</c>,
/// so its replays, the re-records of design 12.2, are recorded as before. Taking over a replay (the old world's
/// <c>HandedOff</c>) is for later.
/// </summary>
internal static class PlaybackLink
{
    public const string TypeName = "CairnPlayback.PlaybackStatus";
    public const string AssemblyName = "CairnPlayback";

    // Found once, then kept; looked for again at each run start until found (mods load before any run starts).
    private static PropertyInfo? _drivesRun;

    /// <summary>True while Playback drives the run; false when it does not, or is absent, or is the old Playback.</summary>
    public static bool DrivesRun
    {
        get
        {
            try { return Property() is { } p && p.GetValue(null) is true; }
            catch (Exception ex) when (ex is TargetInvocationException or MethodAccessException or InvalidOperationException) { return false; }
        }
    }

    private static PropertyInfo? Property()
    {
        if (_drivesRun != null) return _drivesRun;
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.GetName().Name != AssemblyName) continue;
            var type = assembly.GetType(TypeName, throwOnError: false);
            var p = type?.GetProperty("DrivesRun", BindingFlags.Public | BindingFlags.Static);
            if (p != null && p.PropertyType == typeof(bool) && p.GetMethod != null) { _drivesRun = p; break; }
        }
        return _drivesRun;
    }
}
