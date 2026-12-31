using System.Text.Json;
using Cairn.Mods;

namespace CairnHistory;

/// <summary>One of a run's tapes on the server.</summary>
/// <param name="Name">Its file's name, by which Playback's list has it once it is here.</param>
/// <param name="Here">On this computer.</param>
/// <param name="Shareable">It can have a public link.</param>
internal sealed record SyncedTape(string Name, bool Here, string Computer, int Seat, bool Shareable);

/// <summary>A run that the server has, as Cairn Sync tells of it (<c>SyncDoor.Runs</c>). Game-free.</summary>
/// <param name="Run">The server's name of it.</param>
/// <param name="Copy">Cairn Sync has its run file, which the game here doesn't.</param>
/// <param name="There">The star and the note on the server.</param>
/// <param name="Agreed">What it and this computer last both said.</param>
/// <param name="OnServer">False: it was there before the server was put back from a backup.</param>
internal sealed record SyncedRun(string Run, long Start, string Seed, bool Copy, RunMark There, RunMark Agreed, bool OnServer, IReadOnlyList<SyncedTape> Tapes)
{
    public string Key => RunMarks.KeyOf(Start, Seed);

    /// <summary>The computers its tapes came from.</summary>
    public IReadOnlyList<string> Computers => Tapes.Select(t => t.Computer).Where(c => c.Length > 0).Distinct().ToList();

    /// <summary>An odd entry is left out, and so is a run that the server can't read yet.</summary>
    public static IReadOnlyList<SyncedRun> Read(string json)
    {
        using var document = JsonDocument.Parse(json);
        var all = new List<SyncedRun>();
        foreach (var run in document.RootElement.EnumerateArray())
            if (TapedRun.Text(run, "run") is { Length: > 0 } name && TapedRun.Text(run, "seed") is { Length: > 0 } seed)
                all.Add(new SyncedRun(name, TapedRun.Number(run, "start") ?? 0, seed, TapedRun.True(run, "copy"), new RunMark(TapedRun.True(run, "starred"), TapedRun.Text(run, "note") ?? ""),
                    new RunMark(TapedRun.True(run, "agreed_starred"), TapedRun.Text(run, "agreed_note") ?? ""), TapedRun.True(run, "on_server"),
                    TapedRun.Items(run, "tapes").Select(t => new SyncedTape(TapedRun.Text(t, "name") ?? "", TapedRun.True(t, "here"), TapedRun.Text(t, "computer") ?? "", (int)(TapedRun.Number(t, "seat") ?? 0), TapedRun.True(t, "shareable"))).ToList()));
        return all;
    }

    /// <summary>The stars and notes to take over from the server, as nothing here is newer. What is newer here Cairn Sync sends.</summary>
    /// <param name="here">What the player says of the run with that key.</param>
    public static List<SyncedRun> ToTake(IEnumerable<SyncedRun> runs, Func<string, RunMark> here) =>
        runs.Where(r => r.OnServer && here(r.Key) is var mine && mine != r.There && RunMarks.Merge(mine, r.Agreed, r.There) == r.There).ToList();
}
