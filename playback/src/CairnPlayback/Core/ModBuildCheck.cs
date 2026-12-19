#nullable enable
using Cairn.Tape;

namespace CairnPlayback.Core;

/// <summary>A mod the running game has loaded: its manifest's ID, version and <c>affects_gameplay</c>, and its files'
/// hashes when they were taken (first 16 bytes of SHA-256, as the Recorder writes them in header key 130).</summary>
public sealed record LiveMod(string Id, string Version, bool AffectsGameplay, byte[]? DllHash = null, byte[]? PckHash = null);

/// <summary>A mod as the tape recorded it: header key 3's <c>[id, version]</c> with key 130's entry in the same
/// place, when the tape has one for every mod.</summary>
public sealed record TapeMod(string Id, string Version, bool AffectsGameplay, byte[]? DllHash, byte[]? PckHash);

/// <summary>What <see cref="ModBuildCheck"/> found: <see cref="Why"/> (one or two short sentences, shown on Run
/// History's page and in the check's line) when the tape is refused, and notes for the replay log either way.</summary>
public sealed record ModBuildVerdict(UiText? Why, IReadOnlyList<string> Notes)
{
    public bool Refused => Why != null;

    /// <summary><see cref="Why"/> for logs, the check's line and tests.</summary>
    public string? Reason => Why?.English;
}

/// <summary>
/// Whether a tape was recorded on this game (the user, 2026-12-13; <c>docs/RUN-HISTORY.md</c> section 8): a tape from
/// another game version or a differently modded game is refused before it starts, and Run History says why on its page.
/// <list type="bullet">
/// <item>The game version (header key 2) must have the running game's major.minor, as the mod builds refuse by
/// major.minor (<c>Cairn.Mods.GameGate</c>); a patch difference is a note. Older versions are refused too: the replay
/// decodes the tape's actions with the running game's code.</item>
/// <item>The mods (header key 3, key 130's builds): a mod that affects gameplay must be loaded on both sides at the same
/// version, so one missing, one added or one at another version refuses. A mod whose manifest says
/// <c>affects_gameplay: false</c> on the side that has it (key 130 key 3 on the tape, the manifest now) is left out:
/// recorders, replayers and UI mods, Cairn's own among them, with no mod named. Without key 130 for every mod (an
/// entry count that does not match key 3) every recorded mod counts as affecting gameplay. A same-version mod whose
/// file hashes differ is a note: the replay may diverge, but nothing says the run changes.</item>
/// </list>
/// Generic: no mod is named here (root <c>CLAUDE.md</c>). Game-free, so <c>tools/Playback.Check</c> tests it.
/// </summary>
public static class ModBuildCheck
{
    /// <summary>"0.114" for "v0.114.0" (or "0.114.0", "0.114"); null when it does not read as a version.</summary>
    public static string? MajorMinor(string? version)
    {
        if (string.IsNullOrWhiteSpace(version)) return null;
        string[] parts = version.Trim().TrimStart('v', 'V').Split('.');
        if (parts.Length < 2 || !int.TryParse(parts[0], out int major) || !int.TryParse(parts[1], out int minor)) return null;
        return $"{major}.{minor}";
    }

    /// <summary>The tape's mods: header key 3, with key 130's entries when it has one per mod.</summary>
    public static List<TapeMod> RecordedMods(CborValue header)
    {
        var mods = CborMap.ToObject(header.Get(3)) as List<object?> ?? new List<object?>();
        var builds = CborMap.ToObject(header.Get(130)) as List<object?>;
        bool paired = builds != null && builds.Count == mods.Count;
        var result = new List<TapeMod>(mods.Count);
        for (int i = 0; i < mods.Count; i++)
        {
            if (mods[i] is not List<object?> { Count: >= 1 } pair || pair[0] is not string id) continue;
            string version = pair.Count >= 2 && pair[1] is string v ? v : "";
            // Shown on Run History's page, and matched with the loaded mods, whose own are never like this.
            if (TapeText.Plain(id, 100) != id || TapeText.Plain(version, 100) != version) (id, version) = (TapeText.Plain(id, 100) + "?", TapeText.Plain(version, 100));
            var build = paired && builds![i] is Dictionary<object, object?> d ? new CborMap(d) : null;
            result.Add(new TapeMod(id, version, build?.Bool(3) ?? true, build?.Bytes(4), build?.Bytes(5)));
        }
        return result;
    }

    /// <summary>What Run History, Import and the check say about a tape made by a newer Cairn Recorder.</summary>
    public static readonly UiText NewerTapeWhy = Texts.Of("refused.newer");

    public static string NewerTapeReason => NewerTapeWhy.English;

    /// <summary>
    /// Why a tape promising a must-understand capability flag this Playback does not know is not replayed, or null
    /// (format spec 5.10: flags 1–99 are must-understand, from 100 up may-ignore, <see cref="TapeCapabilities"/>). Such a
    /// tape holds something a later format added that this replay would get wrong. The flags: <see cref="UnknownFlags"/>.
    /// </summary>
    public static UiText? NewerTape(CborValue header) => TapeCapabilities.UnknownMustUnderstand(header).Count > 0 ? NewerTapeWhy : null;

