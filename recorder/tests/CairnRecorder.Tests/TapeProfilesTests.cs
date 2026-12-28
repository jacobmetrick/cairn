using System.Diagnostics;
using System.Text;
using Cairn.Mods;
using Cairn.Tape;
using CairnRecorder;
using Xunit;

namespace CairnRecorder.Tests;

/// <summary>Which of the game's profiles each tape was played on (<c>data/tape-profiles.json</c>): an entry is never lost while its tape is there. All names and IDs are made up.</summary>
public sealed class TapeProfilesTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "cairn-profiles-" + Guid.NewGuid().ToString("N"));
    readonly PlainModFiles _plain;
    readonly Flaky _files;
    readonly List<string> _log = new();
    static readonly GameProfile Modded1 = GameProfile.Create(1, true), Modded2 = GameProfile.Create(2, true), Plain3 = GameProfile.Create(3, false);

    public TapeProfilesTests() { _plain = new PlainModFiles(_dir, "test"); _files = new Flaky(_plain); }
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    /// <summary>Storage that fails as told: as plain files do (throwing), or as the game's does (a list or a read that says nothing).</summary>
    sealed class Flaky(IModFiles files) : IModFiles
    {
        public Func<string, bool> FailWrite = _ => false, FailRead = _ => false, ReadsNull = _ => false;
        public Func<IReadOnlyList<string>, IReadOnlyList<string>>? Listed;
        public bool ExistsNothing;
        public int Writes;
        public string Label => files.Label;
        public byte[]? Read(string name) => FailRead(name) ? throw new IOException(@"C:\Users\ann.example\x") : ReadsNull(name) ? null : files.Read(name);
        public bool Exists(string name) => !ExistsNothing && files.Exists(name);
        public void Append(string name, byte[] data) => files.Append(name, data);
        public void Write(string name, byte[] data) { if (FailWrite(name)) throw new IOException(@"C:\Users\ann.example\x"); Writes++; files.Write(name, data); }
        public void Delete(string name) => files.Delete(name);
        public IReadOnlyList<string> List(string folder) => Listed != null ? Listed(files.List(folder)) : files.List(folder);
        public void CreateFolder(string folder) => files.CreateFolder(folder);
    }

    void Tape(string name) => _plain.WriteText("tapes/" + name, "tape");
    void Raw(string text) => _plain.WriteText(TapeProfiles.FileName, text);
    string? Text() => _plain.ReadText(TapeProfiles.FileName);
    bool Note(string tape, GameProfile? profile, bool resumed = false) { Tape(tape); return TapeProfiles.Note(_files, "tapes", tape, profile, resumed, _log.Add); }
    GameProfile? Of(string tape) => TapeProfiles.Of(_files, tape);

    // ------------------------------------------------------------------ the profile

    [Theory]
    [InlineData("profile1", 1, false)]
    [InlineData("modded/profile1", 1, true)]
    [InlineData("modded/profile3", 3, true)]
    [InlineData("profile999", 999, false)]
    public void The_games_folders_are_read(string folder, int number, bool modded)
    {
        Assert.Equal(GameProfile.Create(number, modded), GameProfile.Read(() => folder, _log.Add));
        Assert.Empty(_log);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("modded/")]
    [InlineData("profile")]
    [InlineData("profile0")]
    [InlineData("profile01")]
    [InlineData("profile1000")]
    [InlineData("profile40000302")]
    [InlineData("profile1/")]
    [InlineData("profile１")]
    [InlineData("Profile1")]
    [InlineData("other/profile1")]
    [InlineData("modded/modded/profile1")]
    [InlineData("user://steam/76561198000266030/profile1")]
    public void Any_other_folder_is_none_and_the_log_does_not_show_it(string? folder)
    {
        Assert.Null(GameProfile.Read(() => folder, _log.Add));
        Assert.DoesNotContain("steam", Assert.Single(_log));
    }

    [Fact]
    public void A_game_that_cannot_say_gives_none()
    {
        Assert.Null(GameProfile.Read(() => throw new InvalidOperationException("/steam/76561198000266030"), _log.Add));
        Assert.Null(GameProfile.Read(() => throw new MissingMethodException("/steam/76561198000266030"), _log.Add));
        Assert.All(_log, l => Assert.DoesNotContain("steam", l));
    }

    // ------------------------------------------------------------------ which tape gets what

    [Fact]
    public void A_new_tape_gets_its_profile_and_the_file_holds_nothing_else()
    {
        Assert.True(Note("A.cairn", Modded1));
        Assert.True(Note("B_take1.cairn", Plain3)); // taken over: the new player's own
        Assert.Equal("""{"version":1,"tapes":{"A.cairn":{"profile":1,"modded":true},"B_take1.cairn":{"profile":3,"modded":false}}}""", Text());
        Assert.Equal(Modded1, Of("A.cairn"));
        Assert.Equal(Plain3, Of("B_take1.cairn"));
        Assert.Null(Of("C.cairn"));
        Assert.Null(Of(null!));
        Assert.Empty(_log);
        Assert.Equal(2, TapeProfiles.LoadAll(new ReadOnlyModFiles(_files)).Count); // as another mod reads it
    }

    [Fact]
    public void A_resumed_tape_keeps_its_entry_or_gets_one()
    {
        Note("A.cairn", Modded1);
        int writes = _files.Writes;
        Assert.True(Note("A.cairn", Modded2, resumed: true));
        Assert.True(Note("A.cairn", null, resumed: true));
        Assert.Equal(Modded1, Of("A.cairn"));
        Assert.Equal(writes, _files.Writes);
        Assert.True(Note("Old.cairn", Modded2, resumed: true)); // from before there were entries
        Assert.Equal(Modded2, Of("Old.cairn"));
        Assert.True(Note("Old2.cairn", null, resumed: true));
        Assert.Null(Of("Old2.cairn"));
    }

    [Fact]
    public void A_new_tape_without_a_profile_does_not_take_over_an_old_entry_of_its_name()
    {
        Assert.True(Note("A.cairn", null)); // a run a replayer drives
        Assert.Null(Text());
        Note("A.cairn", Modded1);
        Note("B.cairn", Modded2);
        Assert.True(Note("A.cairn", null));
        Assert.Null(Of("A.cairn"));
        Assert.Equal(Modded2, Of("B.cairn"));
        Assert.True(Note("A.cairn", Plain3));
        Assert.Equal(Plain3, Of("A.cairn"));
    }

    // ------------------------------------------------------------------ nothing is lost

    [Fact]
    public void Thousands_of_entries_all_stay_and_only_a_gone_tapes_entry_goes()
    {
        const int n = 6000;
        var json = new StringBuilder("{\"version\":1,\"tapes\":{");
        for (int i = 0; i < n; i++)
        {
            string name = $"SEED{i:0000}_CHARACTER_IRONCLAD_1_{1765400000 + i}.cairn";
            Directory.CreateDirectory(Path.Combine(_dir, "tapes"));
            File.WriteAllBytes(Path.Combine(_dir, "tapes", name), Array.Empty<byte>());
            json.Append(i > 0 ? "," : "").Append($"\"{name}\":{{\"profile\":{i % 3 + 1},\"modded\":true}}");
        }
        Raw(json.Append("}}").ToString());
        var clock = Stopwatch.StartNew();
        Assert.True(Note("New.cairn", Modded2));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"took {clock.Elapsed}");
        Assert.Equal(n + 1, TapeProfiles.LoadAll(_files).Count);

        string gone = "SEED0007_CHARACTER_IRONCLAD_1_1765400007.cairn", first = "SEED0000_CHARACTER_IRONCLAD_1_1765400000.cairn";
        _plain.Delete("tapes/" + gone);
        Assert.True(Note("New2.cairn", Modded2));
        var all = TapeProfiles.LoadAll(_files);
        Assert.Equal(n + 1, all.Count);
        Assert.DoesNotContain(gone, all.Keys);
        Assert.Equal(Modded1, all[first]);
    }

    [Fact]
    public void A_list_of_tapes_that_failed_drops_nothing()
    {
        Note("A.cairn", Modded1);
        Note("B.cairn", Modded2);
        var lists = new Func<IReadOnlyList<string>, IReadOnlyList<string>>[]
        {
            _ => throw new IOException(), _ => throw new UnauthorizedAccessException(),
            _ => Array.Empty<string>(),                         // the game's storage, when listing failed at once
            l => l.Where(x => x.Contains("New")).ToList(),      // or on the way
        };
        for (int i = 0; i < lists.Length; i++)
        {
            _files.Listed = lists[i];
            Assert.True(Note($"New{i}.cairn", Plain3));
            Assert.Equal(Modded1, Of("A.cairn"));
            Assert.Equal(Modded2, Of("B.cairn"));
            Assert.Equal(Plain3, Of($"New{i}.cairn"));
        }
        // The folder does not answer at all.
        _files.Listed = l => l.Where(x => x.Contains("New")).ToList();
        _files.ExistsNothing = true;
        Assert.True(Note("New9.cairn", Plain3));
        Assert.Equal(6 + 1, TapeProfiles.LoadAll(_files).Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{\"version\":1,\"tapes\":{\"A.cairn\":{\"profile\":1,\"mod")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"version\":\"1\",\"tapes\":{}}")]
    [InlineData("{\"version\":0,\"tapes\":{}}")]
    [InlineData("{\"version\":1,\"tapes\":[]}")]
    [InlineData("{\"version\":1,\"version\":1,\"tapes\":{}}")]
    [InlineData("{\"version\":1,\"tapes\":{\"A.cairn\":{\"profile\":1,\"modded\":true},\"A.cairn\":{\"profile\":2,\"modded\":true}}}")]
    [InlineData("\0\0\0\0\0\0\0\0")]
    public void A_file_that_is_not_understood_is_put_aside(string text)
    {
        Raw(text);
        Assert.Empty(TapeProfiles.LoadAll(_files));
        Assert.True(Note("Old.cairn", null, resumed: true)); // nothing to write: left where it is
        Assert.Equal(text, Text());
        Assert.True(Note("New.cairn", Modded1));
        Assert.Equal(Modded1, Of("New.cairn"));
        Assert.Equal(text, _plain.ReadText(TapeProfiles.AsideName(1)));
        Raw("also broken");
        Assert.True(Note("New2.cairn", Modded2));
        Assert.Equal(text, _plain.ReadText(TapeProfiles.AsideName(1)));
        Assert.Equal("also broken", _plain.ReadText(TapeProfiles.AsideName(2)));
    }

    [Fact]
    public void One_that_cannot_be_put_aside_stays()
    {
        Raw("broken");
        _files.FailWrite = n => n != TapeProfiles.FileName;
        Assert.False(Note("New.cairn", Modded1));
        Assert.Equal("broken", Text());
        // Put aside, then the new file could not be written: next time the copy that is there counts.
        _files.FailWrite = n => n == TapeProfiles.FileName;
        Assert.False(Note("New.cairn", Modded1));
        _files.FailWrite = _ => false;
        Assert.True(Note("New.cairn", Modded1));
        Assert.Equal("broken", _plain.ReadText(TapeProfiles.AsideName(1)));
        Assert.False(_plain.Exists(TapeProfiles.AsideName(2)));
        Assert.All(_log, l => Assert.DoesNotContain("ann.example", l));
    }

    [Fact]
    public void One_that_cannot_be_read_now_or_is_newer_is_left_alone()
    {
        Note("A.cairn", Modded1);
        string before = Text()!;
        _files.FailRead = n => n == TapeProfiles.FileName;
        Assert.False(Note("B.cairn", Modded2));
        Assert.Empty(TapeProfiles.LoadAll(_files));
        _files.FailRead = _ => false;
        _files.ReadsNull = n => n == TapeProfiles.FileName; // as the game's storage does
        Assert.False(Note("B.cairn", Modded2));
        _files.ReadsNull = _ => false;
        Assert.Equal(before, Text());

        string newer = """{"version":2,"tapes":"elsewhere"}""";
        Raw(newer);
        Assert.False(Note("B.cairn", Modded2));
        Assert.Empty(TapeProfiles.LoadAll(_files));
        Assert.Equal(newer, Text());
        Assert.False(_plain.Exists(TapeProfiles.AsideName(1)));
    }

    [Fact]
    public void Odd_entries_are_not_known_and_stay_with_what_else_the_file_holds()
    {
        string[] odd = { "1", "null", "[]", "{}", "{\"profile\":1}", "{\"modded\":true}", "{\"profile\":0,\"modded\":true}", "{\"profile\":40000302,\"modded\":true}",
            "{\"profile\":\"1\",\"modded\":true}", "{\"profile\":1.5,\"modded\":true}", "{\"profile\":1,\"modded\":1}", "{\"profile\":1,\"profile\":2,\"modded\":true}" };
        for (int i = 0; i < odd.Length; i++) Tape($"Odd{i}.cairn");
        Tape("Good.cairn");
        Raw("\uFEFF{\"version\":1,\"note\":\"x\",\"tapes\":{" + string.Join(",", odd.Select((o, i) => $"\"Odd{i}.cairn\":{o}")) + ",\"Good.cairn\":{\"profile\":2,\"modded\":true,\"later\":5}}}");
        Assert.Equal(new[] { "Good.cairn" }, TapeProfiles.LoadAll(_files).Keys);
        Assert.True(Note("New.cairn", Modded1));
        Assert.Contains("\"later\":5", Text());
        Assert.Contains("\"note\":\"x\"", Text());
        Assert.Contains("\"Odd5.cairn\":{\"modded\":true}", Text());
        Assert.True(Note("Odd5.cairn", Plain3, resumed: true));
        Assert.Equal(Plain3, Of("Odd5.cairn"));
        Assert.Equal(3, TapeProfiles.LoadAll(_files).Count);
    }

    [Fact]
    public void No_storage_or_no_file_is_not_known()
    {
        Assert.Empty(TapeProfiles.LoadAll(null!));
        Assert.Empty(TapeProfiles.LoadAll(_files));
        Assert.Null(TapeProfiles.Of(null!, "A.cairn"));
    }

    // ------------------------------------------------------------------ beside the recording

    TapeSink Sink(string name, Action<string>? log = null) =>
        TapeSink.Create(new FolderTapeStorage(_files, "tapes"), name, CborValue.NewMap().Set(1, "SEED"), log ?? _log.Add);

    void Play(TapeSink sink)
    {
        for (int i = 0; i < 3; i++) sink.Append(Records.MakeAction(1, 1, new byte[] { (byte)i }, "NetPlayCardAction", (uint)i));
        sink.Detach();
        Assert.True(sink.Drain(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void The_entry_is_written_once_the_tape_is_there()
    {
        var sink = Sink("A.cairn");
        bool there = false;
        sink.Beside("Noting", () => { there = _plain.Exists("tapes/A.cairn"); TapeProfiles.Note(_files, "tapes", "A.cairn", Modded1, false, _log.Add); });
        Play(sink);
        Assert.True(there);
        Assert.Equal(Modded1, Of("A.cairn"));
        Assert.Empty(_log);
    }

    [Fact]
    public void An_entry_that_cannot_be_written_does_not_disturb_the_recording()
    {
        _files.FailWrite = n => n == TapeProfiles.FileName;
        var sink = Sink("A.cairn");
        sink.Beside("Noting", () => Assert.False(TapeProfiles.Note(_files, "tapes", "A.cairn", Modded1, false, _log.Add)));
        sink.Beside("Worse", () => throw new InvalidOperationException(@"C:\Users\ann.example"));
        Play(sink);
        Assert.Null(sink.Failed);
        Assert.Equal(3, sink.Written);
        var tape = TapeReader.Read(_plain.Read("tapes/A.cairn"), _plain.Read("tapes/A.cairn" + TapeFormat.TailSuffix));
        Assert.Empty(tape.Problems);
        Assert.Equal(3, tape.Records.Count);
        Assert.Equal(2, _log.Count);
        Assert.All(_log, l => Assert.DoesNotContain("ann.example", l));
    }

    [Fact]
    public void A_tape_that_could_not_be_started_gets_no_entry()
    {

        var sink = TapeSink.Create(new Refusing(), "A.cairn", CborValue.NewMap().Set(1, "SEED"), _log.Add);
        bool ran = false;
        sink.Beside("Noting", () => ran = true);
        sink.Detach();
        Assert.True(sink.Drain(TimeSpan.FromSeconds(10)));
        Assert.NotNull(sink.Failed);
        Assert.False(ran);
    }

    sealed class Refusing : ITapeStorage
    {
        public byte[]? Read(string name) => null;
        public void Append(string name, byte[] data) => throw new IOException("full");
        public void WriteAtomic(string name, byte[] data) => throw new IOException("full");
        public void Delete(string name) { }
    }
}
