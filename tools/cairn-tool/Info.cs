using System.Text.Json;
using Cairn.Tape;

namespace CairnTool;

/// <summary>`info`: the header, where the bytes go, segments, checkpoints and rooms.</summary>
public static class Info
{
    sealed record SegmentInfo(int Number, long FileOffset, long FirstRecord, long Records, int Chunks, long Stored, long Decoded);
    sealed record KindInfo(string Name, int Count, long Bytes);
    sealed record CheckpointInfo(CheckpointEntry Entry, long? SaveBytes);

    sealed class Facts
    {
        public int HeaderStored, HeaderDecoded, BodyChunks, IndexStored;
        public long BodyStored, Superseded;
        public List<SegmentInfo> Segments = new();
        public List<KindInfo> Kinds = new();
        public List<CheckpointInfo> Checkpoints = new();
    }

    static Facts Gather(Tape t)
    {
        var f = new Facts
        {
            HeaderStored = t.Chunks[0].Payload.Length,
            HeaderDecoded = t.Header.Encode().Length,
            Superseded = t.Records.Count(r => r.Superseded),
        };
        foreach (var c in t.Chunks)
        {
            if (c.Kind == (byte)ChunkKind.Body) { f.BodyChunks++; f.BodyStored += c.Payload.Length; }
            else if (c.Kind == (byte)ChunkKind.Index) f.IndexStored = c.Payload.Length;
        }
        // Segments as the records give them (the stored index of a damaged tape can disagree).
        var segs = t.BuiltIndex.Segments;
        for (int i = 0; i < segs.Count; i++)
        {
            long end = i + 1 < segs.Count ? segs[i + 1].FileOffset : long.MaxValue;
            var chunks = t.Chunks.Where(c => c.Kind == (byte)ChunkKind.Body && c.Offset >= segs[i].FileOffset && c.Offset < end).ToList();
            f.Segments.Add(new SegmentInfo(i, segs[i].FileOffset, segs[i].FirstRecord, t.Records.Count(r => r.Segment == i),
                chunks.Count, chunks.Sum(c => (long)c.Payload.Length), segs[i].DecodedLength));
        }
        f.Kinds = t.Records.GroupBy(r => r.Kind).OrderBy(g => g.Key)
            .Select(g => new KindInfo(Names.Kind(g.Key), g.Count(), g.Sum(r => (long)r.Bytes.Length))).ToList();
        foreach (var c in t.Index.Checkpoints)
        {
            long? save = null;
            if (c.Record >= 0 && c.Record < t.Records.Count && t.Records[(int)c.Record] is { Kind: Kind.Checkpoint } r
                && r.Value.Get(4) is { Type: CborType.Bytes } b) save = b.Bytes.Length;
            f.Checkpoints.Add(new CheckpointInfo(c, save));
        }
        return f;
    }

    public static void Run(Options opt, Loaded l, TextWriter o)
    {
        var ids = new PlayerIds(l.Tape, opt.ShowIds);
        var render = new Render(ids, bytes: false, full: false);
        var f = Gather(l.Tape);
        if (opt.Json) o.WriteLine(Render.ToJson(j => Json(j, l, f, render)));
        else Text(l, f, render, ids, o);
    }

    static string Where(long segment) => segment < 0 ? "tail" : "s" + segment;

