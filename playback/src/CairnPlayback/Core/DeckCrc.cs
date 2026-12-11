#nullable enable
using System.Text;
using Cairn.Tape;

namespace CairnPlayback.Core;

/// <summary>
/// The deck checksum of a state anchor (Boundary key 9, entry 4): CRC-32C over the deck's lines
/// <c>ID:upgrade:enchantment:amount</c> (enchantment <c>-</c> and amount 0 when absent), sorted ordinally and joined by
/// newlines, as the Recorder writes it. Ported from cairn-old-spgn <c>Spgn/Bits.cs</c> (c32aeabb).
/// </summary>
public static class DeckCrc
{
    public readonly record struct DeckCard(string Id, int Upgrade, string? Enchantment, int EnchantmentAmount);

    public static uint Compute(IEnumerable<DeckCard> deck)
    {
        var lines = deck
            .Select(c => $"{c.Id}:{c.Upgrade}:{c.Enchantment ?? "-"}:{(c.Enchantment == null ? 0 : c.EnchantmentAmount)}")
            .ToList();
        lines.Sort(string.CompareOrdinal);
        return Crc32C.Compute(Encoding.UTF8.GetBytes(string.Join("\n", lines)));
    }
}
