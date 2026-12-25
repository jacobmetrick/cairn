using Cairn.Mods;
using Cairn.Tape;
using CairnPlayback.Core;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Saves;

namespace CairnPlayback;

/// <summary>
/// Real names for one's own co-op run (format spec 5.14: a tape holds stand-ins, never a Steam ID).
/// <para>
/// Order of lookup: (1) the game's <c>.run</c> of the run on this computer (start time and seed, as Run History matches
/// them), whose real IDs are mapped via <see cref="PlayerNumbers.Assign"/> and must match the tape's players seat by seat,
/// queried live through <c>PlatformUtil</c> (on Steam a friend's name at once; a stranger's after
/// <c>SteamFriends.RequestUserInformation</c>, untested); (2) the Recorder's local-only <c>names.json</c> cache
/// (<see cref="PlayerNameCache"/>, read via <see cref="ModFiles.SiblingStorage"/>), which covers in-progress runs (no
/// <c>.run</c> yet), branched tapes, deleted <c>.run</c> files, and offline/stranger sessions; (3) the name a player typed for their
/// own tape (0.59.0, format spec 5.16), from this tape or another of the same run in Run History; (4) "Player N".
/// Names are strangers' text: made plain here, escaped by the game's <c>GetPlayerName</c>, and never written to a tape or
/// a log; nor is an ID.
/// </para>
/// </summary>
internal static class PlayerNames
{
    private static Dictionary<ulong, ulong>? _real;
    private static Dictionary<ulong, string>? _cached;
    private static Dictionary<string, Dictionary<ulong, string>>? _allCached;
    private static Dictionary<ulong, UiText>? _typed;
    private static PlatformType _platform;
    private static string? _forTape;
    private static readonly HashSet<ulong> Asked = new();
    [ThreadStatic] private static bool _inside;

    /// <summary>True while a real ID's name is asked of the platform (the name patch lets the game answer).</summary>
    public static bool Asking => _inside;

    /// <summary>Reloads the Recorder's local-only <c>names.json</c> (called on Run History rescan and replay start).</summary>
    public static void RefreshCache()
    {
        try { _allCached = PlayerNameCache.LoadAll(ModFiles.SiblingStorage(PlaybackStorage.RecorderModId)); }
        catch { _allCached = null; }
    }

    /// <summary>A cached local display name for a tape-only Run History page (e.g. an in-progress co-op run), else null.</summary>
    public static string? CachedForRun(string? seed, long startTime, ulong standIn)
    {
        string? rk = PlayerNameCache.RunKey(seed, startTime);
        if (rk == null) return null;
        var all = _allCached;
        if (all == null) { RefreshCache(); all = _allCached; }
        if (all == null || !all.TryGetValue(rk, out var map) || !map.TryGetValue(standIn, out var name)) return null;
        string plain = TapeText.Plain(name, PlayerNameCache.MaxNameLength);
        return plain.Length == 0 ? null : plain;
    }

    /// <summary>The labels of a run's players from the names they typed for their own tapes, by stand-in (<see cref="PlayedBy.Labels"/>).</summary>
    /// <param name="players">The run's players' stand-ins, in slot order.</param>
    public static Dictionary<ulong, UiText> Typed(IEnumerable<TapeRow> seats, IReadOnlyList<ulong> players, Func<ulong, string?> known)
    {
        var typed = new Dictionary<int, string>();
        var ours = new Dictionary<int, string>();
        for (int i = 0; i < players.Count; i++)
        {
            ulong id = players[i];
            if (known(id) is { } k) ours[i + 1] = k;
            if (seats.Where(s => s.IdFree && s.LocalNetId == id).Select(s => s.Parts[0].Name).FirstOrDefault(n => n != null) is { } name) typed[i + 1] = name;
        }
        return PlayedBy.Labels(typed, ours, players.Count).ToDictionary(kv => players[kv.Key - 1], kv => kv.Value);
    }

    /// <summary>Finds the `.run` and local name cache of <paramref name="tape"/>'s run and the players for each stand-in.</summary>
    public static void ForTape(PlaybackTape tape, IReadOnlyList<ulong> players)
    {
        _typed = null;
        FindKnown(tape, players);
        try
        {
            if (!tape.Multiplayer || !PlayerNumbers.Promised(tape.Tape.Header)) return;
            var own = new TapeRow();
            TapeShelf.Fill(own, tape.Tape.Header, tape.Tape.Index, false);
            _typed = Typed(RunHistoryTapes.SeatsOf(own).Prepend(own), players, Known);
        }
        catch (Exception ex) { ModEntry.LogError("Player names: " + ex.Message); }
    }

