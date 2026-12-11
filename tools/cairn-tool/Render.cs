using System.Globalization;
using System.Text;
using System.Text.Json;
using Cairn.Tape;

namespace CairnTool;

/// <summary>CBOR values as readable text and as JSON, with names for known keys and account IDs masked.</summary>
public sealed class Render
{
    const int TextLimit = 120, HexLimit = 64, ItemLimit = 40;

    readonly PlayerIds _ids;
    readonly bool _bytes, _full;

    public Render(PlayerIds ids, bool bytes, bool full)
    {
        _ids = ids;
        _bytes = bytes;
        _full = full;
    }

    // ---- text -------------------------------------------------------------------------------------------------------

    /// <summary>A record's fields as `name=value`, in the writer's order, without the kind.</summary>
    public string Record(TapeRecord r)
    {
        if (r.Kind < 0) return Value(r.Value);
        var sb = new StringBuilder();
        foreach (var p in r.Value.Pairs)
        {
            if (p.Key.IsUInt && p.Key.U == 0) continue;
            if (sb.Length > 0) sb.Append(' ');
            string? name = p.Key.IsUInt ? Names.RecordKey(r.Kind, p.Key.U) : null;
            sb.Append(name ?? Value(p.Key)).Append('=');
            string? e = p.Key.IsUInt && p.Value.IsUInt ? Names.Enum(r.Kind, p.Key.U, p.Value.U) : null;
            sb.Append(e ?? Value(p.Value));
        }
        return sb.ToString();
    }

    public string Value(CborValue v)
    {
        var sb = new StringBuilder();
        Value(sb, v);
        return sb.ToString();
    }

    void Value(StringBuilder sb, CborValue v)
    {
        switch (v.Type)
        {
            case CborType.UInt: sb.Append(_ids.Mask(v.U) ?? v.U.ToString(CultureInfo.InvariantCulture)); break;
            case CborType.Text: Quote(sb, _ids.Clean(v.Text)); break;
            case CborType.Bytes:
                if (!_bytes) { sb.Append('<').Append(v.Bytes.Length).Append(" bytes>"); break; }
                int n = _full ? v.Bytes.Length : Math.Min(v.Bytes.Length, HexLimit);
                sb.Append("h'").Append(Convert.ToHexString(v.Bytes, 0, n).ToLowerInvariant()).Append('\'');
                if (n < v.Bytes.Length) sb.Append("…(").Append(v.Bytes.Length).Append(" bytes)");
                break;
            case CborType.Array:
                sb.Append('[');
                for (int i = 0; i < v.Items.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    if (!_full && i == ItemLimit) { sb.Append("…(").Append(v.Items.Count).Append(" items)"); break; }
                    Value(sb, v.Items[i]);
                }
                sb.Append(']');
                break;
            case CborType.Map:
                sb.Append('{');
                for (int i = 0; i < v.Pairs.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    if (!_full && i == ItemLimit) { sb.Append("…(").Append(v.Pairs.Count).Append(" pairs)"); break; }
                    Value(sb, v.Pairs[i].Key);
                    sb.Append(": ");
                    Value(sb, v.Pairs[i].Value);
                }
                sb.Append('}');
                break;
            case CborType.Tag:
                sb.Append(v.U).Append('(');
                Value(sb, v.Items[0]);
                sb.Append(')');
                break;
            default: sb.Append(v.ToDiag()); break;
        }
    }

    void Quote(StringBuilder sb, string s)
    {
        int n = _full ? s.Length : Math.Min(s.Length, TextLimit);
        sb.Append('"').Append(Printable(s.Substring(0, n))).Append('"');
        if (n < s.Length) sb.Append("…(").Append(s.Length).Append(" chars)");
    }

