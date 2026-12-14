using System.Reflection;

namespace CairnRecorder;

/// <summary>
/// Cairn Playback's status, read by reflection so the Recorder needs no reference to that mod and works without it.
/// The contract:
/// <list type="bullet">
/// <item>(Cairn Playback 0.13.0) a public static bool property <c>DrivesRun</c> on <c>CairnPlayback.PlaybackStatus</c>,
/// true while Playback loads or replays a run (already true when the run's <c>RunStarted</c> fires). A run Playback
/// drives is not recorded, whatever <c>record_unsaved_runs</c> says: a replay would only record a second copy of its
/// tape, and a Back's load in place looked to the Recorder like a gap (2026-12-12: a recorded replay claimed floor 25's
/// rewards twice). The old Playback (SPGN, cairn-old-spgn) has no <c>DrivesRun</c>, so its replays, the re-records of
/// design 12.2, are recorded as before.</item>
/// <item>(Cairn Playback 0.27.0, Take over: <c>playback/docs/TAKE-OVER.md</c>) a public static event <c>HandedOff</c> of
/// type <c>Action&lt;string, byte[], byte[], long, string&gt;</c>: the replay handed its run to the player (tape file
/// name, the tape's bytes, its tail sidecar's bytes or null, the copy end: records before it describe the run so far,
/// and a reason). Raised on the game thread before the player's first own move runs, so the Recorder records that move
/// in a branched tape (format spec 5.11). The bytes are handed over: the Recorder reads nothing outside its storage.</item>
/// <item>(Cairn Playback 0.29.0, decision timing: format spec 5.13) public static properties <c>ReplayedStartTime</c>
/// (<c>long</c>, the original run's start time, Unix seconds, 0 when unknown) and <c>ReplayedTape</c> (<c>string</c>, the
/// tape's file name): written as header key 146 when a run Playback drives is recorded (<c>record_replays</c>), so a
/// re-record keeps the original run's start time beside the replay's.</item>
/// </list>
/// </summary>
internal static class PlaybackLink
{
    public const string TypeName = "CairnPlayback.PlaybackStatus";
    public const string AssemblyName = "CairnPlayback";

    // Found once, then kept; looked for again at each run start until found (mods load before any run starts).
    private static PropertyInfo? _drivesRun;
    private static Type? _type;
    private static Delegate? _subscribed;

    /// <summary>True while Playback drives the run; false when it does not, or is absent, or is the old Playback.</summary>
    public static bool DrivesRun
    {
        get
        {
            try { return Property() is { } p && p.GetValue(null) is true; }
            catch (Exception ex) when (ex is TargetInvocationException or MethodAccessException or InvalidOperationException) { return false; }
        }
    }

    /// <summary>
    /// Listens to Playback's <c>HandedOff</c> once it is loaded (called at each run start until it is). False when
    /// Playback is absent or has no such event (before 0.27.0); true once subscribed.
    /// </summary>
    public static bool ListenForHandOffs(Action<string, byte[], byte[]?, long, string> handler)
    {
        if (_subscribed != null) return true;
        try
        {
            var ev = StatusType()?.GetEvent("HandedOff", BindingFlags.Public | BindingFlags.Static);
            if (ev?.EventHandlerType != typeof(Action<string, byte[], byte[], long, string>)) return false;
            ev.AddEventHandler(null, handler);
            _subscribed = handler;
            return true;
        }
        catch (Exception ex) when (ex is TargetInvocationException or MethodAccessException or InvalidOperationException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>The run Playback drives: its original start time and tape name, or null (absent, older, or not driving).</summary>
    public static (long StartTime, string? Tape)? Replayed
    {
        get
        {
            try
            {
                if (!DrivesRun || StatusType() is not { } t) return null;
                var start = t.GetProperty("ReplayedStartTime", BindingFlags.Public | BindingFlags.Static);
                var tape = t.GetProperty("ReplayedTape", BindingFlags.Public | BindingFlags.Static);
                if (start?.PropertyType != typeof(long)) return null;
                long s = (long)start.GetValue(null)!;
                string? name = tape?.PropertyType == typeof(string) ? tape.GetValue(null) as string : null;
                return s > 0 || name != null ? (s, name) : null;
            }
            catch (Exception ex) when (ex is TargetInvocationException or MethodAccessException or InvalidOperationException) { return null; }
        }
    }

    private static Type? StatusType()
    {
        if (_type != null) return _type;
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.GetName().Name != AssemblyName) continue;
            if (assembly.GetType(TypeName, throwOnError: false) is { } t) { _type = t; break; }
        }
        return _type;
    }

    private static PropertyInfo? Property()
    {
        if (_drivesRun != null) return _drivesRun;
        var p = StatusType()?.GetProperty("DrivesRun", BindingFlags.Public | BindingFlags.Static);
        if (p != null && p.PropertyType == typeof(bool) && p.GetMethod != null) _drivesRun = p;
        return _drivesRun;
    }

    /// <summary>
    /// Whether a hand-off starts a branched recording: recording is on, so is recording a taken-over run (record_take_over), and no session is open (a <c>record_replays</c>
    /// re-record already records the run; a second tape of it would be a copy).
    /// </summary>
    public static bool BranchOnHandOff(bool enabled, bool recordTakeOver, bool sessionOpen) => enabled && recordTakeOver && !sessionOpen;
}
