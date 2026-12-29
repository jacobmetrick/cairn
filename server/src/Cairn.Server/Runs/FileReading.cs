namespace Cairn.Server.Runs;

/// <summary>
/// Reads uploaded files a few at a time, and gives up on one that takes too long. The readers can't be stopped, but the format's limits end them;
/// until then the abandoned one keeps its place, so made-up files can't fill the server with readers.
/// </summary>
public sealed class FileReading : IDisposable
{
    private static readonly TimeSpan MostTime = TimeSpan.FromSeconds(30);
    private readonly SemaphoreSlim _places = new(Math.Clamp(Environment.ProcessorCount, 1, 4));

    /// <summary>What reads, and since which version. Tests put others here.</summary>
    internal Func<byte[], Inspected> Tape { get; set; } = TapeInspector.Inspect;
    internal Func<byte[], Inspected> RunFile { get; set; } = RunFileInspector.Inspect;
    internal int Version { get; set; } = TapeInspector.Version;

    public Task<Inspected> ReadTapeAsync(byte[] file, CancellationToken cancel) => ReadAsync(Tape, file, cancel);
    public Task<Inspected> ReadRunFileAsync(byte[] file, CancellationToken cancel) => ReadAsync(RunFile, file, cancel);

    private async Task<Inspected> ReadAsync(Func<byte[], Inspected> read, byte[] file, CancellationToken cancel)
    {
        await _places.WaitAsync(cancel);
        var work = Task.Run(() =>
        {
            try { return read(file); }
            finally { _places.Release(); }
        }, CancellationToken.None);
        try { return await work.WaitAsync(MostTime, cancel); }
        catch (TimeoutException) { return new Inspected.Broken("Reading the file took too long."); }
    }

    public void Dispose() => _places.Dispose();
}
