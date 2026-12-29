using System.Collections.Concurrent;
using System.Diagnostics;
using Cairn.Tape;

namespace CairnRecorder;

/// <summary>
/// One tape's writer on a background thread (design 3.1; src/CLAUDE.md: a durable record costs about 1.5 ms, too much
/// for the game thread). The game thread encodes a record and queues its bytes; this thread appends it with
/// <see cref="TapeWriter"/> (encoder plus tail sidecar), cuts at room entries, closes and repacks at the run's end.
/// An I/O failure stops the sink and is reported through <see cref="Failed"/>; the game is never affected.
/// <para>
/// The thread is a background thread, so the process does not wait for it on its own: the game's quit
/// (<see cref="FinishAll(TimeSpan, TimeSpan, Action{string})"/>, called from <c>GameExit</c>) waits for every sink's backlog,
/// close and repack, while they make progress. Before 1.9.2 nothing waited, and a busy machine lost the last records of a tape,
/// or its close, at a quit (v0.115 re-records, 2026-12-12).
/// </para>
/// </summary>
internal sealed class TapeSink : IDisposable
{
    private abstract record Op;
    private sealed record AppendOp(byte[] Record) : Op;
    private sealed record CutOp : Op;
    private sealed record BesideOp(string What, Action Do) : Op;
    private sealed record CloseOp(CborValue? Claims, bool Repack) : Op;
    private sealed record DrainOp(ManualResetEventSlim Done) : Op;

    /// <summary>Every sink whose thread is still running (the game's quit waits for them).</summary>
    private static readonly ConcurrentDictionary<TapeSink, byte> Live = new();

#if CAIRN_SLOW_WRITER
    /// <summary>Test builds only (<c>build.ps1 -SlowWriter</c>): each record waits this long, as on a busy disk.</summary>
    private const int SlowWriterMs = 25;
#endif

    private readonly BlockingCollection<Op> _queue = new(new ConcurrentQueue<Op>());
    private readonly Thread _thread;
    private readonly Func<TapeWriter> _open;
    private readonly ITapeStorage _storage;
    private readonly Action<string> _log;
    private TapeWriter? _writer;
    private volatile string? _failed;
    private volatile bool _closed;
    private volatile bool _repacking;
    private long _steps;

    public string Name { get; }

    /// <summary>The record number the next queued record will get (game thread only).</summary>
    public long NextRecord { get; private set; }

    /// <summary>Set once the writer failed: nothing more is written to this tape.</summary>
    public string? Failed => _failed;

    /// <summary>Records written by this sink (closed tape's index: its record count).</summary>
    public long Written { get; private set; }

    /// <summary>The close was asked for and is durable (the index chunk and trailer are written).</summary>
    public bool Closed => _closed;

    // Player stand-ins (format spec 5.14): every record goes through the map as it is queued, and the last check runs on
    // the writer thread before it is written.
    private readonly PlayerIdMap _ids;
    private readonly IdScan? _scan;

    /// <summary>The last check found an ID: what was found (never the ID). The tape stops there, in progress.</summary>
    public string? IdFound { get; private set; }

    private TapeSink(ITapeStorage storage, string name, long firstRecord, Func<TapeWriter> open, Action<string> log,
        PlayerIdMap? ids = null, IdScan? scan = null)
    {
        _ids = ids ?? PlayerIdMap.None;
        _scan = scan;
        _storage = storage;
        Name = name;
        NextRecord = firstRecord;
        _open = open;
        _log = log;
        _thread = new Thread(Run) { IsBackground = true, Name = "Cairn Recorder tape writer" };
        Live[this] = 0;
        _thread.Start();
    }

    /// <summary>A new tape: the lead and header are written on the writer thread, first.</summary>
    public static TapeSink Create(ITapeStorage storage, string name, CborValue header, Action<string> log,
        PlayerIdMap? ids = null, IdScan? scan = null)
    {
        (ids ?? PlayerIdMap.None).Apply(header);
        if (scan?.Find(header.Encode()) is string form)
            throw new InvalidOperationException($"the header still holds a player's ID ({form}); no tape is written");
        return new(storage, name, 0, () => TapeWriter.Create(storage, name, header), log, ids, scan);
    }

