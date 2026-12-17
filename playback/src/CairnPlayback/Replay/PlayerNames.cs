using Cairn.Tape;
using CairnPlayback.Core;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Saves;

namespace CairnPlayback;

/// <summary>
/// Real names for one's own co-op run (format spec 5.14: a tape holds stand-ins, never a Steam ID). When the game's `.run`
/// of the tape's run is on this computer (its start time and seed, as Run History matches them), it names the players by
/// their real IDs; their stand-ins are worked out from those IDs (<see cref="PlayerNumbers.Assign"/>) and must match the
/// tape's players seat by seat. The names come from the platform through the game's own <c>PlatformUtil</c> (on Steam a
/// friend's name at once; a stranger's after <c>SteamFriends.RequestUserInformation</c>, untested), else "Player N".
/// Names are strangers' text: made plain here, escaped by the game's <c>GetPlayerName</c>, and never written to a tape or
/// a log; nor is an ID.
/// </summary>
internal static class PlayerNames
{
    private static Dictionary<ulong, ulong>? _real;
    private static PlatformType _platform;
    private static string? _forTape;
    private static readonly HashSet<ulong> Asked = new();
    [ThreadStatic] private static bool _inside;

    /// <summary>True while a real ID's name is asked of the platform (the name patch lets the game answer).</summary>
    public static bool Asking => _inside;

    /// <summary>Finds the `.run` of <paramref name="tape"/>'s run (once resolved per tape) and the real ID of each stand-in.</summary>
    public static void ForTape(PlaybackTape tape, IReadOnlyList<ulong> players)
    {
        string key = $"{tape.Tape.Header.GetText(1)}|{tape.Tape.Header.Get(5)?.GetInt(9)}|{string.Join(",", players)}";
        if (_forTape == key && _real != null) return;
        _forTape = null;
        _real = null;
        try
        {
            var header = tape.Tape.Header;
            if (!tape.Multiplayer || !PlayerNumbers.Promised(header) || players.Count < 2) return;
            long start = ReplayedRun.OriginalStartTime(header);
            if (start <= 0) return;
            long s = start;
            string name = s.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".run";
            if (!SaveManager.Instance.GetAllRunHistoryNames().Contains(name)) return;
            var load = SaveManager.Instance.LoadRunHistory(name);
            if (!load.Success || load.SaveData is not { } history || history.Seed != header.GetText(1)) return;
            var ids = history.Players.Select(p => p.Id).ToList();
            var numbers = PlayerNumbers.Assign(ids);
            if (ids.Count != players.Count || ids.Where((id, i) => numbers[id] != players[i]).Any())
            {
                ModEntry.Log("Player names: the run's .run does not match the tape's players seat by seat; \"Player N\" is shown.");
                return;
            }
            _real = ids.ToDictionary(id => numbers[id], id => id);
            _platform = history.PlatformType;
            _forTape = key;
            ModEntry.Log($"Player names: from the run's .run ({ids.Count} players, platform {_platform}).");
        }
        catch (Exception ex) { ModEntry.LogError("Player names: " + ex.Message); _real = null; }
    }

    /// <summary>The display name for 1-based player <paramref name="slot"/> in the active replay (real name from `.run`, else "Player N").</summary>
    public static string DisplayName(int slot)
    {
        var players = MegaCrit.Sts2.Core.Runs.RunManager.Instance.DebugOnlyGetState()?.Players;
        if (players != null && slot >= 1 && slot <= players.Count && Of(players[slot - 1].NetId) is { } name)
            return name;
        return $"Player {slot}";
    }

    /// <summary>The player's real name for a stand-in of the tape being replayed, else null (the caller shows "Player N").</summary>
    public static string? Of(ulong standIn)
    {
        if (_inside || _real == null || !_real.TryGetValue(standIn, out ulong real)) return null;
        try
        {
            _inside = true;
            string raw = PlatformUtil.GetPlayerNameRaw(_platform, real);
            // The platform gives the ID as the name when it has none yet.
            if (string.IsNullOrWhiteSpace(raw) || raw == real.ToString(System.Globalization.CultureInfo.InvariantCulture))
            {
                AskSteam(real);
                return null;
            }
            string plain = TapeText.Plain(raw, 32);
            return plain.Length == 0 ? null : plain;
        }
        catch { return null; }
        finally { _inside = false; }
    }

    /// <summary>A stranger's name: Steam fetches it once asked, and a later look finds it (untested: no run with a stranger yet).</summary>
    private static void AskSteam(ulong id)
    {
        if (_platform != PlatformType.Steam || !Asked.Add(id)) return;
        try { Steamworks.SteamFriends.RequestUserInformation(new Steamworks.CSteamID(id), true); }
        catch { /* no Steam: "Player N" */ }
    }
}