    private static void FindKnown(PlaybackTape tape, IReadOnlyList<ulong> players)
    {
        string key = $"{tape.Tape.Header.GetText(1)}|{tape.Tape.Header.Get(5)?.GetInt(9)}|{string.Join(",", players)}";
        if (_forTape == key && _real != null) return;
        _forTape = null;
        _real = null;
        _cached = null;
        try
        {
            var header = tape.Tape.Header;
            if (!tape.Multiplayer || !PlayerNumbers.Promised(header) || players.Count < 2) return;
            string? seed = header.GetText(1);
            long start = ReplayedRun.OriginalStartTime(header, tape.Tape.Index?.Claims);
            if (string.IsNullOrEmpty(seed) || start <= 0) return;

            bool runMismatched = false;
            string name = start.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".run";
            if (SaveManager.Instance.GetAllRunHistoryNames().Contains(name))
            {
                var load = SaveManager.Instance.LoadRunHistory(name);
                if (load.Success && load.SaveData is { } history && history.Seed == seed)
                {
                    var ids = history.Players.Select(p => p.Id).ToList();
                    var numbers = PlayerNumbers.Assign(ids);
                    if (ids.Count != players.Count || ids.Where((id, i) => numbers[id] != players[i]).Any())
                    {
                        ModEntry.Log("Player names: the run's .run does not match the tape's players seat by seat; \"Player N\" is shown.");
                        runMismatched = true;
                    }
                    else
                    {
                        _real = ids.ToDictionary(id => numbers[id], id => id);
                        _platform = history.PlatformType;
                        _forTape = key;
                        ModEntry.Log($"Player names: from the run's .run ({ids.Count} players, platform {_platform}).");
                    }
                }
            }

            if (!runMismatched)
            {
                RefreshCache();
                string? rk = PlayerNameCache.RunKey(seed, start);
                if (rk != null && _allCached != null && _allCached.TryGetValue(rk, out var map))
                {
                    var valid = new HashSet<ulong>(players);
                    var filtered = map.Where(kv => valid.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
                    if (filtered.Count > 0)
                    {
                        _cached = filtered;
                        if (_real == null)
                            ModEntry.Log($"Player names: from the Recorder's local name cache ({filtered.Count} players).");
                    }
                }
            }
        }
        catch (Exception ex) { ModEntry.LogError("Player names: " + ex.Message); _real = null; _cached = null; }
    }

    /// <summary>The display name for 1-based player <paramref name="slot"/> in the active replay (real name from `.run` or local cache, else "Player N").</summary>
    public static string DisplayName(int slot)
    {
        var players = MegaCrit.Sts2.Core.Runs.RunManager.Instance.DebugOnlyGetState()?.Players;
        if (players != null && slot >= 1 && slot <= players.Count && Of(players[slot - 1].NetId) is { } name)
            return name;
        return Texts.Get("player.name", slot);
    }

    /// <summary>The player's name for a stand-in of the tape being replayed: their real one, else the one they typed for their own
    /// tape, else null (the caller shows "Player N").</summary>
    public static string? Of(ulong standIn) =>
        _inside ? null : Known(standIn) ?? (_typed != null && _typed.TryGetValue(standIn, out var typed) ? typed.Shown : null);

    /// <summary>The name this computer knows the player by, else null.</summary>
    private static string? Known(ulong standIn)
    {
        if (_inside) return null;
        if (_real != null && _real.TryGetValue(standIn, out ulong real))
        {
            try
            {
                _inside = true;
                string raw = PlatformUtil.GetPlayerNameRaw(_platform, real);
                // The platform gives the ID as the name when it has none yet.
                if (!string.IsNullOrWhiteSpace(raw) && raw != real.ToString(System.Globalization.CultureInfo.InvariantCulture))
                {
                    string plain = TapeText.Plain(raw, PlayerNameCache.MaxNameLength);
                    if (plain.Length > 0) return plain;
                }
                else
                {
                    AskSteam(real);
                }
            }
            catch { }
            finally { _inside = false; }
        }
        if (_cached != null && _cached.TryGetValue(standIn, out var cached))
        {
            string plain = TapeText.Plain(cached, PlayerNameCache.MaxNameLength);
            if (plain.Length > 0) return plain;
        }
        return null;
    }

    /// <summary>A stranger's name: Steam fetches it once asked, and a later look finds it (untested: no run with a stranger yet).</summary>
    private static void AskSteam(ulong id)
    {
        if (_platform != PlatformType.Steam || !Asked.Add(id)) return;
        try { Steamworks.SteamFriends.RequestUserInformation(new Steamworks.CSteamID(id), true); }
        catch { /* no Steam: "Player N" */ }
    }
}
