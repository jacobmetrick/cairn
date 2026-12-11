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
        try
        {
            RecorderConfig.Load();
            ModBuilds.StartHashing();
            new Harmony(HarmonyId).PatchAll(typeof(ModEntry).Assembly);
            RunManager.Instance.RunStarted += RecordingSession.OnRunStarted;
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
            Log($"Loaded {GameFacts.RecorderName} {GameFacts.RecorderVersion} (.cairn {Cairn.Tape.TapeFormat.Major}.{Cairn.Tape.TapeFormat.Minor}). " +
                $"Tapes go to mod_data/{RecorderStorage.ModId}/tapes in the game's account folder. Nothing is uploaded; this mod makes no network requests.");
        }
        catch (Exception ex)
        {
            LogError($"Initialization failed; recording is off for this launch. {ex}");
        }
    }

    internal static void Log(string message) => GD.Print($"{LogPrefix} {message}");

    internal static void LogError(string message) => GD.PrintErr($"{LogPrefix} {message}");
}
