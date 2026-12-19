using System.Collections;
using System.Reflection;
using CairnPlayback.Core;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;

namespace CairnPlayback;

/// <summary>
/// What a resume resets in the recorded game that the replay, which never reloads, keeps (format spec 5.6). The game
/// loads its save and sets the run up again with new synchronizers (<c>RunManager.InitializeShared</c>), so the
/// run-wide ID counters a save does not hold start again at 0 (next action, hook, choice and reward set IDs), and every
/// player's combat state is gone until the next fight. All of them are in the state checksum.
/// <para>
/// Ported from cairn-old-spgn <c>playback/src/CairnPlayback/ResumeReload.cs</c> (c32aeabb), for the Session records of
/// a <c>.cairn</c> tape: a continue or rollback (key 42 = 0 or 1: the reload echoes the room entry, and the superseded
/// records are already left out by the reader), and a Session in place (42 = 3: a recorder that recorded a replay saw
/// the replayer make this very reset at an old tape's resume, so the counters restart there with no reload and no echo).
/// A gap (42 = 2) is not reset here: the replay loads the gap's checkpoint (<see cref="CheckRun"/>).
/// </para>
/// <para>
/// When: before the first record after the Session (past its echoes and checksums) runs, or, for a resume into a fight
/// (an echoed CombatStart, or a Session in place right before or after a CombatStart), when the live game sets that
/// fight up (<see cref="OnCombatSetUp"/>): the replay already ran the decision that entered the room, and the reset must
/// come before the fight's start hooks take IDs. A reload followed by another one before anything happens (two Sessions
/// in a row) resets once, at the last.
/// </para>
/// </summary>
internal sealed class ResumeReload
{
    // Record indexes to reset at: the first record the replay runs after each resume.
    private readonly HashSet<int> _applyAt = new();
    // A resume into a fight: the fight's total floor -> that resume's apply record.
    private readonly Dictionary<int, int> _fightAt = new();

    private ResumeReload(ReplayScript script)
    {
        var steps = script.Steps;
        for (int i = 0; i < steps.Count; i++)
        {
            if (steps[i].Record is not SessionRecord session || steps[i].Role is StepRole.Discarded) continue;
            if (session.IsGap) continue;
            if (session.Reloaded && FollowedByAnotherSession(steps, i)) continue;
            int? fightFloor = null;
            int apply = -1;
            if (session.InPlace)
            {
                int next = NextLive(steps, i, +1), previous = NextLive(steps, i, -1);
                if (next >= 0) apply = steps[next].Record.Index;
                if (next >= 0 && steps[next].Record is BoundaryRecord { Type: BoundaryType.CombatStart, TotalFloor: { } f }) fightFloor = f;
                else if (previous >= 0 && steps[previous].Record is BoundaryRecord { Type: BoundaryType.CombatStart, TotalFloor: { } p }) fightFloor = p;
            }
            else
            {
                for (int j = i + 1; j < steps.Count; j++)
                {
                    var s = steps[j];
                    if (s.Role is StepRole.ResumeEcho && s.Record is BoundaryRecord { Type: BoundaryType.CombatStart, TotalFloor: { } f }) fightFloor = f;
                    if (s.Role is StepRole.ResumeEcho or StepRole.Discarded || s.Record is ChecksumRecord or SessionRecord) continue;
                    // The resume's own checkpoint (point 0) comes before the echoes: it is where the reset applies, but
                    // the scan goes on past it to see whether the reload's room is a fight (an echoed CombatStart).
                    // Stopping there missed the fight, so the reset waited for the step loop to reach the checkpoint,
                    // which a replay can do after the fight's first turn start (KPFVKNM6DRN8 #545, Playback 0.31.4).
                    // The save's mod state right after it the same (0.49.3).
                    if (s.Record.KindValue is (int)RecordKind.Checkpoint or (int)RecordKind.ModState)
                    {
                        if (apply < 0) apply = s.Record.Index;
                        continue;
                    }
                    if (apply < 0) apply = s.Record.Index;
                    // Co-op: a teammate's records can come before the echoes (ReplayScript.MarkResumeEchoes).
                    if (!EchoAhead(steps, j)) break;
                }
            }
            if (apply < 0) continue;
            _applyAt.Add(apply);
            // One fight per floor; a second resume into the same fight resets at its record (the game set it up once).
            if (fightFloor is { } floor) _fightAt.TryAdd(floor, apply);
        }
    }

    /// <summary>The next (or previous) step that is neither a checksum, a checkpoint's save nor out of the replay.</summary>
    private static int NextLive(IReadOnlyList<ReplayStep> steps, int from, int direction)
    {
        for (int j = from + direction; j >= 0 && j < steps.Count; j += direction)
        {
            var s = steps[j];
            if (s.Role is StepRole.Discarded || s.Record is ChecksumRecord || s.Record.KindValue == (int)RecordKind.Checkpoint) continue;
            return j;
        }
        return -1;
    }

    /// <summary>An echo of the same resume is still to come after step <paramref name="from"/>: before the next Session or new boundary.</summary>
    private static bool EchoAhead(IReadOnlyList<ReplayStep> steps, int from)
    {
        for (int j = from + 1; j < steps.Count && steps[j].Record is not SessionRecord; j++)
        {
            if (steps[j].Role is StepRole.ResumeEcho) return true;
            if (steps[j].Role is not StepRole.Discarded && steps[j].Record is BoundaryRecord) return false;
        }
        return false;
    }

