using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Rngs;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace CairnRecorder;

/// <summary>The run's RNG streams and each player's, as the game serializes them (a stream's value is its seed state
/// and counter, a record compared by value).</summary>
public sealed class RunRngSnapshot
{
    public required Dictionary<RunRngType, SerializableRng> Run { get; init; }
    public required List<Dictionary<PlayerRngType, SerializableRng>> Players { get; init; }

    public static RunRngSnapshot? Take()
    {
        var state = RunManager.Instance.DebugOnlyGetState();
        if (state == null) return null;
        return new RunRngSnapshot
        {
            Run = new Dictionary<RunRngType, SerializableRng>(state.Rng.ToSerializable().Rngs),
            Players = state.Players.Select(p => new Dictionary<PlayerRngType, SerializableRng>(p.PlayerRng.ToSerializable().Rngs)).ToList(),
        };
    }
}

/// <summary>A combat-layout event's monsters, made at its start (<c>EventCombatSynchronizer.InitializeForEvent</c>):
/// the combat state they stand in and the RNG before and after they were made (<see cref="RngRewind"/>).</summary>
internal sealed record LayoutRolls(CombatState State, RunRngSnapshot Before, RunRngSnapshot After)
{
    /// <summary>Puts the run's streams the rolls moved back to before them in <paramref name="save"/> (the run's RNG
    /// at the fight's start); false, with why, when that would not give the fight's start.</summary>
    public bool RewindInto(SerializableRunRngSet save, out string why)
    {
        if (Before.Players.Count != After.Players.Count || Before.Players.Zip(After.Players).Any(p => !RngRewind.Same(p.First, p.Second)))
        {
            why = "making the event's monsters drew from a player's RNG";
            return false;
        }
        var back = RngRewind.Plan(Before.Run, After.Run, save.Rngs, out why);
        if (back == null) return false;
        foreach (var (key, value) in back) save.Rngs[key] = value;
        return true;
    }
}
