using System.Text;
using Cairn.Mods;
using Cairn.Tape;
using CairnRecorder;
using Xunit;

namespace CairnRecorder.Tests;

/// <summary>The mods' storage (src/Cairn.Mods, plain-file backend): the tape writer on it, crash safety, migration.</summary>
public sealed class ModFilesTests : IDisposable
{
    static readonly RunKey Key = new("SEED1", 1700000000, "CHARACTER.IRONCLAD", 1);
    readonly string _dir = Path.Combine(Path.GetTempPath(), "cairn-modfiles-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    static CborValue Header(RunKey k) => CborValue.NewMap().Set(1, k.Seed)
        .Set(5, CborValue.NewMap().Set(1, CborValue.Arr(CborValue.Str(k.Character))).Set(3, (ulong)k.GameMode).Set(9, (ulong)k.StartTime));

    static void Room(TapeSink sink, int floor)
    {
        sink.Cut();
        long cp = sink.Append(Records.MakeCheckpoint(1, floor, Encoding.UTF8.GetBytes("{\"floor\":" + floor + "}"), 8, null, null));
        sink.Append(Records.MakeBoundary(1, null, null, floor, 0, "MonsterRoom", null, null, null, null, null, null, cp));
        for (int i = 0; i < 3; i++) sink.Append(Records.MakeAction(1, 1, new byte[] { (byte)i }, "NetPlayCardAction", (uint)i));
    }

    [Fact]
    public void Folder_name_is_the_games()
    {
        // ModStorageRules.FolderNameFor in v0.115's sts2.dll: lower case, then 8 bytes of the id's SHA-256.
        Assert.Equal("cairnrecorder-7a75b30c05ff7899", ModFileNames.FolderNameFor("CairnRecorder"));
        Assert.Equal("cairnplayback-8a6aec4b9f503a61", ModFileNames.FolderNameFor("CairnPlayback"));
    }

    [Fact]
    public void Tape_names_fit_the_games_limit()
    {
        var k = new RunKey(new string('S', 40), long.MaxValue, "CHARACTER." + new string('X', 40), 99);
        string name = TapeCatalog.NewName(k, Array.Empty<string>());
        Assert.Null(ModFileNames.Check("tapes/" + name + TapeFormat.TailSuffix));
        Assert.NotNull(ModFileNames.Check("tapes/.hidden"));
        Assert.NotNull(ModFileNames.Check("tapes/../x"));
        Assert.NotNull(ModFileNames.Check(new string('a', 73)));
    }

    [Fact]
    public void A_run_written_through_plain_files_reads_clean_and_resumes()
    {
        var files = new PlainModFiles(_dir, "test");
        var tapes = new FolderTapeStorage(files, "tapes");
        string name = TapeCatalog.NewName(Key, tapes.Names(TapeCatalog.Extension));
        var sink = TapeSink.Create(tapes, name, Header(Key), _ => { });
        Room(sink, 1);
        Room(sink, 2);
        sink.Detach();
        Assert.True(sink.Drain(TimeSpan.FromSeconds(10)));
        Assert.Null(sink.Failed);
        Assert.Equal(new[] { name }, tapes.Names(TapeCatalog.Extension));
        Assert.Equal(new[] { "tapes/" + name, "tapes/" + name + TapeFormat.TailSuffix }, files.List("tapes"));

        // A crash mid-append: the body chunk's bytes only partly on disk. The reader drops the torn chunk, the
        // records it held are in the tail sidecar, and a resume goes on from them.
        byte[] before = files.Read("tapes/" + name)!;
        files.Append("tapes/" + name, new byte[] { 0x43, 0x41, 0x49, 0x52, 0x4e, 1, 2, 3 });
        var torn = TapeReader.Read(files.Read("tapes/" + name), files.Read("tapes/" + name + TapeFormat.TailSuffix));
        Assert.Equal(before.Length, torn.ValidLength);
        long records = torn.Records.Count;

        var resumed = TapeSink.Resume(tapes, name, _ => { });
        Assert.Equal(records, resumed.NextRecord);
        Room(resumed, 3);
        resumed.Close(CborValue.NewMap().Set(1, 0ul), repack: true);
        Assert.True(resumed.Drain(TimeSpan.FromSeconds(30)));
        Assert.Null(resumed.Failed);
        var tape = TapeReader.Read(files.Read("tapes/" + name), files.Read("tapes/" + name + TapeFormat.TailSuffix));
        Assert.Empty(tape.Problems);
        Assert.Equal(TapeStatus.Closed, tape.Status);
        Assert.True(tape.Index.Repacked);
        Assert.Equal(new[] { "tapes/" + name }, files.List("tapes"));
        Assert.False(files.Exists("tapes/" + name + TapeFormat.TailSuffix));
    }

    [Fact]
    public void Temp_files_go_at_open_and_scratch_is_emptied()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "data", "tapes"));
        File.WriteAllText(Path.Combine(_dir, "data", "tapes", ".x.cairn.tmp"), "half");
        File.WriteAllText(Path.Combine(_dir, "data", "keep.txt"), "kept");
        var files = new PlainModFiles(Path.Combine(_dir, "data"), "test");
        Assert.False(File.Exists(Path.Combine(_dir, "data", "tapes", ".x.cairn.tmp")));
        Assert.Equal("kept", files.ReadText("keep.txt"));
        var scratch = new PlainModFiles(Path.Combine(_dir, "scratch"), "s");
        scratch.WriteText("a/b.txt", "x");
        Assert.Equal(new[] { "a/b.txt" }, scratch.List("a"));
        scratch = new PlainModFiles(Path.Combine(_dir, "scratch"), "s", clear: true);
        Assert.Empty(scratch.List("a"));
        Assert.Throws<IOException>(() => files.Write("../out.txt", new byte[1]));
    }

    [Fact]
    public void Migration_copies_verifies_then_deletes_and_keeps_conflicts()
    {
        string legacy = Path.Combine(_dir, "CairnRecorder");
        Directory.CreateDirectory(Path.Combine(legacy, "tapes"));
        File.WriteAllBytes(Path.Combine(legacy, "tapes", "a.cairn"), new byte[] { 1, 2, 3 });
        File.WriteAllBytes(Path.Combine(legacy, "tapes", "a.cairn.tail"), new byte[] { 4 });
        File.WriteAllBytes(Path.Combine(legacy, "tapes", "b.cairn"), new byte[] { 5 });
        File.WriteAllText(Path.Combine(legacy, "config.json"), "{\"enabled\":false}");
        var to = new PlainModFiles(Path.Combine(_dir, "cairnrecorder-x", "data"), "new");
        to.Write("tapes/b.cairn", new byte[] { 9 }); // another file of that name: both kept
        var log = new List<string>();

        var r = LegacyMigration.Run(legacy, to, new[] { "tapes" }, new[] { "config.json" }, log.Add, new[] { "config.json" });
        Assert.Equal(3, r.Moved);
        Assert.Equal(1, r.Kept);
        Assert.Single(log);
        Assert.Equal(new byte[] { 1, 2, 3 }, to.Read("tapes/a.cairn"));
        Assert.Equal(new byte[] { 4 }, to.Read("tapes/a.cairn.tail"));
        Assert.Equal(new byte[] { 9 }, to.Read("tapes/b.cairn"));
        Assert.Equal("{\"enabled\":false}", to.ReadText("config.json"));
        Assert.False(File.Exists(Path.Combine(legacy, "tapes", "a.cairn")));
        Assert.False(File.Exists(Path.Combine(legacy, "config.json")));
        Assert.True(File.Exists(Path.Combine(legacy, "tapes", "b.cairn")));

        // A copy already made (a crash before the original went): verified as the same and the original deleted.
        File.WriteAllBytes(Path.Combine(legacy, "tapes", "a.cairn"), new byte[] { 1, 2, 3 });
        // Settings the mod rewrote: the new one wins.
        File.WriteAllText(Path.Combine(legacy, "config.json"), "{}");
        r = LegacyMigration.Run(legacy, to, new[] { "tapes" }, new[] { "config.json" }, log.Add, new[] { "config.json" });
        Assert.Equal(2, r.AlreadyThere);
        Assert.False(File.Exists(Path.Combine(legacy, "tapes", "a.cairn")));
        Assert.False(File.Exists(Path.Combine(legacy, "config.json")));
        Assert.Equal("{\"enabled\":false}", to.ReadText("config.json"));

        File.Delete(Path.Combine(legacy, "tapes", "b.cairn"));
        LegacyMigration.Run(legacy, to, new[] { "tapes" }, new[] { "config.json" }, log.Add);
        Assert.False(Directory.Exists(legacy));
    }

    [Fact]
    public void Outside_reads_stay_narrow()
    {
        var outside = new PlainOutsideFiles();
        string mod = Path.Combine(_dir, "mods", "SomeMod");
        Directory.CreateDirectory(mod);
        File.WriteAllText(Path.Combine(mod, "SomeMod.json"), "{\"id\":\"SomeMod\"}");
        File.WriteAllText(Path.Combine(mod, "a.json"), "{\"id\":\"SomeMod\",\"spgn\":{}}");
        File.WriteAllText(Path.Combine(mod, "SomeMod.dll"), "dll");
        File.WriteAllText(Path.Combine(_dir, "mods", "secret.txt"), "not the mod's");

        // The manifest named for the id is the only file read when it is there; another JSON file is not a fallback then.
        Assert.Null(outside.ReadManifest(mod, "SomeMod", t => t.Contains("spgn")));
        Assert.Equal("{\"id\":\"SomeMod\"}", outside.ReadManifest(mod, "SomeMod", t => true));
        File.Delete(Path.Combine(mod, "SomeMod.json"));
        Assert.Contains("spgn", outside.ReadManifest(mod, "SomeMod", t => t.Contains("spgn")));

        Assert.NotNull(outside.HashModFile(mod, Path.Combine(mod, "SomeMod.dll")));
        Assert.Null(outside.HashModFile(mod, Path.Combine(_dir, "mods", "secret.txt")));
        Assert.Null(outside.ReadDeclaredText(mod, "../secret.txt", 1 << 20));
        Assert.Null(outside.ReadDeclaredText(mod, "SomeMod.dll", 2));

        // A file outside the storage is read only once the player picked it (with its sidecar), or a folder of them.
        string tape = Path.Combine(_dir, "picked", "x.cairn");
        Directory.CreateDirectory(Path.GetDirectoryName(tape)!);
        File.WriteAllText(tape, "tape");
        File.WriteAllText(tape + TapeFormat.TailSuffix, "tail");
        Assert.Throws<UnauthorizedAccessException>(() => outside.ReadPicked(tape, 100));
        Assert.False(outside.PickedExists(tape + TapeFormat.TailSuffix));
        outside.Pick(tape);
        Assert.Equal("tape", Encoding.UTF8.GetString(outside.ReadPicked(tape, 100)));
        Assert.True(outside.PickedExists(tape + TapeFormat.TailSuffix));
        Assert.Throws<InvalidDataException>(() => outside.ReadPicked(tape, 3));
        Assert.Throws<UnauthorizedAccessException>(() => outside.ReadPicked(Path.Combine(_dir, "mods", "secret.txt"), 100));
        var other = new PlainOutsideFiles();
        Assert.Equal(new[] { tape }, other.PickFolder(Path.GetDirectoryName(tape)!, ".cairn"));
        Assert.Equal("tail", Encoding.UTF8.GetString(other.ReadPicked(tape + TapeFormat.TailSuffix, 100)));

        var none = new NoOutsideFiles();
        Assert.Null(none.HashModFile(mod, Path.Combine(mod, "SomeMod.dll")));
        Assert.Throws<UnauthorizedAccessException>(() => none.ReadPicked(tape, 100));
    }

    [Fact]
    public void Another_mods_storage_is_only_read()
    {
        var files = new ReadOnlyModFiles(new PlainModFiles(Path.Combine(_dir, "other", "data"), "mod_data/other/data", tidy: false));
        Assert.Throws<IOException>(() => files.Write("tapes/a.cairn", new byte[1]));
        Assert.Throws<IOException>(() => files.Append("tapes/a.cairn", new byte[1]));
        Assert.Throws<IOException>(() => files.Delete("tapes/a.cairn"));
        Assert.Throws<IOException>(() => files.CreateFolder("tapes"));
        Assert.False(Directory.Exists(Path.Combine(_dir, "other")));
        Assert.Empty(files.List("tapes"));
    }
}
