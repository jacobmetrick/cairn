#nullable disable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Cairn.Tape
{
    public enum CborType { UInt, NInt, Bytes, Text, Array, Map, Tag, Simple, Float }

    public class CborException : Exception
    {
        public CborException(string message) : base(message) { }
    }

    /// <summary>More items or levels than <see cref="TapeLimits"/> allows.</summary>
    public sealed class CborLimitException : CborException
    {
        public CborLimitException(string message) : base(message) { }
    }

    /// <summary>One CBOR data item (RFC 8949). Enough of the model to read any well-formed item and write it back the
    /// same way: indefinite lengths and float widths are kept. Map pairs keep their order.</summary>
    public sealed class CborValue
    {
        public CborType Type;
        /// <summary>UInt: the value. NInt: n, where the value is -1 - n. Tag: the tag number. Simple: the simple value
        /// (20 false, 21 true, 22 null, 23 undefined).</summary>
        public ulong U;
        public byte[] Bytes;
        public string Text;
        /// <summary>Array items, or the one item a tag wraps.</summary>
        public List<CborValue> Items;
        public List<KeyValuePair<CborValue, CborValue>> Pairs;
        public double Float;
        /// <summary>2, 4 or 8 bytes.</summary>
        public int FloatSize;
        /// <summary>Written with an indefinite-length head (arrays, maps, strings as one chunk).</summary>
        public bool Indefinite;

        public static CborValue UInt(ulong v) => new CborValue { Type = CborType.UInt, U = v };
        public static CborValue Int(long v) => v >= 0 ? UInt((ulong)v) : new CborValue { Type = CborType.NInt, U = (ulong)(-1 - v) };
        public static CborValue Str(string s) => new CborValue { Type = CborType.Text, Text = s ?? "" };
        public static CborValue Bin(byte[] b) => new CborValue { Type = CborType.Bytes, Bytes = b ?? System.Array.Empty<byte>() };
        public static CborValue Bool(bool b) => new CborValue { Type = CborType.Simple, U = b ? 21u : 20u };
        public static CborValue Null() => new CborValue { Type = CborType.Simple, U = 22 };
        public static CborValue Arr(params CborValue[] items) => new CborValue { Type = CborType.Array, Items = new List<CborValue>(items) };
        public static CborValue NewMap() => new CborValue { Type = CborType.Map, Pairs = new List<KeyValuePair<CborValue, CborValue>>() };

        public bool IsMap => Type == CborType.Map;
        public bool IsArray => Type == CborType.Array;
        public bool IsUInt => Type == CborType.UInt;
        public bool IsInteger => Type == CborType.UInt || Type == CborType.NInt;
        public bool IsTrue => Type == CborType.Simple && U == 21;
        public bool IsBool => Type == CborType.Simple && (U == 20 || U == 21);

        /// <summary>The integer value, when it fits a long; throws otherwise.</summary>
        public long AsLong()
        {
            if (Type == CborType.UInt && U <= long.MaxValue) return (long)U;
            if (Type == CborType.NInt && U <= long.MaxValue) return -1 - (long)U;
            throw new CborException("not an integer that fits 64 bits signed");
        }

        /// <summary>Adds a pair with an unsigned integer key (maps only). Returns this map, for chaining.</summary>
        public CborValue Set(ulong key, CborValue value)
        {
            if (Type != CborType.Map) throw new InvalidOperationException("not a map");
            for (int i = 0; i < Pairs.Count; i++)
                if (Pairs[i].Key.Type == CborType.UInt && Pairs[i].Key.U == key)
                { Pairs[i] = new KeyValuePair<CborValue, CborValue>(Pairs[i].Key, value); return this; }
            Pairs.Add(new KeyValuePair<CborValue, CborValue>(UInt(key), value));
            return this;
        }

        public CborValue Set(ulong key, ulong value) => Set(key, UInt(value));
        public CborValue Set(ulong key, string value) => Set(key, Str(value));

        /// <summary>The value of an unsigned integer key in a map, or null when absent or this is not a map.</summary>
        public CborValue Get(ulong key)
        {
            if (Type != CborType.Map) return null;
            foreach (var p in Pairs)
                if (p.Key.Type == CborType.UInt && p.Key.U == key) return p.Value;
            return null;
        }

        /// <summary>The unsigned integer at a key, or null when absent or not an unsigned integer.</summary>
        public ulong? GetUInt(ulong key)
        {
            var v = Get(key);
            return v != null && v.Type == CborType.UInt ? v.U : (ulong?)null;
        }

        public long? GetInt(ulong key)
        {
            var v = Get(key);
            if (v == null || !v.IsInteger) return null;
            try { return v.AsLong(); } catch (CborException) { return null; }
        }

        public string GetText(ulong key)
        {
            var v = Get(key);
            return v != null && v.Type == CborType.Text ? v.Text : null;
        }

        public byte[] Encode() => CborEncoder.Encode(this);
        public string ToDiag() => CborDiag.Print(this);
        public override string ToString() => ToDiag();

        /// <summary>Same encoding, byte for byte.</summary>
        public bool SameAs(CborValue other) => other != null && Encode().AsSpan().SequenceEqual(other.Encode());
    }

    public static class CborEncoder
    {
        public static byte[] Encode(CborValue v)
        {
            var ms = new MemoryStream();
            Write(ms, v);
            return ms.ToArray();
        }

        public static void Write(Stream s, CborValue v)
        {
            switch (v.Type)
            {
                case CborType.UInt: Head(s, 0, v.U); break;
                case CborType.NInt: Head(s, 1, v.U); break;
                case CborType.Bytes:
                    if (v.Indefinite) { s.WriteByte(0x5F); Head(s, 2, (ulong)v.Bytes.Length); s.Write(v.Bytes, 0, v.Bytes.Length); s.WriteByte(0xFF); }
                    else { Head(s, 2, (ulong)v.Bytes.Length); s.Write(v.Bytes, 0, v.Bytes.Length); }
                    break;
                case CborType.Text:
                    var t = Encoding.UTF8.GetBytes(v.Text);
                    if (v.Indefinite) { s.WriteByte(0x7F); Head(s, 3, (ulong)t.Length); s.Write(t, 0, t.Length); s.WriteByte(0xFF); }
                    else { Head(s, 3, (ulong)t.Length); s.Write(t, 0, t.Length); }
                    break;
                case CborType.Array:
                    if (v.Indefinite) s.WriteByte(0x9F); else Head(s, 4, (ulong)v.Items.Count);
                    foreach (var i in v.Items) Write(s, i);
                    if (v.Indefinite) s.WriteByte(0xFF);
                    break;
                case CborType.Map:
                    if (v.Indefinite) s.WriteByte(0xBF); else Head(s, 5, (ulong)v.Pairs.Count);
                    foreach (var p in v.Pairs) { Write(s, p.Key); Write(s, p.Value); }
                    if (v.Indefinite) s.WriteByte(0xFF);
                    break;
                case CborType.Tag:
                    Head(s, 6, v.U);
                    Write(s, v.Items[0]);
                    break;
                case CborType.Simple:
                    if (v.U < 24) s.WriteByte((byte)(0xE0 | v.U));
                    else { s.WriteByte(0xF8); s.WriteByte((byte)v.U); }
                    break;
                case CborType.Float:
                    if (v.FloatSize == 2)
                    {
                        s.WriteByte(0xF9);
                        ushort h = BitConverter.HalfToUInt16Bits((Half)v.Float);
                        s.WriteByte((byte)(h >> 8)); s.WriteByte((byte)h);
                    }
                    else if (v.FloatSize == 4)
                    {
                        s.WriteByte(0xFA);
                        var b = new byte[4]; BinaryPrimitives.WriteSingleBigEndian(b, (float)v.Float); s.Write(b, 0, 4);
                    }
                    else
                    {
                        s.WriteByte(0xFB);
                        var b = new byte[8]; BinaryPrimitives.WriteDoubleBigEndian(b, v.Float); s.Write(b, 0, 8);
                    }
                    break;
                default: throw new CborException("unknown CBOR type");
            }
        }

        /// <summary>A head in preferred (shortest) form.</summary>
        public static void Head(Stream s, int major, ulong v)
        {
            int m = major << 5;
            if (v < 24) s.WriteByte((byte)(m | (int)v));
            else if (v <= 0xFF) { s.WriteByte((byte)(m | 24)); s.WriteByte((byte)v); }
            else if (v <= 0xFFFF) { s.WriteByte((byte)(m | 25)); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); }
            else if (v <= 0xFFFFFFFF) { s.WriteByte((byte)(m | 26)); for (int i = 3; i >= 0; i--) s.WriteByte((byte)(v >> (8 * i))); }
            else { s.WriteByte((byte)(m | 27)); for (int i = 7; i >= 0; i--) s.WriteByte((byte)(v >> (8 * i))); }
        }
    }

    /// <summary>Reads CBOR items. Accepts every well-formed item (any head width, indefinite lengths, floats, tags,
    /// simple values); throws <see cref="CborException"/> on anything malformed or truncated.</summary>
    public static class CborDecoder
    {
        public const int MaxDepth = TapeLimits.Depth;

        /// <summary>Reads exactly one item that fills the whole span, of at most <paramref name="items"/> items in all.</summary>
        public static CborValue DecodeOne(ReadOnlySpan<byte> data, int items = TapeLimits.RecordItems)
        {
            int p = 0;
            var v = Read(data, ref p, 0, ref items);
            if (p != data.Length) throw new CborException("bytes after the item");
            return v;
        }

        public static CborValue Read(ReadOnlySpan<byte> b, ref int p)
        {
            int items = TapeLimits.RecordItems;
            return Read(b, ref p, 0, ref items);
        }

        /// <summary>Counts one item, before anything is allocated for it.</summary>
        private static void Count(int depth, ref int items)
        {
            if (depth > MaxDepth) throw new CborLimitException("nested too deep");
            if (--items < 0) throw new CborLimitException("too many CBOR items");
        }

        private static CborValue Read(ReadOnlySpan<byte> b, ref int p, int depth, ref int items)
        {
            Count(depth, ref items);
            int ib = Byte(b, ref p);
            int major = ib >> 5, ai = ib & 31;
            if (major == 7) return ReadSimple(b, ref p, ai);
            if (ai == 31)
            {
                switch (major)
                {
                    case 2:
                    case 3:
                        {
                            var ms = new MemoryStream();
                            while (Peek(b, p) != 0xFF)
                            {
                                var c = Read(b, ref p, depth + 1, ref items);
                                if ((int)c.Type != major) throw new CborException("bad chunk in an indefinite string");
                                var cb = major == 2 ? c.Bytes : Encoding.UTF8.GetBytes(c.Text);
                                ms.Write(cb, 0, cb.Length);
                            }
                            p++;
                            return major == 2
                                ? new CborValue { Type = CborType.Bytes, Bytes = ms.ToArray(), Indefinite = true }
                                : new CborValue { Type = CborType.Text, Text = Utf8(ms.ToArray()), Indefinite = true };
                        }
                    case 4:
                        {
                            var a = new CborValue { Type = CborType.Array, Items = new List<CborValue>(), Indefinite = true };
                            while (Peek(b, p) != 0xFF) a.Items.Add(Read(b, ref p, depth + 1, ref items));
                            p++;
                            return a;
                        }
                    case 5:
                        {
                            var m = new CborValue { Type = CborType.Map, Pairs = new List<KeyValuePair<CborValue, CborValue>>(), Indefinite = true };
                            while (Peek(b, p) != 0xFF)
                            {
                                var k = Read(b, ref p, depth + 1, ref items);
                                m.Pairs.Add(new KeyValuePair<CborValue, CborValue>(k, Read(b, ref p, depth + 1, ref items)));
                            }
                            p++;
                            return m;
                        }
                    default: throw new CborException("indefinite length on a type that has none");
                }
            }
            ulong v = Arg(b, ref p, ai);
            switch (major)
            {
                case 0: return new CborValue { Type = CborType.UInt, U = v };
                case 1: return new CborValue { Type = CborType.NInt, U = v };
                case 2: return new CborValue { Type = CborType.Bytes, Bytes = Take(b, ref p, v).ToArray() };
                case 3: return new CborValue { Type = CborType.Text, Text = Utf8(Take(b, ref p, v)) };
                case 4:
                    {
                        if (v > (ulong)(b.Length - p)) throw new CborException("array longer than the data");
                        var a = new CborValue { Type = CborType.Array, Items = new List<CborValue>(Room(v)) };
                        for (ulong i = 0; i < v; i++) a.Items.Add(Read(b, ref p, depth + 1, ref items));
                        return a;
                    }
                case 5:
                    {
                        if (v > (ulong)(b.Length - p) / 2) throw new CborException("map longer than the data");
                        var m = new CborValue { Type = CborType.Map, Pairs = new List<KeyValuePair<CborValue, CborValue>>(Room(v)) };
                        for (ulong i = 0; i < v; i++)
                        {
                            var k = Read(b, ref p, depth + 1, ref items);
                            m.Pairs.Add(new KeyValuePair<CborValue, CborValue>(k, Read(b, ref p, depth + 1, ref items)));
                        }
                        return m;
                    }
                case 6:
                    return new CborValue { Type = CborType.Tag, U = v, Items = new List<CborValue> { Read(b, ref p, depth + 1, ref items) } };
            }
            throw new CborException("unreachable");
        }

        /// <summary>The places to make at once for a list that says it has <paramref name="count"/> items. It may say so without having them, at each of 96 levels,
        /// so the rest is made as the items come.</summary>
        private static int Room(ulong count) => (int)Math.Min(count, 256);

        /// <summary>Moves past one well-formed item without building it. <paramref name="items"/>: how many it may hold, less
        /// those it did on return.</summary>
        public static void Skip(ReadOnlySpan<byte> b, ref int p, ref int items) => Skip(b, ref p, 0, ref items);

        private static void Skip(ReadOnlySpan<byte> b, ref int p, int depth, ref int items)
        {
            Count(depth, ref items);
            int ib = Byte(b, ref p);
            int major = ib >> 5, ai = ib & 31;
            if (major == 7) { ReadSimple(b, ref p, ai); return; }
            if (ai == 31)
            {
                if (major < 2 || major == 6) throw new CborException("indefinite length on a type that has none");
                while (Peek(b, p) != 0xFF)
                {
                    if (major == 2 || major == 3)
                    {
                        int cb = Peek(b, p);
                        if (cb >> 5 != major || (cb & 31) == 31) throw new CborException("bad chunk in an indefinite string");
                    }
                    Skip(b, ref p, depth + 1, ref items);
                    if (major == 5) Skip(b, ref p, depth + 1, ref items);
                }
                p++;
                return;
            }
            ulong v = Arg(b, ref p, ai);
            switch (major)
            {
                case 0: case 1: return;
                case 2: Take(b, ref p, v); return;
                case 3: Utf8(Take(b, ref p, v)); return;
                case 4:
                    if (v > (ulong)(b.Length - p)) throw new CborException("array longer than the data");
                    for (ulong i = 0; i < v; i++) Skip(b, ref p, depth + 1, ref items);
                    return;
                case 5:
                    if (v > (ulong)(b.Length - p) / 2) throw new CborException("map longer than the data");
                    for (ulong i = 0; i < 2 * v; i++) Skip(b, ref p, depth + 1, ref items);
                    return;
                case 6: Skip(b, ref p, depth + 1, ref items); return;
            }
        }

        private static CborValue ReadSimple(ReadOnlySpan<byte> b, ref int p, int ai)
        {
            if (ai < 24) return new CborValue { Type = CborType.Simple, U = (ulong)ai };
            if (ai == 24)
            {
                int s = Byte(b, ref p);
                if (s < 32) throw new CborException("two-byte simple value below 32");
                return new CborValue { Type = CborType.Simple, U = (ulong)s };
            }
            if (ai == 25)
            {
                var x = Take(b, ref p, 2);
                ushort h = (ushort)(x[0] << 8 | x[1]);
                return new CborValue { Type = CborType.Float, Float = (double)BitConverter.UInt16BitsToHalf(h), FloatSize = 2 };
            }
            if (ai == 26) return new CborValue { Type = CborType.Float, Float = BinaryPrimitives.ReadSingleBigEndian(Take(b, ref p, 4)), FloatSize = 4 };
            if (ai == 27) return new CborValue { Type = CborType.Float, Float = BinaryPrimitives.ReadDoubleBigEndian(Take(b, ref p, 8)), FloatSize = 8 };
            if (ai == 31) throw new CborException("unexpected break");
            throw new CborException("reserved additional information");
        }

        private static ulong Arg(ReadOnlySpan<byte> b, ref int p, int ai)
        {
            if (ai < 24) return (ulong)ai;
            int n = ai == 24 ? 1 : ai == 25 ? 2 : ai == 26 ? 4 : ai == 27 ? 8 : -1;
            if (n < 0) throw new CborException("reserved additional information");
            var x = Take(b, ref p, (ulong)n);
            ulong v = 0;
            foreach (byte c in x) v = v << 8 | c;
            return v;
        }

        private static int Byte(ReadOnlySpan<byte> b, ref int p)
        {
            if (p >= b.Length) throw new CborException("truncated");
            return b[p++];
        }

        private static int Peek(ReadOnlySpan<byte> b, int p)
        {
            if (p >= b.Length) throw new CborException("truncated");
            return b[p];
        }

        private static ReadOnlySpan<byte> Take(ReadOnlySpan<byte> b, ref int p, ulong n)
        {
            if (n > (ulong)(b.Length - p)) throw new CborException("truncated");
            var s = b.Slice(p, (int)n);
            p += (int)n;
            return s;
        }

        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        private static string Utf8(ReadOnlySpan<byte> s)
        {
            try { return StrictUtf8.GetString(s); }
            catch (ArgumentException) { throw new CborException("text string is not valid UTF-8"); }
        }
    }

    /// <summary>CBOR diagnostic notation (RFC 8949 section 8, with the encoding indicators of its appendix G for
    /// indefinite lengths `_` and float widths `_1`, `_2`, `_3`). Used by the vectors and the tools.</summary>
    public static class CborDiag
    {
        public static string Print(CborValue v)
        {
            var sb = new StringBuilder();
            Print(sb, v);
            return sb.ToString();
        }

        private static void Print(StringBuilder sb, CborValue v)
        {
            switch (v.Type)
            {
                case CborType.UInt: sb.Append(v.U.ToString(CultureInfo.InvariantCulture)); break;
                case CborType.NInt:
                    sb.Append('-');
                    sb.Append(((System.Numerics.BigInteger)v.U + 1).ToString(CultureInfo.InvariantCulture));
                    break;
                case CborType.Bytes:
                    if (v.Indefinite) sb.Append("(_ ");
                    sb.Append("h'").Append(Convert.ToHexString(v.Bytes).ToLowerInvariant()).Append('\'');
                    if (v.Indefinite) sb.Append(')');
                    break;
                case CborType.Text:
                    if (v.Indefinite) sb.Append("(_ ");
                    Quote(sb, v.Text);
                    if (v.Indefinite) sb.Append(')');
                    break;
                case CborType.Array:
                    sb.Append(v.Indefinite ? "[_ " : "[");
                    for (int i = 0; i < v.Items.Count; i++) { if (i > 0) sb.Append(", "); Print(sb, v.Items[i]); }
                    sb.Append(']');
                    break;
                case CborType.Map:
                    sb.Append(v.Indefinite ? "{_ " : "{");
                    for (int i = 0; i < v.Pairs.Count; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        Print(sb, v.Pairs[i].Key); sb.Append(": "); Print(sb, v.Pairs[i].Value);
                    }
                    sb.Append('}');
                    break;
                case CborType.Tag:
                    sb.Append(v.U.ToString(CultureInfo.InvariantCulture)).Append('(');
                    Print(sb, v.Items[0]);
                    sb.Append(')');
                    break;
                case CborType.Simple:
                    sb.Append(v.U == 20 ? "false" : v.U == 21 ? "true" : v.U == 22 ? "null" : v.U == 23 ? "undefined"
                        : "simple(" + v.U.ToString(CultureInfo.InvariantCulture) + ")");
                    break;
                case CborType.Float:
                    string f = double.IsNaN(v.Float) ? "NaN" : double.IsPositiveInfinity(v.Float) ? "Infinity"
                        : double.IsNegativeInfinity(v.Float) ? "-Infinity" : v.Float.ToString("R", CultureInfo.InvariantCulture);
                    if (!f.Contains('.') && !f.Contains('E') && !f.Contains('N') && !f.Contains('I')) f += ".0";
                    sb.Append(f).Append(v.FloatSize == 2 ? "_1" : v.FloatSize == 4 ? "_2" : "_3");
                    break;
            }
        }

        private static void Quote(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                if (c == '"') sb.Append("\\\"");
                else if (c == '\\') sb.Append("\\\\");
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\t') sb.Append("\\t");
                else if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                else sb.Append(c);
            }
            sb.Append('"');
        }

        public static CborValue Parse(string text)
        {
            int p = 0;
            var v = ParseItem(text, ref p);
            Ws(text, ref p);
            if (p != text.Length) throw new CborException($"diag: text after the item at {p}");
            return v;
        }

        private static void Ws(string s, ref int p)
        {
            while (p < s.Length && char.IsWhiteSpace(s[p])) p++;
        }

        private static bool Eat(string s, ref int p, string tok)
        {
            Ws(s, ref p);
            if (string.CompareOrdinal(s, p, tok, 0, tok.Length) == 0) { p += tok.Length; return true; }
            return false;
        }

        private static void Expect(string s, ref int p, string tok)
        {
            if (!Eat(s, ref p, tok)) throw new CborException($"diag: expected '{tok}' at {p}");
        }

        private static CborValue ParseItem(string s, ref int p)
        {
            Ws(s, ref p);
            if (p >= s.Length) throw new CborException("diag: unexpected end");
            char c = s[p];
            if (c == '[')
            {
                p++;
                var a = new CborValue { Type = CborType.Array, Items = new List<CborValue>(), Indefinite = Eat(s, ref p, "_") };
                if (Eat(s, ref p, "]")) return a;
                do a.Items.Add(ParseItem(s, ref p)); while (Eat(s, ref p, ","));
                Expect(s, ref p, "]");
                return a;
            }
            if (c == '{')
            {
                p++;
                var m = new CborValue { Type = CborType.Map, Pairs = new List<KeyValuePair<CborValue, CborValue>>(), Indefinite = Eat(s, ref p, "_") };
                if (Eat(s, ref p, "}")) return m;
                do
                {
                    var k = ParseItem(s, ref p);
                    Expect(s, ref p, ":");
                    m.Pairs.Add(new KeyValuePair<CborValue, CborValue>(k, ParseItem(s, ref p)));
                } while (Eat(s, ref p, ","));
                Expect(s, ref p, "}");
                return m;
            }
            if (c == '(')
            {
                p++;
                Expect(s, ref p, "_");
                var inner = ParseItem(s, ref p);
                Expect(s, ref p, ")");
                if (inner.Type != CborType.Bytes && inner.Type != CborType.Text) throw new CborException("diag: (_ ) holds a string");
                inner.Indefinite = true;
                return inner;
            }
            if (c == '"') return CborValue.Str(ParseString(s, ref p));
            if (c == 'h' && p + 1 < s.Length && s[p + 1] == '\'')
            {
                p += 2;
                int e = s.IndexOf('\'', p);
                if (e < 0) throw new CborException("diag: unterminated h''");
                var hex = s.Substring(p, e - p).Replace(" ", "");
                p = e + 1;
                return CborValue.Bin(Convert.FromHexString(hex));
            }
            if (Eat(s, ref p, "false")) return CborValue.Bool(false);
            if (Eat(s, ref p, "true")) return CborValue.Bool(true);
            if (Eat(s, ref p, "null")) return CborValue.Null();
            if (Eat(s, ref p, "undefined")) return new CborValue { Type = CborType.Simple, U = 23 };
            if (Eat(s, ref p, "simple("))
            {
                var n = ParseNumberToken(s, ref p);
                Expect(s, ref p, ")");
                return new CborValue { Type = CborType.Simple, U = ulong.Parse(n, CultureInfo.InvariantCulture) };
            }
            // numbers, floats, tags
            string tok = ParseNumberToken(s, ref p);
            if (tok.Length == 0) throw new CborException($"diag: unexpected '{c}' at {p}");
            int width = 0;
            int us = tok.IndexOf('_');
            if (us >= 0) { width = tok[us + 1] - '0'; tok = tok.Substring(0, us); }
            bool isFloat = width > 0 || tok.Contains('.') || tok.Contains('e') || tok.Contains('E') || tok.Contains("NaN") || tok.Contains("Infinity");
            if (isFloat)
            {
                double d = tok == "NaN" ? double.NaN : tok == "Infinity" ? double.PositiveInfinity : tok == "-Infinity" ? double.NegativeInfinity
                    : double.Parse(tok, NumberStyles.Float, CultureInfo.InvariantCulture);
                return new CborValue { Type = CborType.Float, Float = d, FloatSize = width == 1 ? 2 : width == 2 ? 4 : 8 };
            }
            Ws(s, ref p);
            if (p < s.Length && s[p] == '(')
            {
                p++;
                var inner = ParseItem(s, ref p);
                Expect(s, ref p, ")");
                return new CborValue { Type = CborType.Tag, U = ulong.Parse(tok, CultureInfo.InvariantCulture), Items = new List<CborValue> { inner } };
            }
            if (tok.StartsWith("-"))
            {
                var n = System.Numerics.BigInteger.Parse(tok, CultureInfo.InvariantCulture);
                return new CborValue { Type = CborType.NInt, U = (ulong)(-1 - n) };
            }
            return CborValue.UInt(ulong.Parse(tok, CultureInfo.InvariantCulture));
        }

        private static string ParseNumberToken(string s, ref int p)
        {
            Ws(s, ref p);
            int st = p;
            while (p < s.Length && (char.IsLetterOrDigit(s[p]) || s[p] == '-' || s[p] == '+' || s[p] == '.' || s[p] == '_')) p++;
            return s.Substring(st, p - st);
        }

        private static string ParseString(string s, ref int p)
        {
            var sb = new StringBuilder();
            p++;
            while (true)
            {
                if (p >= s.Length) throw new CborException("diag: unterminated string");
                char c = s[p++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                char e = s[p++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u': sb.Append((char)Convert.ToInt32(s.Substring(p, 4), 16)); p += 4; break;
                    default: sb.Append(e); break;
                }
            }
        }
    }
}