    /// <summary>Tape text on one line, with control characters (terminal escapes included) written out.</summary>
    public static string Printable(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            if (c == '"' || c == '\\') sb.Append('\\').Append(c);
            else if (c == '\n') sb.Append("\\n");
            else if (c == '\r') sb.Append("\\r");
            else if (c == '\t') sb.Append("\\t");
            else if (char.IsControl(c)) sb.Append("\\u").Append(((int)c).ToString("x4"));
            else sb.Append(c);
        }
        return sb.ToString();
    }

    // ---- JSON -------------------------------------------------------------------------------------------------------

    /// <summary>A map with names for its known keys; <paramref name="name"/> maps a key to its name, or null.</summary>
    public void Named(Utf8JsonWriter j, CborValue map, Func<ulong, string?> name, long enumKind = -1, bool skipKind = false)
    {
        j.WriteStartObject();
        foreach (var p in map.Pairs)
        {
            if (skipKind && p.Key.IsUInt && p.Key.U == 0) continue;
            string? n = p.Key.IsUInt ? name(p.Key.U) : null;
            j.WritePropertyName(n ?? Key(p.Key));
            string? e = p.Key.IsUInt && p.Value.IsUInt ? Names.Enum(enumKind, p.Key.U, p.Value.U) : null;
            if (e != null) j.WriteStringValue(e);
            else Json(j, p.Value);
        }
        j.WriteEndObject();
    }

    string Key(CborValue k) => k.Type switch
    {
        CborType.Text => _ids.Clean(k.Text),
        CborType.UInt => _ids.Mask(k.U) ?? k.U.ToString(CultureInfo.InvariantCulture),
        _ => Value(k),
    };

    /// <summary>A CBOR value as JSON. What JSON lacks becomes an object: bytes `{"$bytes": length, "hex": …}`, tags
    /// `{"$tag": n, "value": …}`; non-finite floats, undefined and other simple values become strings.</summary>
    public void Json(Utf8JsonWriter j, CborValue v)
    {
        switch (v.Type)
        {
            case CborType.UInt:
                if (_ids.Mask(v.U) is string a) j.WriteStringValue(a);
                else j.WriteNumberValue(v.U);
                break;
            case CborType.NInt:
                j.WriteRawValue((-1 - (System.Numerics.BigInteger)v.U).ToString(CultureInfo.InvariantCulture));
                break;
            case CborType.Text: j.WriteStringValue(_ids.Clean(v.Text)); break;
            case CborType.Bytes:
                j.WriteStartObject();
                j.WriteNumber("$bytes", v.Bytes.Length);
                if (_bytes) j.WriteString("hex", Convert.ToHexString(v.Bytes).ToLowerInvariant());
                j.WriteEndObject();
                break;
            case CborType.Array:
                j.WriteStartArray();
                foreach (var i in v.Items) Json(j, i);
                j.WriteEndArray();
                break;
            case CborType.Map:
                j.WriteStartObject();
                foreach (var p in v.Pairs) { j.WritePropertyName(Key(p.Key)); Json(j, p.Value); }
                j.WriteEndObject();
                break;
            case CborType.Tag:
                j.WriteStartObject();
                j.WriteNumber("$tag", v.U);
                j.WritePropertyName("value");
                Json(j, v.Items[0]);
                j.WriteEndObject();
                break;
            case CborType.Float:
                if (double.IsFinite(v.Float)) j.WriteNumberValue(v.Float);
                else j.WriteStringValue(v.Float.ToString(CultureInfo.InvariantCulture));
                break;
            default:
                if (v.IsBool) j.WriteBooleanValue(v.IsTrue);
                else if (v.U == 22) j.WriteNullValue();
                else j.WriteStringValue(v.ToDiag());
                break;
        }
    }

    // ---- JSON documents ---------------------------------------------------------------------------------------------

    static readonly JsonWriterOptions Indented = new() { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    static readonly JsonWriterOptions OneLine = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string ToJson(Action<Utf8JsonWriter> write, bool indented = true)
    {
        var ms = new MemoryStream();
        using (var j = new Utf8JsonWriter(ms, indented ? Indented : OneLine)) write(j);
        return Encoding.UTF8.GetString(ms.ToArray());
    }
}
