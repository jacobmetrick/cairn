using MegaCrit.Sts2.Core.Modding;
using CairnPlayback.Core;

namespace CairnPlayback;

/// <summary>
/// The mod build check in the game (<see cref="ModBuildCheck"/>, the user's rules of 2026-12-13): a tape recorded on
/// another game major.minor or with other gameplay mods is refused before it starts, and Run History says why on the
/// tape's page. The running game's mods come from <c>ModManager</c> (mods cannot load or unload during a launch, so
/// once per launch); their file hashes, for the replay log's notes only, through <c>OutsideFiles</c> as the Recorder
/// takes them. No override in the game; the headless check's <c>--cairn-check-any-build</c> lets a refused tape replay
/// (a re-record onto a new game build needs that), with the reason in the replay log.
/// </summary>
internal static class ModBuildGate
{
    public const string AnyBuildArgument = "--cairn-check-any-build";

    /// <summary>True when the headless check was told to replay a tape whatever its game or mods.</summary>
    public static bool AnyBuild { get; set; }

    private static List<LiveMod>? _live;
    private static List<LiveMod>? _liveHashed;
    private static readonly Dictionary<string, ModBuildVerdict> Verdicts = new();

    /// <summary>The loaded mods (no hashes).</summary>
    public static IReadOnlyList<LiveMod> Live => _live ??= ModManager.GetLoadedMods()
        .Where(m => m.manifest?.id != null)
        .Select(m => new LiveMod(m.manifest!.id!, m.manifest.version ?? "unknown", m.manifest.affectsGameplay))
        .ToList();

    /// <summary>The loaded mods with their DLL and PCK hashes (gameplay mods only; others are not compared).</summary>
    private static IReadOnlyList<LiveMod> LiveHashed => _liveHashed ??= ModManager.GetLoadedMods()
        .Where(m => m.manifest?.id != null)
        .Select(m => m.manifest!.affectsGameplay
            ? new LiveMod(m.manifest.id!, m.manifest.version ?? "unknown", true,
                m.manifest.hasDll ? Hash(m.path, Path.Combine(m.path, m.manifest.id + ".dll")) : null,
                m.manifest.hasPck ? Hash(m.path, Path.Combine(m.path, m.manifest.id + ".pck")) : null)
            : new LiveMod(m.manifest.id!, m.manifest.version ?? "unknown", false))
        .ToList();

    private static byte[]? Hash(string folder, string file)
    {
        try { return Cairn.Mods.OutsideFiles.Current.HashModFile(folder, file); }
        catch (Exception ex) { ModEntry.LogError($"mod build check: could not hash {Path.GetFileName(file)}: {ex.Message}"); return null; }
    }

    /// <summary>The verdict for a tape, cached by <paramref name="key"/> (its location and size): the header against this
    /// game's version and loaded mods, without file hashes (Run History's page asks on every display).</summary>
    public static ModBuildVerdict For(string key, Func<Cairn.Tape.CborValue> header)
    {
        if (Verdicts.TryGetValue(key, out var v)) return v;
        try
        {
            var h = header();
            v = ModBuildCheck.Check(h, GameBuild.RunningVersion, Live);
            if (ModBuildCheck.UnknownFlags(h) is { } flags) ModEntry.Log($"mod build check: {TapeText.Plain(Path.GetFileName(key.Split('|')[0]), 80)}: {flags}");
        }
        catch (Exception ex) { v = new ModBuildVerdict(Texts.Of("refused.unreadable", ex.Message), Array.Empty<string>()); }
        return Verdicts[key] = v;
    }

    /// <summary>
    /// Throws when the tape is refused (unless <see cref="AnyBuild"/>); else returns the notes for the replay log, with
    /// the file hashes compared. With <see cref="AnyBuild"/>, a refusal's reason comes first among the notes.
    /// </summary>
    public static List<string> Require(PlaybackTape tape)
    {
        // A tape from a newer Recorder (format spec 5.10): refused whatever --cairn-check-any-build says, the flags in the log.
        string? flags = ModBuildCheck.UnknownFlags(tape.Tape.Header);
        if (ModBuildCheck.NewerTape(tape.Tape.Header) is { } newer)
        {
            ModEntry.Log($"mod build check: {TapeText.Plain(Path.GetFileName(tape.Path ?? ""), 80)} refused: {flags}");
            throw newer.On(new InvalidOperationException(newer.English));
        }
        if (ModBuildCheck.OldTape(tape.Tape.Header) is { } old) throw old.On(new InvalidOperationException(old.English));
        var v = ModBuildCheck.Check(tape.Tape.Header, GameBuild.RunningVersion, LiveHashed);
        if (v.Refused && !AnyBuild) throw new ModBuildRefusedException(v.Reason!);
        var notes = new List<string>();
        if (v.Refused) notes.Add($"Mod build check: refused, replayed anyway ({AnyBuildArgument}): {v.Reason}");
        notes.AddRange(v.Notes.Select(n => "Mod build check: " + n));
        if (flags != null) notes.Add($"Mod build check: {flags} (may-ignore: played as without them).");
        if (notes.Count == 0) notes.Add("Mod build check: recorded on this game's version, with the same gameplay mods.");
        return notes;
    }
}

/// <summary>A tape from another game version or a differently modded game (<see cref="ModBuildGate"/>).</summary>
internal sealed class ModBuildRefusedException : InvalidOperationException
{
    public ModBuildRefusedException(string reason) : base(reason + " Replay it in a game with the same version and mods.") { }
}
