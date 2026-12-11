using System.Text.Json;
using Cairn.Tape;

namespace CairnTool;

/// <summary>`dump`: the records, as text (one line each) or JSON (one document, one record per line). `~` marks a
/// superseded record. Reading problems go to stderr (text) or the `problems` array (JSON).</summary>
public static class Dump
{
    public static void Run(Options opt, Loaded l, TextWriter o, TextWriter err)
    {
        var t = l.Tape;
        var render = new Render(new PlayerIds(t, opt.ShowIds), opt.Bytes, opt.Full);
        var records = t.Records.Where(r =>
            r.Number >= opt.From && r.Number <= opt.To && !(opt.Live && r.Superseded) &&
            (opt.Kinds == null || opt.Kinds.Contains(r.Kind)));

        if (opt.Json) { Json(opt, t, render, records, o); return; }

        if (opt.Header)
        {
            o.WriteLine("header:");
            foreach (var p in t.Header.Pairs)
                o.WriteLine($"  {(p.Key.IsUInt ? Names.HeaderKey(p.Key.U) : null) ?? render.Value(p.Key)}={render.Value(p.Value)}");
        }
        foreach (var r in records)
        {
            string where = r.Segment < 0 ? "tail@" + r.Offset : $"s{r.Segment}@{r.Offset}";
            o.WriteLine($"{(r.Superseded ? '~' : ' ')}{r.Number,6} {where,-10} {Names.Kind(r.Kind),-14} {render.Record(r)}");
        }
        foreach (var p in t.Problems) err.WriteLine("problem: " + p);
    }

    static void Json(Options opt, Tape t, Render render, IEnumerable<TapeRecord> records, TextWriter o)
    {
        o.Write("{\"status\":\"" + (t.Status == TapeStatus.Closed ? "closed" : "in_progress") + "\",\"recordCount\":" + t.Records.Count);
        if (opt.Header) o.Write(",\n\"header\":" + Render.ToJson(j => render.Named(j, t.Header, Names.HeaderKey), indented: false));
        o.Write(",\n\"problems\":" + Render.ToJson(j => Verify.Problems(j, t.Problems), indented: false));
        o.Write(",\n\"records\":[");
        bool first = true;
        foreach (var r in records)
        {
            o.Write(first ? "\n" : ",\n");
            first = false;
            o.Write(Render.ToJson(j => Record(j, render, r), indented: false));
        }
        o.WriteLine("\n]}");
    }

    static void Record(Utf8JsonWriter j, Render render, TapeRecord r)
    {
        j.WriteStartObject();
        j.WriteNumber("n", r.Number);
        j.WriteNumber("segment", r.Segment);
        j.WriteNumber("offset", r.Offset);
        j.WriteNumber("size", r.Bytes.Length);
        if (r.Superseded) j.WriteBoolean("superseded", true);
        j.WriteNumber("kind", r.Kind);
        j.WriteString("name", Names.Kind(r.Kind));
        j.WritePropertyName("fields");
        if (r.Kind < 0) render.Json(j, r.Value);
        else render.Named(j, r.Value, k => Names.RecordKey(r.Kind, k), r.Kind, skipKind: true);
        j.WriteEndObject();
    }
}
