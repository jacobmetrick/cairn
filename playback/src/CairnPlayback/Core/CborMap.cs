#nullable enable
using Cairn.Tape;

namespace CairnPlayback.Core;

/// <summary>
/// Typed accessors for a decoded CBOR map with integer keys, as the replay's record classes read them (ported from
/// cairn-old-spgn <c>Spgn/Cbor.cs</c>'s <c>CborMap</c>, c32aeabb). Built from Cairn.Tape's <see cref="CborValue"/>:
/// integers become <c>long</c>, text <c>string</c>, bytes <c>byte[]</c>, arrays <c>List&lt;object?&gt;</c>, maps
/// <c>Dictionary&lt;object, object?&gt;</c>, booleans <c>bool</c>, null <c>null</c>. The format has no floats (spec 5.1).
/// </summary>
public sealed class CborMap
{
    public CborMap(Dictionary<object, object?> raw) => Raw = raw;

    public Dictionary<object, object?> Raw { get; }

    /// <summary>The map <paramref name="value"/> holds (an empty one for anything else).</summary>
    public static CborMap From(CborValue? value) =>
        new(ToObject(value) as Dictionary<object, object?> ?? new Dictionary<object, object?>());

    /// <summary>A CBOR value as plain objects. An unsigned integer above <c>long.MaxValue</c> stays a <c>ulong</c>.</summary>
    public static object? ToObject(CborValue? v)
    {
        if (v == null) return null;
        switch (v.Type)
        {
            case CborType.UInt: return v.U <= long.MaxValue ? (long)v.U : v.U;
            case CborType.NInt: return v.U <= long.MaxValue ? -1 - (long)v.U : null;
            case CborType.Text: return v.Text;
            case CborType.Bytes: return v.Bytes;
            case CborType.Array: return v.Items.Select(ToObject).ToList();
            case CborType.Map:
                var d = new Dictionary<object, object?>();
                foreach (var p in v.Pairs)
                    if (ToObject(p.Key) is { } k) d[k] = ToObject(p.Value);
                return d;
            case CborType.Simple: return v.U == 21 ? true : v.U == 20 ? false : null;
            default: return null;
        }
    }

    public bool Has(long key) => Raw.ContainsKey(key);

    public object? Get(long key) => Raw.TryGetValue(key, out var v) ? v : null;

    public long? Long(long key) => Get(key) switch
    {
        long l => l,
        ulong u => unchecked((long)u),
        _ => null,
    };

    public int? Int(long key) => Long(key) is { } l ? (int)l : null;

    public string? String(long key) => Get(key) as string;

    public bool? Bool(long key) => Get(key) as bool?;

    public byte[]? Bytes(long key) => Get(key) as byte[];

    public CborMap? Map(long key) => Get(key) is Dictionary<object, object?> d ? new CborMap(d) : null;

    public List<object?>? List(long key) => Get(key) as List<object?>;

    public List<string> Strings(long key) => List(key)?.OfType<string>().ToList() ?? new List<string>();

    /// <summary>Reads a map of integer keys to integer values, such as RNG counters.</summary>
    public Dictionary<int, long> LongMap(long key)
    {
        var result = new Dictionary<int, long>();
        if (Get(key) is Dictionary<object, object?> d)
            foreach (var (k, v) in d)
                if (k is long lk && v is long lv) result[(int)lk] = lv;
        return result;
    }
}
