using Cairn.Tape;
using CairnRecorder;
using Xunit;

namespace CairnRecorder.Tests;

/// <summary>Decision timing (format spec 5.13): the recorder's clock, and the records read back through Cairn.Tape.</summary>
public class TimingTests
{
    private long _now;
    private const long Unix = 1_797_000_000_000;

    private TapeClock Clock() => new(() => _now, () => Unix + _now);

    private static CborValue Rec(int kind) => CborValue.NewMap().Set(0, (ulong)kind);

    [Fact]
    public void Every_record_gets_its_gap_and_a_segments_first_its_start()
    {
        var c = Clock();
        var early = Rec(3);
        c.Apply(early, c.Take());
        Assert.Null(early.Get(TapeTiming.DeltaKey)); // before any segment: untimed
        _now = 100;
        c.StartSegment();
        _now = 130;
        var a = Rec(3);
        c.Apply(a, c.Take());
        Assert.Equal(30ul, a.GetUInt(TapeTiming.DeltaKey));
        Assert.Equal((ulong)(Unix + 100), a.GetUInt(TapeTiming.SegmentStartKey));
        _now = 130;
        var b = Rec(7);
        c.Apply(b, c.Take());
        Assert.Equal(0ul, b.GetUInt(TapeTiming.DeltaKey)); // always written, even 0
        Assert.Null(b.Get(TapeTiming.SegmentStartKey));
    }

    [Fact]
    public void Think_time_runs_from_the_last_ready_moment_and_leaves_pauses_and_focus_out()
    {
        var c = Clock();
        c.StartSegment();
        _now = 1000;
        c.MarkReady();
        _now = 3000;
        c.SetPaused(true);
        _now = 8000;
        c.SetPaused(false);
        _now = 9000;
        c.SetUnfocused(true);
        _now = 12000;
        c.SetUnfocused(false);
        _now = 13000;
        var input = c.TakeInput();
        Assert.Equal(4000, input.ThinkMs); // 12 s since ready, less 5 s paused and 3 s away
        var r = Rec(1);
        c.Apply(r, c.Take(input));
        Assert.Equal(4000ul, r.GetUInt(TapeTiming.ThinkKey));
        Assert.Equal(13000ul, r.GetUInt(TapeTiming.DeltaKey));
        Assert.Equal(5000ul, r.GetUInt(TapeTiming.PausedKey));
        Assert.Equal(3000ul, r.GetUInt(TapeTiming.UnfocusedKey));
        // The input is the next ready moment.
        _now = 13500;
        Assert.Equal(500, c.TakeInput().ThinkMs);
    }

    [Fact]
    public void No_think_time_before_a_ready_moment_and_lag_from_the_input()
    {
        var c = Clock();
        c.StartSegment();
        _now = 200;
        var input = c.TakeInput();
        Assert.Null(input.ThinkMs);
        _now = 900;
        var r = Rec(1);
        c.Apply(r, c.Take(input));
        Assert.Null(r.Get(TapeTiming.ThinkKey));
        Assert.Equal(700ul, r.GetUInt(TapeTiming.InputLagKey));
    }

    [Fact]
    public void A_held_record_is_timed_at_its_moment_in_tape_order()
    {
        var c = Clock();
        c.StartSegment();
        _now = 1000;
        var held = c.Take();   // a fight end's checkpoint, held until the fight settles
        _now = 1200;
        var after = c.Take();  // a record made while it is held
        _now = 5000;
        var a = Rec(20); c.Apply(a, held);
        var b = Rec(3); c.Apply(b, after);
        var d = Rec(1); c.Apply(d, c.Take());
        Assert.Equal(1000ul, a.GetUInt(TapeTiming.DeltaKey));
        Assert.Equal(200ul, b.GetUInt(TapeTiming.DeltaKey));
        Assert.Equal(3800ul, d.GetUInt(TapeTiming.DeltaKey));
    }

