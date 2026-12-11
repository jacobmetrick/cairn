using System.Collections.Concurrent;
using Cairn.Tape;

namespace CairnRecorder;

/// <summary>
/// One tape's writer on a background thread (design 3.1; src/CLAUDE.md: a durable record costs about 1.5 ms, too much
/// for the game thread). The game thread encodes a record and queues its bytes; this thread appends it with
/// <see cref="TapeWriter"/> (encoder plus tail sidecar), cuts at room entries, closes and repacks at the run's end.
/// An I/O failure stops the sink and is reported through <see cref="Failed"/>; the game is never affected.
/// </summary>
internal sealed class TapeSink : IDisposable
{
    private abstract record Op;
    private sealed record AppendOp(byte[] Record) : Op;
    private sealed record CutOp : Op;
    private sealed record CloseOp(CborValue? Claims, bool Repack) : Op;
    private sealed record DrainOp(ManualResetEventSlim Done) : Op;

    private readonly BlockingCollection<Op> _queue = new(new ConcurrentQueue<Op>());
    private readonly Thread _thread;
    private readonly Func<TapeWriter> _open;
    private readonly ITapeStorage _storage;
    private readonly Action<string> _log;
    private TapeWriter? _writer;
    private volatile string? _failed;

    public string Name { get; }

    /// <summary>The record number the next queued record will get (game thread only).</summary>
    public long NextRecord { get; private set; }

    /// <summary>Set once the writer failed: nothing more is written to this tape.</summary>
    public string? Failed => _failed;

    /// <summary>Records written by this sink (closed tape's index: its record count).</summary>
    public long Written { get; private set; }

    private TapeSink(ITapeStorage storage, string name, long firstRecord, Func<TapeWriter> open, Action<string> log)
    {
        _storage = storage;
        Name = name;
        NextRecord = firstRecord;
        _open = open;
        _log = log;
        _thread = new Thread(Run) { IsBackground = true, Name = "Cairn Recorder tape writer" };
        _thread.Start();
    }

    /// <summary>A new tape: the lead and header are written on the writer thread, first.</summary>
    public static TapeSink Create(ITapeStorage storage, string name, CborValue header, Action<string> log) =>
        new(storage, name, 0, () => TapeWriter.Create(storage, name, header), log);

    /// <summary>
    /// Continues an in-progress tape (spec 3.3). Opens it at once, on the calling thread, since the caller needs the
    /// record number the session's records start at; a resume happens once per session, at a run's start.
    /// </summary>
    public static TapeSink Resume(ITapeStorage storage, string name, Action<string> log)
    {
        var w = TapeWriter.Resume(storage, name);
        var sink = new TapeSink(storage, name, w.NextRecord, () => w, log);
        return sink;
    }

    /// <summary>Queues a record; returns its record number (spec 2.3: positions, counted from 0).</summary>
    public long Append(CborValue record)
    {
        long n = NextRecord++;
        _queue.Add(new AppendOp(record.Encode()));
        return n;
    }

    /// <summary>Ends a body chunk (spec 3.2, at room entry before the room's checkpoint).</summary>
    public void Cut() => _queue.Add(new CutOp());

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

    private void Run()
    {
        foreach (var op in _queue.GetConsumingEnumerable())
        {
            if (op is DrainOp d) { d.Done.Set(); continue; }
            if (_failed != null) continue;
            try
            {
                _writer ??= _open();
                switch (op)
                {
                    case AppendOp a:
                        _writer.Append(a.Record);
                        Written++;
                        break;
                    case CutOp:
                        _writer.Cut();
                        break;
                    case CloseOp c:
                        _writer.Close(c.Claims);
                        _writer.Dispose();
                        _writer = null;
                        if (c.Repack)
                        {
                            try { TapeRepack.Repack(_storage, Name); }
                            catch (Exception ex) { _log($"Repacking {Name} failed; the quality-5 tape stays, just as valid. {ex.Message}"); }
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
        }
        _writer?.Dispose();
        _writer = null;
    }

    public void Dispose()
    {
        if (!_queue.IsAddingCompleted) _queue.CompleteAdding();
        _thread.Join(TimeSpan.FromSeconds(30));
    }
}
