using System.Reflection;
using System.Runtime.CompilerServices;
using Cairn.Mods;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Runs;

namespace CairnRecorder;

[ModInitializer(nameof(Initialize))]
public static class ModEntry
{
    public const string HarmonyId = "cairnrecorder.CairnRecorder";
    public const string LogPrefix = "[Cairn Recorder]";

    public static void Initialize()
    {
        // First of all: on a game this build is not for, nothing is moved, patched or recorded. The message goes straight
        // to the log: Log's scrubbing asks the game for the account, and there is no account in it.
        var gate = GameGate.For(RecorderStorage.ModId);
        if (gate.Message != null) GD.PrintErr($"{LogPrefix} {gate.Message}");
        if (gate.Runs) Start();
    }

    /// <summary>A method of its own: a game this build is not for may lack what it uses, and .NET would then fail
    /// <see cref="Initialize"/> before the gate is asked.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Start()
    {
        try
        {
            try { RecorderStorage.Migrate(); }
            catch (Exception ex) { LogError($"Moving the old folder's files failed; they stay there. {ex}"); }
            RecorderConfig.Load();
            ModBuilds.StartHashing();
            if (!PatchAllOrNone()) return;
            RunManager.Instance.RunStarted += RecordingSession.OnRunStarted;
            GameExit.Watch();
            if (RecorderConfig.Current.Repack)
            {
                var names = RecorderStorage.TapeNames();
                var storage = RecorderStorage.Tapes;
                new Thread(() =>
                {
                    int n = PendingRepacks.Run(storage, names, LogError);
                    if (n > 0) Log($"Repacked {n} closed tape(s) the last launch left at quality 5.");
                }) { IsBackground = true, Name = "Cairn Recorder repack" }.Start();
            }
            // The account folder holds the Steam ID: log the path inside it only.
            Log($"Loaded {GameFacts.RecorderName} {GameFacts.RecorderVersion} on game {GameGate.RunningVersion ?? "unknown"} (.cairn {Cairn.Tape.TapeFormat.Major}.{Cairn.Tape.TapeFormat.Minor}). " +
                $"Tapes go to {RecorderStorage.Files.Label}/{RecorderStorage.TapesFolder} in the game's account folder, through {Cairn.Mods.ModFiles.Backend}. Nothing is uploaded; this mod makes no network requests.");
        }
        catch (Exception ex)
        {
            LogError($"Initialization failed; recording is off for this launch. {ex}");
        }
    }

    /// <summary>
    /// Every patch class, or none: one that throws takes off those already applied and recording stays off for this
    /// launch. Going on without it would write tapes that lack what it records, with nothing on them to say so. A patch a
    /// game version may lack says so itself (<c>Prepare</c>) and does not count as failed.
    /// </summary>
    private static bool PatchAllOrNone()
    {
        var harmony = new Harmony(HarmonyId);
        Type? at = null;
        try
        {
            foreach (var type in typeof(ModEntry).Assembly.GetTypes())
            {
                // The classes Harmony's own PatchAll takes (class- or method-level Harmony attributes).
                if (!type.IsDefined(typeof(HarmonyAttribute), false)
                    && !type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                        .Any(m => m.IsDefined(typeof(HarmonyAttribute), false)))
                    continue;
                at = type;
                harmony.CreateClassProcessor(type).Patch();
            }
            return true;
        }
        catch (Exception ex)
        {
            LogError($"{at?.Name ?? "The patches"} could not be applied, so recording is off for this launch. {ex}");
            try
            {
                harmony.UnpatchAll(HarmonyId);
                LogError($"Patches taken off again; {harmony.GetPatchedMethods().Count()} left.");
            }
            catch (Exception undo) { LogError($"Taking the applied patches off failed: {undo.Message}"); }
            return false;
        }
    }

    internal static void Log(string message) => GD.Print($"{LogPrefix} {StandIns.Scrub(message)}");

    internal static void LogError(string message) => GD.PrintErr($"{LogPrefix} {StandIns.Scrub(message)}");
}
