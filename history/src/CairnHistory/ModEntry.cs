using System.Runtime.CompilerServices;
using Cairn.Mods;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;

namespace CairnHistory;

[ModInitializer(nameof(Initialize))]
public static class ModEntry
{
    public const string HarmonyId = "cairnhistory.CairnHistory";
    public const string LogPrefix = "[Cairn History]";

    public static void Initialize()
    {
        // First of all: on a game this build is not for, nothing is opened or patched.
        var gate = GameGate.For(HistoryStorage.ModId);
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
            // At load, not when it is first needed: whoever opens a mod's storage first in a launch empties its scratch folder (src/CLAUDE.md, "SiblingStorage").
            var files = HistoryStorage.Files;
            HistoryConfig.Load();
            TextsInGame.Start(() => HistoryConfig.Current.KeepEnglish);
            string version = typeof(ModEntry).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
            var harmony = new Harmony(HarmonyId);
            foreach (var type in GamePatches.Of(typeof(ModEntry).Assembly)) harmony.CreateClassProcessor(type).Patch();
            Log($"Loaded {version} on game {GameGate.RunningVersion ?? "unknown"}. Files are in {files.Label} in the game's account folder, through {ModFiles.Backend}.");
        }
        catch (Exception ex)
        {
            LogError($"Initialization failed; the game's own Run History is unaffected. {ex.GetType().Name}: {ex.Message}");
        }
    }

    internal static void Log(string message) => GD.Print($"{LogPrefix} {message}");

    internal static void LogError(string message) => GD.PrintErr($"{LogPrefix} {message}");
}
