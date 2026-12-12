using System.Collections;
using Cairn.Tape;

namespace CairnRecorder;

/// <summary>
/// Encodes a mod screen task's result as a ModChoice result map (kind 16 key 8). Game objects are reached through the
/// delegates, so the rules are tested outside the game. Ported from cairn-old-spgn's <c>ModChoiceValues</c>.
/// Value types: 0 none, 1 model IDs, 2 deck indices, 3 combat cards ([pile, index]), 4 int, 5 bool, 6 text, 7 ints,
/// 99 unsupported (type name, then its text).
/// </summary>
internal static class ModChoiceValues
{
    private const int MaxText = 200;

    /// <param name="modelId">A model's ID text (<c>RELIC.X</c>), or null for an object that is not a model.</param>
    /// <param name="deckIndex">A card's index in the owner's deck, or null.</param>
    /// <param name="combatCard">A card's combat pile type and index in that pile, or null.</param>
    internal static CborValue Encode(object? value, Func<object, string?> modelId, Func<object, int?> deckIndex,
        Func<object, (int Pile, int Index)?> combatCard)
    {
        switch (value)
        {
            case null: return Records.MakeModChoiceResult(0);
            case bool b: return Records.MakeModChoiceResult(5, b);
            case string s: return Records.MakeModChoiceResult(6, s);
            case sbyte or byte or short or ushort or int or uint or long:
                return Records.MakeModChoiceResult(4, Convert.ToInt64(value));
        }
        List<object?> items;
        if (value is IEnumerable list) items = list.Cast<object?>().ToList();
        else if (modelId(value) != null) items = new List<object?> { value };
        else return Unsupported(value);

        if (items.Count == 0) return Records.MakeModChoiceResult(0);
        if (items.All(i => i is sbyte or byte or short or ushort or int or uint or long))
            return Records.MakeModChoiceResult(7, Records.Ints(items.Select(i => Convert.ToInt64(i))));
        if (items.Any(i => i == null || modelId(i) == null)) return Unsupported(value);
        var deck = items.Select(i => deckIndex(i!)).ToList();
        if (deck.All(d => d != null)) return Records.MakeModChoiceResult(2, Records.Ints(deck.Select(d => (long)d!.Value)));
        var combat = items.Select(i => combatCard(i!)).ToList();
        if (combat.All(c => c != null))
            return Records.MakeModChoiceResult(3, CborValue.Arr(combat.Select(c => Records.Ints(new long[] { c!.Value.Pile, c.Value.Index })).ToArray()));
        return Records.MakeModChoiceResult(1, Records.Texts(items.Select(i => modelId(i!)!)));
    }

    private static CborValue Unsupported(object value)
    {
        string text;
        try { text = value.ToString() ?? ""; }
        catch { text = ""; }
        if (text.Length > MaxText) text = text[..MaxText];
        return Records.MakeModChoiceResult(99, value.GetType().FullName ?? value.GetType().Name, text);
    }
}
