using System.Runtime.CompilerServices;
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

    /// <summary>False when this copy does not run on this game (<see cref="Cairn.Mods.GameGate"/>): nothing is patched then.</summary>
    public static bool Enabled { get; private set; }

    public static void Initialize()
    {
        var gate = Cairn.Mods.GameGate.For(PlaybackStorage.ModId);
        if (gate.Message != null) LogError(gate.Message);
        if (gate.Runs) Start();
    }

    /// <summary>A method of its own: a game this build is not for may lack what it uses, and .NET would then fail
    /// <see cref="Initialize"/> before the gate is asked.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Start()
    {
        var harmony = new Harmony(HarmonyId);
        PatchEach(harmony);
        // Each on its own, failing safe (Run History stays the game's own where one does not apply).
        RunHistoryTapes.Install(harmony);
        DrivenRunGuards.Install(harmony);
        Enabled = true;
        try { PlaybackStorage.Migrate(); }
        catch (Exception ex) { LogError($"Moving the old folder's tapes failed; they stay there. {ex}"); }
        Log($"{BuildLabel}.x loaded on game {GameBuild.RunningVersion ?? "unknown"}.");
    }

    /// <summary>
    /// Harmony's <c>PatchAll</c>, one patch class at a time (0.25.2). <c>PatchAll</c> stops at the first class whose
    /// target the game lacks (a private method renamed in a patch release), so every class after it went unpatched.
    /// Here such a class is logged and left out, and the rest are patched. A class names one target, or several that
    /// stand or fall together: the guards on private methods are classes of their own (<c>ReplayInputGuardChest</c> …).
    /// </summary>
    private static void PatchEach(Harmony harmony)
    {
        int failed = 0;
        foreach (var type in AccessTools.GetTypesFromAssembly(typeof(ModEntry).Assembly))
        {
            // Only patch classes, as PatchAll takes them: Harmony would otherwise run a plain class's own Prepare or
            // Cleanup method as a patch's (ReplayController.Prepare).
            if (!type.IsDefined(typeof(HarmonyAttribute), false)
                && !type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
                        | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
                    .Any(m => m.IsDefined(typeof(HarmonyAttribute), false)))
                continue;
            try { harmony.CreateClassProcessor(type).Patch(); }
            catch (Exception ex)
            {
                failed++;
                LogError($"{type.Name} not patched, so that part of Playback is off: {(ex.InnerException ?? ex).Message}");
            }
        }
        if (failed > 0) LogError($"{failed} patch class(es) could not be applied on game {GameBuild.RunningVersion}; the rest are on.");
        Log($"Patched {harmony.GetPatchedMethods().Count()} game methods ({failed} patch class(es) left out).");
    }

    internal static void Log(string message) => GD.Print($"{LogPrefix} {message}");

    internal static void LogError(string message) => GD.PrintErr($"{LogPrefix} {message}");
}
