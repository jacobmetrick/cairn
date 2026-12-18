using System.Collections;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.DevConsole;
using MegaCrit.Sts2.Core.DevConsole.ConsoleCommands;
using MegaCrit.Sts2.Core.Nodes.Debug;
using CairnPlayback.Core;

namespace CairnPlayback;

/// <summary>
/// The running game's say in <see cref="RunCommands"/>, and the last gate: while Playback holds the run, nothing reaches
/// a command through <c>DevConsole.ProcessNetCommand</c> unless it may. Both ways a tape has end there: a console record
/// (<see cref="ConsoleReplay"/>) and a co-op action (<c>ConsoleCmdGameAction</c>), be it an action record's or one inside
/// a recorded network message. A mod's own command never runs, networked or not: nothing in the game says what it touches.
/// What the player types in single player goes another way (<c>ProcessCommand</c>) and is not touched.
/// </summary>
[HarmonyPatch(typeof(DevConsole), nameof(DevConsole.ProcessNetCommand))]
internal static class ConsoleGate
{
    private static readonly FieldInfo? Commands = AccessTools.Field(typeof(DevConsole), "_commands");

    private static RunCommands.Live? Lookup(DevConsole console, string name) =>
        (Commands?.GetValue(console) as IDictionary)?[name] is AbstractConsoleCmd command
            ? new RunCommands.Live(command.GetType().Assembly == typeof(AbstractConsoleCmd).Assembly, command.IsNetworked)
            : null;

    private static readonly FieldInfo? ConsoleNode = AccessTools.Field(typeof(NDevConsole), "_instance");

    private static DevConsole? Console() => ConsoleNode?.GetValue(null) is NDevConsole node
        ? Traverse.Create(node).Field("_devConsole").GetValue() as DevConsole : null;

    /// <summary>Why a tape's command must not run in this game, or null when it may.</summary>
    internal static string? WhyNot(string? line)
    {
        try { return Console() is { } console ? WhyNot(console, line) : "the game's dev console is not available"; }
        catch (Exception ex) { return $"the game's dev console could not be asked ({ex.GetType().Name})"; }
    }

    private static string? WhyNot(DevConsole console, string? line) => RunCommands.WhyNot(line, name => Lookup(console, name));

    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    private static bool Prefix(DevConsole __instance, string inputValue, ref CmdResult __result)
    {
        if (!PlaybackStatus.Guarded && ReplayHostService.Current == null) return true;
        if (WhyNot(__instance, inputValue) is not { } why) return true;
        ModEntry.Log($"Console command `{TapeText.Plain(inputValue)}` not run: {why}.");
        __result = new CmdResult(success: false, $"Not run by Cairn Playback: {why}.");
        return false;
    }
}
