using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using CairnPlayback.Core;

namespace CairnPlayback;

/// <summary>
/// A combat without rewards (a fight an event starts and resumes after, <c>EnterCombatWithoutExitingEvent</c>) ends in
/// the order the recording's game ended it. <c>NCombatUi.OnCombatWon</c> runs <c>ProceedWithoutRewards</c>:
/// <c>Cmd.Wait(1f)</c>, then the room proceeds (the event resumes and <c>CombatManager.Reset</c> drops the combat).
/// Under Normal or Fast speed that wait lets <c>EndCombatInternal</c> finish first: <c>CombatEnded</c> is raised and the
/// turn loop that ended the fight goes on to <c>SwitchSides</c>, which (a fight won at an enemy turn's end) increments
/// the players' turn numbers. <c>Cmd.Wait</c> returns at once under Instant fast mode or <c>NonInteractiveMode</c>, as in
/// a fast-forward or a headless check, so the room proceeds inside <c>CombatWon</c>: no <c>CombatEnded</c>, no
/// <c>SwitchSides</c>, and the turn number stays one low in every later state checksum until the next fight
/// (9LJM56441HVB #2073: recorded 4, replayed 3; confirmed in the decompiled v0.114.0 code and by the replay's state dump).
/// So in a replay whose game would skip that wait, the room proceeds a frame later, after the combat's end has run,
/// (The old Playback skipped this when the tape said the recording's game was itself at Instant, decision timing key
/// 28; the new Recorder does not write decision timing yet.) Ported from cairn-old-spgn <c>CombatEndOrder.cs</c> (c32aeabb).
/// </summary>
[HarmonyPatch(typeof(NCombatUi), nameof(NCombatUi.ProceedWithoutRewards))]
internal static class ProceedAfterCombatEnds
{
    private static readonly AccessTools.FieldRef<NCombatUi, CancellationTokenSource> Cts =
        AccessTools.FieldRefAccess<NCombatUi, CancellationTokenSource>("_cts");

    [HarmonyPrefix]
    public static bool Prefix(NCombatUi __instance, ref Task __result)
    {
        var replay = ReplayController.Active;
        if (replay == null) return true;
        bool liveSkipsWait = NonInteractiveMode.IsActive || SaveManager.Instance.PrefsSave.FastMode == FastModeType.Instant;
        if (!liveSkipsWait) return true;
        __result = ProceedNextFrame(Cts(__instance).Token);
        return false;
    }

    private static async Task ProceedNextFrame(CancellationToken ct)
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        ct.ThrowIfCancellationRequested();
        await RunManager.Instance.ProceedFromTerminalRewardsScreenAsync();
    }
}