    /// <summary>The unknown flags for the log: "must-understand 15, 20; may-ignore 150", or null when there are none.</summary>
    public static string? UnknownFlags(CborValue header)
    {
        var must = TapeCapabilities.UnknownMustUnderstand(header);
        var may = TapeCapabilities.UnknownMayIgnore(header);
        var parts = new List<string>();
        if (must.Count > 0) parts.Add("must-understand " + string.Join(", ", must));
        if (may.Count > 0) parts.Add("may-ignore " + string.Join(", ", may));
        return parts.Count == 0 ? null : "capability flags this Playback does not know: " + string.Join("; ", parts);
    }

    /// <summary>
    /// Why a tape from before Cairn Recorder 1.22.0 is not replayed, or null: it lacks the Opened records (capability 13,
    /// format spec 5.7), so it does not say what each of its choices belongs to.
    /// </summary>
    public static UiText? OldTape(CborValue header) =>
        CborMap.ToObject(header.Get(141)) is List<object?> caps && caps.Contains(13L) ? null
            : Texts.Of("refused.older");

    /// <summary>The check for a tape: its header against the running game's version and loaded mods.</summary>
    public static ModBuildVerdict Check(CborValue header, string? runningVersion, IReadOnlyList<LiveMod> live) =>
        (NewerTape(header) ?? OldTape(header)) is { } refused ? new ModBuildVerdict(refused, Array.Empty<string>()) : Compare(header.GetText(2), RecordedMods(header), runningVersion, live);

    /// <summary>
    /// The comparison. <paramref name="runningVersion"/> null or unreadable: the version is not compared (a note);
    /// the tape's own missing: refused (every Recorder writes key 2).
    /// </summary>
    public static ModBuildVerdict Compare(string? tapeVersion, IReadOnlyList<TapeMod> recorded, string? runningVersion,
        IReadOnlyList<LiveMod> live)
    {
        var reasons = new List<UiText>();
        var notes = new List<string>();

        string? tapeMm = MajorMinor(tapeVersion), liveMm = MajorMinor(runningVersion);
        if (liveMm == null) notes.Add($"This game's version is unknown ({runningVersion ?? "none"}); the tape's ({tapeVersion}) was not compared.");
        else if (tapeMm == null) reasons.Add(Texts.Of("refused.no_version"));
        else if (tapeMm != liveMm) reasons.Add(Texts.Of("refused.version", Show(tapeVersion!), Show(runningVersion!)));
        else if (!string.Equals(Show(tapeVersion!), Show(runningVersion!), StringComparison.Ordinal))
            notes.Add($"Recorded on game {Show(tapeVersion!)}, replayed on {Show(runningVersion!)} (same {liveMm}).");

        var byIdRecorded = new Dictionary<string, TapeMod>(StringComparer.Ordinal);
        foreach (var m in recorded) byIdRecorded.TryAdd(m.Id, m);
        var byIdLive = new Dictionary<string, LiveMod>(StringComparer.Ordinal);
        foreach (var m in live) byIdLive.TryAdd(m.Id, m);

        var missing = new List<UiText>();
        var added = new List<UiText>();
        var changed = new List<UiText>();
        foreach (var r in recorded)
        {
            if (!ReferenceEquals(byIdRecorded[r.Id], r)) continue;
            byIdLive.TryGetValue(r.Id, out var now);
            if (!r.AffectsGameplay && (now == null || !now.AffectsGameplay)) continue;
            if (now == null) { missing.Add(UiText.Raw($"{r.Id} {r.Version}")); continue; }
            if (!string.Equals(r.Version, now.Version, StringComparison.Ordinal)) { changed.Add(Texts.Of("refused.changed_mod", $"{r.Id} {r.Version}", now.Version)); continue; }
            var files = new List<string>();
            if (r.DllHash != null && now.DllHash != null && !r.DllHash.AsSpan().SequenceEqual(now.DllHash)) files.Add("dll");
            if (r.PckHash != null && now.PckHash != null && !r.PckHash.AsSpan().SequenceEqual(now.PckHash)) files.Add("pck");
            if (files.Count > 0)
                notes.Add($"{r.Id} {r.Version}: the same version with another build ({string.Join(" and ", files)} hash differs); the replay may diverge.");
        }
        foreach (var m in live)
        {
            if (!ReferenceEquals(byIdLive[m.Id], m) || !m.AffectsGameplay || byIdRecorded.ContainsKey(m.Id)) continue;
            added.Add(UiText.Raw($"{m.Id} {m.Version}"));
        }
        if (missing.Count > 0) reasons.Add(Texts.Of("refused.missing", Join(Few(missing))));
        if (changed.Count > 0) reasons.Add(Texts.Of("refused.changed", Join(Few(changed))));
        if (added.Count > 0) reasons.Add(Texts.Of("refused.added", Join(added)));
        return new ModBuildVerdict(reasons.Count == 0 ? null : UiText.Sentences(reasons), notes);
    }

    /// <summary>The first dozen: a tape may name any number of mods, and the page shows the line.</summary>
    private static List<UiText> Few(List<UiText> items) => items.Count <= 12 ? items : items.Take(12).Append(Texts.Of("refused.more", items.Count - 12)).ToList();

    private static string Show(string version) => "v" + TapeText.Plain(version, 40).Trim().TrimStart('v', 'V');

    private static UiText Join(List<UiText> items) =>
        items.Count == 1 ? items[0] : Texts.Of("join.and", items.Take(items.Count - 1).Aggregate((a, b) => Texts.Of("join.pair", a, b)), items[^1]);
}
