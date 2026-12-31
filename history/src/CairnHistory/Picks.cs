using Cairn.Runs;

namespace CairnHistory;

/// <summary>What the picker has a page for.</summary>
internal enum PickKind { Card, Relic, Potion, Fight, Badge }

/// <summary>What became of it.</summary>
internal enum PickHow { AtEnd, Taken, Skipped, Ever, Bought, Removed, Upgraded, Used, Met, EndedBy }

/// <summary>One thing that runs are asked for: "Bash, skipped", or runs without it.</summary>
/// <param name="What">The game's ID.</param>
/// <param name="Plus">Cards only: upgraded.</param>
internal sealed record RunPick(PickKind Kind, string What, PickHow How, bool Plus = false, bool Without = false)
{
    public static IReadOnlyList<PickHow> HowsOf(PickKind kind) => kind switch
    {
        PickKind.Card => [PickHow.AtEnd, PickHow.Taken, PickHow.Skipped, PickHow.Ever, PickHow.Bought, PickHow.Removed, PickHow.Upgraded],
        PickKind.Relic => [PickHow.AtEnd, PickHow.Taken, PickHow.Skipped],
        PickKind.Potion => [PickHow.AtEnd, PickHow.Taken, PickHow.Skipped, PickHow.Used],
        PickKind.Fight => [PickHow.Met, PickHow.EndedBy],
        _ => [PickHow.AtEnd],
    };

    public static ItemKind KindOf(PickKind kind) => kind switch { PickKind.Card => ItemKind.Card, PickKind.Relic => ItemKind.Relic, PickKind.Potion => ItemKind.Potion, _ => ItemKind.Badge };

    public static Had HadOf(PickHow how) => how switch
    {
        PickHow.Taken => Had.Picked, PickHow.Skipped => Had.Skipped, PickHow.Ever => Had.Ever, PickHow.Bought => Had.Bought, PickHow.Removed => Had.Removed,
        PickHow.Upgraded => Had.Upgraded, PickHow.Used => Had.Used, _ => Had.AtEnd,
    };

    /// <summary>The same question as in the search words and on the server.</summary>
    public RunCondition Asked => Kind == PickKind.Fight
        ? new(How == PickHow.EndedBy ? Cairn.Runs.Asked.EndedBy : Cairn.Runs.Asked.Met) { Names = [What], Not = Without }
        : new(Cairn.Runs.Asked.Item) { Names = [What], Kind = KindOf(Kind), How = HadOf(How), Upgrades = Plus ? 1 : 0, Not = Without };

    /// <summary>What the runs hold of a kind, and in how many of them.</summary>
    public static Dictionary<string, int> Count(IReadOnlyList<LocalRun> runs, PickKind kind, PickHow how, bool plus = false)
    {
        var (counts, last) = (new Dictionary<int, int>(), new Dictionary<int, int>());
        var (item, hows) = (KindOf(kind), RunCondition.HowsOf(HadOf(how), KindOf(kind)));
        for (int at = 0; at < runs.Count; at++)
        {
            var record = runs[at].Record;
            if (kind != PickKind.Fight)
            {
                foreach (var i in record.Items)
                    if (i.Kind == item && (!plus || i.Upgrade > 0) && Array.IndexOf(hows, i.How) >= 0) Once(i.What, at);
            }
            else if (how == PickHow.EndedBy) { if (record.EndedBy != null) Once(NameTable.IdOf(record.EndedBy), at); }
            else foreach (var room in record.Rooms) Once(room.What, at);
        }
        // Shops, rests and treasures are rooms without a name of their own.
        return counts.Select(c => (Name: NameTable.NameOf(c.Key), c.Value)).Where(c => kind != PickKind.Fight || c.Name.StartsWith("ENCOUNTER.", StringComparison.Ordinal) || c.Name.StartsWith("EVENT.", StringComparison.Ordinal)).ToDictionary(c => c.Name, c => c.Value, StringComparer.Ordinal);

        void Once(int what, int run)
        {
            if (last.TryGetValue(what, out int before) && before == run) return;
            last[what] = run;
            counts[what] = counts.GetValueOrDefault(what) + 1;
        }
    }
}
