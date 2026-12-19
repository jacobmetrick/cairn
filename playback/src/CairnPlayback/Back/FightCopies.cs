using System.Diagnostics;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Runs;

namespace CairnPlayback;

/// <summary>
/// In-room undo (cairn-old-spgn playback/docs/UNDO-VIA-SIMULATOR.md §8.2, §8.11): before each fight action the replay issues, with the game
/// idle, the run's model is copied in place (<see cref="Memento"/>: exact, 3,897 of 3,897 write-backs in §8.2). A step
/// back to a decision of the current fight that has a copy writes that copy back, rebuilds the combat screen and moves
/// the replay's cursor there: no main menu, no room load. Copies are kept for the current fight only (§8.2: keeping
/// every copy of a run costs over a gigabyte), inside a memory budget (<see cref="BudgetBytes"/>).
/// <para>A copy holds the model, not the screen, but for the enemies' places and looks (<see cref="EnemyNodes"/>): after a
/// write-back the creatures that came or went get their nodes made or taken away, the hand's card nodes are matched to the hand, the pile counts and end-turn button are set
/// (<see cref="CombatScreen.Refresh"/>), and the combat state's change event is raised for the counters that
/// listen to it.</para>
/// </summary>
internal static class FightCopies
{
    private static readonly List<Memento> Copies = new();
    private static readonly MethodInfo? Notify =
        typeof(CombatStateTracker).GetMethod("NotifyCombatStateChanged", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>Copies are made when Back is possible: a check with Backs (<c>--cairn-check-back</c>), later a replay a person watches.</summary>
    public static bool On(ReplayController rc) => StepBack.Enabled;

    public static void Clear() => Copies.Clear();

    /// <summary>The current room is an event's fight: a combat room the event entered over its own room, which stays
    /// under it on the room stack (§8.33).</summary>
    public static bool InEventFight() =>
        RunManager.Instance.DebugOnlyGetState() is { CurrentRoomCount: > 1, CurrentRoom: MegaCrit.Sts2.Core.Rooms.CombatRoom { ParentEventId: not null } };

    /// <summary>On a room entry the copies of the room before go, except an event's copies when the room entered is
    /// that event's fight: a step back from the fight to the event's decisions writes them back (§8.33).</summary>
    public static void OnRoomEntered()
    {
        if (InEventFight()) Copies.RemoveAll(c => c.Kind != CopyKind.Event);
        else Copies.Clear();
    }

    /// <summary>
    /// The copy policy (0.19.0; numbers in <c>docs/TURN-SEEKS.md</c>): a copy before every decision of the current fight, with
    /// no cap on their number, inside a memory budget of <see cref="BudgetBytes"/> (the copies' own estimate,
    /// <see cref="Memento.EstimatedBytes"/>, within 10% of the heap they keep). Over it, the oldest copy that is not a turn's
    /// first decision goes first, so every turn of a long fight stays a write-back for a turn seek; then the oldest fight
    /// copy. An event's copies kept over its fight go last. Route A's longest fights (112 decisions in a 4-seat co-op
    /// fight, 77 in a final boss at about 1.6 MB a copy) stay whole under it. <see cref="MaxCount"/> is a backstop.
    /// </summary>
    public const long BudgetBytes = 256L * 1024 * 1024;
    public const int MaxCount = 1000;

    /// <summary>Copies kept now, and their estimated bytes (for the log and the UI check).</summary>
    public static string Facts() => $"{Copies.Count} copies, {Copies.Sum(c => c.EstimatedBytes) / 1048576.0:0.0} MB";

    private static void Trim()
    {
        if (CopyMeasure.On) return;
        long bytes = Copies.Sum(c => c.EstimatedBytes);
        while (Copies.Count > 1 && (bytes > BudgetBytes || Copies.Count > MaxCount))
        {
            // The newest copy stays: it was just taken for the decision at hand.
            int k = Copies.FindIndex(c => c.Kind == CopyKind.Fight && !c.TurnStart && c != Copies[^1]);
            if (k < 0) k = Copies.FindIndex(c => c.Kind == CopyKind.Fight && c != Copies[^1]);
            if (k < 0) k = 0;
            bytes -= Copies[k].EstimatedBytes;
            Copies.RemoveAt(k);
        }
    }

    private static readonly FieldInfo? StateDisplay = typeof(MegaCrit.Sts2.Core.Nodes.Combat.NCreature).GetField("_stateDisplay", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo? PowerContainer = typeof(MegaCrit.Sts2.Core.Nodes.Combat.NCreatureStateDisplay).GetField("_powerContainer", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly MethodInfo? OnPowerApplied = typeof(MegaCrit.Sts2.Core.Nodes.Combat.NPowerContainer).GetMethod("OnPowerApplied", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly MethodInfo? OnPowerRemoved = typeof(MegaCrit.Sts2.Core.Nodes.Combat.NPowerContainer).GetMethod("OnPowerRemoved", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly MethodInfo? DisplayAmountChanged = typeof(MegaCrit.Sts2.Core.Models.PowerModel).GetMethod("InvokeDisplayAmountChanged", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>A creature whose node stays: its power icons follow its powers (the container adds and removes them
    /// on the creature's power events, which a write-back doesn't raise), and its power amounts and intent refresh.</summary>
    private static void RefreshCreature(Creature cr, List<MegaCrit.Sts2.Core.Models.PowerModel> before)
    {
        var node = MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom.Instance?.GetCreatureNode(cr);
        if (node == null) return;
        var after = cr.Powers.ToList();
        if (StateDisplay?.GetValue(node) is { } display && PowerContainer?.GetValue(display) is { } container)
        {
            foreach (var p in before.Where(p => !after.Contains(p))) OnPowerRemoved?.Invoke(container, new object[] { p });
            foreach (var p in after.Where(p => !before.Contains(p))) OnPowerApplied?.Invoke(container, new object[] { p });
        }
        foreach (var p in after) DisplayAmountChanged?.Invoke(p, null);
        if (cr.IsMonster) MegaCrit.Sts2.Core.Helpers.TaskHelper.RunSafely(node.RefreshIntents());
    }

    public static bool Has(int record) => Copies.Any(c => c.Record == record);

    /// <summary>The replay's own state taken with the copy of <paramref name="record"/>, or null.</summary>
    public static ReplayController.Mark? MarkAt(int record) => Copies.LastOrDefault(c => c.Record == record)?.Mark as ReplayController.Mark;

    /// <summary>The kind of the copy of <paramref name="record"/>.</summary>
    public static CopyKind? KindAt(int record) => Copies.LastOrDefault(c => c.Record == record)?.Kind;

    /// <summary>A copy taken inside the current fight before <paramref name="record"/> (not an event's copy kept over its fight).</summary>
    public static bool HasFight(int record) => Copies.Any(c => c.Record == record && c.Kind == CopyKind.Fight);

    /// <summary>A copy taken outside the fight (a reward screen, a rest site, a shop, an event) before <paramref name="record"/>.</summary>
    public static bool HasInRoom(int record) => Copies.Any(c => c.Record == record && c.Kind != CopyKind.Fight);

    public static bool HasRewardsCopy(int record) => Copies.Any(c => c.Record == record && c.Kind == CopyKind.Rewards);

    /// <summary>
    /// Before a decision outside a fight, with the game idle at the replay's gate: a copy of the run. On a won fight's
    /// reward screen (a reward taken, a card reward's pick, a potion discarded, the room left) its rewards set is added
    /// as a root (once every reward is taken, the set is held only by the screen; §8.18). In a rest site, a shop or an
    /// event (§8.21) what the room's screen needs noted is kept with it. Kept with the room's other copies until the room
    /// is left.
    /// </summary>
    /// <param name="waitSeconds">How long to wait for the room or screen to be idle (0: only if it is now).</param>
    public static async Task CaptureInRoomAsync(ReplayController rc, int record, bool rewardDecision, bool insideOption = false, double waitSeconds = 5)
    {
        if (!On(rc) || Has(record) || CombatManager.Instance.IsInProgress) return;
        // A copy can't hold a card selection the game waits in (a teammate's decision while the watched player picks).
        if (rc.SelectionAsked) return;
        object? extraRoot = null;
        CopyKind kind;
        object? screenNote = null;
        if (insideOption)
        {
            // A decision on a rewards screen an option offered (an event's, a rest site's): copied as on a fight's
            // reward screen, with the option still waiting for the screen.
            NRewardsScreen? screen = null;
            if (!await rc.WaitUntilAsync(() => (screen = RewardScreen.Offered()) != null && RewardScreen.Idle(screen), waitSeconds) || screen == null)
            {
                TimedOut(rc, record, waitSeconds, "the option's rewards screen");
                return;
            }
            extraRoot = RewardScreen.SetOf(screen);
            kind = CopyKind.Rewards;
            screenNote = screen;
        }
        else if (RunManager.Instance.DebugOnlyGetState()?.CurrentRoom is MegaCrit.Sts2.Core.Rooms.CombatRoom)
        {
            // Rewards a relic offered, up over the fight's own: those are not idle before these are done, so a Back here loads.
            if (RewardScreen.Offered() != null) return;
            NRewardsScreen? screen = null;
            // The screen comes up after the fight's victory animation, which the replay doesn't wait for. A decision that
            // isn't a reward's (leaving the room) waits only for a screen that is there: a fight without rewards has none.
            bool there = rewardDecision || UiDriver.FindAll<NRewardsScreen>(MegaCrit.Sts2.Core.Nodes.NRun.Instance).Count > 0;
            if (!there) return;
            if (!await rc.WaitUntilAsync(() => (screen = RewardScreen.Current()) != null && RewardScreen.Idle(screen), waitSeconds) || screen == null)
            {
                TimedOut(rc, record, waitSeconds, "the fight's rewards screen");
                return;
            }
            extraRoot = RewardScreen.SetOf(screen);
            kind = CopyKind.Rewards;
            screenNote = screen;
        }
        else
        {
            if (RoomScreens.Kind() is not CopyKind k || MegaCrit.Sts2.Core.Nodes.Screens.Overlays.NOverlayStack.Instance?.Peek() != null) return;
            // The previous decision's effects (a rest's animation, a purchase) may still be running.
            // Not for an event where another player's option asks for cards or offers rewards: only a later record of the tape answers it, so the
            // event is never idle here, and a Back to this decision loads (0.40.8; before, the replay stood still for the 5 s).
            bool Open() => k == CopyKind.Event && CoopQueues.AnyOtherPlayersChoiceOpen;
            if (!await rc.WaitUntilAsync(() => RoomScreens.Idle(k) || Open(), waitSeconds) || !RoomScreens.Idle(k))
            {
                if (Open()) return;
                TimedOut(rc, record, waitSeconds, $"the room ({k})");
                return;
            }
            kind = k;
            screenNote = RoomScreens.Note(k);
        }
        try
        {
            var roots = Memento.Roots(rooms: true).Append(extraRoot).ToArray();
            var copy = Memento.Capture(roots, Memento.LiveChecksum());
            copy.Record = record;
            copy.Mark = rc.TakeMark();
            copy.Kind = kind;
            copy.Screen = screenNote;
            Copies.Add(copy);
            Trim();
        }
        catch (Exception ex) { ModEntry.LogError($"In-room undo: could not copy the run ({kind}) at record #{record}: {ex.Message}"); }
    }

    /// <summary>A room copy's wait ran out: no copy here, so a Back to this decision loads. A normal replay never waits one
    /// out, so it is logged (grep "copy's wait timed out").</summary>
    private static void TimedOut(ReplayController rc, int record, double waitSeconds, string what)
    {
        if (waitSeconds > 0) rc.Log.Line($"#{record}: no room copy: {what} was not idle within {waitSeconds:0.#} s (the copy's wait timed out).");
    }

    /// <summary>The room is where a copy outside a fight can be written back now (idle, and of the copy's kind).</summary>
    public static bool CanRestoreInRoom(int record)
    {
        if (Copies.FirstOrDefault(c => c.Record == record && c.Kind != CopyKind.Fight) is not { } copy
            || CombatManager.Instance.IsInProgress || RunManager.Instance.ActionExecutor.IsRunning) return false;
        if (copy.Kind == CopyKind.Rewards) return RewardScreenOf() is { } screen && OnItsScreen(copy, screen);
        // Paused on a rewards screen an option offered, for a step back to the option or before it: the screen is
        // skipped first, the option ends, then the copy is written back.
        // A card selection the player could have closed is closed first, as by its back arrow: what asked for it ends unused.
        // A screen the option left open after it ended (a mini-game's) is closed first, too.
        // None of that ends an event's option while another player's rewards or choice in it are open: a load (0.49.2; before,
        // the watched player's rewards were skipped and the event waited for, 3 s twice).
        return RoomScreens.Kind() == copy.Kind
               && (RoomScreens.Idle(copy.Kind) || !(copy.Kind == CopyKind.Event && CoopQueues.AnyOtherPlayersChoiceOpen)
                   && (ReplayController.Active?.CanCloseAsked == true || RewardScreen.Offered() != null || RoomScreens.LeftOpen(copy.Kind) != null));
    }

    /// <summary>
    /// Writes back the copy taken outside a fight before <paramref name="record"/> and makes the room's screen and the
    /// top bar follow it. Returns a line for the log, or null when there is no copy or the room can't take it.
    /// </summary>
    public static async Task<string?> RestoreInRoomAsync(ReplayController rc, int record)
    {
        int at = Copies.FindIndex(c => c.Record == record && c.Kind != CopyKind.Fight);
        if (at < 0) return null;
        var copy = Copies[at];
        NRewardsScreen? screen = null;
        if (copy.Kind == CopyKind.Rewards ? (screen = RewardScreenOf()) == null || !OnItsScreen(copy, screen) : RoomScreens.Kind() != copy.Kind) return null;
        long t0 = Stopwatch.GetTimestamp();
        bool asked = rc.CanCloseAsked;
        if (asked) rc.CloseAsked();
        if (screen != null && !await RewardScreen.CloseOverAsync(rc, screen)) return null;
        if (asked && screen != null && !await rc.WaitUntilAsync(() => RewardScreen.Idle(screen), 3)) return null;
        // From the map vote after the rewards (the map opened by their proceed, 0.12.0) the map is closed as its back
        // button closes it, back onto the rewards screen: before 0.32.0 it stayed open over the rewards, and over a card
        // reward's pick that waits with its cards open. From any other room too (0.35.0): it stayed open over an event's
        // pick a Back went to.
        bool mapClosed = false;
        if (MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapScreen.Instance is { IsOpen: true } map)
        {
            map.Close(animateOut: false);
            mapClosed = true;
        }
        bool skipped = false;
        if (screen == null && RewardScreen.Offered() != null)
        {
            if (!await RewardScreen.CloseOfferedAsync(rc))
            {
                ModEntry.LogError($"In-room undo: the rewards screen an option offered did not close; record #{record} not written back.");
                return null;
            }
            skipped = true;
        }
        bool closed = false;
        if (screen == null && await rc.WaitUntilAsync(() => RoomScreens.LeftOpen(copy.Kind) != null || RoomScreens.Idle(copy.Kind), 3)
            && RoomScreens.LeftOpen(copy.Kind) != null)
        {
            if (!await RoomScreens.CloseLeftOpenAsync(rc, copy.Kind))
            {
                ModEntry.LogError($"In-room undo: a screen the option left open did not close; record #{record} not written back.");
                return null;
            }
            closed = true;
        }
        if (screen == null && !await rc.WaitUntilAsync(() => RoomScreens.Idle(copy.Kind), 3))
        {
            if (skipped) ModEntry.LogError($"In-room undo: the option did not end after its rewards screen was skipped; record #{record} not written back.");
            return null;
        }
        int errors = 0, writes = 0;
        bool exact = false;
        while (writes < 4 && !exact)
        {
            errors += copy.Restore();
            writes++;
            for (int i = 0; i < 2; i++) await rc.NextFrameAsync();
            exact = Memento.LiveChecksum() == copy.Checksum;
        }
        int renewed = copy.RenewSources();
        double restoreMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
        Copies.RemoveRange(at + 1, Copies.Count - at - 1);
        long t1 = Stopwatch.GetTimestamp();
        List<string> fails;
        if (screen != null)
        {
            fails = RewardScreen.Rebuild(screen);
            fails.AddRange(RewardScreen.RefreshTopBar());
        }
        else fails = RoomScreens.Rebuild(copy.Kind, (RoomScreens.Screen)copy.Screen!);
        double screenMs = (Stopwatch.GetTimestamp() - t1) * 1000.0 / Stopwatch.Frequency;
        string where = copy.Kind switch
        {
            CopyKind.Rewards when RunManager.Instance.DebugOnlyGetState()?.CurrentRoom is not MegaCrit.Sts2.Core.Rooms.CombatRoom => "rewards an option offered",
            CopyKind.Rewards => "reward screen", CopyKind.RestSite => "rest site", CopyKind.Shop => "shop", _ => "event" };
        return $"in-memory copy of record #{record} ({where}) written back in {restoreMs:F1} ms ({writes} write(s), {errors} field errors, checksum {(exact ? "equal to the copy's" : "DIFFERS from the copy's")}"
            + (renewed > 0 ? $", {renewed} completion source(s) renewed" : "") + $"), screen in {screenMs:F0} ms"
            + (fails.Count > 0 ? $" (screen: {string.Join(", ", fails)})" : "")
            + (asked ? "; the open card selection closed first" : "")
            + (mapClosed ? "; the map closed first" : "")
            + (skipped ? "; the option's rewards screen skipped first" : "")
            + (closed ? "; a screen the option left open closed first" : "");
    }

    /// <summary>In an event's fight, idle and with no screen over it (not on its rewards screen), with the event's copy
    /// taken before <paramref name="record"/>.</summary>
    public static bool CanRestoreOverEventFight(int record) =>
        Copies.Any(c => c.Record == record && c.Kind == CopyKind.Event) && InEventFight() && !GameBuild.IsChangingRooms
        && MegaCrit.Sts2.Core.Nodes.Screens.Overlays.NOverlayStack.Instance?.Peek() == null
        && !RunManager.Instance.ActionExecutor.IsRunning;

    /// <summary>
    /// A step back from an event's fight to a decision of the event before it (§8.33). The fight ends as the game ends
    /// it when its room is left (<c>CombatRoom.Exit</c>: <see cref="CombatManager.Reset"/>, which cancels the turn
    /// loop and detaches the creatures); then the event's copy is written back, which puts the room stack, the event,
    /// its synchronizers (the event's fight not yet asked for) and the combat manager back as they were before the
    /// option; then the event's room node is made again. Returns a line for the log, or null when there is no copy.
    /// </summary>
    public static async Task<string?> RestoreOverEventFightAsync(ReplayController rc, int record)
    {
        int at = Copies.FindIndex(c => c.Record == record && c.Kind == CopyKind.Event);
        if (at < 0 || !InEventFight()) return null;
        var copy = Copies[at];
        long t0 = Stopwatch.GetTimestamp();
        bool started = CombatManager.Instance.IsInProgress;
        CombatManager.Instance.Reset(graceful: true);
        for (int i = 0; i < 2; i++) await rc.NextFrameAsync();
        int errors = 0, writes = 0;
        bool exact = false;
        while (writes < 4 && !exact)
        {
            errors += copy.Restore();
            writes++;
            for (int i = 0; i < 2; i++) await rc.NextFrameAsync();
            exact = Memento.LiveChecksum() == copy.Checksum;
        }
        int renewed = copy.RenewSources();
        double restoreMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
        Copies.RemoveRange(at + 1, Copies.Count - at - 1);
        long t1 = Stopwatch.GetTimestamp();
        var fails = RoomScreens.RebuildEventRoom();
        // The new page shows its options, as at the copy's decision.
        if (!await rc.WaitUntilAsync(() => RoomScreens.Kind() == CopyKind.Event && RoomScreens.Idle(CopyKind.Event), 3)) fails.Add("page-not-idle");
        double screenMs = (Stopwatch.GetTimestamp() - t1) * 1000.0 / Stopwatch.Frequency;
        return $"in-memory copy of record #{record} (event) written back over the event's fight ({(started ? "under way" : "still starting")}) in {restoreMs:F1} ms ({writes} write(s), {errors} field errors, checksum {(exact ? "equal to the copy's" : "DIFFERS from the copy's")}"
            + (renewed > 0 ? $", {renewed} completion source(s) renewed" : "") + $"), event room in {screenMs:F0} ms"
            + (fails.Count > 0 ? $" (screen: {string.Join(", ", fails)})" : "");
    }

    /// <summary>
    /// A copy taken on a rewards screen is written back only on that screen (the node it was taken on, which the copy
    /// notes): the copy holds the model, and the screen's buttons are made again from the set that screen shows. A later
    /// option in the room can offer a rewards screen of its own (a Blitz merchant's second card-rewards purchase): the
    /// copy of a decision on the first screen written back there left the second screen up, its buttons made from a set
    /// the copy's run had not made yet (BHZSEBQ0SHYG `700:4`, from #693 to #689, then to #687: a click there threw
    /// "BOW_SMACK must be added to a RunState", and the replay parted at #689). Such a Back loads instead.
    /// </summary>
    private static bool OnItsScreen(Memento copy, NRewardsScreen screen) =>
        copy.Screen is NRewardsScreen at && ReferenceEquals(at, screen) && GodotObject.IsInstanceValid(at);

    /// <summary>The current room's reward screen (a won fight's, or one an option offered), also under a card reward's
    /// pick screen.</summary>
    private static NRewardsScreen? RewardScreenOf() =>
        RewardScreen.Current() ?? (CombatManager.Instance.IsInProgress ? null
            : UiDriver.FindAll<NRewardsScreen>(MegaCrit.Sts2.Core.Nodes.NRun.Instance).LastOrDefault(s => GodotObject.IsInstanceValid(s) && s.IsInsideTree()));

    /// <summary>The record of the fight's earliest copy, or null.</summary>
    public static int? Earliest => Copies.FirstOrDefault(c => c.Kind == CopyKind.Fight)?.Record;

    /// <summary>The record of the fight's latest copy before <paramref name="record"/>, or null.</summary>
    public static int? LatestBefore(int record) => Copies.LastOrDefault(c => c.Kind == CopyKind.Fight && c.Record < record)?.Record;

    private static readonly FieldInfo? TurnStateField = typeof(CombatManager).GetField("_turnState", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>
    /// Where the fight's turn loop waits: for every player to end the turn, or (between end-turn phase one and two) for
    /// every player to be ready to begin the enemies' turn. The loop is a running task whose await can't be written back,
    /// and its two signals are completion sources, which a copy doesn't hold. In single player the second wait passes at
    /// once, but in co-op a teammate's ready message is a decision of its own (743C77T9VBXN #115): a copy from before the
    /// turn's end written back there left the loop past that end, so the end turn replayed again ran no phase one (no
    /// discard, no ready of the local player's) and the replay parted from the tape at #116. Null when the game has no
    /// such state (then copies are used as before).
    /// </summary>
    internal static string? TurnStage()
    {
        try
        {
            if (TurnStateField?.GetValue(CombatManager.Instance) is not { } ts) return null;
            var t = ts.GetType();
            string Of(string name) => t.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(ts) is not { } src ? "none"
                : src.GetType().GetProperty("Task")?.GetValue(src) is Task { IsCompleted: true } ? "signalled" : "awaited";
            return $"turn end {Of("EndTurnSignalSource")}, enemy turn {Of("BeginEnemyTurnSignalSource")}";
        }
        catch (Exception) { return null; }
    }

    /// <summary>The fight copy of <paramref name="record"/> was taken with the turn loop waiting where it waits now (or
    /// either is unknown): only then can it be written back.</summary>
    public static bool SameTurnStage(int record, out string? copyStage, out string? liveStage)
    {
        copyStage = Copies.LastOrDefault(c => c.Record == record && c.Kind == CopyKind.Fight)?.Turn;
        liveStage = TurnStage();
        return copyStage == null || liveStage == null || copyStage == liveStage;
    }

    /// <summary>What of the fight's look the last write-back could not put back: the Back loads instead.</summary>
    public static List<string> LookWrong { get; private set; } = new();
    private static Func<List<string>>? _lookCheck;

    /// <summary>The look compared again with the copy last written back (for the checks).</summary>
    public static List<string> LookNow() => _lookCheck?.Invoke() ?? new();

    private static (string Path, HashSet<int> Starts)? _turnStarts;

    /// <summary>The records that start a turn on the replay's tape (its whole script's fights), worked out once per tape.</summary>
    private static HashSet<int> TurnStarts(ReplayController rc)
    {
        if (_turnStarts is { } t && t.Path == rc.TapePath) return t.Starts;
        var starts = Core.FightTurns.Starts(Core.FightTurns.Of(StepBack.Full(rc)));
        _turnStarts = (rc.TapePath, starts);
        return starts;
    }

    /// <summary>
    /// Before a fight action is issued, with the game idle. None while a player's action waits for their choice (co-op: the
    /// other player acts meanwhile; 0.39.0): the answer completes a task a copy can't hold, so after a write-back the choice
    /// was asked of nobody, or a teammate's completed its task twice. A Back there takes the copy before that action, else loads.
    /// Nor while a hook action is made but not started (0.40.3), for the same reason.
    /// Nor between the turn's end and the enemies' turn, where co-op waits for each player's ready signal (0.40.1): the game
    /// queues the watched player's own, and after a write-back it was gone (9DW7SEPGPVPS #45, three players: a false divergence).
    /// </summary>
    public static void Capture(ReplayController rc, int record)
    {
        if (!On(rc) || !CombatManager.Instance.IsInProgress || Has(record) || ReplayController.AnyAwaitingChoice || CoopQueues.AnyPendingHook || ResumeOrder.AnyHeld
            || TurnStage()?.StartsWith("turn end signalled", StringComparison.Ordinal) == true) return;
        try
        {
            CopyMeasure.Before();
            long t0 = Stopwatch.GetTimestamp();
            var copy = Memento.Capture(Memento.Roots(), Memento.LiveChecksum());
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            copy.Record = record;
            copy.Mark = rc.TakeMark();
            copy.Turn = TurnStage();
            copy.Screen = EnemyNodes.Note();
            copy.Scene = LastingLook.Take();
            copy.TurnStart = TurnStarts(rc).Contains(record);
            Copies.Add(copy);
            Trim();
            CopyMeasure.After(rc, copy, ms, Copies.Count);
        }
        catch (Exception ex) { ModEntry.LogError($"In-room undo: could not copy the run at record #{record}: {ex.Message}"); }
    }

    /// <summary>The enemies' nodes as the fight copy of <paramref name="record"/> noted them (<see cref="EnemyNodes"/>), or null.</summary>
    public static Dictionary<Creature, EnemyNodes.Look>? EnemiesAt(int record) =>
        Copies.LastOrDefault(c => c.Record == record && c.Kind == CopyKind.Fight)?.Screen as Dictionary<Creature, EnemyNodes.Look>;

    /// <summary>
    /// Writes back the copy taken before <paramref name="record"/> and rebuilds the combat screen. Returns a line for the
    /// log, or null when there is no copy. The copies taken after it are dropped (the replay makes them again).
    /// </summary>
    public static async Task<string?> RestoreAsync(ReplayController rc, int record)
    {
        // A resume held for its place (ResumeOrder) belongs to the state that goes: given to the game after the write-back it
        // took an action ID of the state put back (0.40.1).
        ResumeOrder.Reset();
        int at = Copies.FindIndex(c => c.Record == record && c.Kind == CopyKind.Fight);
        // The local player, whose hand the screen shows (CombatScreen.Refresh): watched as another seat it is not the first
        // player (0.32.1: the hand before was the recording player's, so the watched player's card nodes were never matched
        // and "hand-remove" failed for each of the other player's cards).
        if (at < 0 || (ReplayController.Me ?? RunManager.Instance.DebugOnlyGetState()?.Players[0]) is not { PlayerCombatState: { } pcs } player) return null;
        var copy = Copies[at];
        long t0 = Stopwatch.GetTimestamp();
        var handBefore = pcs.Hand.Cards.ToList();
        var creaturesBefore = (player.Creature.CombatState as CombatState)?.Creatures.ToList() ?? new List<Creature>();
        var powersBefore = new Dictionary<Creature, List<MegaCrit.Sts2.Core.Models.PowerModel>>(ReferenceEqualityComparer.Instance);
        foreach (var c in creaturesBefore) powersBefore[c] = c.Powers.ToList();
        var aliveBefore = creaturesBefore.Where(c => c.IsAlive).ToHashSet(ReferenceEqualityComparer.Instance);
        // Effects still running from the decisions after the copy (an arrow's flight back, a tween) can write the
        // model after it is written back (0VSKKWZQY9D2 floor 12: an arrow slot); write it back again until it holds.
        int errors = 0, writes = 0;
        bool exact = false;
        while (writes < 4 && !exact)
        {
            errors += copy.Restore();
            writes++;
            for (int i = 0; i < 5; i++) await rc.NextFrameAsync();
            exact = Memento.LiveChecksum() == copy.Checksum;
        }
        double restoreMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
        var scenes = Copies.Select(c => c.Kind == CopyKind.Fight ? c.Scene : null).ToList();
        Copies.RemoveRange(at + 1, Copies.Count - at - 1);
        // The screen: creatures that came or went get their nodes added or removed, the hand's nodes are matched to the
        // hand; a creature that stays keeps its node, whose power icons are matched to its powers, and whose intent,
        // health bar and power amounts are refreshed.
        var creaturesAfter = (player.Creature.CombatState as CombatState)?.Creatures.ToList() ?? new List<Creature>();
        var result = new CombatScreen.Change { HandBefore = handBefore, Enemies = copy.Screen as Dictionary<Creature, EnemyNodes.Look> };
        result.Removed.AddRange(creaturesBefore.Where(c => !creaturesAfter.Contains(c)));
        result.Spawned.AddRange(creaturesAfter.Where(c => !creaturesBefore.Contains(c)));
        result.Turned.AddRange(creaturesAfter.Where(c => c.Side == CombatSide.Enemy && powersBefore.ContainsKey(c) && c.IsAlive != aliveBefore.Contains(c)));
        long t1 = Stopwatch.GetTimestamp();
        var fails = CombatScreen.Refresh(result);
        // The orb nodes follow the restored orbs (§8.22: an orb without a node ends the action that evokes it), every player's:
        // a teammate's orbs have nodes too (0.49.4).
        foreach (var p in player.RunState.Players)
        {
            try { CombatLoadOrbNodes.Sync(p, fails); }
            catch (Exception ex) { fails.Add("orb-nodes:" + ex.GetType().Name); }
        }
        foreach (var cr in creaturesAfter)
        {
            // A node made again has its powers' icons already; an enemy's intent it shows only when told (0.43.2).
            bool made = result.Spawned.Contains(cr) || result.Turned.Contains(cr);
            if (made && cr.Side != CombatSide.Enemy) continue;
            try { RefreshCreature(cr, made ? cr.Powers.ToList() : powersBefore[cr]); }
            catch (Exception ex) { fails.Add("creature:" + (ex.InnerException ?? ex).GetType().Name); }
        }
        try { Notify?.Invoke(CombatManager.Instance.StateTracker, new object[] { "in-room undo" }); }
        catch (Exception ex) { fails.Add("notify:" + (ex.InnerException ?? ex).GetType().Name); }
        long t2 = Stopwatch.GetTimestamp();
        LookWrong = new List<string>();
        _lookCheck = null;
        if (copy.Scene is { } scene)
        {
            try
            {
                LookWrong.AddRange(LastingLook.Put(scene, scenes, at));
                _lookCheck = () => LastingLook.Differences(scene, scenes, at);
                LookWrong.AddRange(_lookCheck());
            }
            catch (Exception ex) { LookWrong.Add("the look: " + (ex.InnerException ?? ex)); }
        }
        double lookMs = (Stopwatch.GetTimestamp() - t2) * 1000.0 / Stopwatch.Frequency;
        double screenMs = (Stopwatch.GetTimestamp() - t1) * 1000.0 / Stopwatch.Frequency;
        return $"in-memory copy of record #{record} written back in {restoreMs:F1} ms ({writes} write(s), {errors} field errors, checksum {(exact ? "equal to the copy's" : "DIFFERS from the copy's")}), screen in {screenMs:F0} ms, of it the lasting look {lookMs:F1} ms"
            + (fails.Count > 0 ? $" (screen: {string.Join(", ", fails)})" : "");
    }
}