    static void Text(Loaded l, Facts f, Render render, PlayerIds ids, TextWriter o)
    {
        var t = l.Tape;
        var h = t.Header;
        var run = h.Get(5);

        o.WriteLine($"{Path.GetFileName(l.Path)}: Cairn {t.Major}.{t.Minor}, {(t.Status == TapeStatus.Closed ? "closed" : "in progress")}" +
            (t.Damaged ? ", DAMAGED" : ""));

        string Text(CborValue? v) => v == null ? "?" : v.Type == CborType.Text ? Render.Printable(ids.Clean(v.Text)) : render.Value(v);
        string List(CborValue? v) => v is { IsArray: true } ? string.Join(", ", v.Items.Select(Text)) : Text(v);
        void Line(string name, string value) => o.WriteLine($"  {name,-12} {value}");

        Line("seed", Text(h.Get(1)));
        Line("game", $"{Text(h.Get(2))} ({Text(h.Get(101))})");
        if (h.Get(6) is { IsArray: true } rec) Line("recorder", string.Join(" ", rec.Items.Select(Text)));
        if (run != null)
        {
            Line("characters", List(run.Get(1)));
            Line("ascension", $"{Text(run.Get(2))}, game mode {Text(run.Get(3))}, players {Text(run.Get(6))}" +
                (run.Get(5)?.IsTrue == true ? ", daily" : "") + (run.Get(7)?.IsTrue == true ? ", custom" : ""));
            if (run.Get(4) is { IsArray: true } mods && mods.Items.Count > 0) Line("modifiers", List(mods));
        }
        if (h.GetInt(8) is long start) Line("recorded", Utc(start));
        if (h.Get(10)?.IsTrue == true) Line("multiplayer", "yes");
        if (h.GetInt(143) is long floor) Line("starts", $"mid-run at floor {floor}");
        // The names players typed for themselves (format spec 5.16), made plain; nobody checks them.
        var parts = PlayedParts.Of(h);
        foreach (var part in parts)
            if (parts.Any(p => p.Name != null)) Line("name typed", (part.Name ?? "(none)") + (part.First > 0 ? $" (from record {part.First})" : ""));
        // A recording of a replay (format spec 5.13, header key 146): the original run's start beside this one's.
        if (ReplayedRun.Of(h) is { } replayed)
            Line("replay of", (replayed.TapeName ?? "a tape") + (replayed.StartTime > 0 ? $", run started {Utc(replayed.StartTime)}" : ""));
        if (new RecordedTime(h, t.Records) is { } time && t.Records.Count > 0)
        {
            static string Hms(long ms) => $"{ms / 3_600_000}:{ms / 60_000 % 60:00}:{ms / 1000 % 60:00}";
            long last = t.Records[^1].Number;
            if (time.PlayersPace) Line("run time", $"{Hms(time.MsAt(last))} (the player there {Hms(time.Keys.ActiveMsAt(last))})");
            else if (time.Known) Line("run time", $"{Hms(time.MsAt(last))} (from the saves)");
            if (time.OfReplay && time.Keys.HasTiming) Line("replay time", $"{Hms(time.Keys.MsAt(last))} (the decision timing is the replay's, not the player's)");
        }
        var loadedMods = h.Get(3);
        Line("mods", loadedMods is { IsArray: true } && loadedMods.Items.Count > 0
            ? string.Join(", ", loadedMods.Items.Select(m => m is { IsArray: true } ? string.Join(" ", m.Items.Select(Text)) : Text(m)))
            : "none");
        if (h.Get(141) is { IsArray: true } caps)
            Line("promises", string.Join(", ", caps.Items.Select(c => c.IsUInt ? Names.Capability(c.U) : Text(c))));

        o.WriteLine();
        o.WriteLine($"size          {l.FileLength:N0} bytes" + (l.TailLength is long tl ? $" + tail {tl:N0}" : ""));
        o.WriteLine($"  header      {f.HeaderStored:N0}" + (f.HeaderStored != f.HeaderDecoded ? $" ({f.HeaderDecoded:N0} decoded)" : ""));
        o.WriteLine($"  body        {f.BodyStored:N0} in {f.BodyChunks} chunks ({f.Segments.Sum(s => s.Decoded):N0} decoded)");
        if (t.Status == TapeStatus.Closed) o.WriteLine($"  index       {f.IndexStored:N0}" + (t.Index.Repacked ? ", repacked" : ", not repacked"));

        o.WriteLine();
        o.WriteLine($"records       {t.Records.Count:N0} ({f.Superseded:N0} superseded, {t.TailRecords:N0} from the tail)");
        foreach (var k in f.Kinds) o.WriteLine($"  {k.Name,-16} {k.Count,7:N0}  {k.Bytes,12:N0} bytes");

        o.WriteLine();
        o.WriteLine($"segments      {f.Segments.Count}");
        foreach (var s in f.Segments)
            o.WriteLine($"  s{s.Number}  offset {s.FileOffset}, records from {s.FirstRecord} ({s.Records}), {s.Chunks} chunks, {s.Stored:N0} stored, {s.Decoded:N0} decoded");

        o.WriteLine();
        o.WriteLine($"checkpoints   {f.Checkpoints.Count} live");
        foreach (var (c, save) in f.Checkpoints)
            o.WriteLine($"  record {c.Record,6}  {Where(c.Segment)}@{c.Offset}  floor {c.Floor,2}  {Names.Point(c.Point)}" + (save is long n ? $"  save {n:N0} bytes" : ""));

        o.WriteLine();
        o.WriteLine($"rooms         {t.Index.Rooms.Count} live");
        foreach (var r in t.Index.Rooms)
            o.WriteLine($"  record {r.Record,6}  floor {r.Floor,2}  {Render.Printable(r.Room ?? ""),-16} checkpoint {(r.Checkpoint < 0 ? "none" : r.Checkpoint.ToString())}");

        o.WriteLine();
        if (t.Index.Claims is { } claims)
            o.WriteLine($"result        {(claims.GetUInt(1) is ulong res ? Names.Result(res) : "?")}, floor {claims.GetInt(2)}, score {claims.GetInt(3)}");
        if (t.Index.Integrity is { } i)
            o.WriteLine($"integrity     sessions {i.GetUInt(1)}, rollbacks {i.GetUInt(2)}, gaps {i.GetUInt(10)}, superseded {i.GetUInt(3)}, faults {i.GetUInt(5)}" +
                (i.Get(6)?.IsTrue == true ? ", INCOMPLETE" : ""));
        if (t.Index.Console is { } con)
            o.WriteLine($"console       commands {con.GetUInt(3)} ({con.GetUInt(4)} networked)" + (con.Get(2)?.IsTrue == true ? ", debug used" : ""));
        if (t.Index.Sha256 is { } sha) o.WriteLine($"sha256        {Convert.ToHexString(sha).ToLowerInvariant()}");
        if (t.Problems.Count == 0) o.WriteLine("problems      none");
        else
        {
            o.WriteLine($"problems      {t.Problems.Count}");
            foreach (var p in t.Problems) o.WriteLine("  " + p);
        }
    }

