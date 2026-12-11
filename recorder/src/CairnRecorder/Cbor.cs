using System.Collections;
using Cairn.Tape;

namespace CairnRecorder;

/// <summary>
/// An ordered CBOR map with integer keys, built like the old recorder's (cairn-old-spgn <c>SpgnWriter.CMap</c>), so the
/// ported mod-state code builds its records unchanged. <see cref="Cbor.From"/> turns it into Cairn.Tape's value.
/// </summary>
public sealed class CMap : IEnumerable<KeyValuePair<long, object?>>
{
    private readonly List<KeyValuePair<long, object?>> _items = new();

    public int Count => _items.Count;

    public void Add(long key, object? value) => _items.Add(new(key, value));

    /// <summary>Adds a pair only when the value is not null, for optional keys.</summary>
    public CMap AddIf(long key, object? value)
    {
        if (value != null) _items.Add(new(key, value));
        return this;
    }

    public IEnumerator<KeyValuePair<long, object?>> GetEnumerator() => _items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>An ordered CBOR map with text keys, for JSON objects (mod state), in the JSON's order.</summary>
public sealed class TMap : IEnumerable<KeyValuePair<string, object?>>
{
    private readonly List<KeyValuePair<string, object?>> _items = new();

    public int Count => _items.Count;

    public void Add(string key, object? value) => _items.Add(new(key, value));

    public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() => _items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>
/// Plain .NET values to <see cref="CborValue"/> (format/spec.md 5.1): integers, text, bytes, bools, lists, maps.
/// The format has no null and no floats: a null map value drops its key; a null list item becomes an empty map (the
/// "nothing here" of E10's per-modifier list); a float is written as its text.
/// </summary>
public static class Cbor
{
    public static byte[] Encode(object? value) => From(value).Encode();

    public static CborValue From(object? value)
    {
        switch (value)
        {
            case null: return CborValue.NewMap();
            case CborValue v: return v;
            case bool b: return CborValue.Bool(b);
            case byte v: return CborValue.UInt(v);
            case short v: return CborValue.Int(v);
            case ushort v: return CborValue.UInt(v);
            case int v: return CborValue.Int(v);
            case uint v: return CborValue.UInt(v);
            case long v: return CborValue.Int(v);
            case ulong v: return CborValue.UInt(v);
            case float f: return CborValue.Str(f.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            case double d: return CborValue.Str(d.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            case decimal m: return CborValue.Str(m.ToString(System.Globalization.CultureInfo.InvariantCulture));
            case string s: return CborValue.Str(s);
            case byte[] bytes: return CborValue.Bin(bytes);
            case ArraySegment<byte> seg: return CborValue.Bin(seg.ToArray());
            case Enum e: return CborValue.Int(Convert.ToInt64(e, System.Globalization.CultureInfo.InvariantCulture));
            case CMap map:
            {
                var m = CborValue.NewMap();
                foreach (var kv in map)
                    if (kv.Value != null) m.Pairs.Add(new(CborValue.Int(kv.Key), From(kv.Value)));
                return m;
            }
            case TMap tmap:
            {
                var m = CborValue.NewMap();
                foreach (var kv in tmap)
                    if (kv.Value != null) m.Pairs.Add(new(CborValue.Str(kv.Key), From(kv.Value)));
                return m;
            }
            case IDictionary dict:
            {
                var m = CborValue.NewMap();
                foreach (DictionaryEntry kv in dict)
                    if (kv.Value != null) m.Pairs.Add(new(From(kv.Key), From(kv.Value)));
                return m;
            }
            case IEnumerable list:
            {
                var a = CborValue.Arr();
                foreach (var item in list) a.Items.Add(From(item));
                return a;
            }
            default:
                throw new ArgumentException($"No CBOR form for {value.GetType().Name}");
        }
    }
}

/// <summary>
/// A modifier's saved settings (registry header 5.8, E10's layout): what the game writes into the run save for it.
/// Ported from cairn-old-spgn <c>SpgnWriter.ModifierPropsInfo</c>.
/// </summary>
public sealed class ModifierPropsInfo
{
    public SortedDictionary<string, int> Ints { get; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, bool> Bools { get; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, string> Strings { get; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, List<int>> IntArrays { get; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, string> ModelIds { get; } = new(StringComparer.Ordinal);
    public List<string> Omitted { get; } = new();

    public bool IsEmpty => Ints.Count == 0 && Bools.Count == 0 && Strings.Count == 0 && IntArrays.Count == 0 && ModelIds.Count == 0 && Omitted.Count == 0;

    public CMap ToCbor()
    {
        var map = new CMap();
        if (Ints.Count > 0) map.Add(1, Ints);
        if (Bools.Count > 0) map.Add(2, Bools);
        if (Strings.Count > 0) map.Add(3, Strings);
        if (IntArrays.Count > 0) map.Add(4, IntArrays);
        if (ModelIds.Count > 0) map.Add(5, ModelIds);
        if (Omitted.Count > 0) map.Add(6, Omitted);
        return map;
    }

    /// <summary>Largest CBOR encoding of one property value that is recorded (the same cap as mod state's entries).</summary>
    public const int MaxPropertyBytes = 4096;

    public static ModifierPropsInfo? FromGroups(
        IEnumerable<(string Name, int Value)>? ints, IEnumerable<(string Name, bool Value)>? bools,
        IEnumerable<(string Name, string? Value)>? strings, IEnumerable<(string Name, int[]? Value)>? intArrays,
        IEnumerable<(string Name, string? Value)>? modelIds, IEnumerable<string>? omitted,
        Action<string, int>? tooLarge = null)
    {
        var info = new ModifierPropsInfo();
        bool Fits(string name, object value)
        {
            int size = Cbor.Encode(value).Length;
            if (size <= MaxPropertyBytes) return true;
            info.Omitted.Add(name);
            tooLarge?.Invoke(name, size);
            return false;
        }
        foreach (var (n, v) in ints ?? []) info.Ints[n] = v;
        foreach (var (n, v) in bools ?? []) info.Bools[n] = v;
        foreach (var (n, v) in strings ?? []) if (v != null && Fits(n, v)) info.Strings[n] = v;
        foreach (var (n, v) in intArrays ?? []) if (v != null && Fits(n, v)) info.IntArrays[n] = v.ToList();
        foreach (var (n, v) in modelIds ?? []) if (v != null) info.ModelIds[n] = v;
        info.Omitted.AddRange(omitted ?? []);
        return info.IsEmpty ? null : info;
    }
}
