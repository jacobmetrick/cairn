using Cairn.Tape;
using CairnRecorder;
using Xunit;

namespace CairnRecorder.Tests;

/// <summary>"Name in my tapes" (format spec 5.16): what goes into a header, and that a name never stops a recording. All names and IDs are made up.</summary>
public class NameInTapesTests
{
    const ulong Own = 76561198000266030;
    static readonly PlayerIdMap Map = PlayerIdMap.For(new ulong[] { 1 }, new[] { (Own, 1ul) }, new[] { (@"C:\Users\ann.example", "~") });
    static readonly IdScan Scan = new(Map.Map.Keys);

    static string? For(string? typed, bool replayed = false, List<string>? log = null) => NameInTapes.For(typed, replayed, Map, Scan, m => log?.Add(m));

    [Fact]
    public void Nothing_typed_means_no_name_and_no_word_about_it()
    {
        var log = new List<string>();
        foreach (var none in new[] { null, "", "   ", "\u200B" }) Assert.Null(For(none, log: log));
        Assert.Empty(log);
        Assert.Null(PlayerName.ToCbor(null));
    }

    [Fact]
    public void A_typed_name_is_made_plain()
    {
        Assert.Equal("Ann of the Spire", For("  Ann\n of the\u202E Spire "));
        Assert.Equal("(b)Ann(/b)", For("[b]Ann[/b]"));
        Assert.Equal("安妮", For("安妮"));
    }

    [Fact]
    public void A_replay_that_is_recorded_gets_none() => Assert.Null(For("Ann", replayed: true));

    [Theory]
    [InlineData("76561198000266030")]
    [InlineData("Ann 7656 1198 0002 66030")]
    [InlineData("39 is not it, 40000302 is")] // the account number of the made-up ID, below
    [InlineData(@"C:\Users\ann.example")]
    public void An_ID_or_a_folder_is_left_out_and_never_logged(string typed)
    {
        typed = typed.Replace("40000302", (unchecked((uint)Own)).ToString());
        var log = new List<string>();
        Assert.Null(For(typed, log: log));
        Assert.Single(log);
        Assert.DoesNotContain(typed, log[0]);
    }

    [Fact]
    public void A_named_header_passes_the_last_check_and_a_tape_is_written()
    {
        CborValue Header() => CborValue.NewMap().Set(1, "SEED").Set(141, Records.Ints(new long[] { (long)PlayerNumbers.Capability })).Set(142, 1ul);
        var mem = new MemoryTapeStorage();
        foreach (var typed in new[] { "Ann", Own.ToString(), (unchecked((uint)Own)).ToString(), "" })
        {
            var header = Header();
            if (PlayerName.ToCbor(For(typed)) is { } name) header.Set(PlayerName.HeaderKey, name);
            string file = "t" + mem.Files.Count + ".cairn";
            var sink = TapeSink.Create(mem, file, header, m => Assert.Fail(m), Map, Scan);
            sink.Cut();
            sink.Append(Records.MakeAction(1, 1, new byte[] { 1 }, "X", 1));
            sink.Detach();
            Assert.True(sink.Drain(TimeSpan.FromSeconds(10)));
            var read = TapeReader.Read(mem.Read(file), mem.Read(file + TapeFormat.TailSuffix)).Header;
            Assert.Equal(typed == "Ann" ? "Ann" : null, PlayedParts.Of(read)[0].Name);
            if (typed != "Ann") Assert.Equal(Header().Encode(), read.Encode()); // as before there were names
        }
    }
}
