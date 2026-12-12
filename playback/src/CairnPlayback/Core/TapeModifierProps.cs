#nullable enable
namespace CairnPlayback.Core;

/// <summary>A modifier's saved settings (run params key 8, E10's layout). Ported from cairn-old-spgn <c>Spgn.TapeModifierProps</c>.</summary>
public sealed class TapeModifierProps
{
    public IReadOnlyDictionary<string, int> Ints { get; init; } = new Dictionary<string, int>();
    public IReadOnlyDictionary<string, bool> Bools { get; init; } = new Dictionary<string, bool>();
    public IReadOnlyDictionary<string, string> Strings { get; init; } = new Dictionary<string, string>();
    public IReadOnlyDictionary<string, IReadOnlyList<int>> IntArrays { get; init; } = new Dictionary<string, IReadOnlyList<int>>();
    /// <summary>Model-ID properties as <c>CATEGORY.ENTRY</c>, e.g. <c>CharacterModel</c> = <c>CHARACTER.REGENT</c>.</summary>
    public IReadOnlyDictionary<string, string> ModelIds { get; init; } = new Dictionary<string, string>();
    /// <summary>Properties the producer left out (types it does not record, such as cards).</summary>
    public IReadOnlyList<string> Omitted { get; init; } = Array.Empty<string>();

    public bool IsEmpty => Ints.Count == 0 && Bools.Count == 0 && Strings.Count == 0 && IntArrays.Count == 0 && ModelIds.Count == 0 && Omitted.Count == 0;

    /// <summary>Reads run params key 8, padded or cut to <paramref name="count"/> entries (one per modifier).</summary>
    public static IReadOnlyList<TapeModifierProps?> ReadList(List<object?>? raw, int count)
    {
        var result = new List<TapeModifierProps?>();
        for (int i = 0; i < count; i++)
            result.Add(raw != null && i < raw.Count && raw[i] is Dictionary<object, object?> d ? Read(new CborMap(d)) : null);
        return result;
    }


    /// <summary>
    /// Reads a modifier's <c>props</c> in the game's JSON shape (the run-history file's <c>modifiers[].props</c>, and
    /// Spire Codex's <c>modifier_props</c>): <c>{"model_ids": [{"name": "CharacterModel", "value": "CHARACTER.REGENT"}], ...}</c>.
    /// Null when it holds no property.
    /// </summary>
    public static TapeModifierProps? FromJson(System.Text.Json.JsonElement props)
    {
        if (props.ValueKind != System.Text.Json.JsonValueKind.Object) return null;
        Dictionary<string, T> Group<T>(string name, Func<System.Text.Json.JsonElement, T?> value) where T : class
        {
            var result = new Dictionary<string, T>(StringComparer.Ordinal);
            if (!props.TryGetProperty(name, out var list) || list.ValueKind != System.Text.Json.JsonValueKind.Array) return result;
            foreach (var entry in list.EnumerateArray())
                if (entry.ValueKind == System.Text.Json.JsonValueKind.Object && entry.TryGetProperty("name", out var n) && n.GetString() is { } key
                    && entry.TryGetProperty("value", out var v) && value(v) is { } x)
                    result[key] = x;
            return result;
        }
        static object? Int(System.Text.Json.JsonElement v) => v.ValueKind == System.Text.Json.JsonValueKind.Number && v.TryGetInt32(out int i) ? i : null;
        var props2 = new TapeModifierProps
        {
            Ints = Group<object>("ints", Int).ToDictionary(kv => kv.Key, kv => (int)kv.Value),
            Bools = Group<object>("bools", v => v.ValueKind is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False ? v.GetBoolean() : null)
                .ToDictionary(kv => kv.Key, kv => (bool)kv.Value),
            Strings = Group("strings", v => v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : null),
            IntArrays = Group<IReadOnlyList<int>>("int_arrays", v => v.ValueKind == System.Text.Json.JsonValueKind.Array
                ? v.EnumerateArray().Where(e => e.ValueKind == System.Text.Json.JsonValueKind.Number).Select(e => e.GetInt32()).ToList() : null),
            ModelIds = Group("model_ids", v => v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : null),
            Omitted = new[] { "cards", "card_arrays" }
                .Where(g => props.TryGetProperty(g, out var l) && l.ValueKind == System.Text.Json.JsonValueKind.Array)
                .SelectMany(g => props.GetProperty(g).EnumerateArray())
                .Select(e => e.ValueKind == System.Text.Json.JsonValueKind.Object && e.TryGetProperty("name", out var n) ? n.GetString() : null)
                .OfType<string>().ToList(),
        };
        return props2.IsEmpty ? null : props2;
    }

    /// <summary>Short text for logs, e.g. <c>CharacterModel = CHARACTER.REGENT</c>.</summary>
    public string Describe() => string.Join(", ",
        Ints.Select(kv => $"{kv.Key} = {kv.Value}")
            .Concat(Bools.Select(kv => $"{kv.Key} = {kv.Value}"))
            .Concat(Strings.Select(kv => $"{kv.Key} = \"{kv.Value}\""))
            .Concat(IntArrays.Select(kv => $"{kv.Key} = [{string.Join(", ", kv.Value)}]"))
            .Concat(ModelIds.Select(kv => $"{kv.Key} = {kv.Value}")));

    public static TapeModifierProps Read(CborMap m) => new()
    {
        Ints = Group(m.Get(1), v => v is long l ? (int)l : (int?)null),
        Bools = Group(m.Get(2), v => v as bool?),
        Strings = Group(m.Get(3), v => v as string),
        IntArrays = Group<IReadOnlyList<int>>(m.Get(4), v => v is List<object?> list ? list.OfType<long>().Select(l => (int)l).ToList() : null),
        ModelIds = Group(m.Get(5), v => v as string),
        Omitted = m.Strings(6),
    };

    private static Dictionary<string, T> Group<T>(object? raw, Func<object?, T?> value) where T : class
    {
        var result = new Dictionary<string, T>(StringComparer.Ordinal);
        if (raw is Dictionary<object, object?> d)
            foreach (var (k, v) in d)
                if (k is string name && value(v) is { } x) result[name] = x;
        return result;
    }

    private static Dictionary<string, T> Group<T>(object? raw, Func<object?, T?> value) where T : struct
    {
        var result = new Dictionary<string, T>(StringComparer.Ordinal);
        if (raw is Dictionary<object, object?> d)
            foreach (var (k, v) in d)
                if (k is string name && value(v) is { } x) result[name] = x;
        return result;
    }
}
