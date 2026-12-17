#nullable disable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Cairn.Tape
{
    /// <summary>
    /// Player stand-ins (format spec 5.14, capability 14): a tape holds no player's platform account ID (a Steam ID). The
    /// game's net IDs below 2^32 (1 in single player, a local test game's 1, 1000, 2000) are no account and stay as they
    /// are; IDs from 2^32 up get the numbers after the largest small one (in a Steam run 1, 2, 3…), in the numeric order of
    /// the real IDs, never the seats': the game sorts some effects by net ID (<c>DeterministicModelComparer</c>). Every
    /// player's machine, and every rejoin, gets the same numbers from the same set of players.
    /// </summary>
    public static class PlayerNumbers
    {
        /// <summary>Header key 141 flag: the tape holds no platform account ID (registry 6).</summary>
        public const ulong Capability = 14;

        /// <summary>Net IDs from here up are taken to be platform account IDs.</summary>
        public const ulong AccountIdFrom = 1UL << 32;

        /// <summary>The upper half of an individual Steam account's ID (universe 1, type 1, instance 1).</summary>
        public const uint SteamIndividualHigh = 0x01100001;

        public static bool IsAccountId(ulong id) => id >= AccountIdFrom;

        /// <summary>An ID shaped like an individual Steam account's, known or not.</summary>
        public static bool IsSteamShaped(ulong id) => (uint)(id >> 32) == SteamIndividualHigh;

        /// <summary>Each of <paramref name="ids"/> with its stand-in (itself when it is below 2^32).</summary>
        public static Dictionary<ulong, ulong> Assign(IEnumerable<ulong> ids)
        {
            var all = (ids ?? Enumerable.Empty<ulong>()).Distinct().OrderBy(x => x).ToList();
            ulong next = all.Where(x => !IsAccountId(x)).DefaultIfEmpty(0UL).Max() + 1;
            var map = new Dictionary<ulong, ulong>();
            foreach (var id in all) map[id] = IsAccountId(id) ? next++ : id;
            return map;
        }

        /// <summary>The header promises stand-ins (capability 14).</summary>
        public static bool Promised(CborValue header) =>
            header?.Get(141) is CborValue caps && caps.IsArray && caps.Items.Any(c => c.IsUInt && c.U == Capability);
    }

    /// <summary>
    /// Replaces players' account IDs with their stand-ins (<see cref="PlayerNumbers"/>) in a record, a text or a byte
    /// string, keeping every packed format whole: a CBOR integer or key, a decimal number in text or JSON, a 64-bit field the
    /// game's <c>PacketWriter</c> wrote at any bit position (its <c>WriteULong</c>, low bit first), big-endian 64 bits, the
    /// number as zero-padded text in packed data, and the gzip and base64 strings the game's saves pack their map drawings
    /// into. Also replaces the player's own folders (home, the game's user data) in text, as the mod-state rule does.
    /// Game-free; the Recorder makes one per session. Never prints an ID.
    /// </summary>
    public sealed class PlayerIdMap
    {
        private readonly Dictionary<ulong, ulong> _map = new Dictionary<ulong, ulong>();
        private readonly Dictionary<ulong, ulong> _accounts = new Dictionary<ulong, ulong>();
        private readonly List<(string From, string To)> _folders = new List<(string, string)>();
        private readonly List<(byte[] From, byte[] To)> _binary = new List<(byte[], byte[])>();
        private readonly List<(byte[] From, byte[] To)> _paddedText = new List<(byte[], byte[])>();

        /// <summary>A map that changes nothing (a branch of a tape with real IDs, tests).</summary>
        public static readonly PlayerIdMap None = new PlayerIdMap();

        /// <summary>Unknown Steam-shaped IDs replaced by 0 so far (none expected; logged by the caller).</summary>
        public int UnknownReplaced { get; private set; }

        /// <summary>Each real account ID (and alias) with its stand-in.</summary>
        public IReadOnlyDictionary<ulong, ulong> Map => _map;

        /// <summary>True when an account ID is replaced (a co-op run with platform IDs, or a single player's own on Steam).</summary>
        public bool Active => _map.Count > 0;

        /// <param name="players">The run's players' net IDs.</param>
        /// <param name="aliases">Other IDs of a player, each with that player's net ID (the local player's platform ID in
        /// single player, where the net ID is 1).</param>
        /// <param name="folders">Folders replaced in text (the longest first), each with what stands for it.</param>
        public static PlayerIdMap For(IEnumerable<ulong> players, IEnumerable<(ulong Alias, ulong Player)> aliases = null,
            IEnumerable<(string From, string To)> folders = null)
        {
            var m = new PlayerIdMap();
            var numbers = PlayerNumbers.Assign(players);
            foreach (var kv in numbers) if (kv.Key != kv.Value) m._map[kv.Key] = kv.Value;
            foreach (var (alias, player) in aliases ?? Enumerable.Empty<(ulong, ulong)>())
                if (PlayerNumbers.IsAccountId(alias) && !numbers.ContainsKey(alias) && numbers.TryGetValue(player, out ulong to))
                    m._map[alias] = to;
            foreach (var kv in m._map)
            {
                // The account number alone (the low 32 bits of a Steam ID), when it is long enough not to be any number.
                ulong account = kv.Key & 0xFFFFFFFF;
                if (PlayerNumbers.IsSteamShaped(kv.Key) && account >= 10_000_000) m._accounts[account] = kv.Value;
                m._binary.Add((Le(kv.Key), Le(kv.Value)));
                m._binary.Add((Be(kv.Key), Be(kv.Value)));
                string from = kv.Key.ToString(CultureInfo.InvariantCulture);
                string to = kv.Value.ToString(CultureInfo.InvariantCulture).PadLeft(from.Length, '0');
                m._paddedText.Add((Encoding.ASCII.GetBytes(from), Encoding.ASCII.GetBytes(to)));
                m._paddedText.Add((Encoding.Unicode.GetBytes(from), Encoding.Unicode.GetBytes(to)));
            }
            foreach (var (from, to) in (folders ?? Enumerable.Empty<(string, string)>())
                     .Where(f => !string.IsNullOrWhiteSpace(f.From) && f.From.TrimEnd('/', '\\').Length >= 4)
                     .SelectMany(f => new[] { (f.From.TrimEnd('/', '\\'), f.To), (f.From.TrimEnd('/', '\\').Replace("\\", "\\\\"), f.To.Replace("\\", "\\\\")), (f.From.TrimEnd('/', '\\').Replace('\\', '/'), f.To), (f.From.TrimEnd('/', '\\').Replace('/', '\\'), f.To) })
                     .Distinct().OrderByDescending(f => f.Item1.Length))
                m._folders.Add((from, to));
            return m;
        }

        internal static byte[] Le(ulong v) { var b = new byte[8]; BinaryPrimitives.WriteUInt64LittleEndian(b, v); return b; }
        internal static byte[] Be(ulong v) { var b = new byte[8]; BinaryPrimitives.WriteUInt64BigEndian(b, v); return b; }

        /// <summary>The stand-in of a net ID (itself when it is no account).</summary>
        public ulong Of(ulong id)
        {
            if (_map.TryGetValue(id, out ulong to)) return to;
            if (Active && PlayerNumbers.IsSteamShaped(id)) { UnknownReplaced++; return 0; }
            return id;
        }

        // ---- records ----------------------------------------------------------------------------------------------------

        /// <summary>Replaces in place, through every array and map (keys too); returns the value.</summary>
        public CborValue Apply(CborValue v)
        {
            if (v == null || (!Active && _folders.Count == 0)) return v;
            switch (v.Type)
            {
                case CborType.UInt:
                    if (Active) v.U = Of(v.U);
                    break;
                case CborType.Text:
                    v.Text = Text(v.Text);
                    break;
                case CborType.Bytes:
                    v.Bytes = Bytes(v.Bytes);
                    break;
                case CborType.Array:
                    foreach (var item in v.Items) Apply(item);
                    break;
                case CborType.Map:
                    foreach (var p in v.Pairs) { Apply(p.Key); Apply(p.Value); }
                    break;
            }
            return v;
        }

        // ---- text -------------------------------------------------------------------------------------------------------

        private static readonly Regex Number = new Regex("[0-9]{5,20}", RegexOptions.CultureInvariant);

        /// <summary>Text with the players' folders and IDs (as numbers, and Steam account numbers) replaced.</summary>
        public string Text(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            foreach (var (from, to) in _folders)
                if (s.IndexOf(from, StringComparison.OrdinalIgnoreCase) >= 0) s = Replace(s, from, to);
            if (!Active) return s;
            return Number.Replace(s, m =>
            {
                if (!ulong.TryParse(m.Value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong n)) return m.Value;
                if (_map.TryGetValue(n, out ulong to)) return to.ToString(CultureInfo.InvariantCulture);
                if (m.Length >= 8 && _accounts.TryGetValue(n, out to)) return to.ToString(CultureInfo.InvariantCulture);
                if (PlayerNumbers.IsSteamShaped(n)) { UnknownReplaced++; return "0"; }
                return m.Value;
            });
        }

        private static string Replace(string s, string from, string to)
        {
            var sb = new StringBuilder(s.Length);
            int at = 0;
            for (int i; (i = s.IndexOf(from, at, StringComparison.OrdinalIgnoreCase)) >= 0; at = i + from.Length)
                sb.Append(s, at, i - at).Append(to);
            return sb.Append(s, at, s.Length - at).ToString();
        }

        // A gzip stream as base64, as the game writes map drawings into a save: "H4sI…" (JSON may escape + and /).
        private static readonly Regex GzipBase64 = new Regex("\"(H4sI(?:[A-Za-z0-9=]|\\+|/|\\\\u002[bB]|\\\\/)+)\"", RegexOptions.CultureInvariant);

        /// <summary>A byte string: JSON text replaced as text (gzip strings in it unpacked, replaced, packed again), anything
        /// else by same-length swaps. The same array when nothing changed.</summary>
        public byte[] Bytes(byte[] b) => Bytes(b, 0);

        /// <summary>Packed (binary) data known not to be text, such as the game's packet bytes: same-length swaps only. The
        /// same array when nothing changed.</summary>
        public byte[] Packed(byte[] b)
        {
            if (b == null || b.Length == 0 || !Active) return b;
            byte[] copy = null;
            foreach (var (from, to) in _binary) BitSwap(ref copy, b, from, to);
            foreach (var (from, to) in _paddedText) BitSwap(ref copy, b, from, to);
            return copy ?? b;
        }

        private byte[] Bytes(byte[] b, int depth)
        {
            if (b == null || b.Length == 0 || (!Active && _folders.Count == 0)) return b;
            if (LooksLikeJson(b) && TryUtf8(b, out string text))
            {
                string after = Text(text);
                if (Active && depth < 2 && after.Contains("\"H4sI")) after = GzipBase64.Replace(after, m => "\"" + Repack(m.Groups[1].Value, depth) + "\"");
                if (!ReferenceEquals(after, text) && after != text) b = Encoding.UTF8.GetBytes(after);
            }
            if (!Active) return b;
            byte[] copy = null;
            foreach (var (from, to) in _binary) BitSwap(ref copy, b, from, to);
            if (!LooksLikeJson(b))
                foreach (var (from, to) in _paddedText) BitSwap(ref copy, b, from, to);
            return copy ?? b;
        }

        private string Repack(string escaped, int depth)
        {
            try
            {
                byte[] packed = Convert.FromBase64String(escaped.Replace("\\u002B", "+").Replace("\\u002b", "+").Replace("\\/", "/"));
                byte[] inner = Gunzip(packed, TapeLimits.RecordBytes);
                byte[] after = Bytes(inner, depth + 1);
                if (ReferenceEquals(after, inner)) return escaped;
                using var ms = new MemoryStream();
                using (var gz = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true)) gz.Write(after, 0, after.Length);
                return Convert.ToBase64String(ms.ToArray());
            }
            catch (Exception e) when (e is FormatException or InvalidDataException or IOException) { return escaped; }
        }

        internal static byte[] Gunzip(byte[] packed, int limit)
        {
            using var src = new MemoryStream(packed);
            using var gz = new GZipStream(src, CompressionMode.Decompress);
            using var dst = new MemoryStream();
            var buf = new byte[81920];
            for (int n; (n = gz.Read(buf, 0, buf.Length)) > 0;)
            {
                if (dst.Length + n > limit) throw new InvalidDataException("unpacks past the limit");
                dst.Write(buf, 0, n);
            }
            return dst.ToArray();
        }

        internal static bool LooksLikeJson(byte[] b)
        {
            int i = 0;
            while (i < b.Length && (b[i] == ' ' || b[i] == '\n' || b[i] == '\r' || b[i] == '\t')) i++;
            return i < b.Length && (b[i] == '{' || b[i] == '[');
        }

        internal static bool TryUtf8(byte[] b, out string s)
        {
            try { s = new UTF8Encoding(false, true).GetString(b); return true; }
            catch (DecoderFallbackException) { s = null; return false; }
        }

        // ---- bits -------------------------------------------------------------------------------------------------------

        /// <summary>Every occurrence of <paramref name="from"/> at any bit offset (bits low first, as the game's
        /// <c>PacketWriter</c> writes) replaced by <paramref name="to"/> (same length). Copies <paramref name="b"/> on the first hit.</summary>
        private static void BitSwap(ref byte[] copy, byte[] b, byte[] from, byte[] to)
        {
            for (int shift = 0; shift < 8; shift++)
                foreach (int p in BitFinder.Find(copy ?? b, from, shift).ToList())
                {
                    copy ??= (byte[])b.Clone();
                    BitFinder.Write(copy, p, shift, to);
                }
        }
    }

    /// <summary>Finds a byte pattern at a bit offset: the pattern's bit 0 at bit <c>shift</c> of byte <c>p</c>.</summary>
    internal static class BitFinder
    {
        private static (byte[] Val, byte[] Mask) Spread(byte[] pat, int shift)
        {
            int n = pat.Length;
            var val = new byte[n + 1];
            var mask = new byte[n + 1];
            for (int j = 0; j <= n; j++)
            {
                int lo = j < n ? pat[j] << shift : 0, hi = j > 0 ? pat[j - 1] >> (8 - shift) : 0;
                val[j] = (byte)(shift == 0 ? (j < n ? pat[j] : 0) : lo | hi);
                mask[j] = (byte)(shift == 0 ? (j < n ? 0xFF : 0) : j == 0 ? 0xFF << shift : j == n ? (1 << shift) - 1 : 0xFF);
            }
            return (val, mask);
        }

        /// <summary>The byte positions where the pattern starts at <paramref name="shift"/>.</summary>
        public static IEnumerable<int> Find(byte[] b, byte[] pat, int shift)
        {
            int n = pat.Length;
            if (b == null || n < 2 || b.Length < n) yield break;
            var (val, mask) = Spread(pat, shift);
            // The full bytes in the middle are searched for (vectorized), the partial bytes at the ends then checked.
            int first = shift == 0 ? 0 : 1, len = shift == 0 ? n : n - 1;
            var needle = new ReadOnlyMemory<byte>(val, first, len);
            int from = 0;
            while (from + len <= b.Length)
            {
                int i = b.AsSpan(from).IndexOf(needle.Span);
                if (i < 0) yield break;
                int at = from + i - first;
                from += i + 1;
                if (at < 0) continue;
                if (shift != 0 && ((b[at] & mask[0]) != val[0] || at + n >= b.Length || (b[at + n] & mask[n]) != val[n])) continue;
                yield return at;
            }
        }

        public static void Write(byte[] b, int at, int shift, byte[] pat)
        {
            var (val, mask) = Spread(pat, shift);
            for (int j = 0; j <= pat.Length; j++)
                if (mask[j] != 0) b[at + j] = (byte)((b[at + j] & ~mask[j]) | val[j]);
        }
    }

    /// <summary>
    /// The last look before anything is written (format spec 5.14): does a record or header still hold a known player's
    /// account ID, or any individual Steam ID, in any of the forms <see cref="PlayerIdMap"/> replaces, or inside a gzip
    /// stream (raw, or as base64 text)? Says only the form it found, never the ID.
    /// </summary>
    public sealed class IdScan
    {
        private readonly List<byte[]> _bits = new List<byte[]>();
        private readonly List<byte[]> _bytes = new List<byte[]>();
        private readonly HashSet<ulong> _accounts = new HashSet<ulong>();
        private static readonly byte[] SteamCbor = { 0x1B, 0x01, 0x10, 0x00, 0x01 };
        private static readonly Regex SteamText = new Regex("(?<![0-9])7656119[0-9]{10}(?![0-9])", RegexOptions.CultureInvariant);
        private static readonly Regex Digits = new Regex("[0-9]{8,10}", RegexOptions.CultureInvariant);

        /// <param name="ids">Every known account ID (players' and aliases'); IDs below 2^32 are ignored.</param>
        public IdScan(IEnumerable<ulong> ids)
        {
            foreach (ulong id in (ids ?? Enumerable.Empty<ulong>()).Where(PlayerNumbers.IsAccountId).Distinct())
            {
                _bits.Add(PlayerIdMap.Le(id));
                _bytes.Add(PlayerIdMap.Be(id));
                string dec = id.ToString(CultureInfo.InvariantCulture);
                _bits.Add(Encoding.ASCII.GetBytes(dec));
                _bits.Add(Encoding.Unicode.GetBytes(dec));
                _bytes.Add(Encoding.ASCII.GetBytes(id.ToString("x16", CultureInfo.InvariantCulture)));
                _bytes.Add(Encoding.ASCII.GetBytes(id.ToString("X16", CultureInfo.InvariantCulture)));
                if (PlayerNumbers.IsSteamShaped(id) && (id & 0xFFFFFFFF) >= 10_000_000) _accounts.Add(id & 0xFFFFFFFF);
            }
        }

        /// <summary>Null when <paramref name="data"/> holds no ID; else the form found (no value).</summary>
        public string Find(byte[] data) => Find(data, 0);

        private string Find(byte[] data, int depth)
        {
            if (data == null || data.Length == 0) return null;
            foreach (var pat in _bits)
                for (int shift = 0; shift < 8; shift++)
                    if (BitFinder.Find(data, pat, shift).Any()) return pat.Length == 8 ? $"a 64-bit field at bit offset {shift}" : $"its number as text at bit offset {shift}";
            foreach (var pat in _bytes)
                if (data.AsSpan().IndexOf(pat) >= 0) return pat.Length == 8 ? "a big-endian 64-bit number" : "its number in hexadecimal";
            if (data.AsSpan().IndexOf(SteamCbor) >= 0) return "a Steam ID as a CBOR number";
            string latin = Encoding.Latin1.GetString(data);
            if (SteamText.IsMatch(latin)) return "a Steam ID as text";
            if (_accounts.Count > 0)
                foreach (Match m in Digits.Matches(latin))
                {
                    bool bounded = (m.Index == 0 || !char.IsDigit(latin[m.Index - 1])) && (m.Index + m.Length == latin.Length || !char.IsDigit(latin[m.Index + m.Length]));
                    if (bounded && ulong.TryParse(m.Value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong n) && _accounts.Contains(n))
                        return "a Steam account number as text";
                }
            if (depth >= 2) return null;
            // Inside packed streams: gzip as base64 text (map drawings) and raw gzip.
            int at = 0;
            while ((at = latin.IndexOf("H4sI", at, StringComparison.Ordinal)) >= 0)
            {
                int end = at;
                while (end < latin.Length && (char.IsLetterOrDigit(latin[end]) || latin[end] == '+' || latin[end] == '/' || latin[end] == '=' || latin[end] == '\\')) end++;
                string b64 = latin.Substring(at, end - at).Replace("\\u002B", "+").Replace("\\u002b", "+").Replace("\\/", "/");
                at = end;
                byte[] inner;
                try { inner = PlayerIdMap.Gunzip(Convert.FromBase64String(b64), TapeLimits.RecordBytes); }
                catch (Exception e) when (e is FormatException or InvalidDataException or IOException) { continue; }
                if (Find(inner, depth + 1) is string why) return why + " inside a packed (gzip) text";
            }
            var magic = new byte[] { 0x1F, 0x8B, 0x08 };
            for (int i = 0; i < data.Length;)
            {
                int k = data.AsSpan(i).IndexOf(magic);
                if (k < 0) break;
                i += k;
                byte[] inner = null;
                try { inner = PlayerIdMap.Gunzip(data.AsSpan(i).ToArray(), TapeLimits.RecordBytes); }
                catch (Exception e) when (e is InvalidDataException or IOException) { }
                i++;
                if (inner != null && Find(inner, depth + 1) is string why) return why + " inside a gzip stream";
            }
            return null;
        }
    }
}
