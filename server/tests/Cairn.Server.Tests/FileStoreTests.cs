using System.Security.Cryptography;
using System.Text;
using Cairn.Server.Files;

namespace Cairn.Server.Tests;

public sealed class FileStoreTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("cairn-test-").FullName;
    private readonly FolderFileStore _store;

    public FileStoreTests() => _store = new FolderFileStore(new CairnOptions { DataFolder = _folder });
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string[] FilesIn(string part) => Directory.GetFiles(Path.Combine(_folder, part), "*", SearchOption.AllDirectories);

    [Fact]
    public async Task Kept_bytes_are_found_by_their_hash_and_dropped_ones_leave_nothing()
    {
        byte[] bytes = Encoding.UTF8.GetBytes("a tape");
        using (var file = await _store.ReceiveAsync(new MemoryStream(bytes), default))
        {
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), file.Hash.Text);
            Assert.Equal(bytes.Length, file.Size);
            Assert.Null(_store.Open(file.Hash));
            _store.Keep(file);
            using var found = _store.Open(file.Hash)!;
            Assert.Equal(bytes, await ReadAsync(found));
            _store.Delete(file.Hash); // while it is being read
            Assert.Null(_store.Open(file.Hash));
        }
        using (await _store.ReceiveAsync(new MemoryStream(bytes), default)) { }
        Assert.Empty(FilesIn("incoming"));
        Assert.Empty(FilesIn("files"));
    }

    [Fact]
    public async Task The_same_file_twice_is_there_once()
    {
        for (int i = 0; i < 2; i++)
        {
            using var file = await _store.ReceiveAsync(new MemoryStream([1, 2, 3]), default);
            _store.Keep(file);
        }
        Assert.Single(FilesIn("files"));
        Assert.Empty(FilesIn("incoming"));
    }

    [Fact]
    public async Task A_broken_off_upload_leaves_nothing()
    {
        await Assert.ThrowsAsync<IOException>(() => _store.ReceiveAsync(new BreakingStream(), default));
        Assert.Empty(FilesIn("incoming"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("../../../../etc/passwd")]
    [InlineData("ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcde/")]
    public void Only_a_plain_hash_is_a_name(string text) => Assert.False(FileHash.TryParse(text, out _));

    private static async Task<byte[]> ReadAsync(Stream stream)
    {
        var copy = new MemoryStream();
        await stream.CopyToAsync(copy);
        return copy.ToArray();
    }

    private sealed class BreakingStream : MemoryStream
    {
        private int _reads;
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default) => _reads++ == 0 ? new(10) : throw new IOException("gone");
    }
}