    static string Utc(long unix) => unix is >= 0 and < 253402300800
        ? DateTimeOffset.FromUnixTimeSeconds(unix).ToString("yyyy-MM-dd HH:mm:ss 'UTC'", System.Globalization.CultureInfo.InvariantCulture)
        : unix.ToString();

    static void Json(Utf8JsonWriter j, Loaded l, Facts f, Render render)
    {
        var t = l.Tape;
        j.WriteStartObject();
        j.WriteString("file", Path.GetFileName(l.Path));
        j.WriteString("status", t.Status == TapeStatus.Closed ? "closed" : "in_progress");
        j.WriteString("version", $"{t.Major}.{t.Minor}");
        j.WriteBoolean("damaged", t.Damaged);
        j.WritePropertyName("header");
        render.Named(j, t.Header, Names.HeaderKey);

        j.WriteStartObject("sizes");
        j.WriteNumber("file", l.FileLength);
        if (l.TailLength is long tl) j.WriteNumber("tail", tl);
        j.WriteNumber("header", f.HeaderStored);
        j.WriteNumber("headerDecoded", f.HeaderDecoded);
        j.WriteNumber("body", f.BodyStored);
        j.WriteNumber("bodyChunks", f.BodyChunks);
        j.WriteNumber("bodyDecoded", f.Segments.Sum(s => s.Decoded));
        j.WriteNumber("index", f.IndexStored);
        j.WriteEndObject();

        j.WriteStartObject("records");
        j.WriteNumber("total", t.Records.Count);
        j.WriteNumber("superseded", f.Superseded);
        j.WriteNumber("tail", t.TailRecords);
        j.WriteStartArray("kinds");
        foreach (var k in f.Kinds)
        {
            j.WriteStartObject();
            j.WriteString("name", k.Name);
            j.WriteNumber("count", k.Count);
            j.WriteNumber("bytes", k.Bytes);
            j.WriteEndObject();
        }
        j.WriteEndArray();
        j.WriteEndObject();

        j.WriteStartArray("segments");
        foreach (var s in f.Segments)
        {
            j.WriteStartObject();
            j.WriteNumber("fileOffset", s.FileOffset);
            j.WriteNumber("firstRecord", s.FirstRecord);
            j.WriteNumber("records", s.Records);
            j.WriteNumber("chunks", s.Chunks);
            j.WriteNumber("stored", s.Stored);
            j.WriteNumber("decoded", s.Decoded);
            j.WriteEndObject();
        }
        j.WriteEndArray();

        j.WriteStartArray("checkpoints");
        foreach (var (c, save) in f.Checkpoints)
        {
            j.WriteStartObject();
            j.WriteNumber("record", c.Record);
            j.WriteNumber("segment", c.Segment);
            j.WriteNumber("offset", c.Offset);
            j.WriteNumber("floor", c.Floor);
            j.WriteString("point", Names.Point(c.Point));
            if (save is long n) j.WriteNumber("saveBytes", n);
            j.WriteEndObject();
        }
        j.WriteEndArray();

        j.WriteStartArray("rooms");
        foreach (var r in t.Index.Rooms)
        {
            j.WriteStartObject();
            j.WriteNumber("record", r.Record);
            j.WriteNumber("segment", r.Segment);
            j.WriteNumber("offset", r.Offset);
            j.WriteNumber("floor", r.Floor);
            j.WriteString("room", r.Room);
            j.WriteNumber("checkpoint", r.Checkpoint);
            j.WriteEndObject();
        }
        j.WriteEndArray();

        // The index's maps as stored: their keys are format/registry.md section 4's.
        void Map(string name, CborValue? v) { if (v != null) { j.WritePropertyName(name); render.Json(j, v); } }
        Map("claims", t.Index.Claims);
        Map("integrity", t.Index.Integrity);
        Map("console", t.Index.Console);
        j.WriteBoolean("repacked", t.Index.Repacked);
        if (t.Index.Sha256 is { } sha) j.WriteString("sha256", Convert.ToHexString(sha).ToLowerInvariant());
        j.WritePropertyName("problems");
        Verify.Problems(j, t.Problems);
        j.WriteEndObject();
    }
}
