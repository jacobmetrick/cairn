using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace Cairn.Server;

/// <summary>The host's settings: the section <c>Cairn</c> of the configuration (environment variables are <c>Cairn__Name</c>).</summary>
public sealed class CairnOptions
{
    public const string Section = "Cairn";

    /// <summary>The name shown to players.</summary>
    [Required] public string DisplayName { get; set; } = "Cairn Server";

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

    [Range(1, 10_000)] public int MaxRegisterItems { get; set; } = 100;
    [Range(1, 100_000)] public int MaxCheckItems { get; set; } = 1000;
    [Range(1, 10_000)] public int MaxPageSize { get; set; } = 200;
}