    /// <summary>
    /// A branched tape (format spec 5.11, Take over): the lead and <paramref name="header"/>, then
    /// <paramref name="copied"/> (the source's records, byte for byte) and a cut, written first on the writer thread. The
    /// session's own records then follow from record number <c>copied.Count</c>.
    /// </summary>
    public static TapeSink CreateBranch(ITapeStorage storage, string name, CborValue header, IReadOnlyList<byte[]> copied, Action<string> log,
        PlayerIdMap? ids = null, IdScan? scan = null) =>
        new(storage, name, copied.Count, () =>
        {
            var w = TapeWriter.Create(storage, name, header);
            foreach (var record in copied) w.Append(record);
            w.Cut();
            return w;
        }, log, ids, scan);

    /// <summary>
    /// Continues an in-progress tape (spec 3.3). Opens it at once, on the calling thread, since the caller needs the
    /// record number the session's records start at; a resume happens once per session, at a run's start.
    /// </summary>
    public static TapeSink Resume(ITapeStorage storage, string name, Action<string> log, PlayerIdMap? ids = null, IdScan? scan = null)
    {
        var w = TapeWriter.Resume(storage, name);
        var sink = new TapeSink(storage, name, w.NextRecord, () => w, log, ids, scan);
        return sink;
    }

    /// <summary>Queues a record; returns its record number (spec 2.3: positions, counted from 0).</summary>
    public long Append(CborValue record)
    {
        long n = NextRecord++;
        _ids.Apply(record);
        _queue.Add(new AppendOp(record.Encode()));
        return n;
    }

    /// <summary>Ends a body chunk (spec 3.2, at room entry before the room's checkpoint).</summary>
    public void Cut() => _queue.Add(new CutOp());

    /// <summary>
    /// Work beside the tape, on the writer thread, once the tape's file is there (a tape that could not be written gets none), and
    /// waited for at the game's quit. If it fails, that is logged and the tape goes on.
    /// </summary>
    public void Beside(string what, Action work) => _queue.Add(new BesideOp(what, work));

    /// <summary>Closes the tape (the run ended) with its claims, then repacks it at quality 11 (spec 3.4).</summary>
    public void Close(CborValue? claims, bool repack)
    {
        _queue.Add(new CloseOp(claims, repack));
        _queue.CompleteAdding();
    }

    /// <summary>Stops taking records; what was queued is written, and the tape stays in progress (save and quit).</summary>
    public void Detach() => _queue.CompleteAdding();

    /// <summary>Waits until everything queued so far is written (tests, and the game's exit).</summary>
    public bool Drain(TimeSpan timeout)
    {
        if (_queue.IsAddingCompleted) return _thread.Join(timeout);
        using var done = new ManualResetEventSlim();
        _queue.Add(new DrainOp(done));
        return done.Wait(timeout);
    }

    /// <summary>Records and other steps queued and not yet taken by the writer thread.</summary>
    public int Pending => _queue.Count;

    /// <summary>
    /// The game is quitting: every live sink stops taking records (a sink still open stays in progress, as at a save
    /// and quit) and the calling thread waits for each to write its backlog, its close and its repack. It waits as long
    /// as the writers make progress (a busy disk is slow, not stuck), but gives up once none has finished a step for
    /// <paramref name="stall"/>, or after <paramref name="cap"/> in all, so a disk that does not answer cannot hang the
    /// game's quit; it then logs what was left and returns false. A repack cut short is harmless (it replaces the file
    /// at once; the next launch repacks the closed quality-5 tape).
    /// </summary>
    public static bool FinishAll(TimeSpan stall, TimeSpan cap, Action<string> log) => FinishAll(Live.Keys.ToList(), stall, cap, log);

