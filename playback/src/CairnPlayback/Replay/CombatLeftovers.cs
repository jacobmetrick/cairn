using System.Reflection;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Runs;

namespace CairnPlayback;

/// <summary>
/// The player's combat state as the last fight left it (turn number, turn phase, energy, stars), which the state
/// checksum reads out of a fight (<c>NetFullCombatState.FromRun</c>: <c>PlayerState.turnNumber</c>, <c>phase</c>,
/// <c>energy</c>, <c>stars</c>) and a save does not hold. A seek into a room that follows a fight without one in
/// between (an event, a rest site, a shop) has none, so the first checksum there differs: 0VSKKWZQY9D2 from floor 30
/// (leaving Brain Leech after floor 29's fight) and 7X40QM2N7HKV from floor 46 (leaving a rest site), each by that one
/// checksum, the next fight setting them again. Checkpoint key 6 carries them (registry 3.9) from Cairn Recorder 1.1.0 on,
/// and <c>CheckpointLoad</c> puts them back before the room loads.
/// <para>
/// A tape without key 6 (older recorders) settles them instead: at the first checksum after a load that differs, out of a fight, the four
/// values are searched for the ones whose state hashes (<c>ChecksumTracker.GenerateChecksum</c>: xxHash32 of the packet
/// form) to the recorded checksum, every other field as the replay has it. A match is put on the player and logged; a
/// 32-bit match over about 10<sup>5</sup> candidates is a false one with odds near 1 in 40,000. No match leaves the
/// divergence as it is. The old Playback settled choice IDs from the recorded checksum the same way
/// (cairn-old-spgn <c>ChoiceIdSettle</c>).
/// </para>
/// </summary>
internal static class CombatLeftovers
{
    private const int MaxTurn = 60, MaxEnergy = 20, MaxStars = 40;

    private static readonly FieldInfo? TurnField =
        typeof(PlayerCombatState).GetField("<TurnNumber>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? StarsField =
        typeof(PlayerCombatState).GetField("_stars", BindingFlags.Instance | BindingFlags.NonPublic);

    public sealed record Values(int Turn, PlayerTurnPhase Phase, int Energy, int Stars)
    {
        public override string ToString() => $"turn {Turn}, phase {Phase}, energy {Energy}, stars {Stars}";
    }

    /// <summary>The leftovers that make <paramref name="live"/> hash to <paramref name="recorded"/>, or null.
    /// Single player: the run's one player. <paramref name="live"/> is left as it was.</summary>
    public static Values? Find(NetFullCombatState live, uint recorded)
    {
        if (live.Players.Count != 1 || CombatManager.Instance.IsInProgress) return null;
        var tracker = RunManager.Instance.ChecksumTracker;
        var original = live.Players[0];
        var phases = Enum.GetValues<PlayerTurnPhase>();
        try
        {
            foreach (var phase in phases)
                for (int turn = 0; turn <= MaxTurn; turn++)
                    for (int energy = 0; energy <= MaxEnergy; energy++)
                        for (int stars = 0; stars <= MaxStars; stars++)
                        {
                            var p = original;
                            p.turnNumber = turn;
                            p.phase = phase;
                            p.energy = energy;
                            p.stars = stars;
                            live.Players[0] = p;
                            if (tracker.GenerateChecksum(live) == recorded) return new Values(turn, phase, energy, stars);
                        }
        }
        finally { live.Players[0] = original; }
        return null;
    }

    /// <summary>Puts <paramref name="v"/> on the run's player, as the end of a fight leaves them.</summary>
    public static void Apply(RunState state, Values v) => Apply(state.Players[0], v);

    /// <summary>Puts <paramref name="v"/> on <paramref name="player"/>, as the end of a fight leaves them.</summary>
    public static void Apply(Player player, Values v)
    {
        player.ResetCombatState();
        var pcs = player.PlayerCombatState!;
        pcs.AfterCombatEnd();
        if (TurnField != null) TurnField.SetValue(pcs, v.Turn);
        else for (int turn = pcs.TurnNumber; turn < v.Turn; turn++) pcs.IncrementTurnNumber();
        pcs.Phase = v.Phase;
        pcs.Energy = v.Energy;
        StarsField?.SetValue(pcs, v.Stars);
    }
}
