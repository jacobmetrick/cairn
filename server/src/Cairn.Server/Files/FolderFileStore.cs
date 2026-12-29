using System.Buffers;
using System.Security.Cryptography;
using Cairn.Server.Data;

namespace Cairn.Server.Files;

/// <summary>Files in a folder: <c>files/ab/cd/abcd…</c>, and <c>incoming/</c> for uploads under way. Both are on one disk, so that a file appears at once and whole.</summary>
public sealed class FolderFileStore : IFileStore
{
    private readonly string _files, _incoming;

    public FolderFileStore(CairnOptions options)
    {
        string root = Path.GetFullPath(options.DataFolder);
        (_files, _incoming) = (Path.Combine(root, "files"), Path.Combine(root, "incoming"));
        try
        {
            Directory.CreateDirectory(_files);
            Directory.CreateDirectory(_incoming);
            // Left by a server that was stopped in the middle of an upload. A day: another server may share the folder.
            foreach (string old in Directory.EnumerateFiles(_incoming)) if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-1)) File.Delete(old);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new StartupException($"The server can't write to its data folder: {e.Message}");
        }
    }

    private string PathOf(FileHash hash) => Path.Combine(_files, hash.Text[..2], hash.Text[2..4], hash.Text);

    public async Task<IncomingFile> ReceiveAsync(Stream body, CancellationToken cancel)
    {
        string path = Path.Combine(_incoming, Guid.NewGuid().ToString("N"));
        byte[] buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long size = 0;
            await using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.Asynchronous))
            {
                for (int read; (read = await body.ReadAsync(buffer, cancel)) > 0; size += read)
                {
                    sha.AppendData(buffer, 0, read);
                    await file.WriteAsync(buffer.AsMemory(0, read), cancel);
                }
                file.Flush(flushToDisk: true); // the database will say it is there
            }
            return new IncomingFile(path, new FileHash(sha.GetHashAndReset()), size);
        }
        catch
        {
            File.Delete(path);
            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public void Keep(IncomingFile file)
    {
        string path = PathOf(file.Hash);
        if (File.Exists(path)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Move(file.Path, path);
    }

    public Stream? Open(FileHash hash)
    {
        try
        {
            // Delete: the clean-up may remove a file while somebody still reads it.
            return new FileStream(PathOf(hash), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    public void Delete(FileHash hash)
    {
        string path = PathOf(hash);
        if (File.Exists(path)) File.Delete(path);
    }

    public IEnumerable<FileHash> OlderThan(DateTime utc)
    {
        foreach (string path in Directory.EnumerateFiles(_files, "*", SearchOption.AllDirectories))
            if (FileHash.TryParse(Path.GetFileName(path), out var hash) && File.GetLastWriteTimeUtc(path) < utc)
                yield return hash;
    }
}
