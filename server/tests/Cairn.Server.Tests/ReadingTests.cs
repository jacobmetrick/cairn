using System.Text;
using Cairn.Server.Runs;
using Cairn.V1;

namespace Cairn.Server.Tests;

/// <summary>What the server makes of files, which can come from anybody.</summary>
public sealed class ReadingTests
{
    private static string Vectors()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
            if (Directory.Exists(Path.Combine(folder.FullName, "format", "vectors"))) return Path.Combine(folder.FullName, "format", "vectors");
        throw new DirectoryNotFoundException("format/vectors");
    }

    private static Inspected Vector(string name) => TapeInspector.Inspect(File.ReadAllBytes(Path.Combine(Vectors(), name + ".cairn")));

    [Fact]
    public void Every_vector_gets_a_plain_answer()
    {
        string[] files = Directory.GetFiles(Vectors(), "*.cairn");
        Assert.True(files.Length > 30);
        Assert.All(files, f =>
        {
            var read = TapeInspector.Inspect(File.ReadAllBytes(f));
            if (Path.GetFileName(f).StartsWith("hostile-", StringComparison.Ordinal)) Assert.IsType<Inspected.Broken>(read);
        });
        Assert.IsType<Inspected.ReadTape>(Vector("minimal-closed"));
        Assert.IsType<Inspected.NotReadYet>(Vector("rejected-major"));
        Assert.IsType<Inspected.NotReadYet>(Vector("unknown-capability-must"));
        Assert.IsType<Inspected.Broken>(Vector("unknown-capability-may")); // names no time at all, which every Recorder writes
        Assert.IsType<Inspected.Unfinished>(Vector("in-progress-tail"));
        Assert.IsType<Inspected.Broken>(Vector("corrupt-middle-chunk"));
        Assert.IsType<Inspected.Broken>(Vector("rejected-magic"));
        Assert.NotNull(Assert.IsType<Inspected.ReadTape>(Vector("branched")).Branch);
    }

    [Fact]
    public void A_tape_says_which_run_it_is_of()
    {
        var read = Assert.IsType<Inspected.ReadTape>(TapeInspector.Inspect(MadeUp.Coop(2).Tape()));
        Assert.Equal(("SEED1", MadeUp.Noon, 2, 5, "standard"), (read.Facts.Seed, read.Facts.StartTime, read.Facts.PlayerCount, read.Facts.Ascension, read.Facts.GameMode));
        Assert.Equal((RunResult.Victory, 48, 1234L), (read.Facts.Result, read.Facts.Floor!.Value, read.Facts.Score!.Value));
        Assert.Equal((2, true, "1.30.0"), (read.Seat!.Value, read.WithoutAccountIds, read.RecorderVersion));
        Assert.Null(read.Branch);

        var again = Assert.IsType<Inspected.ReadTape>(TapeInspector.Inspect(MadeUp.Coop(2).Tape(recompressed: true)));
        Assert.Equal(read.ContentHash, again.ContentHash);
        Assert.Equal((false, true), (read.Recompressed, again.Recompressed));
    }

    [Fact]
    public void A_seat_never_tells_who_it_is()
    {
        // An old tape with real account IDs: the seat is their place, as stand-ins would number them.
        var old = MadeUp.Coop(1) with { Players = [76561190000000009, 76561190000000003], Capabilities = [1, 2, 3, 4, 5, 7] };
        var read = Assert.IsType<Inspected.ReadTape>(TapeInspector.Inspect(old.Tape()));
        Assert.Equal((2, false), (read.Seat!.Value, read.WithoutAccountIds));
    }

    [Theory]
    [InlineData("v0.111.1", 3, "standard", true)]
    [InlineData("v0.115.0", 3, "dread", false)]
    [InlineData("v0.115.0", 4, "blitz", false)]
    [InlineData("v0.115.0", 12, "mode-12", false)]
    public void The_mode_goes_by_the_games_version(string game, int mode, string name, bool custom)
    {
        var facts = Assert.IsType<Inspected.ReadTape>(TapeInspector.Inspect((new MadeUp { Game = game, Mode = mode }).Tape())).Facts;
        Assert.Equal((name, custom), (facts.GameMode, facts.Custom));
    }

    [Fact]
    public void A_run_file_matches_its_tape()
    {
        foreach (var run in new[] { new MadeUp(), MadeUp.Coop(1) })
        {
            var file = Assert.IsType<Inspected.ReadRunFile>(RunFileInspector.Inspect(run.RunFile())).Facts;
            var tape = Assert.IsType<Inspected.ReadTape>(TapeInspector.Inspect(run.Tape())).Facts;
            Assert.Equal(tape.MatchKey(), file.MatchKey());
            Assert.Equal((RunResult.Victory, 48, 2712), (file.Result, file.Floor!.Value, file.RunTimeSeconds!.Value));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"seed\":\"X\",\"start_time\":1765454400,\"players\":[]}")]
    [InlineData("{\"seed\":5,\"start_time\":\"x\",\"players\":7}")]
    [InlineData("{\"seed\":\"X\",\"start_time\":1e300,\"players\":[{\"character\":\"A\"}]}")]
    public void Junk_is_no_run_file(string text) => Assert.IsType<Inspected.Broken>(RunFileInspector.Inspect(Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void Made_up_run_files_do_no_harm()
    {
        Assert.IsType<Inspected.Broken>(RunFileInspector.Inspect(Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("[", 100_000)))));
        string players = string.Join(',', Enumerable.Repeat("{\"character\":\"A\\u0000\\u202E\\nB\"}", 5000));
        var facts = Assert.IsType<Inspected.ReadRunFile>(RunFileInspector.Inspect(Encoding.UTF8.GetBytes($$"""{"seed":"{{new string('s', 9000)}}","start_time":1765454400,"players":[{{players}}],"ascension":-4,"game_mode":99}"""))).Facts;
        Assert.Equal((100, 64, "AB", 0, "mode-99"), (facts.Seed.Length, facts.Characters.Length, facts.Characters[0], facts.Ascension, facts.GameMode));
    }

    [Fact]
    public void Only_plain_file_names_are_taken()
    {
        Assert.All(["a.cairn", "2025-12-11 IRONCLAD A5.cairn", "1765454400_SEED.cairn"], n => Assert.True(FileNames.IsPlain(n, ".cairn"), n));
        Assert.All(["", ".cairn", "a.run", "../a.cairn", "a/b.cairn", "a\\b.cairn", "C:a.cairn", "a\nb.cairn", "a\u202Eb.cairn", "nul.cairn", "COM1.x.cairn", ".hidden.cairn", new string('a', 200) + ".cairn"], n => Assert.False(FileNames.IsPlain(n, ".cairn"), n));
    }
}
