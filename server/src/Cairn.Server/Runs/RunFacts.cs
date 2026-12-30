using System.Security.Cryptography;
using System.Text;

namespace Cairn.Server.Runs;

/// <summary>What a tape or a run file says about its run. Everything here comes from a file and may be made up: it is only shown, and it groups runs in lists.</summary>
public sealed record RunFacts
{
    public required string Seed { get; init; }
    /// <summary>Unix seconds, as the game named the run's history file.</summary>
    public required long StartTime { get; init; }
    /// <summary>The game's model IDs, in seat order.</summary>
    public required string[] Characters { get; init; }
    public required int PlayerCount { get; init; }
    public required int Ascension { get; init; }
    public required string GameMode { get; init; }
    public bool Custom { get; init; }
    public string[] Acts { get; init; } = [];
    public string[] Modifiers { get; init; } = [];
    public V1.RunResult Result { get; init; }
    public int? Floor { get; init; }
    public long? Score { get; init; }
    public int? RunTimeSeconds { get; init; }
    public string GameVersion { get; init; } = "";

    public bool Coop => PlayerCount > 1;

    /// <summary>
    /// What recordings of one run have in common (database document, section 3). Solo: seed, character and start time, which the game writes into
    /// tape and run file alike. Co-op: without the start time, as each computer has its own clock; <see cref="SameCoopRun"/> compares it.
    /// </summary>
    public byte[] MatchKey() => Hash(Coop
        ? ["coop", Seed, PlayerCount.ToString(), Ascension.ToString(), .. Characters]
        : ["solo", Seed, StartTime.ToString(), .. Characters]);

    /// <summary>Which run file it is, for one that was deleted for good: a user has one per run, whatever its bytes.</summary>
    public byte[] RunFileKey() => Hash(["run-file", Seed, StartTime.ToString()]);

    /// <summary>For two of the same key: whether they are one run and not two groups on one Daily seed.</summary>
    public static bool SameCoopRun(DateTime start, string[] acts, DateTime otherStart, string[] otherActs, TimeSpan tolerance) =>
        (start - otherStart).Duration() <= tolerance && (acts.Length == 0 || otherActs.Length == 0 || acts.SequenceEqual(otherActs));

    /// <summary>Each part with its length, so that no two lists give the same bytes.</summary>
    private static byte[] Hash(IEnumerable<string> parts) => SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(parts.Select(p => $"{p.Length}:{p}"))));
}

/// <summary>A branch made by Take over (format spec 5.11).</summary>
public sealed record BranchFacts(string SourceFile, byte[]? SourceHash, long Time);

/// <summary>What the server makes of an uploaded file.</summary>
public abstract record Inspected
{
    /// <summary>A finished tape.</summary>
    public sealed record ReadTape(RunFacts Facts, byte[] ContentHash, bool Recompressed, int? Seat, bool WithoutAccountIds, string RecorderVersion, BranchFacts? Branch, int[] Floors) : Inspected;

    /// <summary>The game's history of a run.</summary>
    public sealed record ReadRunFile(RunFacts Facts) : Inspected;

    /// <summary>From a newer Recorder. Kept as it is until the server can read it.</summary>
    public sealed record NotReadYet : Inspected;

    /// <summary>A tape that is still being recorded.</summary>
    public sealed record Unfinished : Inspected;

    /// <summary>Damaged, no such file, or past a limit. The message holds nothing from the file.</summary>
    public sealed record Broken(string Message) : Inspected;
}

/// <summary>Text from a file, made harmless: no control characters, which Postgres and terminals don't take, and not too long.</summary>
internal static class Plain
{
    public const int MaxItems = 64;

    public static string Text(string? text, int most = 200)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var kept = new StringBuilder(Math.Min(text.Length, most));
        foreach (var rune in text.EnumerateRunes())
        {
            if (kept.Length + rune.Utf16SequenceLength > most) break;
            if (rune.Value != 0xFFFD && !Rune.IsControl(rune) && Rune.GetUnicodeCategory(rune) is not (System.Globalization.UnicodeCategory.Format or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator)) kept.Append(rune);
        }
        return kept.ToString();
    }

    /// <summary>What a user wrote themselves: with its new lines.</summary>
    public static string Note(string text, int most) => string.Join('\n', text.ReplaceLineEndings("\n").Split('\n').Select(line => Text(line, most))).Trim();

    public static int Number(long? value, int least = 0, int most = 1_000_000) => (int)Math.Clamp(value ?? 0, least, most);

    /// <summary>A time a calendar and the database have: 2000 to 2200.</summary>
    public static bool IsTime(long unix) => unix is > 946_684_800 and < 7_258_118_400;
}
