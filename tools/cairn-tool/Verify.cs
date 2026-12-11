using System.Text.Json;
using Cairn.Tape;

namespace CairnTool;

/// <summary>`verify`: reads each tape through <see cref="TapeReader"/> (every CRC, the Brotli streams, every record's
/// CBOR, the stored index against the records) and says what was recovered and what was lost. The exit code is the
/// worst of the tapes'.</summary>
public static class Verify
{
    public static int Run(Options opt, TextWriter o, TextWriter err)
    {
        int worst = Exit.Ok;
        var results = new List<(string file, int code, Loaded? loaded, string why)>();
        foreach (var path in opt.Files)
        {
            int code = Cli.TryLoad(opt, path, out var l, out var why);
            if (l != null) code = l.Tape.Damaged ? Exit.Damaged : Exit.Ok;
            worst = Math.Max(worst, code);
            results.Add((path, code, l, why));
        }

        if (opt.Json)
        {
            o.WriteLine(Render.ToJson(j =>
            {
                j.WriteStartArray();
                foreach (var (file, code, l, why) in results) Json(j, file, code, l, why);
                j.WriteEndArray();
            }));
            return worst;
        }
        foreach (var (file, code, l, why) in results)
        {
            if (l == null) { o.WriteLine($"{file}: {(code == Exit.Unreadable ? "NOT A READABLE TAPE" : "CANNOT OPEN")}: {why}"); continue; }
            Text(file, l, o);
        }
        return worst;
    }

    /// <summary>Bytes of the tape file after the last chunk the reader used: what a torn or corrupt chunk costs.</summary>
    static long Unread(Loaded l) => Math.Max(0, l.FileLength - l.Tape.ValidLength);

    static void Text(string file, Loaded l, TextWriter o)
    {
        var t = l.Tape;
        o.WriteLine($"{file}: {(t.Damaged ? "DAMAGED" : "OK")} ({(t.Status == TapeStatus.Closed ? "closed" : "in progress")})");
        o.WriteLine($"  chunks    {t.Chunks.Count} whole with good CRCs, {t.ValidLength:N0} of {l.FileLength:N0} bytes");
        o.WriteLine($"  records   {t.Records.Count:N0} read: {t.Records.Count - t.TailRecords:N0} from the body, {t.TailRecords:N0} from the tail, " +
            $"{t.Records.Count(r => r.Superseded):N0} superseded");
        o.WriteLine(l.TailLength is long tl
            ? $"  tail      {tl:N0} bytes, {t.TailRecords} records recovered, {t.StaleTailRecords} already in the body"
            : "  tail      none");
        if (Unread(l) > 0) o.WriteLine($"  dropped   the last {Unread(l):N0} bytes of the tape");
        foreach (var p in t.Problems) o.WriteLine("  " + p);
    }

    public static void Problems(Utf8JsonWriter j, List<TapeProblem> problems)
    {
        j.WriteStartArray();
        foreach (var p in problems)
        {
            j.WriteStartObject();
            j.WriteString("severity", p.Damage ? "damage" : "note");
            j.WriteString("code", p.Code);
            j.WriteString("message", p.Message);
            j.WriteEndObject();
        }
        j.WriteEndArray();
    }

    static void Json(Utf8JsonWriter j, string file, int code, Loaded? l, string why)
    {
        j.WriteStartObject();
        j.WriteString("file", file);
        j.WriteString("result", code switch { Exit.Ok => "ok", Exit.Damaged => "damaged", Exit.Unreadable => "unreadable", _ => "error" });
        if (l == null) j.WriteString("reason", why);
        else
        {
            var t = l.Tape;
            j.WriteString("status", t.Status == TapeStatus.Closed ? "closed" : "in_progress");
            j.WriteNumber("chunks", t.Chunks.Count);
            j.WriteNumber("fileLength", l.FileLength);
            j.WriteNumber("validLength", t.ValidLength);
            j.WriteNumber("droppedBytes", Unread(l));
            j.WriteNumber("records", t.Records.Count);
            j.WriteNumber("tailRecords", t.TailRecords);
            j.WriteNumber("staleTailRecords", t.StaleTailRecords);
            j.WriteNumber("superseded", t.Records.Count(r => r.Superseded));
            j.WritePropertyName("problems");
            Problems(j, t.Problems);
        }
        j.WriteEndObject();
    }
}