    [Fact]
    public void Speed_is_written_at_a_segments_start_and_when_it_changes()
    {
        var c = Clock();
        c.StartSegment();
        c.SetSpeed("Fast", 1000);
        var a = Rec(3); c.Apply(a, c.Take());
        var b = Rec(3); c.Apply(b, c.Take());
        c.SetSpeed("Instant", 25000);
        var d = Rec(3); c.Apply(d, c.Take());
        Assert.Equal("Fast", a.Get(TapeTiming.SpeedKey).GetText(1));
        Assert.Null(b.Get(TapeTiming.SpeedKey));
        Assert.Equal(25000ul, d.Get(TapeTiming.SpeedKey).GetUInt(2));
        c.StartSegment();
        var e = Rec(4); c.Apply(e, c.Take());
        Assert.NotNull(e.Get(TapeTiming.SpeedKey));
    }

    [Fact]
    public void The_run_clock_reads_segments_leaves_pauses_and_superseded_records_out()
    {
        // Segment 1: three records (1 s, 2 s with 0.5 s paused, 3 s). Resume rolls back to the first checkpoint (#0):
        // records #1 and #2 are superseded. Segment 2: the Session, then 4 s.
        var s = new MemoryTapeStorage();
        var header = CborValue.NewMap().Set(1, "SEED").Set(141, CborValue.Arr(CborValue.UInt(5), CborValue.UInt(9)));
        using (var w = TapeWriter.Create(s, "t.cairn", header))
        {
            w.Append(CborValue.NewMap().Set(0, (ulong)Kind.Checkpoint).Set(1, 0).Set(2, 1).Set(3, 0).Set(4, CborValue.Bin(new byte[] { (byte)'{', (byte)'}' }))
                .Set(23, 1000).Set(24, (ulong)Unix));
            w.Append(Rec(3).Set(23, 2000).Set(25, 500));
            w.Append(Rec(1).Set(22, 1200).Set(23, 3000));
            w.Cut();
            w.Append(CborValue.NewMap().Set(0, (ulong)Kind.Session).Set(2, 1).Set(42, 1).Set(43, 0).Set(23, 0).Set(24, (ulong)Unix + 60_000));
            w.Append(Rec(1).Set(23, 4000).Set(26, 1000));
            w.Append(Rec(3)); // untimed: ends the segment
            w.Append(Rec(3).Set(23, 50)); // still untimed (no key 24 since)
        }
        var t = TapeReader.Read(s.Read("t.cairn")!, s.Read("t.cairn" + TapeFormat.TailSuffix));
        var times = TapeTiming.Times(t.Records);
        Assert.Equal(0, times[0]!.Value.Segment);
        Assert.Equal(6000, times[2]!.Value.Ms);
        Assert.Equal(1200, times[2]!.Value.ThinkMs);
        Assert.Equal(1, times[3]!.Value.Segment);
        Assert.Null(times[5]);
        Assert.Null(times[6]);
        var clock = new RunClock(t.Records);
        Assert.True(t.Records[1].Superseded && t.Records[2].Superseded);
        Assert.Equal(1000, clock.MsAt(0));
        Assert.Equal(1000, clock.MsAt(2));        // superseded: nothing
        Assert.Equal(5000, clock.MsAt(4));        // the game's timer counts unfocused time
        Assert.Equal(4000, clock.ActiveMsAt(4));  // the player's own time does not
        Assert.Equal(5000, clock.MsAt(6));
        Assert.Equal(0, clock.MsAt(-1));
        var gap = clock.Gap(3, 4);
        Assert.Equal((4000L, 0L, 1000L, 3000L), gap);
    }

    [Fact]
    public void A_replayed_run_keeps_the_original_start()
    {
        var run = CborValue.NewMap().Set(9, 1_797_000_100);
        var header = CborValue.NewMap().Set(5, run);
        Assert.Equal(1_797_000_100, ReplayedRun.OriginalStartTime(header));
        header.Set(ReplayedRun.HeaderKey, new ReplayedRun { StartTime = 1_700_000_000, TapeName = "a.cairn" }.ToCbor());
        Assert.Equal(1_700_000_000, ReplayedRun.OriginalStartTime(header));
        Assert.Equal("a.cairn", ReplayedRun.Of(header)!.TapeName);
    }
}
