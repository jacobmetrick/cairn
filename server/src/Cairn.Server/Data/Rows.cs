namespace Cairn.Server.Data;

// The rows of docs/design/server-design/database/schema.sql, as far as they are built. EF Core fills them, so they are plain classes.

public sealed class ServerStateRow
{
    /// <summary>Always true: the table has one row.</summary>
    public bool OnlyRow { get; set; } = true;
    public Guid ServerId { get; set; }
    public DateTime? CleanupPausedUntil { get; set; }
}

public sealed class UserRow
{
    public Guid UserId { get; set; }
    /// <summary>The provider's address, and the permanent ID there. Never the name or the email address.</summary>
    public required string Issuer { get; set; }
    public required string Subject { get; set; }
    public required string DisplayName { get; set; }
    /// <summary>As of the last sign-in.</summary>
    public bool IsAdmin { get; set; }
    public bool Blocked { get; set; }
    /// <summary>Null: the server's default.</summary>
    public long? LimitBytes { get; set; }
    /// <summary>Raised with each change, under this row's lock (database document, section 2).</summary>
    public long ChangeCounter { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? LastSignInAt { get; set; }
}

public sealed class ComputerRow
{
    public Guid UserId { get; set; }
    /// <summary>Random, made by the client.</summary>
    public required string ComputerId { get; set; }
    public required string Name { get; set; }
}

/// <summary>A token. Only its hash is kept, and a revoked token is a deleted row.</summary>
public sealed class TokenRow
{
    public Guid TokenId { get; set; }
    public Guid UserId { get; set; }
    public required byte[] TokenHash { get; set; }
    /// <summary>Only on personal tokens, which have none of the client's columns.</summary>
    public string? PersonalName { get; set; }
    public string? ClientName { get; set; }
    public string? ClientVersion { get; set; }
    public string? ComputerId { get; set; }
    public string? ProfileKey { get; set; }
    public string? ProfileLabel { get; set; }
    /// <summary>The numbers of <see cref="V1.Right"/>.</summary>
    public required short[] Rights { get; set; }
    public DateTime? AdminUntil { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime LastUsedAt { get; set; }
    public DateTime ExpiresAt { get; set; }

    public UserRow? User { get; set; }
    public ComputerRow? Computer { get; set; }
}

/// <summary>Bytes on disk.</summary>
public sealed class FileRow
{
    public required byte[] Sha256 { get; set; }
    public long SizeBytes { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>"This user sent this file." Without it, a user is told nothing about a file.</summary>
public sealed class UserFileRow
{
    public Guid UserId { get; set; }
    public required byte[] Sha256 { get; set; }
    /// <summary>Renewed when the file is sent again: the day for registering starts anew.</summary>
    public DateTime SentAt { get; set; }
    public string? ComputerId { get; set; }
}
