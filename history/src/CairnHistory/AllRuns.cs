using Cairn.Mods;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Platform;

namespace CairnHistory;

/// <summary>
/// All runs of the open profile: the game's files, those that have only a tape, and those of other computers. Read when the main menu appears, so that the page
/// opens with what is known already, and kept for the whole launch. What takes time is done in the background, and <see cref="Changed"/> is raised only when
/// something is another then. Everything here is called, and tells, on the game's thread.
/// </summary>
internal static class AllRuns
{
    /// <summary>What was read in this launch, for each of the game's profiles.</summary>
    private static readonly Dictionary<string, LocalRuns> Known = new(StringComparer.Ordinal);
    /// <summary>Those of them that the game has a file of.</summary>
    private static IReadOnlyList<LocalRun> _files = [];
    private static bool _busy, _loading, _looking, _lookAgain, _listening;
    /// <summary>Cairn Sync has told of something new that isn't looked at yet.</summary>
    private static bool _syncDue, _syncNow;
    private static int _tapesHere;
    private static long _lookedAt;
    private static object? _watcher;
    /// <summary>To be done once the tapes have been looked at.</summary>
    private static readonly List<Action> After = [];

    public static GameProfile? Profile { get; private set; }
    /// <summary>The newest first.</summary>
    public static IReadOnlyList<LocalRun> List { get; private set; } = [];
    /// <summary>The profile's files are being read for the first time, so <see cref="List"/> says nothing yet.</summary>
    public static bool Reading { get; private set; }
    public static (int Done, int Of)? Progress { get; private set; }
    public static int Unreadable { get; private set; }
    /// <summary>What Cairn Sync tells of the open profile.</summary>
    public static SyncRuns Synced { get; private set; } = SyncRuns.None;
    public static TapeRuns Tapes { get; } = new();
    /// <summary>The stars and notes.</summary>
    public static Marks Kept { get; } = new(() => HistoryStorage.Files.ReadText(RunMarks.FileName), text => { try { HistoryStorage.Files.WriteText(RunMarks.FileName, text); return true; } catch (Exception e) { ModEntry.LogError($"The notes could not be written: {e.GetType().Name}"); return false; } });

    public static bool HasTape(LocalRun run) => Tapes.Has(run) || Synced.Of(run) is { OnServer: true, Tapes.Count: > 0 };
    public static bool AnyTape => Tapes.Any || Synced.All.Any(r => r.OnServer && r.Tapes.Count > 0);

    /// <summary>The runs, or what is known of them, are others. Also raised while they are read for the first time.</summary>
    public static event Action? Changed;

    /// <summary>A page shows the runs, so what Cairn Sync tells is looked at at once.</summary>
    public static void Watch(object by, bool on)
    {
        if (on) _watcher = by; else if (_watcher == by) _watcher = null;
        if (on && _syncDue) LoadSync();
    }

    /// <summary>Looks for what is new since the last time. What is known of the open profile is there at once.</summary>
    public static void Read()
    {
        var profile = OpenProfile.Now(ModEntry.LogError);
        if (Profile?.Folder != profile?.Folder)
        {
            (Profile, List, _files, Synced, Unreadable, Progress, Reading) = (profile, [], [], SyncRuns.None, 0, null, profile != null);
            Tapes.Clear();
        }
        if (profile == null) return;
        if (!_listening && SyncWay.IsThere) { SyncWay.Listen(() => { _syncDue = true; if (_watcher != null) LoadSync(); }); _listening = true; }
        if (_busy) return;
        if (!Known.TryGetValue(profile.Folder, out var known))
        {
            var files = new GameRunFiles();
            Known[profile.Folder] = known = new LocalRuns(name => files.Read(profile, name), Mine);
        }
        (_busy, _syncDue) = (true, false);
        var mine = Mine;
        long began = System.Environment.TickCount64;
        Background.Do("Reading the runs", () =>
        {
            var runs = known.Update(new GameRunFiles().Names(profile), (done, of) => Background.Later("runs", () => { if (Reading && Profile?.Folder == profile.Folder) { Progress = (done, of); Changed?.Invoke(); } }));
            var synced = SyncRuns.None;
            try { synced = SyncRuns.Load(profile.Folder, Keys(runs), mine); }
            catch (Exception ex) { ModEntry.LogError($"Cairn Sync's runs could not be read: {ex.GetType().Name}"); }
            return (Runs: runs, Synced: synced, Known: true);
        }, found =>
        {
            _busy = false;
            if (Profile?.Folder != profile.Folder) { Read(); return; }
            bool other = Reading;
            (Reading, Progress) = (false, null);
            if (found.Known)
            {
                ModEntry.Log($"{found.Runs.Count} runs in {System.Environment.TickCount64 - began} ms, {known.Unreadable} files not readable.{(found.Synced.Connected ? $" {found.Synced.Only.Count} more of other computers." : "")}");
                other |= known.Unreadable != Unreadable || !found.Runs.SequenceEqual(_files, ReferenceEqualityComparer.Instance);
                (_files, Unreadable) = (found.Runs, known.Unreadable);
                other |= Take(found.Synced);
            }
            // What can be shown is shown first: looking through many tapes takes a moment.
            if (other) Merge();
            LookAtTapes();
            if (_syncDue && _watcher != null) LoadSync();
        });
    }

    private static HashSet<string> Keys(IReadOnlyList<LocalRun> runs) => runs.Select(Marks.KeyOf).ToHashSet(StringComparer.Ordinal);

