using System.Diagnostics;
using System.Text;
using Cairn.Tape;
using CairnRecorder;
using Xunit;

namespace CairnRecorder.Tests;

/// <summary>
/// The game's quit waits for the tape writer (1.9.2). Before, the writer was a background thread nothing waited for:
/// on a busy machine a quit right after a replay left one v0.115 tape unclosed and another without its last records.
/// </summary>
public class QuitTests
{
    static readonly RunKey Key = new("SEED1", 1700000000, "CHARACTER.IRONCLAD", 1);

    static CborValue Header() => CborValue.NewMap().Set(1, Key.Seed)
        .Set(5, CborValue.NewMap().Set(1, CborValue.Arr(CborValue.Str(Key.Character))).Set(3, (ulong)Key.GameMode).Set(9, (ulong)Key.StartTime));

    /// <summary>A disk that takes its time (or, with <see cref="Stuck"/>, never answers) on every append.</summary>
    sealed class SlowStorage : ITapeStorage
    {
        public readonly MemoryTapeStorage Mem = new();
        public int DelayMs;
        public readonly ManualResetEventSlim Stuck = new(true);
        private readonly object _gate = new();
        public byte[] Read(string name) { lock (_gate) return Mem.Read(name); }
        public void Append(string name, byte[] data)
        {
            Stuck.Wait();
            if (DelayMs > 0) Thread.Sleep(DelayMs);
            lock (_gate) Mem.Append(name, data);
        }
        public void WriteAtomic(string name, byte[] data) { Stuck.Wait(); lock (_gate) Mem.WriteAtomic(name, data); }
        public void Delete(string name) { Stuck.Wait(); lock (_gate) Mem.Delete(name); }
    }

    static void Fill(TapeSink sink, int records)
    {
        sink.Cut();
        for (int i = 0; i < records; i++) sink.Append(Records.MakeAction(1, 1, new byte[] { (byte)i }, "NetPlayCardAction", (uint)i));
    }

    static Tape ReadBack(SlowStorage s, string name) =>
        TapeReader.Read(s.Read(name), s.Read(name + TapeFormat.TailSuffix));

    [Fact]
    public void The_quit_writes_a_slow_writers_backlog_close_and_repack()
    {
        var slow = new SlowStorage { DelayMs = 3 };
        string ended = "ended.cairn", open = "open.cairn";
        var a = TapeSink.Create(slow, ended, Header(), _ => { });
        var b = TapeSink.Create(slow, open, Header(), _ => { });
        Fill(a, 60);
        a.Close(CborValue.NewMap().Set(1, 1ul), repack: true); // the run ended just before the quit
        Fill(b, 60);                                            // a run still open at the quit
        Assert.True(a.Pending > 10 && b.Pending > 10);          // the backlog is there when the quit comes

        var log = new List<string>();
        Assert.True(TapeSink.FinishAll(new[] { a, b }, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(60), log.Add));
        Assert.Empty(log);

        var closed = ReadBack(slow, ended);
        Assert.Empty(closed.Problems);
        Assert.Equal(TapeStatus.Closed, closed.Status);
        Assert.True(closed.Index.Repacked);
        Assert.Equal(60, closed.Records.Count);
        Assert.Null(slow.Read(ended + TapeFormat.TailSuffix));

        var inProgress = ReadBack(slow, open);
        Assert.Equal(TapeStatus.InProgress, inProgress.Status);
        Assert.False(inProgress.Damaged);
        Assert.Equal(60, inProgress.Records.Count);
        Assert.NotNull(slow.Read(open + TapeFormat.TailSuffix));
    }

