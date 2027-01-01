using System.Reflection;
using CairnPlayback.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Runs;

namespace CairnPlayback;

/// <summary>
/// Co-op: the place of what the game queues by itself among the players' actions (0.39.1). An action that resumes after its
/// player's choice, and the watched player's hook actions, get the next action ID, and the game runs waiting actions lowest
/// ID first. A player can queue cards while a teammate's action resolves; the tape has each card where it ran, after such a
/// resume, though it was queued before it and has the lower ID. Given to the game at once, the resume took that ID and ran
/// first. So while the next ID belongs to an action that comes later on the tape, it is held, and given to the game right
/// after that action is queued. And with two players choosing at once, a resume is held while the tape has another player's
/// first (0.40.1): the watched player's own card resumed at once, where the replay waited between the two choices.
/// </summary>
internal static class ResumeOrder
{
    private const double GiveUpSeconds = 5;
    private const int LookAhead = 60;

    private sealed record Item(string What, ulong Owner, bool IsResume, MethodInfo Call, object Argument);

    private static readonly List<Item> Held = new();
    /// <summary>When the replay came to the action the first one waits for; 0 before that.</summary>
    private static ulong _since;
    /// <summary>The one call let through: a hook released can ask and resume inside its own call, which is judged anew.</summary>
    private static bool _pass;
    /// <summary>The resume records whose resume the game has already.</summary>
    private static readonly HashSet<int> Done = new();
    /// <summary>The replay's step when this began or a Back last moved it: resumes before it are over. -1: the next step seen.</summary>
    private static int _from = -1;

    /// <summary>The player's resumes held for an action still to be queued: that action is not to wait for them.</summary>
    internal static int HeldOf(ReplayController c, ulong owner) => Held.Count(h => h.IsResume && h.Owner == owner && (LaterOwner(c, h) ?? FinishedFirst(c, h)) != null);

    internal static bool AnyHeld => Held.Count > 0;

    internal static void Reset()
    {
        Held.Clear();
        Done.Clear();
        RecordedIds.Last = null;
        _from = -1;
        _since = 0;
        _pass = false;
    }

    /// <summary>False when the resume of action <paramref name="id"/> is held.</summary>
    internal static bool Allow(uint id, MethodBase call) =>
        Allow(() => new Item($"The resume of action {id}",
            GameQueues.QueuedActions().Append(RunManager.Instance.ActionExecutor.CurrentlyRunningAction).FirstOrDefault(a => a?.Id == id)?.OwnerId ?? 0,
            true, (MethodInfo)call, id));

    /// <summary>False when the hook action is held.</summary>
    internal static bool Allow(GenericHookGameAction hook, MethodBase call) =>
        Allow(() => new Item($"Hook action {hook.HookId}", hook.OwnerId, false, (MethodInfo)call, hook));

    private static bool Allow(Func<Item> item)
    {
        if (_pass)
        {
            _pass = false;
            return true;
        }
        if (ReplayHostService.Current == null || ReplayController.Active is not { } c) return true;
        var it = item();
        if (WaitsFor(c, it) is { } first)
        {
            Held.Add(it);
            c.Log.Line($"{it.What} waits for #{first}, which came before it.");
            return false;
        }
        Passed(c, it);
        return true;
    }

    /// <summary>The record <paramref name="item"/> has to wait for, or null when it can go now.</summary>
    private static int? WaitsFor(ReplayController c, Item item) =>
        LaterOwner(c, item) ?? (item.IsResume ? FinishedFirst(c, item) ?? EarlierResume(c, item) : ResumeBeforeHook(c, item));

    /// <summary>Another action's resume that took its ID before this hook action did (<see cref="ReplayScript.ResumeBeforeHook"/>).
    /// An action gets a new ID as it resumes, so one the game still has under its first ID has not.</summary>
    private static int? ResumeBeforeHook(ReplayController c, Item item) => item.Argument is GenericHookGameAction hook
        ? c.Script.ResumeBeforeHook(RunManager.Instance.ActionQueueSet.NextActionId, c.Cursor, item.Owner, hook.HookId, id => RecordedIds.Live(id) != null) : null;

