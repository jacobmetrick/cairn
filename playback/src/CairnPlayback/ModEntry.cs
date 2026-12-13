using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;

namespace CairnPlayback;

/// <summary>
/// Cairn Playback for `.cairn` tapes (jacobmetrick/cairn). This first part opens a tape, builds its index and seeks to
/// any room by loading that room's checkpoint save (design 11.3 step 3); replaying the records after the seek comes
/// next. The only way in today is the unattended check (<see cref="CheckRun"/>).
/// </summary>
[ModInitializer(nameof(Initialize))]
public static class ModEntry
{
    public const string HarmonyId = "cairn.CairnPlayback";
    public const string LogPrefix = "[Cairn Playback]";

    public static string BuildLabel =>
        $"{typeof(ModEntry).Assembly.GetName().Version?.ToString(3)} for game v{GameBuild.Target}";

    /// <summary>False when the running game is not the build this copy was compiled for: nothing is patched then.</summary>
    public static bool Enabled { get; private set; }

    public static void Initialize()
    {
        string running = GameBuild.RunningVersion ?? "unknown";
        if (!GameBuild.Matches(GameBuild.RunningVersion))
        {
            LogError($"{BuildLabel}.x, but this game is {running}. Not loaded: install the Cairn Playback build for {running}.");
            return;
        }
        var harmony = new Harmony(HarmonyId);
        harmony.PatchAll(typeof(ModEntry).Assembly);
        // Each on its own, failing safe (Run History stays the game's own where one does not apply).
        RunHistoryTapes.Install(harmony);
        DrivenRunGuards.Install(harmony);
        Enabled = true;
        try { PlaybackStorage.Migrate(); }
        catch (Exception ex) { LogError($"Moving the old folder's tapes failed; they stay there. {ex}"); }
        Log($"{BuildLabel}.x loaded on game {running}.");
    }

    internal static void Log(string message) => GD.Print($"{LogPrefix} {message}");

    internal static void LogError(string message) => GD.PrintErr($"{LogPrefix} {message}");
}