    /// <returns>Whether it is another than before.</returns>
    private static bool Take(SyncRuns synced)
    {
        bool other = !synced.IsSame(Synced);
        Synced = synced;
        return synced.TakeMarks(Kept) || other;
    }

    /// <summary>All runs in one list.</summary>
    private static void Merge()
    {
        var taped = Tapes.Only.ToList();
        var there = Keys(taped);
        List = _files.Concat(taped).Concat(Synced.Only.Where(r => !there.Contains(r.Key)).Select(r => r.Value)).OrderByDescending(r => r.Start).ThenBy(r => r.File, StringComparer.Ordinal).ToList();
        Changed?.Invoke();
    }

    /// <summary>Cairn Sync has something new. While many files arrive it says so every half a second, so the tapes, which take a moment, are looked at less often.</summary>
    /// <param name="now">The tapes too, whatever is new.</param>
    /// <param name="then">Done once they have been looked at.</param>
    public static void LoadSync(bool now = false, Action? then = null)
    {
        if (then != null) After.Add(then);
        _syncNow |= now;
        if (_busy || _loading || Profile is not { } profile) { _syncDue = true; return; }
        (now, _syncNow, _loading, _syncDue) = (_syncNow, false, true, false);
        var (files, mine) = (_files, Mine);
        Background.Do<SyncRuns?>("Cairn Sync's runs", () => SyncRuns.Load(profile.Folder, Keys(files), mine), synced =>
        {
            _loading = false;
            if (Profile?.Folder != profile.Folder) return;
            if (synced != null && Take(synced)) Merge();
            if (now || TapesHere() != _tapesHere)
            {
                if (now || System.Environment.TickCount64 - _lookedAt > 5000) LookAtTapes();
                else Tree.CreateTimer(5).Timeout += () => Background.Safely("Cairn Sync", () => LoadSync());
            }
            if (_syncDue && (_watcher != null || _syncNow)) LoadSync();
        });
    }

    private static int TapesHere() => Synced.All.Sum(r => r.Tapes.Count(t => t.Here));

    /// <param name="then">Done once they have been looked at.</param>
    public static void LookAtTapes(Action? then = null)
    {
        if (then != null) After.Add(then);
        // Reading the runs ends with looking at the tapes.
        if (Profile is not { } profile || _busy) return;
        if (_looking) { _lookAgain = true; return; }
        long began = System.Environment.TickCount64;
        (_looking, _lookAgain, _lookedAt, _tapesHere) = (true, false, began, TapesHere());
        Tapes.Look(profile, Synced.Only, other =>
        {
            _looking = false;
            if (_lookAgain || Profile?.Folder != profile.Folder) { if (other && Profile?.Folder == profile.Folder) Merge(); LookAtTapes(); return; }
            ModEntry.Log($"Cairn Playback: {Tapes.Playback}. Tapes looked at in {System.Environment.TickCount64 - began} ms.");
            MakeRuns(other);
        });
    }

    /// <summary>The runs that have only a tape, one in each frame.</summary>
    private static void MakeRuns(bool other)
    {
        if (_looking) return;
        bool more = false;
        try { more = Tapes.MakeNext(); }
        catch (Exception ex) { ModEntry.LogError($"No run from a tape: {ex.GetType().Name}"); more = true; }
        if (more) { Tree.Connect(SceneTree.SignalName.ProcessFrame, Callable.From(() => Background.Safely("tapes", () => MakeRuns(true))), (uint)GodotObject.ConnectFlags.OneShot); return; }
        if (other) Merge();
        var after = After.ToList();
        After.Clear();
        foreach (var then in after) Background.Safely("after the tapes", then);
    }

    private static SceneTree Tree => (SceneTree)Engine.GetMainLoop();

    /// <summary>The account's IDs, to know the player's own seat in a co-op run. Compared only.</summary>
    private static HashSet<ulong> Mine => _mine ??= AccountIds();
    private static HashSet<ulong>? _mine;
    private static HashSet<ulong> AccountIds()
    {
        var mine = new HashSet<ulong>();
        foreach (var platform in Enum.GetValues<PlatformType>())
            try { mine.Add(PlatformUtil.GetLocalPlayerId(platform)); }
            catch (Exception) { } // a platform that isn't there: Steam is off
        return mine;
    }
}

/// <summary>The runs are read while the player is still in the main menu, which also comes again with another profile and after a run.</summary>
[HarmonyPatch(typeof(NMainMenu), nameof(NMainMenu._Ready))]
internal static class ReadAtMainMenu
{
    private static void Postfix() => Background.Later("the main menu", AllRuns.Read);
}

/// <summary>What takes longer than a frame should.</summary>
internal static class Background
{
    /// <param name="then">On the game's thread, with what came of it. If it failed, which is logged: nothing.</param>
    public static void Do<T>(string what, Func<T> work, Action<T?> then) => _ = Task.Run(() =>
    {
        T? made = default;
        try { made = work(); }
        catch (Exception ex) { ModEntry.LogError($"{what} failed: {ex.GetType().Name}"); }
        Later(what, () => then(made));
    });

    /// <summary>On the game's thread, at the end of the frame.</summary>
    public static void Later(string what, Action action) => Callable.From(() => Safely(what, action)).CallDeferred();

    public static void Safely(string what, Action action)
    {
        try { action(); }
        catch (Exception ex) { ModEntry.LogError($"{what}: {ex}"); }
    }
}