    internal static bool FinishAll(IReadOnlyList<TapeSink> sinks, TimeSpan stall, TimeSpan cap, Action<string> log)
    {
        foreach (var sink in sinks)
        {
            if (sink._queue.IsAddingCompleted) continue;
            try { sink._queue.CompleteAdding(); } catch (ObjectDisposedException) { }
        }
        var clock = Stopwatch.StartNew();
        var lastProgress = TimeSpan.Zero;
        long progress = sinks.Sum(s => Interlocked.Read(ref s._steps));
        var waiting = sinks.ToList();
        string why = "";
        while (waiting.Count > 0)
        {
            waiting.RemoveAll(s => !s._thread.IsAlive);
            if (waiting.Count == 0) break;
            waiting[0]._thread.Join(TimeSpan.FromMilliseconds(50));
            long now = sinks.Sum(s => Interlocked.Read(ref s._steps));
            if (now != progress) { progress = now; lastProgress = clock.Elapsed; }
            if (clock.Elapsed - lastProgress >= stall) { why = $"no step finished for {stall.TotalSeconds:0.#} s (a stuck disk)"; break; }
            if (clock.Elapsed >= cap) { why = $"still writing after {cap.TotalSeconds:0.#} s (a very busy disk)"; break; }
        }
        waiting.RemoveAll(s => !s._thread.IsAlive);
        foreach (var sink in waiting)
        {
            if (sink._closed && sink._repacking)
                log($"The game quit while tapes/{sink.Name} was being repacked; it is closed, and the next launch repacks it.");
            else
                log($"The game quit before tapes/{sink.Name} was written: {sink._queue.Count} step(s) still queued, {why}. " +
                    "What was written reads back; the rest is lost.");
        }
        return waiting.Count == 0;
    }

    private void Run()
    {
        try { RunOps(); }
        finally { Live.TryRemove(this, out _); }
    }

    private void RunOps()
    {
        foreach (var op in _queue.GetConsumingEnumerable())
        {
            if (op is DrainOp d) { d.Done.Set(); continue; }
            if (_failed != null) { Interlocked.Increment(ref _steps); continue; }
            try
            {
                _writer ??= _open();
                switch (op)
                {
                    case AppendOp a:
#if CAIRN_SLOW_WRITER
                        Thread.Sleep(SlowWriterMs);
#endif
                        if (_scan?.Find(a.Record) is string form)
                        {
                            // The last check (format spec 5.14): the record is not written. A Fault stands in its place and
                            // nothing more is written (the tape stays in progress, as at a full disk).
                            IdFound = $"a record (kind {KindOf(a.Record)}) still held a player's ID ({form})";
                            _writer.Append(Records.MakeFault(IdFound + "; it and the rest of this session are not recorded").Encode());
                            Written++;
                            throw new InvalidDataException(IdFound);
                        }
                        _writer.Append(a.Record);
                        Written++;
                        break;
                    case CutOp:
                        _writer.Cut();
                        break;
                    case BesideOp b:
                        try { b.Do(); }
                        catch (Exception ex) { _log($"{b.What} failed; the recording goes on. {ex.GetType().Name}"); }
                        break;
                    case CloseOp c:
                        _writer.Close(c.Claims);
                        _writer.Dispose();
                        _writer = null;
                        _closed = true;
                        if (c.Repack)
                        {
                            _repacking = true;
                            try { TapeRepack.Repack(_storage, Name); }
                            catch (Exception ex) { _log($"Repacking {Name} failed; the quality-5 tape stays, just as valid. {ex.Message}"); }
                            finally { _repacking = false; }
                        }
                        break;
                }
            }
            catch (Exception ex)
            {
                _failed = $"{ex.GetType().Name}: {ex.Message}";
                _log($"Writing {Name} failed; nothing more is recorded to it (what was written stays readable). {ex}");
                try { _writer?.Dispose(); } catch { /* nothing more to do */ }
                _writer = null;
            }
            Interlocked.Increment(ref _steps);
        }
        _writer?.Dispose();
        _writer = null;
    }

    private static string KindOf(byte[] record)
    {
        try { return CborDecoder.DecodeOne(record).GetUInt(0)?.ToString() ?? "?"; }
        catch (CborException) { return "?"; }
    }

    public void Dispose()
    {
        if (!_queue.IsAddingCompleted) _queue.CompleteAdding();
        _thread.Join(TimeSpan.FromSeconds(30));
    }
}
