using Cairn.Mods;
using Cairn.Runs;

namespace CairnHistory;

/// <summary>
/// Which runs have tapes, and the runs that have nothing else: unfinished ones, imported ones, those of other computers and those taken over from a tape.
/// Their run files are made by Playback, one in each frame, and once in a launch.
/// </summary>
internal sealed class TapeRuns
{
    /// <summary>The run files made from tapes, by the run's name and its tapes' sizes. Null: it can't be made.</summary>
    private static readonly Dictionary<string, (LocalRun Run, string Json)?> Made = new(StringComparer.Ordinal);

    private Dictionary<string, TapedRun> _of = new(StringComparer.Ordinal);
    private Queue<TapedRun> _toMake = new();
    private Dictionary<string, LocalRun> _only = new(StringComparer.Ordinal);
    private IReadOnlyList<string> _names = [];
    /// <summary>What it was made from the last time.</summary>
    private (string Said, IReadOnlyCollection<string> Synced) _from = ("", []);

    public PlaybackDoor.State Playback { get; private set; }
    public bool Any => _of.Count > 0 || _names.Count > 0;

    /// <summary>The runs without a file of the game's.</summary>
    public IEnumerable<LocalRun> Only => _only.Values;

    public TapedRun? Of(LocalRun run) => _of.GetValueOrDefault(run.File);

    /// <summary>Whether it has one, also when there is no Playback to play it.</summary>
    public bool Has(LocalRun run) => _of.ContainsKey(run.File) || _names.Count > 0 && _names.Any(n => TapeNames.IsOf(n, run.Summary.Seed, run.Start));

    /// <summary>Nothing is known: another profile is open.</summary>
    public void Clear() => (_of, _only, _toMake, _names, _from) = (new(StringComparer.Ordinal), new(StringComparer.Ordinal), new(), [], ("", []));

    /// <summary>Looks at all tapes again, in the background. What is known stays until then.</summary>
    /// <param name="synced">The runs whose run file Cairn Sync has, by their keys. It is the game's own, so none is made from the tape.</param>
    /// <param name="done">On the game's thread: whether something is another than before.</param>
    public void Look(GameProfile profile, IReadOnlyDictionary<string, LocalRun> synced, Action<bool> done)
    {
        var state = PlaybackDoor.Look();
        void Took(string said, Action take)
        {
            bool other = Playback != state || _from.Said != said || !_from.Synced.SequenceEqual(synced.Keys);
            if (AllRuns.Profile?.Folder == profile.Folder) { Playback = state; if (other) { _from = (said, synced.Keys.ToList()); take(); } }
            done(other);
        }
        if (state != PlaybackDoor.State.Ready)
        {
            Background.Do("Listing the tapes", PlaybackDoor.RecordersTapes, names => Took(string.Join('\n', names ?? []), () => { Clear(names ?? []); }));
            return;
        }
        PlaybackDoor.RunsLater(said => Background.Do("Listing the tapes", () => Sort(profile, synced, TapedRun.Read(said)), sorted => Took(said, () =>
        {
            Clear([]);
            foreach (var run in sorted ?? [])
            {
                _of[run.Run] = run;
                if (run.HasRunFile) continue;
                if (run.Branch == null && synced.GetValueOrDefault(RunMarks.KeyOf(run.Start, run.Seed)) is { } its) _only[run.Run] = its with { File = run.Run };
                else if (Made.TryGetValue(KeyOf(run), out var known)) { if (known is { } old) _only[run.Run] = old.Run; }
                else _toMake.Enqueue(run);
            }
        })));

        void Clear(IReadOnlyList<string> names) => (_of, _only, _toMake, _names) = (new(StringComparer.Ordinal), new(StringComparer.Ordinal), new(), names);
    }

    /// <summary>Leaves out the runs that belong to another of the game's profiles.</summary>
    private static List<TapedRun> Sort(GameProfile profile, IReadOnlyDictionary<string, LocalRun> synced, IReadOnlyList<TapedRun> all)
    {
        var kept = new List<TapedRun>();
        // A run that was played on another of the game's profiles isn't one of this list. The Recorder notes it, and else its run file tells.
        var played = TapeProfiles.LoadAll(ModFiles.SiblingStorage("CairnRecorder"));
        var files = new GameRunFiles();
        var elsewhere = files.Profiles.Where(p => p.Folder != profile.Folder).SelectMany(p => files.Names(p)).ToHashSet(StringComparer.Ordinal);
        foreach (var run in all)
        {
            // Unless both profiles are the same user's on the server: then the run is in this list as well.
            if (!run.HasRunFile && (run.Branch != null || !synced.ContainsKey(RunMarks.KeyOf(run.Start, run.Seed))) && (run.Tapes.Any(t => played.TryGetValue(t.Tape[(t.Tape.LastIndexOf('/') + 1)..], out var whose) && whose.Folder != profile.Folder) || run.Branch == null && elsewhere.Contains(run.Start + ".run"))) continue;
            kept.Add(run);
        }
        return kept;
    }

    /// <summary>Makes the next one.</summary>
    /// <returns>False: none is left.</returns>
    public bool MakeNext()
    {
        if (!_toMake.TryDequeue(out var run)) return false;
        Made[KeyOf(run)] = null;
        if (PlaybackDoor.RunFile(run.Run) is { } json && LocalRun.Of(run.Run, System.Text.Encoding.UTF8.GetBytes(json), run.Tapes.Select(t => t.Player ?? 0).Take(1).ToList()) is { } made)
        {
            made = made with
            {
                Unfinished = run.InProgress,
                // Two runs of one seed and start: the one taken over is of when that was.
                Summary = run.Branch is long taken ? made.Summary with { StartTime = taken } : made.Summary,
            };
            made = made with { Record = made.Record.With(made.Summary) };
            Made[KeyOf(run)] = (made, json);
            _only[run.Run] = made;
        }
        return true;
    }

    /// <summary>The run file that was made for it. Null: it has one of the game's.</summary>
    public static string? FileOf(LocalRun run) => run.Synced != null ? null : Made.Values.FirstOrDefault(m => m?.Run.File == run.File)?.Json;

    private static string KeyOf(TapedRun run) => run.Run + "|" + string.Join(',', run.Tapes.Select(t => t.Size));
}