    [Fact]
    public void A_stuck_disk_does_not_hang_the_quit()
    {
        var slow = new SlowStorage();
        slow.Stuck.Reset();
        var sink = TapeSink.Create(slow, "stuck.cairn", Header(), _ => { });
        Fill(sink, 5);
        sink.Close(null, repack: false);
        var log = new List<string>();
        var clock = Stopwatch.StartNew();
        Assert.False(TapeSink.FinishAll(new[] { sink }, TimeSpan.FromMilliseconds(300), TimeSpan.FromSeconds(60), log.Add));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5));
        Assert.Single(log);
        Assert.Contains("stuck.cairn", log[0]);
        slow.Stuck.Set();
        Assert.True(sink.Drain(TimeSpan.FromSeconds(10)));
        Assert.Equal(TapeStatus.Closed, ReadBack(slow, "stuck.cairn").Status);
    }

    [Fact]
    public void A_killed_writer_leaves_a_tape_the_next_start_reads_and_resumes()
    {
        // A crash gets no quit: whatever reached the disk is read back, a torn last chunk is dropped (spec 3.3), and
        // the tape resumes from what is durable.
        var mem = new MemoryTapeStorage();
        var sink = TapeSink.Create(mem, "crash.cairn", Header(), _ => { });
        Fill(sink, 4);
        Fill(sink, 3);
        Assert.True(sink.Drain(TimeSpan.FromSeconds(10)));
        sink.Dispose();
        var whole = mem.Read("crash.cairn");
        // The crash came mid-cut: part of the next chunk reached the tape, the tail still holds its records.
        var torn = whole.Concat(whole.Skip(whole.Length / 2).Take(17)).ToArray();
        mem.Files["crash.cairn"] = torn;
        var tape = TapeReader.Read(torn, mem.Read("crash.cairn" + TapeFormat.TailSuffix));
        Assert.Equal(TapeStatus.InProgress, tape.Status);
        Assert.Equal(7, tape.Records.Count);
        var resumed = TapeSink.Resume(mem, "crash.cairn", _ => { });
        Assert.Equal(7, resumed.NextRecord);
        Fill(resumed, 2);
        resumed.Close(null, repack: false);
        Assert.True(resumed.Drain(TimeSpan.FromSeconds(10)));
        var after = TapeReader.Read(mem.Read("crash.cairn"), mem.Read("crash.cairn" + TapeFormat.TailSuffix));
        Assert.Empty(after.Problems);
        Assert.Equal(TapeStatus.Closed, after.Status);
        Assert.Equal(9, after.Records.Count);
        Assert.Null(mem.Read("crash.cairn" + TapeFormat.TailSuffix));
    }
}

public class QuitBoundTests
{
    [Fact]
    public void A_busy_disk_is_waited_for_past_the_stall_while_it_makes_progress()
    {
        var slow = new SlowStorageForBound { DelayMs = 15 };
        var sink = TapeSink.Create(slow, "busy.cairn", CborValue.NewMap().Set(1, "S"), _ => { });
        sink.Cut();
        for (int i = 0; i < 60; i++) sink.Append(Records.MakeAction(1, 1, new byte[] { (byte)i }, "NetPlayCardAction", (uint)i));
        sink.Close(null, repack: false);
        var log = new List<string>();
        // About 1 s of writing (two appends a record), each step well inside the 300 ms stall.
        Assert.True(TapeSink.FinishAll(new[] { sink }, TimeSpan.FromMilliseconds(300), TimeSpan.FromSeconds(60), log.Add));
        Assert.Empty(log);
        Assert.Equal(TapeStatus.Closed, TapeReader.Read(slow.Mem.Read("busy.cairn")).Status);
    }

    [Fact]
    public void The_cap_ends_the_wait_even_with_progress()
    {
        var slow = new SlowStorageForBound { DelayMs = 20 };
        var sink = TapeSink.Create(slow, "long.cairn", CborValue.NewMap().Set(1, "S"), _ => { });
        sink.Cut();
        for (int i = 0; i < 200; i++) sink.Append(Records.MakeAction(1, 1, new byte[] { (byte)i }, "NetPlayCardAction", (uint)i));
        var log = new List<string>();
        Assert.False(TapeSink.FinishAll(new[] { sink }, TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(400), log.Add));
        Assert.Contains("still writing", Assert.Single(log));
        Assert.True(sink.Drain(TimeSpan.FromSeconds(30)));
    }

    sealed class SlowStorageForBound : ITapeStorage
    {
        public readonly MemoryTapeStorage Mem = new();
        public int DelayMs;
        private readonly object _gate = new();
        public byte[] Read(string name) { lock (_gate) return Mem.Read(name); }
        public void Append(string name, byte[] data) { Thread.Sleep(DelayMs); lock (_gate) Mem.Append(name, data); }
        public void WriteAtomic(string name, byte[] data) { lock (_gate) Mem.WriteAtomic(name, data); }
        public void Delete(string name) { lock (_gate) Mem.Delete(name); }
    }
}