    private static void Passed(ReplayController c, Item item)
    {
        if (!item.IsResume) return;
        if (Behind(c, item.Owner) is { } behind) { Done.Add(behind); return; }
        foreach (var (index, owner) in ResumesAhead(c))
            if (owner == item.Owner) { Done.Add(index); return; }
    }

    /// <summary>The player's own resume record the replay is past, whose resume the game has not raised yet (it comes a frame or
    /// more after the choice), or null.</summary>
    private static int? Behind(ReplayController c, ulong owner)
    {
        for (int i = Math.Max(_from, 0); i < c.Cursor && i < c.Script.Steps.Count; i++)
            if (c.Script.Steps[i] is { Role: not (StepRole.Discarded or StepRole.ResumeEcho), Record: AuxRecord { AuxType: AuxRecord.ActionResumed } r }
                && r.Owner == owner && !Done.Contains(r.Index) && !c.IsEarlyResume(i)) return r.Index;
        return null;
    }

    /// <summary>Where the action that a resume record names finished on the tape, or null (<see cref="ReplayScript.FinishedAt"/>).</summary>
    private static int? Finish(ReplayController c, ulong owner, uint id) =>
        RecordedIds.Live(id) is { } action ? c.Script.FinishedAt(c.Cursor, owner, id, $"finished action execution {action}") : null;

    /// <summary>Another player's resume still to come whose action finished before this one's on the tape, so it resumed first, wherever
    /// the two resumes' records stand (QUICKTAPE2 #145, #148: Survivor by both players, from the joiner's tape), or null.</summary>
    private static int? FinishedFirst(ReplayController c, Item item)
    {
        if (item.Argument is not uint id || Finish(c, item.Owner, id) is not { } own) return null;
        foreach (var (index, owner) in ResumesAhead(c))
            if (owner != item.Owner && IdOf(c, index) is { } of && Finish(c, owner, of) is { } other && other < own) return index;
        return null;
    }

    /// <summary>The action a resume record names.</summary>
    private static uint? IdOf(ReplayController c, int index)
    {
        for (int i = c.Cursor; i < c.Script.Steps.Count && i < c.Cursor + LookAhead; i++)
            if (c.Script.Steps[i].Record is AuxRecord { GameActionId: { } of } r && r.Index == index) return (uint)of;
        return null;
    }

    /// <summary>The resumes still to come on the tape, in their order.</summary>
    private static IEnumerable<(int Index, ulong Owner)> ResumesAhead(ReplayController c)
    {
        for (int i = c.Cursor; i < c.Script.Steps.Count && i < c.Cursor + LookAhead; i++)
        {
            var s = c.Script.Steps[i];
            if (s.Role is StepRole.Discarded or StepRole.ResumeEcho) continue;
            if (s.Record is SessionRecord or BoundaryRecord { Type: BoundaryType.CombatEnd or BoundaryType.RoomExit }) yield break;
            if (s.Record is AuxRecord { AuxType: AuxRecord.ActionResumed } r && !Done.Contains(r.Index) && !c.IsEarlyResume(i)) yield return (r.Index, r.Owner);
        }
    }

    /// <summary>Another player's resume the tape has before this player's next one, or null.</summary>
    private static int? EarlierResume(ReplayController c, Item item)
    {
        if (Behind(c, item.Owner) != null) return null;
        var ahead = ResumesAhead(c).ToList();
        int own = ahead.FindIndex(r => r.Owner == item.Owner);
        if (own <= 0) return null;
        // Not for one whose action finished after this one's: that one waits for this (FinishedFirst).
        if (item.Argument is uint id && Finish(c, item.Owner, id) is { } finish && IdOf(c, ahead[0].Index) is { } of
            && Finish(c, ahead[0].Owner, of) is { } other && other > finish) return null;
        return ahead[0].Index;
    }

