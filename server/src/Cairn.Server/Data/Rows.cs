namespace Cairn.Server.Data;

// The rows of docs/design/server-design/database/schema.sql, as far as they are built. EF Core fills them, so they are plain classes.

public sealed class ServerStateRow
{
    /// <summary>Always true: the table has one row.</summary>
    public bool OnlyRow { get; set; } = true;
    public Guid ServerId { get; set; }
    public DateTime? CleanupPausedUntil { get; set; }
    /// <summary>What players' account IDs are hashed with (<see cref="ServerIdentity.PlayerHash"/>). In the database, so that a restored one still knows them.</summary>
    public byte[]? PlayerKey { get; set; }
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

/// <summary>One user's entry for one run: <see cref="V1.Run"/>. All but the trash and the number is worked out from its files.</summary>
public sealed class RunRow
{
    public Guid RunId { get; set; }
    public Guid UserId { get; set; }
    public long ChangeNumber { get; set; }
    public DateTime? TrashedAt { get; set; }

    // Null while none of the run's files can be read.
    public string? Seed { get; set; }
    public DateTime? StartTime { get; set; }
    public string[]? Characters { get; set; }
    public int? PlayerCount { get; set; }
    public int? Ascension { get; set; }
    public string? GameMode { get; set; }
    public bool? Custom { get; set; }
    public string[]? Acts { get; set; }
    public string[]? Modifiers { get; set; }
    /// <summary><see cref="V1.RunResult"/>.</summary>
    public short? Result { get; set; }
    public int? Floor { get; set; }
    public long? Score { get; set; }
    public int? RunTimeSeconds { get; set; }
    public string? GameVersion { get; set; }

    /// <summary>What lists sort by: the start, a branch's own time, else the upload.</summary>
    public DateTime ListTime { get; set; }
    /// <summary>Null for branches and runs not read yet: they match nothing.</summary>
    public byte[]? MatchKey { get; set; }

    /// <summary>Set: made by Take over.</summary>
    public DateTime? BranchTime { get; set; }
    public string? BranchSourceFile { get; set; }
    public byte[]? BranchSourceHash { get; set; }
    public Guid? BranchSourceRun { get; set; }
    /// <summary>The first run of a chain of branches.</summary>
    public Guid? BranchRootRun { get; set; }

    /// <summary>The <see cref="Runs.RunEntry.Version"/> its details were worked out by. 0: they have to be, as a file came, went or got another mark.</summary>
    public int DetailsBy { get; set; }

