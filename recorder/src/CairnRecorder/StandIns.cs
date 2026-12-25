using System.Diagnostics;
using System.IO.Hashing;
using Cairn.Tape;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Runs;

namespace CairnRecorder;

/// <summary>
/// Player stand-ins for the running game (format spec 5.14, capability 14; Cairn.Tape's <see cref="PlayerIdMap"/> does the
/// work): which IDs a session replaces (the run's players, and the local player's platform ID, which names the account
/// folder in paths), which folders, the checksums computed again over the stand-ins, and the log's text.
/// </summary>
internal static class StandIns
{
    private static bool _hasLocalId, _inSession;
    /// <summary>The map of the session recording now, else the local player's own ID and folders (for the log).</summary>
    private static PlayerIdMap _current = Make(new ulong[] { 1 }, 1, out _hasLocalId);

    /// <summary>Text for the game's log: no player's ID or folder (format spec 5.14: never log an ID).</summary>
    public static string Scrub(string message)
    {
        try
        {
            // If Steam initialized after ModEntry.Initialize(), pick up the local account ID as soon as it is available.
            if (!_hasLocalId && !_inSession)
            {
                try
                {
                    ulong id = PlatformUtil.GetLocalPlayerId(PlatformUtil.PrimaryPlatform);
                    if (PlayerNumbers.IsAccountId(id))
                        _current = Make(new ulong[] { 1 }, 1, out _hasLocalId);
                }
                catch { /* platform not ready yet */ }
            }
            return _current.Text(message);
        }
        catch { return message; }
    }

    /// <summary>Finds the local player's own account ID in the forms the last check knows (nothing known yet: any Steam ID).</summary>
    public static IdScan OwnScan()
    {
        try { return new IdScan(new[] { PlatformUtil.GetLocalPlayerId(PlatformUtil.PrimaryPlatform) }); }
        catch { return new IdScan(Array.Empty<ulong>()); }
    }

    /// <summary>The map and last check for a session of <paramref name="state"/>, the local player being <paramref name="local"/>.</summary>
    public static (PlayerIdMap Map, IdScan Scan) For(RunState state, ulong local)
    {
        var map = Make(state.Players.Select(p => p.NetId), local, out bool gotLocal);
        if (gotLocal) _hasLocalId = true;
        _inSession = true;
        _current = map;
        return (map, new IdScan(map.Map.Keys));
    }

    private static PlayerIdMap Make(IEnumerable<ulong> players, ulong local, out bool hasLocalAccountId)
    {
        hasLocalAccountId = false;
        var aliases = new List<(ulong, ulong)>();
        try
        {
            ulong id = PlatformUtil.GetLocalPlayerId(PlatformUtil.PrimaryPlatform);
            aliases.Add((id, local));
            hasLocalAccountId = PlayerNumbers.IsAccountId(id);
        }
        catch { /* no platform: only the players' own IDs */ }
        return PlayerIdMap.For(players, aliases, Folders());
    }

    /// <summary>The player's own folders and what stands for them in text (as the game's log sanitizer writes them).</summary>
    private static IEnumerable<(string, string)> Folders()
    {
        var list = new List<(string, string)>();
        try { list.Add((Godot.OS.GetUserDataDir(), "user:/")); } catch { /* outside the game */ }
        list.Add((Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "%LOCALAPPDATA%"));
        list.Add((Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "%APPDATA%"));
        list.Add((Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "~"));
        return list;
    }

    // ---- checksums --------------------------------------------------------------------------------------------------

    private static readonly PacketWriter Writer = new() { WarnOnGrow = false };
    private static readonly Stopwatch Clock = new();
    private static long _count, _mismatches;

    /// <summary>
    /// The game's state checksum (<c>ChecksumTracker.GenerateChecksum</c>: the state's packet bytes, XxHash32) over the same
    /// state with stand-ins, and those bytes (the full dump). Null when an ID is left in them that no same-length swap can
    /// replace (a text of another length): such a checksum is not written. With nothing to replace it must equal the
    /// game's value; a difference is counted (<see cref="Report"/>).
    /// </summary>
    public static (uint Value, byte[] Bytes)? Checksum(NetFullCombatState state, uint gameValue, PlayerIdMap map, IdScan scan)
    {
        Clock.Start();
        try
        {
            Writer.Reset();
            Writer.Write(state);
            Writer.ZeroByteRemainder();
            var raw = Writer.Buffer.AsSpan(0, Writer.BytePosition).ToArray();
            var bytes = map.Packed(raw);
            if (map.Active && scan.Find(bytes) != null) return null;
            uint value = XxHash32.HashToUInt32(bytes);
            _count++;
            if (ReferenceEquals(bytes, raw) && value != gameValue) _mismatches++;
            return (value, bytes);
        }
        finally { Clock.Stop(); }
    }

    /// <summary>What the checksums cost, for the session's last log line.</summary>
    public static string Report() =>
        _count == 0 ? "no checksum computed" :
        $"{_count} checksum(s) over the stand-ins, {Clock.Elapsed.TotalMilliseconds * 1000 / _count:0} µs each on average" +
        (_mismatches > 0 ? $"; {_mismatches} with nothing to replace differed from the game's own (a fault)" : "");

    /// <summary>
    /// Saves co-op players' display names into the Recorder's local-only <c>names.json</c> (outside <c>tapes/</c>),
    /// keyed by stand-in number (never Steam ID). Lets Playback show real names locally before the run finishes (no
    /// <c>.run</c> yet), for branched tapes, or when the <c>.run</c> is gone. Skipped during replays.
    /// </summary>
    public static void SaveNames(RunState state, PlayerIdMap map)
    {
        try
        {
            if (state.Players.Count < 2 || PlaybackLink.DrivesRun) return;
            var key = GameFacts.Key(state);
            if (string.IsNullOrEmpty(key.Seed) || key.StartTime <= 0) return;
            var platform = RunManager.Instance.NetService?.Platform ?? PlatformUtil.PrimaryPlatform;
            var names = new Dictionary<ulong, string>();
            foreach (var p in state.Players)
            {
                ulong standIn = map.Of(p.NetId);
                if (standIn == 0 || PlayerNumbers.IsAccountId(standIn)) continue;
                string raw = PlatformUtil.GetPlayerNameRaw(platform, p.NetId);
                string? clean = Cairn.Mods.PlayerNameCache.CleanName(raw, p.NetId);
                if (clean != null) names[standIn] = clean;
            }
            if (names.Count > 0)
                Cairn.Mods.PlayerNameCache.Save(RecorderStorage.Files, key.Seed, key.StartTime, names);
        }
        catch { /* best effort; never interrupt a run */ }
    }
}
