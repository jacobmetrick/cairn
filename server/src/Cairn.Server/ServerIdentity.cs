using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Cairn.Server;

/// <summary>The server's random ID, from the database. A restored server gets a new one, so that clients sync from the start (design 9.2).</summary>
public sealed class ServerIdentity
{
    public Guid Id { get; internal set; }

    /// <summary>Stays the same after a restore, unlike the ID.</summary>
    internal byte[] PlayerKey { get; set; } = [];

    /// <summary>Stands for a player's account ID in the database, which never holds the ID itself.</summary>
    internal byte[] PlayerHash(ulong id)
    {
        if (PlayerKey.Length == 0) throw new InvalidOperationException("The server hasn't started.");
        Span<byte> bytes = stackalloc byte[8], hash = stackalloc byte[32];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, id);
        HMACSHA256.HashData(PlayerKey, bytes, hash);
        return hash[..16].ToArray();
    }
}
