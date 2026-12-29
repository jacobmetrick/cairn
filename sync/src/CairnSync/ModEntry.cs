using System.Runtime.CompilerServices;
using Cairn.Mods;
using Godot;
using MegaCrit.Sts2.Core.Modding;

namespace CairnSync;

[ModInitializer(nameof(Initialize))]
public static class ModEntry
{
    public const string LogPrefix = "[Cairn Sync]";

    public static void Initialize()
    {
        // First of all: on a game this build is not for, nothing is opened, patched or sent.
        var gate = GameGate.For(SyncStorage.ModId);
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
            // At load, not when it is first needed: Playback reads this storage, and whoever opens it first in a launch empties its scratch
            // folder (src/CLAUDE.md, "SiblingStorage").
            var files = SyncStorage.Files;
            SyncConfig.Load();
            TextsInGame.Start(() => SyncConfig.Current.KeepEnglish);
            Log($"Loaded {typeof(ModEntry).Assembly.GetName().Version?.ToString(3)} on game {GameGate.RunningVersion ?? "unknown"}. " +
                $"Files are in {files.Label} in the game's account folder, through {ModFiles.Backend}. No server is connected, so nothing is sent.");
        }
        catch (Exception ex)
        {
            LogError($"Initialization failed; nothing is synced in this launch. {ex.GetType().Name}: {ex.Message}");
        }
    }

    internal static void Log(string message) => GD.Print($"{LogPrefix} {message}");

    internal static void LogError(string message) => GD.PrintErr($"{LogPrefix} {message}");
}