    /// <summary>From the user, and in no file: only the database has them.</summary>
    public bool Starred { get; set; }
    public string Note { get; set; } = "";
}

public sealed class TapeRow
{
    public Guid TapeId { get; set; }
    public Guid UserId { get; set; }
    public Guid RunId { get; set; }
    public required byte[] Sha256 { get; set; }
    public required string FileName { get; set; }
    /// <summary>Null while not read.</summary>
    public byte[]? ContentHash { get; set; }
    /// <summary><see cref="V1.TapeState"/>.</summary>
    public short State { get; set; }
    public bool Recompressed { get; set; }
    public int? Seat { get; set; }
    public bool NotMine { get; set; }
    public bool WithoutAccountIds { get; set; }
    public string RecorderVersion { get; set; } = "";
    public string? ComputerId { get; set; }
    public DateTime UploadedAt { get; set; }
    /// <summary>The reader's version: an older one means "read it again".</summary>
    public int ReadBy { get; set; }
    /// <summary>The recording player's hash, from a tape made before stand-ins, which names them. Null for all others.</summary>
    public byte[]? OwnPlayer { get; set; }
    /// <summary>The floors Playback can start from.</summary>
    public int[] Floors { get; set; } = [];
}

public sealed class RunFileRow
{
    public Guid RunFileId { get; set; }
    public Guid UserId { get; set; }
    public Guid RunId { get; set; }
    public required byte[] Sha256 { get; set; }
    public required string FileName { get; set; }
    /// <summary><see cref="V1.RunFileOrigin"/>.</summary>
    public short Origin { get; set; }
    public bool NotMine { get; set; }
    public DateTime UploadedAt { get; set; }
    public int ReadBy { get; set; }
    /// <summary>The hashes of its players, sorted by their IDs, as tapes number the seats. Null: not looked at yet, or the file doesn't tell them apart.</summary>
    public byte[][]? Players { get; set; }
}

/// <summary>What the game's own account of a run says, for search and statistics (<see cref="Runs.RunEntry"/>). Worked out from the files, and again at any time.</summary>
public sealed class RunDetailRow
{
    public Guid RunId { get; set; }
    public Guid UserId { get; set; }
    /// <summary><see cref="Runs.SeatFrom"/>: how the user's own seat is known.</summary>
    public short SeatFrom { get; set; }
    /// <summary>The hash that decided it, for <see cref="Runs.SeatFrom.KnownPlayer"/>.</summary>
    public byte[]? OwnPlayer { get; set; }
    /// <summary>All its files are marked "not mine": somebody else's run.</summary>
    public bool NotMine { get; set; }
    /// <summary>The user's own. Null: not known.</summary>
    public string? Character { get; set; }
    public string? EndedBy { get; set; }
    /// <summary>At the run's end. Null: not known.</summary>
    public int? Cards { get; set; }
    public int? Relics { get; set; }
    public int? Badges { get; set; }
}

/// <summary>A card, relic or whatever of the user's own seat: <see cref="Runs.RunItem"/>.</summary>
public sealed class RunItemRow
{
    public Guid RunId { get; set; }
    public int Number { get; set; }
    public Guid UserId { get; set; }
    public short Kind { get; set; }
    public short How { get; set; }
    public required string What { get; set; }
    public int? Floor { get; set; }
    public int Upgrade { get; set; }
    public string? Extra { get; set; }
}

/// <summary>A room of a run: <see cref="Runs.RunRoom"/>.</summary>
public sealed class RunRoomRow
{
    public Guid RunId { get; set; }
    public int Number { get; set; }
    public Guid UserId { get; set; }
    public int Floor { get; set; }
    public int Act { get; set; }
    public required string Point { get; set; }
    public required string Kind { get; set; }
    public required string What { get; set; }
    public int Turns { get; set; }
    public int? DamageTaken { get; set; }
    public int? Hp { get; set; }
    public int? MaxHp { get; set; }
    public int? Gold { get; set; }
}

/// <summary>A public link to one tape. Withdrawn is deleted, and it goes with its tape.</summary>
public sealed class LinkRow
{
    public Guid LinkId { get; set; }
    public Guid UserId { get; set; }
    public Guid TapeId { get; set; }
    /// <summary>What the address holds. Not hashed: lists show the address again.</summary>
    public required string Token { get; set; }
    public DateTime CreatedAt { get; set; }
    /// <summary>Null: until withdrawn.</summary>
    public DateTime? ExpiresAt { get; set; }
}

/// <summary>A run that is gone, for clients that sync.</summary>
public sealed class PurgedRunRow
{
    public Guid UserId { get; set; }
    public long ChangeNumber { get; set; }
    public Guid RunId { get; set; }
    /// <summary>Set: not deleted, but joined with another run.</summary>
    public Guid? MergedInto { get; set; }
    public DateTime PurgedAt { get; set; }
}

/// <summary>What not to take again.</summary>
public sealed class PurgeMarkRow
{
    public const short TapeContent = 1, TapeFile = 2, RunFile = 3;

    public Guid UserId { get; set; }
    public short Kind { get; set; }
    public required byte[] Mark { get; set; }
    public DateTime PurgedAt { get; set; }
}

/// <summary>A refused upload, for admins. Kept for 30 days.</summary>
public sealed class UploadProblemRow
{
    public long ProblemId { get; set; }
    public Guid UserId { get; set; }
    public DateTime At { get; set; }
    public byte[]? Sha256 { get; set; }
    public long? SizeBytes { get; set; }
    public required string Reason { get; set; }
    public required string Message { get; set; }
    /// <summary>The readers' version: a newer one may read the file after all.</summary>
    public int ReadBy { get; set; }
}

/// <summary>A sign-in under way. Deleted when its client collected the answer, or when it is too old.</summary>
public sealed class SignInRow
{
    public required byte[] PollSecretHash { get; set; }
    /// <summary>For people, stored without the dash.</summary>
    public required string UserCode { get; set; }
    public required string ClientName { get; set; }
    public required string ClientVersion { get; set; }
    public required string ComputerId { get; set; }
    public required string ComputerName { get; set; }
    public required string ProfileKey { get; set; }
    public required string ProfileLabel { get; set; }
    /// <summary>What was asked for; once approved, what was given.</summary>
    public required short[] Rights { get; set; }
    /// <summary><see cref="V1.SignInState"/>.</summary>
    public short State { get; set; }
    /// <summary>Who approved it.</summary>
    public Guid? UserId { get; set; }
    /// <summary>The address it was started from, to warn a person who opens it from another. Gone with the row, after minutes.</summary>
    public string StartedFrom { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
}
