namespace Cairn.Server.Runs;

/// <summary>
/// Reads uploaded files one after another, and gives up on one that takes too long. Even within the format's limits a made-up tape can need most of a
/// gigabyte for a moment, so only one is in the memory at a time, its bytes included; an ordinary one takes some 20 ms. The readers can't be stopped, but
/// the limits end them; until then an abandoned one keeps the place.
/// </summary>
public sealed class FileReading : IDisposable
{
    private static readonly TimeSpan MostTime = TimeSpan.FromSeconds(30);
    private readonly SemaphoreSlim _place = new(1);

    /// <summary>What reads, and since which version. Tests put others here.</summary>
    internal Func<byte[], Inspected> Tape { get; set; } = TapeInspector.Inspect;
    internal Func<byte[], Inspected> RunFile { get; set; } = RunFileInspector.Inspect;
    internal int Version { get; set; } = TapeInspector.Version;

    public Task<Inspected?> ReadTapeAsync(Func<Task<byte[]?>> load, CancellationToken cancel) => ReadAsync(f => Tape(f), load, cancel);
    public Task<Inspected?> ReadRunFileAsync(Func<Task<byte[]?>> load, CancellationToken cancel) => ReadAsync(f => RunFile(f), load, cancel);

    /// <summary>Null: there are no bytes.</summary>
    private async Task<Inspected?> ReadAsync(Func<byte[], Inspected> read, Func<Task<byte[]?>> load, CancellationToken cancel)
    {
        await _place.WaitAsync(cancel);
        Task<Inspected?>? work = null;
        try
        {
            if (await load() is not { } file) return null;
            work = Task.Run(() =>
            {
                try { return (Inspected?)read(file); }
                catch (OutOfMemoryException) { return new Inspected.Broken("Reading the file takes too much memory."); }
                finally { _place.Release(); }
            }, CancellationToken.None);
        }
        finally { if (work == null) _place.Release(); }
        try { return await work.WaitAsync(MostTime, cancel); }
        catch (TimeoutException) { return new Inspected.Broken("Reading the file took too long."); }
    }

    public void Dispose() => _place.Dispose();
}
