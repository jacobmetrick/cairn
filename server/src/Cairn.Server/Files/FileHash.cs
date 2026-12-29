using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace Cairn.Server.Files;

/// <summary>A file's SHA-256, which is its name everywhere. In addresses it is 64 lower-case hexadecimal characters, and nothing else is accepted, so
/// one can be part of a path.</summary>
public sealed class FileHash
{
    public byte[] Bytes { get; }
    public string Text { get; }

    public FileHash(byte[] bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(bytes.Length, 32);
        Bytes = bytes;
        Text = Convert.ToHexStringLower(bytes);
    }

    public static bool TryParse(string? text, [NotNullWhen(true)] out FileHash? hash)
    {
        bool fits = text is { Length: 64 } && text.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
        hash = fits ? new FileHash(Convert.FromHexString(text!)) : null;
        return fits;
    }

    /// <summary>The number of the database lock that uploads and the clean-up share for this file.</summary>
    public long LockNumber => BinaryPrimitives.ReadInt64LittleEndian(Bytes);
}
