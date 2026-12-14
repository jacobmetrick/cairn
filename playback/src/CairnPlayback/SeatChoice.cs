using CairnPlayback.Core;

namespace CairnPlayback;

/// <summary>
/// The seat a co-op tape is watched as (<c>docs/SEAT-CHOICE.md</c>): a player number, 1 for the first slot (the host's),
/// never a net ID (on Steam runs those are Steam IDs). Null, or a number the run has no player for, watches the seat
/// that recorded the tape (header key 142), as before. Set for one session from Run History (a player's icon with no
/// tape of their own, or the overlay's seat buttons) or for a whole check (<c>--cairn-check-seat=N</c>); every seek,
/// Back and load of that session reads it, so the run keeps its seat through them.
/// </summary>
internal static class SeatChoice
{
    /// <summary>The player number to watch (1-based), or null for the recording seat.</summary>
    public static int? Player { get; set; }

    /// <summary>
    /// The local player of a replay of <paramref name="tape"/> whose players in slot order are
    /// <paramref name="players"/> (a checkpoint save's): the chosen seat when the run has it, else the recording seat.
    /// Null for a single-player tape.
    /// </summary>
    public static ulong? Local(PlaybackTape tape, IReadOnlyList<ulong>? players)
    {
        if (!tape.Multiplayer) return null;
        if (Player is int n && players != null && n >= 1 && n <= players.Count) return players[n - 1];
        return tape.LocalNetId;
    }

    /// <summary>The script of a co-op or single-player tape as the chosen seat sees it (<see cref="ReplayScript.Build"/>).</summary>
    public static ReplayScript Script(PlaybackTape tape, IReadOnlyList<TapeRecord> records, IReadOnlyList<ulong>? players) =>
        ReplayScript.Build(records, players, tape.Multiplayer ? tape.LocalNetId : null, tape.Multiplayer ? Local(tape, players) : null);
}