    /// <summary>An action was queued, or a frame passed: what can go now goes to the game.</summary>
    internal static void Release(ReplayController c)
    {
        if (_from < 0 || _from > c.Cursor) _from = c.Cursor;
        while (Held.Count > 0)
        {
            // The first that can go; else the first, for the time limit.
            var item = Held.FirstOrDefault(h => WaitsFor(c, h) == null) ?? Held[0];
            int? later = WaitsFor(c, item);
            // Not while the replay waits for the viewer: only once it performs that action.
            if (later == null || c.Cursor >= c.Script.Steps.Count || c.Script.Steps[c.Cursor].Record.Index != later && (item.IsResume || c.Script.Position(later.Value) > c.Cursor) || c.PausedAt != null) _since = 0;
            else if (_since == 0) _since = Godot.Time.GetTicksMsec();
            bool late = _since != 0 && Godot.Time.GetTicksMsec() - _since > GiveUpSeconds * 1000;
            if (!late && later != null) return;
            _since = 0;
            if (late) c.Log.Line($"{item.What} has waited {GiveUpSeconds} s for an action before it; it goes on now.");
            Held.Remove(item);
            Passed(c, item);
            _pass = true;
            try { item.Call.Invoke(RunManager.Instance.ActionQueueSynchronizer, new[] { item.Argument }); }
            finally { _pass = false; }
        }
    }

    /// <summary>The record of a player's action still to come in this fight that holds the game's next action ID, or null. For a
    /// resume the actions that run after it on the tape do not count, its player's own later cards first: they wait for the
    /// resume, which passes over their IDs (0.50.2; before, each waited for the other until the time limit). Nor for a hook
    /// action that ran before them: it gets its recorded ID (<see cref="ReplayScript.HookActionId"/>).</summary>
    private static int? LaterOwner(ReplayController c, Item item)
    {
        CancelledIds.Skip();
        uint next = RunManager.Instance.ActionQueueSet.NextActionId;
        if (item is { IsResume: true, Argument: uint id })
        {
            int goesOn = RecordedIds.GoesOnAt(c, id, item.Owner);
            if (c.Script.PassedButFirst(c.Cursor, goesOn, next, RecordedIds.Queued) is { } first) return first.Index;
            next = c.Script.ResumeId(next, c.Cursor, item.Owner, goesOn);
        }
        else if (item.Argument is GenericHookGameAction hook) next = c.Script.HookActionId(next, c.Cursor, item.Owner, hook.HookId);
        return c.Script.LaterAction(next, c.Cursor)?.Index;
    }
}

/// <summary>
/// The game cancels a player's queued card plays when their running card asks for a choice (and any at a fight's end); each
/// had its action ID already. The tape says so and the replay never queues them, so before the game gives an ID to
/// anything, a resume too, its counter goes past theirs (<see cref="ReplayScript.SkipCancelledIds"/>). Before 0.49.2 only an
/// input action moved it on, so a resume right after a cancelled card ran with the cancelled card's ID, which the state
/// checksum reads (<c>lastExecutedActionId</c>: FOURTAPE01, Survivor, 41 recorded and 40 replayed).
/// </summary>
internal static class CancelledIds
{
    internal static void Skip()
    {
        if (ReplayController.Active is not { } c) return;
        var queues = RunManager.Instance.ActionQueueSet;
        uint next = queues.NextActionId, to = c.Script.SkipCancelledIds(next, c.Cursor);
        if (to == next) return;
        queues.FastForwardNextActionId(to);
        c.Log.Line($"Action IDs {next}..{to - 1} skipped: the recording's game cancelled the actions that had them.");
    }
}

/// <summary>The ID a resume takes (<see cref="ReplayScript.ResumeId"/>), from the live action.</summary>
internal static class RecordedIds
{
    internal static GameAction? Live(uint id) =>
        GameQueues.QueuedActions().Append(RunManager.Instance.ActionExecutor.CurrentlyRunningAction).FirstOrDefault(a => a?.Id == id);

    /// <summary>The ID the game gave last: its action can be over already, inside the very call that queued it.</summary>
    internal static uint? Last;

