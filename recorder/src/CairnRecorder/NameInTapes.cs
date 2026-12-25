using System.Text;
using Cairn.Tape;

namespace CairnRecorder;

/// <summary>
/// "Name in my tapes" (1.29.0, format spec 5.16, docs/design/player-name.md): what the typed setting puts into a tape as it is started. Game-free.
/// </summary>
internal static class NameInTapes
{
    internal enum Verdict { None, Fine, LooksLikeId }

    /// <summary>What a tape would hold for the typed text, and whether it is refused.</summary>
    /// <param name="own">Finds the player's own account IDs, null when none is known.</param>
    public static (Verdict Verdict, string? Name) Check(string? typed, IdScan? own)
    {
        if (PlayerName.LooksLikeId(typed)) return (Verdict.LooksLikeId, null);
        string? name = PlayerName.Clean(typed);
        if (name == null) return (Verdict.None, null);
        return PlayerName.LooksLikeId(name) || own?.Find(Encoding.UTF8.GetBytes(name)) != null ? (Verdict.LooksLikeId, null) : (Verdict.Fine, name);
    }

    /// <summary>
    /// The name for a tape started now, else null: nothing typed, a replayer drives the run, or the session's own replacement or last
    /// check would find something in it. So a name never stops a recording; the reason is logged, never the name.
    /// </summary>
    public static string? For(string? typed, bool replayed, PlayerIdMap map, IdScan? scan, Action<string> log)
    {
        if (string.IsNullOrEmpty(typed) || replayed) return null;
        var (verdict, name) = Check(typed, scan);
        if (verdict == Verdict.Fine && map.Text(name!) != name) verdict = Verdict.LooksLikeId;
        if (verdict == Verdict.LooksLikeId) log("The name in player_name looks like a player's ID or folder, so the tape is written without a name.");
        return verdict == Verdict.Fine ? name : null;
    }
}
