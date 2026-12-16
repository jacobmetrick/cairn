using System.Text.RegularExpressions;
using CairnPlayback.Core;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Runs;

namespace CairnPlayback;

/// <summary>
/// Compares the game's state checksum after every action with the tape's checksum records (kind 7, registry 3.6). The
/// game raises <c>ChecksumTracker.ChecksumGenerated</c> with an ID, the checksum of its full combat state
/// (<c>NetFullCombatState</c>) and a description of what just ran; a tape records the same three. Records are matched by
/// order, not ID, and the descriptions keep the two in step: a recorded checksum the replay does not produce is skipped
/// when the next few records hold the live description. The first differing checksum is reported as a divergence at that
/// exact action; boundaries only show a difference at the next room, turn or combat. Steps before a seek's checkpoint are
/// not expected. Ported from cairn-old-spgn <c>ChecksumCheck</c> (c32aeabb), without the combat loader, step back and
/// the choice-ID settling of SPGN starts (a checkpoint carries its counters, design 5.3).
/// </summary>
internal sealed class ChecksumCheck
{
    private const int LookAhead = 8;
    // Object hashes ("(9540996)") and creature combat IDs ("#C279"), which are not in the state checksum and
    // can differ: 9LJM56441HVB #2202, after a resume, recorded a potion on "Test Subject #C273", the replay on "#C279".
    private static readonly Regex ObjectHash = new(@"\(\d+\)|#C\d+", RegexOptions.Compiled);

    private readonly ReplayController _replay;
    private readonly List<(ReplayStep Step, ChecksumRecord Record)> _expected;
    private int _next;

    /// <summary>The next recorded checksum to match; a Back writes it back with its copy (<see cref="StepBack"/>).</summary>
    internal int Next { get => _next; set { RewoundOver += Math.Max(0, _next - value); _next = value; } }
    /// <summary>Recorded checksums expected again after Backs.</summary>
    public int RewoundOver { get; private set; }
    private ChecksumTracker? _tracker;

    public int Compared { get; private set; }
    public int Differing { get; private set; }
    public int SkippedRecorded { get; private set; }
    public int Unmatched { get; private set; }
    public int Expected => _expected.Count;
    /// <summary>The last fight's leftovers the first checksum after the load settled, or null.</summary>
    public CombatLeftovers.Values? Settled { get; private set; }

    public ChecksumCheck(ReplayController replay, ReplayScript script)
    {
        _replay = replay;
        _expected = new List<(ReplayStep, ChecksumRecord)>();
        foreach (var s in script.Steps)
            if (s.Record is ChecksumRecord c && s.Role is not (StepRole.Discarded or StepRole.ResumeEcho))
                _expected.Add((s, c));
    }

    public bool HasRecords => _expected.Count > 0;

    /// <summary>
    /// The record of the next recorded checksum not matched yet, or null. Checksums are matched as the game makes them,
    /// not waited for, so at the player's speed the last move's checksum can still be to come while the replay waits at
    /// the next decision (Take over: the copy ends before it, docs/TAKE-OVER.md section 3).
    /// </summary>
    public int? PendingRecord => _next < _expected.Count ? _expected[_next].Step.Record.Index : null;

    public void Attach()
    {
        if (_expected.Count == 0) return;
        _tracker = RunManager.Instance.ChecksumTracker;
        _tracker.ChecksumGenerated += OnChecksum;
    }

    public void Detach()
    {
        if (_tracker != null) _tracker.ChecksumGenerated -= OnChecksum;
        _tracker = null;
    }

    private static string Normalize(string? context) => ObjectHash.Replace(context ?? "", "").Trim();