    internal static bool Queued(uint id) => id == Last || Live(id) != null;

    internal static int GoesOnAt(ReplayController c, uint id, ulong owner) =>
        c.Script.GoesOnAt(c.Cursor, owner, id, Live(id) is { } action ? $"finished action execution {action}" : null);
}

[HarmonyPatch(typeof(ActionQueueSet), nameof(ActionQueueSet.ResumeActionWithoutSynchronizing))]
internal static class RecordedIdAtResume
{
    [HarmonyPrefix]
    public static void Prefix(uint id)
    {
        CancelledIds.Skip();
        if (ReplayController.Active is not { } c) return;
        if (RecordedIds.Live(id) is not { } action) return;
        var queues = RunManager.Instance.ActionQueueSet;
        uint next = queues.NextActionId, to = c.Script.ResumeId(next, c.Cursor, action.OwnerId, RecordedIds.GoesOnAt(c, id, action.OwnerId));
        if (to == next) return;
        queues.FastForwardNextActionId(to);
        c.Log.Line($"The resume of action {id} takes ID {to}: {(to - next == 1 ? $"action {next} was" : $"actions {next}..{to - 1} were")} queued before it and ran after it.");
    }
}

/// <summary>An action the replay queues for its step gets the recorded ID where the order of queueing differed
/// (<see cref="ReplayScript.QueuedId"/>), a hook action too (<see cref="ReplayScript.HookActionId"/>). Here, as the game hands the ID over: what the queue then starts already counts on.</summary>
[HarmonyPatch(typeof(GameAction), nameof(GameAction.OnEnqueued))]
internal static class RecordedIdAtEnqueue
{
    [HarmonyPrefix]
    public static void Prefix(GameAction __instance, ref uint id)
    {
        if (ReplayController.Active is not { } c) return;
        RecordedIds.Last = id;
        uint given = id, recorded = __instance is GenericHookGameAction hook
            ? c.Script.HookActionId(given, c.Cursor, hook.OwnerId, hook.HookId)
            : c.Script.QueuedId(given, c.Cursor, __instance.OwnerId, "Net" + __instance.GetType().Name);
        if (recorded == given) return;
        if (RecordedIds.Live(recorded) != null) return;
        id = recorded;
        RecordedIds.Last = id;
        // The game has counted on from the ID it gave: that one is still free, or all up to the recorded one are taken.
        RunManager.Instance.ActionQueueSet.FastForwardNextActionId(recorded < given ? given : recorded + 1);
    }
}

[HarmonyPatch(typeof(ActionQueueSet), nameof(ActionQueueSet.EnqueueWithoutSynchronizing))]
internal static class CancelledIdsAtEnqueue
{
    [HarmonyPrefix]
    public static void Prefix() => CancelledIds.Skip();
}

[HarmonyPatch(typeof(ActionQueueSynchronizer), "ResumeActionAfterPlayerChoice")]
internal static class ResumeOrderHold
{
    [HarmonyPrefix]
    public static bool Prefix(uint id, MethodBase __originalMethod) => ResumeOrder.Allow(id, __originalMethod);

    // The next one goes right after the one it waited for, before anything else takes its ID.
    [HarmonyPostfix]
    public static void Postfix()
    {
        if (ReplayController.Active is { } c) ResumeOrder.Release(c);
    }
}

[HarmonyPatch(typeof(ActionQueueSynchronizer), "EnqueueHookAction")]
internal static class HookOrderHold
{
    [HarmonyPrefix]
    public static bool Prefix(GenericHookGameAction gameAction, MethodBase __originalMethod) => ResumeOrder.Allow(gameAction, __originalMethod);
}

[HarmonyPatch(typeof(ActionQueueSet), nameof(ActionQueueSet.EnqueueWithoutSynchronizing))]
internal static class ResumeOrderRelease
{
    [HarmonyPostfix]
    public static void Postfix()
    {
        if (ReplayController.Active is { } c) ResumeOrder.Release(c);
    }
}
