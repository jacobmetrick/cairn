using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves.Runs;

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
        if (LayoutFight(rm, fight) is { } inLayout)
        {
            await EnterLayoutFightAsync(rm, inLayout);
            return;
        }
        await (Task)EnterInternal!.Invoke(rm, new object[] { fight, false })!;
    }

    // ---- A combat-layout event's fight (0.21.0, Cairn Recorder 1.11.0) ----
    //
    // An event with a combat layout (its monsters on screen during the event) makes its fight's combat state, monsters
    // and their HP rolls included, as it is entered (EventCombatSynchronizer.InitializeForEvent), and its fight is a
    // CombatRoom over that same state with ShouldCreateCombat false: no monsters are made at the fight's start. The
    // event entered again above has made them again, from the checkpoint's RNG (the Recorder puts the streams those
    // rolls moved back to before them), so the fight is entered as the game entered it: over the event's combat state.
    // The room the save describes would make a second set of monsters and roll their HP again. The only screen
    // difference: the event entered as the base has no screen, so the fight's combat screen is made here as an active
    // fight's (the game's own call when a fight makes its monsters), and its switch from the event's screen is skipped.

    private static readonly FieldInfo? CombatSync = AccessTools.Field(typeof(EventSynchronizer), "_combatSynchronizer");

    /// <summary>True while the combat screen made for a combat-layout event's fight is already an active fight's:
    /// the room's switch from the event's screen (<c>NCombatRoom.TransitionToActiveCombat</c>) is then skipped.</summary>
    internal static bool LayoutScreenMade { get; private set; }

    /// <summary>The fight as the game builds it over the event's combat state, when the event entered again made one
    /// (a combat-layout event); else null and the save's room is entered as it is.</summary>
    private static CombatRoom? LayoutFight(RunManager rm, CombatRoom fight)
    {
        if (CombatSync?.GetValue(rm.EventSynchronizer) is not EventCombatSynchronizer sync || sync.CombatStateForLayout is not { Encounter: { } encounter } state)
            return null;
        if (encounter.Id != fight.Encounter.Id)
        {
            ModEntry.LogError($"An event fight's checkpoint loads into a combat-layout event whose encounter is {encounter.Id}, the save's {fight.Encounter.Id}: the save's room is entered.");
            return null;
        }
        var room = new CombatRoom(state)
        {
            ShouldCreateCombat = false,
            ShouldResumeParentEventAfterCombat = fight.ShouldResumeParentEventAfterCombat,
            ParentEventId = fight.ParentEventId,
        };
        foreach (var (player, rewards) in fight.ExtraRewards)
            foreach (var reward in rewards) room.AddExtraReward(player, reward);
        var custom = fight.Encounter.SaveCustomState();
        if (custom.Count > 0) encounter.LoadCustomState(custom);
        ModEntry.Log($"Event fight checkpoint: a combat-layout event's fight ({encounter.Id}) is entered over the event's combat state ({state.Enemies.Count()} enemies).");
        return room;
    }

    private static async Task EnterLayoutFightAsync(RunManager rm, CombatRoom room)
    {
        if (NRun.Instance != null)
        {
            await PreloadManager.LoadRoomCombatAssets(room.Encounter, room.CombatState.RunState ?? rm.DebugOnlyGetState()!);
            if (NRun.Instance is { } run)
            {
                run.SetCurrentRoom(NCombatRoom.Create(room, CombatRoomMode.ActiveCombat));
                LayoutScreenMade = true;
            }
        }
        try { await (Task)EnterInternal!.Invoke(rm, new object[] { room, false })!; }
        finally { LayoutScreenMade = false; }
    }
}

/// <summary>
/// The end of a combat-layout event's fight (point 2) loads through the game's own load, which enters the event again
/// as the room stack's base (<c>RunManager.EnterMapPointInternal</c>); the event's entry makes its fight's combat state
/// and monsters again (<c>EventCombatSynchronizer.InitializeForEvent</c>), rolling their HP from the run's RNG, which in
/// a fight end's save already stands after the fight. The recording rolled them once, at the event's start, so the
/// run's RNG is put back to the save's after those rolls (0.21.0; before, a Back from the next floor to Punch Off's
/// rewards parted from the tape at the next room: Niche 2 ahead, TP82NXS6L4Y2 floor 16).
/// </summary>
[HarmonyPatch(typeof(EventCombatSynchronizer), nameof(EventCombatSynchronizer.InitializeForEvent))]
internal static class FightEndLayoutRolls
{
    private static void Prefix(out SerializableRunRngSet? __state) =>
        __state = EventFightLoad.LoadingFightEnd ? RunManager.Instance.DebugOnlyGetState()?.Rng.ToSerializable() : null;

    private static void Postfix(EventCombatSynchronizer __instance, SerializableRunRngSet? __state)
    {
        if (__state == null || __instance.CombatStateForLayout == null || RunManager.Instance.DebugOnlyGetState() is not { } state) return;
        state.Rng.LoadFromSerializable(__state);
        ModEntry.Log("Event fight end: the combat-layout event entered again under its fight made its monsters again; the run's RNG is put back to the save's.");
    }
}

/// <summary>The combat screen of a combat-layout event's fight loaded by its checkpoint is made active already
/// (<see cref="EventFightLoad"/>): the game's switch of the event's screen into an active fight is not wanted.</summary>
[HarmonyPatch(typeof(NCombatRoom), nameof(NCombatRoom.TransitionToActiveCombat))]
internal static class LayoutFightScreen
{
    private static bool Prefix(NCombatRoom __instance) =>
        !(EventFightLoad.LayoutScreenMade && __instance.Mode == CombatRoomMode.ActiveCombat);
}