    private void OnChecksum(NetChecksumData data, string context, NetFullCombatState full)
    {
        string live = Normalize(context);
        if (_next >= _expected.Count) { Unmatched++; return; }
        int match = -1;
        for (int i = _next; i < _expected.Count && i < _next + LookAhead; i++)
            if (_replay.PastBranchGap(_expected[i].Step.Record.Index)) break;
            else if (Normalize(_expected[i].Record.Context) == live) { match = i; break; }
        if (match < 0) { Unmatched++; return; }
        SkippedRecorded += match - _next;
        var (step, record) = _expected[match];
        _next = match + 1;
        Compared++;
        if (Compared == 1 && _replay.LeftoversFromCheckpoint)
            _replay.Log.Line($"#{record.Index}: the first checksum after the load {(data.checksum == record.Value ? "matches" : "differs")} with the last fight's leftovers from the checkpoint (key 6).");
        if (data.checksum == record.Value) return;
        // The first checksum after the load, out of a fight, from a checkpoint without key 6 (an older recorder): the
        // last fight's leftovers settle it (CombatLeftovers).
        if (Compared == 1 && !_replay.LeftoversFromCheckpoint && _replay.Script.StartRecord != null
            && RunManager.Instance.DebugOnlyGetState() is { } run)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            if (CombatLeftovers.Find(full, record.Value) is { } leftovers)
            {
                CombatLeftovers.Apply(run, leftovers);
                Settled = leftovers;
                _replay.Log.Line($"#{record.Index}: the first checksum after the load settled the last fight's leftovers the save does not hold ({leftovers}; searched in {sw.ElapsedMilliseconds} ms).");
                return;
            }
            _replay.Log.Line($"#{record.Index}: no last-fight leftovers make the first checksum after the load match ({sw.ElapsedMilliseconds} ms).");
        }
        Differing++;
        if (Differing == 1) DumpStates(record, full);
        if (Differing == 1)
            _replay.Diverge(step, "state checksum", $"after {live} the game's state differs from the recording (checksum {data.checksum}, recorded {record.Value}, record #{record.Index}); later differences are counted in the log", pause: false);
    }

    /// <summary>
    /// At the first differing checksum: the live <c>NetFullCombatState</c> and, when the tape holds a full dump there
    /// (Checksum key 5, a recorder with <c>dump_combat_states</c>), the recorded one, decoded with the game's own reader,
    /// as JSON in <c>checks/state-RECORD-live.json</c> and <c>-recorded.json</c> for a field diff.
    /// </summary>
    private void DumpStates(ChecksumRecord record, NetFullCombatState live)
    {
        try
        {
            var opts = new System.Text.Json.JsonSerializerOptions
            {
                IncludeFields = true, WriteIndented = true, MaxDepth = 128,
                ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles,
            };
            string stem = $"checks/state-{record.Index}-{DateTime.Now:HHmmss}";
            WorkDir.Write(stem + "-live.json", System.Text.Json.JsonSerializer.Serialize(live, opts));
            if (record.Raw.Bytes(5) is not { Length: > 0 } bytes) return;
            var reader = new MegaCrit.Sts2.Core.Multiplayer.Serialization.PacketReader();
            reader.Reset(bytes);
            object recorded = new NetFullCombatState();
            typeof(NetFullCombatState).GetMethod("Deserialize", new[] { reader.GetType() })!.Invoke(recorded, new object[] { reader });
            WorkDir.Write(stem + "-recorded.json", System.Text.Json.JsonSerializer.Serialize((NetFullCombatState)recorded, opts));
            _replay.Log.Line($"#{record.Index}: the live and recorded full states are in {WorkDir.Where(stem)}-live.json and -recorded.json.");
        }
        catch (Exception ex) { _replay.Log.Line($"#{record.Index}: the full states could not be written: {ex.GetType().Name}: {ex.Message}"); }
    }

    /// <summary>One line for the replay log.</summary>
    public string Summary() =>
        $"State checksums: {Compared} of {_expected.Count} recorded compared, {Differing} differ"
        + (SkippedRecorded > 0 ? $", {SkippedRecorded} recorded ones not produced by the replay" : "")
        + (Unmatched > 0 ? $", {Unmatched} live ones without a recorded match" : "") + ".";
}
