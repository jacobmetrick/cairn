#nullable enable
namespace CairnPlayback.Core;

/// <summary>One fight on the tape: its CombatStart record, its end (CombatEnd, or the room's exit or the run's end for a
/// fight that ended otherwise), and the first decision of each of its turns, in order.</summary>
public sealed class FightSpan
{
    public int Floor { get; init; }
    public int Start { get; init; }
    public int? End { get; internal set; }
    /// <summary>The record of each turn's first decision: <c>Turns[0]</c> is turn 1's.</summary>
    public List<int> Turns { get; } = new();

    /// <summary>The fight holds record <paramref name="record"/> (after its start, up to its end).</summary>
    public bool Holds(int record) => record > Start && (End is not int e || record <= e);

    /// <summary>The turn (1-based) that record <paramref name="record"/> is in, or 0 before turn 1's first decision.</summary>
    public int TurnOf(int record)
    {
        int turn = 0;
        for (int i = 0; i < Turns.Count && Turns[i] <= record; i++) turn = i + 1;
        return turn;
    }

    /// <summary>The first decision of turn <paramref name="turn"/> (1-based), or null.</summary>
    public int? TurnStart(int turn) => turn >= 1 && turn <= Turns.Count ? Turns[turn - 1] : null;
}

/// <summary>
/// The tape's fights and their turns, for the overlay's turn seeks. A turn starts at a TurnStart Boundary (kind 3, type
/// 6), which the Recorder writes at each side's turn start; the player's turns are the ones with a decision before the
/// next turn start or the fight's end (the enemies' turn has none: the end-turn handshake comes before it), and the turn's
/// first decision is where a seek to it waits. What a turn's start asks before the player's own turn start is written (a hook's
/// action, a card to discard) belongs to that turn (0.50.15: a teammate's Tools of the Trade counted as a turn of its own). Counted the same way in co-op, where every seat's decisions are the turn's.
/// </summary>
public static class FightTurns
{
    public static List<FightSpan> Of(ReplayScript script)
    {
        var fights = new List<FightSpan>();
        FightSpan? open = null;
        bool turnStarted = false, onlyChoices = false;
        foreach (var step in script.Steps)
        {
            if (step.Record is BoundaryRecord b)
            {
                switch (b.Type)
                {
                    case BoundaryType.CombatStart:
                        open = new FightSpan { Floor = b.TotalFloor ?? -1, Start = b.Index };
                        fights.Add(open);
                        turnStarted = onlyChoices = false;
                        break;
                    case BoundaryType.TurnStart when open != null:
                        if (!onlyChoices) turnStarted = true;
                        onlyChoices = false;
                        break;
                    case BoundaryType.CombatEnd or BoundaryType.RoomExit or BoundaryType.RunEnd when open != null:
                        open.End = b.Index;
                        open = null;
                        break;
                }
                continue;
            }
            if (open == null || !step.IsDecision || step.Record is AuxRecord { AuxType: AuxRecord.HookAction }) continue;
            if (step.Record is not ChoiceRecord) onlyChoices = false;
            if (!turnStarted) continue;
            open.Turns.Add(step.Record.Index);
            onlyChoices = step.Record is ChoiceRecord;
            turnStarted = false;
        }
        return fights;
    }

    /// <summary>The fight holding <paramref name="record"/>, or null (between fights).</summary>
    public static FightSpan? At(IReadOnlyList<FightSpan> fights, int record) => fights.LastOrDefault(f => f.Holds(record));

    /// <summary>The records that start a turn (the copies a memory budget keeps longest).</summary>
    public static HashSet<int> Starts(IReadOnlyList<FightSpan> fights) => fights.SelectMany(f => f.Turns).ToHashSet();
}
