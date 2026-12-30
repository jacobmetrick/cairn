using System.Globalization;
using Cairn.Tape;
using Cairn.V1;

namespace Cairn.Server.Runs;

/// <summary>Reads an uploaded tape through the repository's one reader, with the format's limits (spec 6.4). A tape comes from anybody.</summary>
public static class TapeInspector
{
    /// <summary>Raised when the server learns to read more from a tape: older ones are then read again. The same number covers <see cref="RunFileInspector"/>.</summary>
    public const int Version = 2; // 2: the floors a tape can be played from

    public static Inspected Inspect(byte[] file)
    {
        try
        {
            if (TapeFormat.HasMagic(file, 0) && file.Length > TapeFormat.LeadSize && MajorOf(file) > TapeFormat.Major) return new Inspected.NotReadYet();
            var tape = TapeReader.Read(file);
            if (TapeCapabilities.UnknownMustUnderstand(tape.Header).Count > 0) return new Inspected.NotReadYet();
            if (tape.Damaged) return new Inspected.Broken("The tape is damaged.");
            if (tape.Status != TapeStatus.Closed || tape.Index == null) return new Inspected.Unfinished();
            // The index the reader built from the records counts, never the stored one: a tape could claim another's hash.
            return Describe(tape.Header, tape.BuiltIndex, tape.Index.Claims, tape.Index.Repacked);
        }
        catch (TapeLimitException) { return new Inspected.Broken("The tape is past one of the format's limits."); }
        catch (TapeFormatException) { return new Inspected.Broken("This is not a tape the server can read."); }
        // Whatever a made-up tape makes of the reader: it is that tape's fault.
        catch (Exception e) when (e is not OutOfMemoryException) { return new Inspected.Broken($"The tape can't be read ({e.GetType().Name})."); }
    }

    private static Inspected Describe(CborValue header, TapeIndex index, CborValue? claims, bool repacked)
    {
        var run = header.Get(5);
        long start = ReplayedRun.OriginalStartTime(header, claims);
        // Tapes from before the format had it: when the recording started.
        if (!Plain.IsTime(start)) start = header.GetInt(8) ?? 0;
        if (run == null || !run.IsMap || !Plain.IsTime(start)) return new Inspected.Broken("The tape doesn't say which run it is of.");
        if (index.Sha256 is not { Length: 32 } hash) return new Inspected.Broken("The tape has no records.");

        string game = Plain.Text(header.GetText(2), 40);
        var (mode, custom) = Mode(run.GetInt(3) ?? 0, run.Get(7) is { IsTrue: true }, game);
        var facts = new RunFacts
        {
            Seed = Plain.Text(header.GetText(1), 100),
            StartTime = start,
            Characters = Texts(run.Get(1)),
            PlayerCount = Plain.Number(run.GetInt(6) ?? 1, 1, 1000),
            Ascension = Plain.Number(run.GetInt(2)),
            GameMode = mode,
            Custom = custom,
            Acts = Texts(run.Get(10)),
            Modifiers = Texts(run.Get(4)),
            Result = claims?.GetInt(1) switch { 0 => RunResult.Victory, 1 => RunResult.Defeat, 2 => RunResult.Abandoned, _ => RunResult.Unspecified },
            Floor = claims?.GetInt(2) is long floor ? Plain.Number(floor) : null,
            Score = claims?.GetInt(3) is long score ? Math.Clamp(score, -1_000_000_000, 1_000_000_000) : null,
            GameVersion = game,
        };
        BranchFacts? branch = null;
        if (BranchInfo.Of(header) is { } b)
        {
            if (!Plain.IsTime(b.Unix)) return new Inspected.Broken("The tape doesn't say when it was taken over.");
            branch = new BranchFacts(Plain.Text(b.SourceName), b.SourceHash is { Length: 32 } ? b.SourceHash : null, b.Unix);
        }
        string recorder = Plain.Text(branch != null ? BranchInfo.Of(header).RecorderVersion : header.Get(6) is { IsArray: true, Items.Count: > 1 } r ? r.Items[1].Text : "", 40);
        return new Inspected.ReadTape(facts, hash, repacked, facts.Coop ? Seat(header, facts.PlayerCount) : null, PlayerNumbers.Promised(header), recorder, branch, Floors(index));
    }

    /// <summary>
    /// The floors a replay can start from, as Playback finds them (<c>PlaybackTape.Floors</c>): where a room was entered that has a checkpoint, or in a tape
    /// without room entries, the checkpoints' own. A tape that begins mid-run or was interrupted lacks some.
    /// </summary>
    internal static int[] Floors(TapeIndex index)
    {
        var points = index.Checkpoints.Where(c => c.Point is 0 or 1).ToList();
        var records = points.Select(c => c.Record).ToHashSet();
        var rooms = index.Rooms.Where(r => r.Floor is > 0 and <= 10_000 && records.Contains(r.Checkpoint)).Select(r => (int)r.Floor).Distinct().ToArray();
        return (rooms.Length > 0 ? rooms : points.Where(c => c.Floor is > 0 and <= 10_000).Select(c => (int)c.Floor).Distinct()).Order().Take(1000).ToArray();
    }

    /// <summary>
    /// The recording player's place among the run's players, sorted by their IDs. Tapes with stand-ins number them so already (spec 5.14), and an
    /// older tape with real IDs gives the same number, which says nothing about who they are.
    /// </summary>
    private static int? Seat(CborValue header, int players)
    {
        if (header.GetUInt(142) is not ulong own || header.Get(120) is not { IsMap: true } known) return null;
        var ids = known.Pairs.Where(p => p.Key.IsUInt).Select(p => p.Key.U).Distinct().Order().ToList();
        int place = ids.IndexOf(own);
        return place < 0 || place >= Math.Min(players, 64) ? null : place + 1;
    }

    /// <summary>The game renumbered its modes in v0.113: 3 was custom before, and is Dread since (spec 5.15).</summary>
    internal static (string Mode, bool Custom) Mode(long number, bool custom, string gameVersion) => number switch
    {
        1 => ("standard", custom),
        2 => ("daily", custom),
        3 when Before113(gameVersion) => ("standard", true),
        3 => ("dread", custom),
        4 => ("blitz", custom),
        _ => ($"mode-{Plain.Number(number, 0, 999).ToString(CultureInfo.InvariantCulture)}", custom),
    };

    private static bool Before113(string version) => System.Version.TryParse(version.TrimStart('v').Split('-')[0], out var v) && v < new System.Version(0, 113);

    private static string[] Texts(CborValue? list) => list is { IsArray: true } ? list.Items.Take(Plain.MaxItems).Select(i => Plain.Text(i.Text)).ToArray() : [];

    /// <summary>The major version, right after the magic (spec 3.1).</summary>
    private static byte MajorOf(byte[] file) => file[TapeFormat.Magic.Length];
}
