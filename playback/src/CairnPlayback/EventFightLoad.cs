using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace CairnPlayback;

/// <summary>
/// The load of an event fight's start (Checkpoint point 4, Cairn Recorder 1.10.0; format spec 5.4): the save's
/// pre-finished room is the event's fight, not finished. The game's load (<c>RunManager.EnterMapPointInternal</c>)
/// rebuilds the event under a fight only when the fight is finished (its reward screen); an unfinished one it would
/// enter alone, as a map room, and after it the event would not go on. So while such a checkpoint loads, its
/// <c>EnterRoom</c> does what the game does for a finished one, with the fight started: the event entered again as the
/// base of the room stack (<c>isRestoringRoomStackBase</c>: no screen, no room hooks), then the fight entered on top of
/// it as <c>EnterRoomWithoutExitingCurrentRoom</c> entered it in the recording, its hooks and all.
/// </summary>
[HarmonyPatch(typeof(RunManager), nameof(RunManager.EnterRoom))]
internal static class EventFightLoad
{
    /// <summary>Set by <see cref="CheckpointLoad"/> while an event fight's checkpoint loads.</summary>
    public static bool Loading { get; set; }

    /// <summary>The event is being entered again under its fight: the game's <c>RoomEntered</c> it raises is the load's,
    /// not the recording's (the recording entered the event once, before the checkpoint), and a replay ignores it.</summary>
    public static bool RestoringBase { get; private set; }

    /// <summary>Set by <see cref="CheckpointLoad"/> while an event fight's end loads (point 2 whose fight has the event as
    /// its parent, 0.20.0): the game's own load (<c>EnterMapPointInternal</c>) enters the event again as the room stack's
    /// base, then the finished fight on top, and a fight with no rewards goes on into the event inside the load.</summary>
    public static bool LoadingFightEnd { get; set; }

    /// <summary>The room just entered is the event put back under its fight by a load (point 4 here, or the game's own
    /// load of an event fight's end): its <c>RoomEntered</c> is the load's, not the recording's, and a replay ignores it.</summary>
    public static bool EnteringBase =>
        RestoringBase || LoadingFightEnd && RunManager.Instance.DebugOnlyGetState() is { CurrentRoom: EventRoom, CurrentRoomCount: 1 };

    private static readonly MethodInfo? EnterInternal = AccessTools.Method(typeof(RunManager), "EnterRoomInternal");
    private static readonly MethodInfo? ExitRooms = AccessTools.Method(typeof(RunManager), "ExitCurrentRooms");

    [HarmonyPrefix]
    private static bool Prefix(RunManager __instance, AbstractRoom room, ref Task __result)
    {
        if (!Loading || room is not CombatRoom { ParentEventId: { } eventId, IsPreFinished: false } fight) return true;
        if (EnterInternal == null || ExitRooms == null)
        {
            ModEntry.LogError("An event fight's checkpoint loads, but this game has no RunManager.EnterRoomInternal or ExitCurrentRooms: the fight is entered alone.");
            return true;
        }
        __result = EnterAsync(__instance, fight, eventId);
        return false;
    }

    private static async Task EnterAsync(RunManager rm, CombatRoom fight, ModelId eventId)
    {
        await (Task)ExitRooms!.Invoke(rm, null)!;
        RestoringBase = true;
        try { await (Task)EnterInternal!.Invoke(rm, new object[] { new EventRoom(ModelDb.GetById<EventModel>(eventId)), true })!; }
        finally { RestoringBase = false; }
        await (Task)EnterInternal!.Invoke(rm, new object[] { fight, false })!;
    }
}
