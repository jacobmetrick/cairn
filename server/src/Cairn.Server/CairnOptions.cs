using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace Cairn.Server;

/// <summary>The host's settings: the section <c>Cairn</c> of the configuration (environment variables are <c>Cairn__Name</c>).</summary>
public sealed class CairnOptions
{
    public const string Section = "Cairn";

    /// <summary>The name shown to players.</summary>
    [Required] public string DisplayName { get; set; } = "Cairn Server";

    /// <summary>The Postgres connection string.</summary>
    [Required] public string Database { get; set; } = "";

    /// <summary>Where the files are kept. The server needs it for itself.</summary>
    [Required] public string DataFolder { get; set; } = "";

    /// <summary>Change the database when the server starts. Off: the server only starts once <c>--migrate-only</c> was run.</summary>
    public bool AutoMigrate { get; set; } = true;

    /// <summary>How long to wait for the database when starting.</summary>
    [Range(0, 3600)] public int DatabaseWaitSeconds { get; set; } = 60;

    /// <summary>Recordings of a co-op run whose starts are at most this far apart are one run: each computer has its own clock.</summary>
    [Range(0, 24 * 60)] public int CoopStartToleranceMinutes { get; set; } = 15;

    /// <summary>Client name to the oldest version that still works. A client that isn't listed is not limited.</summary>
    public Dictionary<string, string> MinClientVersions { get; set; } = new(StringComparer.Ordinal);

    [ValidateObjectMembers] public LimitOptions Limits { get; set; } = new();
}

public sealed class LimitOptions
{
    /// <summary>One file. The tape format's own limit (format spec 6.4).</summary>
    [Range(1, long.MaxValue)] public long MaxFileBytes { get; set; } = 8 * 1024 * 1024;

    /// <summary>The body of any other call.</summary>
    [Range(1024, 64 * 1024 * 1024)] public long MaxCallBytes { get; set; } = 1024 * 1024;

    /// <summary>What a user may store, unless an admin gave them another limit.</summary>
    [Range(0, long.MaxValue)] public long DefaultUserBytes { get; set; } = 5L * 1024 * 1024 * 1024;

    [Range(1, 10_000)] public int MaxRegisterItems { get; set; } = 100;
    [Range(1, 100_000)] public int MaxCheckItems { get; set; } = 1000;
    [Range(1, 10_000)] public int MaxPageSize { get; set; } = 200;
}
