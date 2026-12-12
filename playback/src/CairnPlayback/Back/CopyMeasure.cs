using System.Diagnostics;
using System.Globalization;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Runs;

namespace CairnPlayback;

/// <summary>
/// <c>--cairn-measure-copies</c> (a test switch, with <c>--cairn-check</c>): what each fight copy costs. Around each
/// <see cref="FightCopies.Capture"/> the managed heap is measured after a full collection before and after the copy (what the
/// copy keeps alive), with the copy's own time, the process working set, the deck, the cards in the fight, the creatures and
/// the turn; one row per copy in <c>checks/copies-TIME.tsv</c>. While it is on no copy is trimmed, so a fight's copies all
/// stay and the heap's growth over a whole fight shows. Off, nothing here runs.
/// </summary>
internal static class CopyMeasure
{
    public const string Argument = "--cairn-measure-copies";
    public static bool On { get; } = OS.GetCmdlineArgs().Concat(OS.GetCmdlineUserArgs()).Contains(Argument);

    private static string? _file;
    private static long _before;

    /// <summary>Before the copy: a full collection, the heap's size.</summary>
    public static void Before()
    {
        if (!On) return;
        _before = GC.GetTotalMemory(forceFullCollection: true);
    }

    /// <summary>After the copy: a full collection again, and the row.</summary>
    public static void After(ReplayController rc, Memento copy, double captureMs, int kept)
    {
        if (!On) return;
        long after = GC.GetTotalMemory(forceFullCollection: true);
        long ws = Process.GetCurrentProcess().WorkingSet64;
        var state = RunManager.Instance.DebugOnlyGetState();
        var player = state?.Players.FirstOrDefault();
        var combat = player?.Creature.CombatState as CombatState;
        int deck = player?.Deck.Cards.Count ?? -1;
        int inFight = -1;
        try
        {
            if (player?.PlayerCombatState is { } pcs)
                inFight = new[] { "Hand", "DrawPile", "DiscardPile", "ExhaustPile" }
                    .Sum(n => pcs.GetType().GetProperty(n)?.GetValue(pcs) is { } pile && pile.GetType().GetProperty("Cards")?.GetValue(pile) is System.Collections.ICollection c ? c.Count : 0);
        }
        catch (Exception) { }
        int creatures = combat?.Creatures.Count() ?? -1;
        object? round = combat?.GetType().GetProperty("RoundNumber")?.GetValue(combat);
        try
        {
            if (_file == null)
            {
                _file = $"checks/copies-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.tsv";
                WorkDir.AppendLine(_file, "tape\tfloor\trecord\tround\tkept\tplayers\tdeck\tcards_in_fight\tcreatures\tobjects\tarrays\testimated_bytes\tretained_bytes\tcapture_ms\theap_mb\tworking_set_mb");
            }
            var inv = CultureInfo.InvariantCulture;
            WorkDir.AppendLine(_file, string.Join("\t", Path.GetFileNameWithoutExtension(rc.TapePath), state?.TotalFloor ?? -1, copy.Record,
                round ?? -1, kept, state?.Players.Count ?? 0, deck, inFight, creatures, copy.Objects, copy.Arrays, copy.EstimatedBytes, after - _before,
                captureMs.ToString("0.00", inv), (after / 1048576.0).ToString("0.0", inv), (ws / 1048576.0).ToString("0.0", inv)));
        }
        catch (IOException) { }
    }
}
