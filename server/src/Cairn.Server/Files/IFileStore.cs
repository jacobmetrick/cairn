namespace Cairn.Server.Files;

/// <summary>Where the bytes are: a folder now, S3 perhaps later. It knows nothing of users. A file is never changed once it is there.</summary>
public interface IFileStore
{
    /// <summary>Takes in bytes under a temporary name and hashes them on the way. Disposing the result drops them unless they were kept.</summary>
    Task<IncomingFile> ReceiveAsync(Stream body, CancellationToken cancel);

    /// <summary>Gives received bytes their name. Nothing happens if they are there already.</summary>
    void Keep(IncomingFile file);

    /// <summary>Null: not there.</summary>
    Stream? Open(FileHash hash);

    void Delete(FileHash hash);

    /// <summary>All files that have been there since before a time.</summary>
    IEnumerable<FileHash> OlderThan(DateTime utc);
}

public sealed class IncomingFile(string path, FileHash hash, long size) : IDisposable
{
    internal string Path { get; } = path;
    public FileHash Hash { get; } = hash;
    public long Size { get; } = size;

    public void Dispose() => File.Delete(Path); // does nothing when it was moved away
}
