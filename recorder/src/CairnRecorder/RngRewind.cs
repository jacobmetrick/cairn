namespace CairnRecorder;

/// <summary>
/// The rule of a combat-layout event's fight checkpoint (point 4), game-free: the event made its fight's monsters at
/// its start, moving some RNG streams from <c>before</c> to <c>after</c>; the save at the fight's start (<c>now</c>)
/// gets those streams as they were before, so a load that makes the monsters again ends where the fight started.
/// That holds only when every stream the rolls moved still stands where they left it (nothing drew from it since).
/// </summary>
public static class RngRewind
{
    /// <summary>The streams to put back and their values before the rolls, or null with <paramref name="why"/> when the
    /// rewind would not give the fight's start. Streams missing from <paramref name="now"/> are not ones the rolls
    /// moved, or the rule fails.</summary>
    public static Dictionary<TKey, TValue>? Plan<TKey, TValue>(
        IReadOnlyDictionary<TKey, TValue> before, IReadOnlyDictionary<TKey, TValue> after,
        IReadOnlyDictionary<TKey, TValue> now, out string why) where TKey : notnull
    {
        var back = new Dictionary<TKey, TValue>();
        foreach (var (key, was) in before)
        {
            if (!after.TryGetValue(key, out var rolled)) { why = $"RNG stream {key} gone after the event's monsters were made"; return null; }
            if (Equals(was, rolled)) continue;
            if (!now.TryGetValue(key, out var current) || !Equals(current, rolled))
            {
                why = $"RNG stream {key} was drawn from between the event's start and its fight";
                return null;
            }
            back[key] = was;
        }
        foreach (var key in after.Keys)
            if (!before.ContainsKey(key)) { why = $"RNG stream {key} made while the event's monsters were made"; return null; }
        why = "";
        return back;
    }

    /// <summary>True when the two sets hold the same streams with the same values.</summary>
    public static bool Same<TKey, TValue>(IReadOnlyDictionary<TKey, TValue> a, IReadOnlyDictionary<TKey, TValue> b) where TKey : notnull =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && Equals(kv.Value, v));
}