    /// <summary>A reload whose only records before the next Session are its checkpoint, its mod state and checksums: undone at once.</summary>
    private static bool FollowedByAnotherSession(IReadOnlyList<ReplayStep> steps, int i)
    {
        for (int j = i + 1; j < steps.Count; j++)
        {
            var s = steps[j];
            if (s.Record is SessionRecord) return true;
            if (s.Role is StepRole.Discarded || s.Record is ChecksumRecord || s.Record.KindValue is (int)RecordKind.Checkpoint or (int)RecordKind.ModState) continue;
            return false;
        }
        return false;
    }

    /// <summary>Null for a script that replays no resume to reset at.</summary>
    public static ResumeReload? For(ReplayScript script)
    {
        var r = new ResumeReload(script);
        return r._applyAt.Count > 0 ? r : null;
    }

    public int Count => _applyAt.Count;

    /// <summary>Before the step for record <paramref name="recordIndex"/> runs.</summary>
    public void BeforeRecord(int recordIndex, Action<string> log)
    {
        if (_applyAt.Remove(recordIndex)) Apply(recordIndex, log, settingUpFight: false);
    }

    /// <summary>The live game set a fight up (<c>CombatManager.CombatSetUp</c>, before its start hooks and first checksum).</summary>
    public void OnCombatSetUp(Action<string> log)
    {
        if (RunManager.Instance.DebugOnlyGetState()?.TotalFloor is not { } floor || !_fightAt.Remove(floor, out int apply)) return;
        if (_applyAt.Remove(apply)) Apply(apply, log, settingUpFight: true);
    }

    /// <summary>Raised after a reset, for the replay's own count of the IDs the game reserves (teammates' choice IDs).</summary>
    public event Action? Reset;

    private void Apply(int recordIndex, Action<string> log, bool settingUpFight)
    {
        if (RunManager.Instance.DebugOnlyGetState() is not RunState state) return;
        RunManager.Instance.ActionQueueSet.FastForwardNextActionId(0);
        RunManager.Instance.ActionQueueSynchronizer.FastForwardHookId(0);
        RunManager.Instance.PlayerChoiceSynchronizer.FastForwardChoiceIds(new List<uint>());
        string rewards = RestartRewardSets(RunManager.Instance.RewardsSetSynchronizer);
        Reset?.Invoke();
        // While a fight is set up CombatManager.IsInProgress is still false, but the fight has its combat state.
        bool inCombat = settingUpFight || CombatManager.Instance.IsInProgress;
        // A combat-end save reloads into the finished combat room, which gives each player a fresh combat state
        // (CombatRoom.StartPreFinishedCombat: Player.ResetCombatState, turn 1); other rooms load with none.
        bool finishedCombatRoom = !inCombat && state.CurrentRoom is MegaCrit.Sts2.Core.Rooms.CombatRoom;
        if (!inCombat)
            foreach (var player in state.Players)
                if (finishedCombatRoom) player.ResetCombatState(); else ClearCombatState(player);
        log($"#{recordIndex}: ID counters reset for the resume before it, as a reload leaves them (open reward sets {rewards})"
            + (settingUpFight ? ", as its fight is set up" : "")
            + (inCombat ? "" : finishedCombatRoom ? "; fresh combat state, as a finished combat room loads" : "; combat state cleared"));
    }

    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    /// <summary>
    /// A new <c>RewardsSetSynchronizer</c> per player: no finished set IDs, and the sets still open numbered from 0 (a
    /// combat-end save's reload offers its rewards again as set 0), the next ID after them. The finished IDs must go
    /// too: the synchronizer refuses to finish a set whose ID it has finished before, and the rewards screen then never
    /// closes. Returns the open counts, for the log.
    /// </summary>
    private static string RestartRewardSets(RewardsSetSynchronizer sync)
    {
        if (sync.GetType().GetField("_rewardStates", Any)?.GetValue(sync) is not IList states) return "?";
        var counts = new List<int>();
        foreach (var playerState in states)
        {
            var t = playerState.GetType();
            (t.GetField("completedRewards", Any)?.GetValue(playerState) as IDictionary)?.Clear();
            int next = 0;
            if (t.GetField("rewardsStack", Any)?.GetValue(playerState) is IList stack)
                foreach (var open in stack)
                    if (open.GetType().GetField("set", Any)?.GetValue(open) is RewardsSet set) set.Id = next++;
            t.GetField("nextId", Any)?.SetValue(playerState, next);
            counts.Add(next);
        }
        return string.Join(",", counts);
    }

    private static readonly PropertyInfo? CombatStateProperty = typeof(Player).GetProperty(nameof(Player.PlayerCombatState), Any);

    private static void ClearCombatState(Player player)
    {
        if (player.PlayerCombatState == null) return;
        CombatStateProperty?.GetSetMethod(nonPublic: true)?.Invoke(player, new object?[] { null });
    }
    /// <summary>What is still to reset, for a Back that writes back a copy from before a reset (<see cref="StepBack"/>).</summary>
    internal (int[] ApplyAt, KeyValuePair<int, int>[] FightAt) Save() => (_applyAt.ToArray(), _fightAt.ToArray());

    internal void Restore((int[] ApplyAt, KeyValuePair<int, int>[] FightAt) saved)
    {
        _applyAt.Clear();
        _applyAt.UnionWith(saved.ApplyAt);
        _fightAt.Clear();
        foreach (var (k, v) in saved.FightAt) _fightAt[k] = v;
    }
}
