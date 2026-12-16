using CairnPlayback.Core;
using MegaCrit.Sts2.Core.Modding;

namespace CairnPlayback;

/// <summary>
/// The loaded mods a tape may reach: those it says it was recorded with, at the version loaded now (docs/SAFE-TO-OPEN.md section 6).
/// Playing a stranger's tape hands its recorded messages and settings to mods as playing co-op with them would; a mod the
/// recording did not have, or had in another version, gets nothing from it. No mod is named here.
/// </summary>
internal static class MatchedMods
{
    private static HashSet<string> _ids = new(StringComparer.Ordinal);

    /// <summary>For the replay that starts now.</summary>
    internal static void Use(Cairn.Tape.CborValue header)
    {
        var live = ModBuildGate.Live.GroupBy(m => m.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Version, StringComparer.Ordinal);
        _ids = ModBuildGate.AnyBuild ? live.Keys.ToHashSet(StringComparer.Ordinal)
            : ModBuildCheck.RecordedMods(header).Where(m => live.TryGetValue(m.Id, out var v) && v == m.Version).Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
    }

    internal static bool Has(string? modId) => modId != null && _ids.Contains(modId);

    /// <summary>Why a recorded action or message of this type is not handed over, or null: the game's own types, and a matched mod's.</summary>
    internal static string? WhyNot(Type type)
    {
        if (type.Assembly == typeof(AssemblyInfo).Assembly) return null;
        string? mod;
        try { mod = AssemblyInfo.ModForType(type, out _)?.manifest?.id; }
        catch (InvalidOperationException) { mod = null; }
        return Has(mod) ? null : $"{type.Name} is of {(mod == null ? "an unknown mod" : $"the mod {mod}")}, which the tape was not recorded with at this version";
    }
}
