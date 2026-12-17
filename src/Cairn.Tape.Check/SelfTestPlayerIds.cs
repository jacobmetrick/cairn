using System.IO.Compression;
using System.Text;
using Cairn.Tape;

// Player stand-ins (format spec 5.14): the numbering, every form of an ID replaced, and the last check.
static partial class SelfTest
{
    // Made-up 17-digit IDs shaped as Steam IDs (never a real person's in a test: any value of that shape would do).
    const ulong A = 76561198000266030, B = 76561197990265829, C = 30000000000000017;

    static void PlayerIds()
    {
        var n = PlayerNumbers.Assign(new[] { A, B, C });
        Ok(n[C] == 1 && n[B] == 2 && n[A] == 3, "stand-ins follow the IDs' numeric order, not the seats'");
        var small = PlayerNumbers.Assign(new ulong[] { 1, 1000, 2000 });
        Ok(small[1] == 1 && small[1000] == 1000 && small[2000] == 2000, "IDs below 2^32 stay as they are");
        var mixed = PlayerNumbers.Assign(new ulong[] { A, 1 });
        Ok(mixed[1] == 1 && mixed[A] == 2, "a long ID after the small ones");
        Ok(PlayerNumbers.Assign(new[] { B, A })[A] == PlayerNumbers.Assign(new[] { A, B })[A], "the same numbers on every machine");

        var map = PlayerIdMap.For(new[] { A, B }, folders: new[] { (@"C:\Users\someone", "~") });
        var scan = new Cairn.Tape.IdScan(new[] { A, B });

        // A packed message: an ID at bit offset 5 (as a 5-bit field before it), then one byte-aligned.
        var packed = new byte[24];
        WriteBits(packed, 5, A);
        WriteBits(packed, 72, B);
        Ok(scan.Find(packed) != null, "the scan finds an ID at an odd bit offset");
        var swapped = map.Bytes(packed);
        Ok(scan.Find(swapped) == null && ReadBits(swapped, 5) == 2 && ReadBits(swapped, 72) == 1 && ReadBits(packed, 5) == A, "IDs at any bit offset swapped, the input untouched");

        // A save: numbers, keys, text and the map drawings as base64 gzip, with an ID packed at bit offset 3.
        var drawings = new byte[16];
        WriteBits(drawings, 3, B);
        string gz;
        using (var ms = new MemoryStream())
        {
            using (var g = new GZipStream(ms, CompressionLevel.Fastest, true)) g.Write(drawings);
            gz = Convert.ToBase64String(ms.ToArray());
        }
        string save = $"{{\"players\":[{{\"net_id\":{A}}},{{\"net_id\":{B}}}],\"map_drawings\":\"{gz}\",\"by\":{{\"{B}\":[{A}]}},\"note\":\"C:\\\\Users\\\\someone\\\\x\"}}";
        Ok(scan.Find(Encoding.UTF8.GetBytes(save)) != null, "the scan finds an ID inside the map drawings");
        var after = Encoding.UTF8.GetString(map.Bytes(Encoding.UTF8.GetBytes(save)));
        Ok(scan.Find(Encoding.UTF8.GetBytes(after)) == null, "no ID left in a save, map drawings included");
        var doc = System.Text.Json.JsonDocument.Parse(after).RootElement;
        Ok(doc.GetProperty("players")[0].GetProperty("net_id").GetUInt64() == 2 && doc.GetProperty("by").GetProperty("1")[0].GetUInt64() == 2, "a save's numbers and keys become stand-ins, still JSON");
        var inner = Gunzip(Convert.FromBase64String(doc.GetProperty("map_drawings").GetString()!));
        Ok(ReadBits(inner, 3) == 1, "the map drawings' player ID is the stand-in");
        Ok(doc.GetProperty("note").GetString() == "~\\x", "the home folder goes from text");

        // A record: owners, map keys, text, an unknown Steam-shaped ID.
        var rec = CborValue.NewMap().Set(0, 1).Set(3, A).Set(4, CborValue.Bin(packed)).Set(5, $"potion used by {B} on {A}");
        var keys = CborValue.NewMap();
        keys.Pairs.Add(new(CborValue.UInt(B), CborValue.UInt(7)));
        rec.Set(12, keys).Set(13, 76561198100000000UL);
        map.Apply(rec);
        Ok(rec.GetUInt(3) == 2 && rec.Get(12).Pairs[0].Key.U == 1 && rec.GetText(5) == "potion used by 1 on 2" && rec.GetUInt(13) == 0, "a record's owners, keys and text");
        Ok(scan.Find(rec.Encode()) == null && new Cairn.Tape.IdScan(Array.Empty<ulong>()).Find(rec.Encode()) == null, "no ID, known or Steam-shaped, after Apply");
        Ok(map.UnknownReplaced == 1, "an unknown Steam ID replaced by 0 and counted");

        // Forms the last check must catch that Apply never writes.
        Ok(scan.Find(Encoding.ASCII.GetBytes("id " + A.ToString("x16"))) != null, "hexadecimal");
        Ok(scan.Find(Encoding.Unicode.GetBytes("id " + A)) != null, "UTF-16 text");
        Ok(scan.Find(Encoding.ASCII.GetBytes("acct " + (A & 0xFFFFFFFF))) != null, "a Steam account number");
        Ok(new Cairn.Tape.IdScan(Array.Empty<ulong>()).Find(Encoding.ASCII.GetBytes("x 76561198123456789 y")) != null, "any Steam ID as text");
        Ok(scan.Find(Encoding.ASCII.GetBytes("gold 1000, floor 17, seed 30000000000000016")) == null, "ordinary numbers are no hit");

        // A map with nothing to replace changes nothing.
        var none = PlayerIdMap.For(new ulong[] { 1, 1000 });
        Ok(!none.Active && ReferenceEquals(none.Bytes(packed), packed), "small IDs: nothing replaced");
    }

    static void WriteBits(byte[] b, int bit, ulong v)
    {
        for (int i = 0; i < 64; i++, bit++)
            if (((v >> i) & 1) != 0) b[bit / 8] |= (byte)(1 << (bit % 8)); else b[bit / 8] &= (byte)~(1 << (bit % 8));
    }

    static ulong ReadBits(byte[] b, int bit)
    {
        ulong v = 0;
        for (int i = 0; i < 64; i++, bit++) if ((b[bit / 8] & (1 << (bit % 8))) != 0) v |= 1UL << i;
        return v;
    }

    static byte[] Gunzip(byte[] b)
    {
        using var src = new MemoryStream(b);
        using var g = new GZipStream(src, CompressionMode.Decompress);
        using var dst = new MemoryStream();
        g.CopyTo(dst);
        return dst.ToArray();
    }
}
