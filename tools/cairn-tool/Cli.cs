using System.Globalization;
using Cairn.Tape;

namespace CairnTool;

/// <summary>Exit codes (README.md).</summary>
public static class Exit
{
    public const int Ok = 0, Damaged = 1, Unreadable = 2, Usage = 3;
}

public sealed class Options
{
    public string Command = "";
    public List<string> Files = new();
    public string? TailPath;
    public bool NoTail, Json, Header, Live, Bytes, Full, ShowIds;
    public long From, To = long.MaxValue;
    /// <summary>Record kinds to dump (-1 = malformed records), null for all.</summary>
    public HashSet<long>? Kinds;
}

/// <summary>A tape as loaded from disk.</summary>
public sealed class Loaded
{
    public string Path = "";
    public long FileLength;
    /// <summary>Length of the tail sidecar read with it, or null when there was none.</summary>
    public long? TailLength;
    public Tape Tape = null!;
}

public static class Cli
{
    const string UsageText = """
        usage: cairn-tool <command> <tape> [options]
          info <tape>        header, segments, checkpoints, rooms, sizes
          dump <tape>        records, one per line
          verify <tape>...   CRCs, structure, recovery report; exit 0 ok, 1 damaged, 2 not a readable tape
          raw <tape>...      raw inputs (RawInput records): well formed, paired with the meaning-level records per room

        all commands:  --json   --tail <file> | --no-tail   (default: <tape>.tail when it exists)
        dump:          --from N --to N   --kind NAME|N[,...]   --live (skip superseded)   --header
                       --bytes (byte strings as hex)   --full (don't shorten long values)
        info, dump:    --show-ids (print players' platform net IDs; masked as player#N otherwise)
        """;

    public static int Run(string[] args, TextWriter o, TextWriter err)
    {
        Options opt;
        try
        {
            if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
            {
                (args.Length == 0 ? err : o).WriteLine(UsageText);
                return args.Length == 0 ? Exit.Usage : Exit.Ok;
            }
            opt = Parse(args);
        }
        catch (ArgumentException e)
        {
            err.WriteLine("cairn-tool: " + e.Message);
            err.WriteLine(UsageText);
            return Exit.Usage;
        }

        if (opt.Command == "verify") return Verify.Run(opt, o, err);
        if (opt.Command == "raw") return Raw.Run(opt, o, err);

        var code = TryLoad(opt, opt.Files[0], out var loaded, out var why);
        if (loaded == null)
        {
            err.WriteLine($"cairn-tool: {opt.Files[0]}: {why}");
            return code;
        }
        if (opt.Command == "info") Info.Run(opt, loaded, o);
        else Dump.Run(opt, loaded, o, err);
        return Exit.Ok;
    }

    static Options Parse(string[] args)
    {
        var o = new Options { Command = args[0] };
        if (o.Command is not ("info" or "dump" or "verify" or "raw")) throw new ArgumentException($"unknown command '{o.Command}'");
        for (int i = 1; i < args.Length; i++)
        {
            string a = args[i];
            string Value() => ++i < args.Length ? args[i] : throw new ArgumentException($"{a} needs a value");
            void DumpOnly() { if (o.Command != "dump") throw new ArgumentException($"{a} is only for dump"); }
            switch (a)
            {
                case "--json": o.Json = true; break;
                case "--tail": o.TailPath = Value(); break;
                case "--no-tail": o.NoTail = true; break;
                case "--show-ids":
                    if (o.Command is "verify" or "raw") throw new ArgumentException("--show-ids is only for info and dump");
                    o.ShowIds = true;
                    break;
                case "--header": DumpOnly(); o.Header = true; break;
                case "--live": DumpOnly(); o.Live = true; break;
                case "--bytes": DumpOnly(); o.Bytes = true; break;
                case "--full": DumpOnly(); o.Full = true; break;
                case "--from": DumpOnly(); o.From = Number(a, Value()); break;
                case "--to": DumpOnly(); o.To = Number(a, Value()); break;
                case "--kind":
                    DumpOnly();
                    o.Kinds ??= new HashSet<long>();
                    foreach (var k in Value().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        o.Kinds.Add(Names.ParseKind(k) ?? throw new ArgumentException($"unknown record kind '{k}'"));
                    break;
                default:
                    if (a.StartsWith('-')) throw new ArgumentException($"unknown option '{a}'");
                    o.Files.Add(a);
                    break;
            }
        }
        if (o.Files.Count == 0) throw new ArgumentException("no tape given");
        if (o.Command is not ("verify" or "raw") && o.Files.Count > 1) throw new ArgumentException($"{o.Command} takes one tape");
        if (o.TailPath != null && (o.NoTail || o.Files.Count > 1)) throw new ArgumentException("--tail goes with one tape and without --no-tail");
        return o;
    }

    static long Number(string option, string s) =>
        long.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : throw new ArgumentException($"{option} takes a record number");

    /// <summary>Loads a tape and its tail. On failure <paramref name="loaded"/> is null and the result says why.</summary>
    public static int TryLoad(Options opt, string path, out Loaded? loaded, out string why)
    {
        loaded = null;
        why = "";
        byte[] file;
        byte[]? tail = null;
        try
        {
            string tailPath = opt.TailPath ?? path + TapeFormat.TailSuffix;
            // The tail first: if a recorder cuts between the two reads, the tape already holds the tail's records and
            // the reader drops them as stale. The other order would lose them.
            if (!opt.NoTail && (opt.TailPath != null || File.Exists(tailPath))) tail = ReadShared(tailPath);
            file = ReadShared(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            why = e.Message;
            return Exit.Usage;
        }
        try
        {
            loaded = new Loaded { Path = path, FileLength = file.Length, TailLength = tail?.Length, Tape = TapeReader.Read(file, tail) };
            return Exit.Ok;
        }
        catch (Exception e)
        {
            // The reader throws TapeFormatException for what is not a tape; anything else is a reader bug worth seeing.
            why = e is TapeFormatException ? e.Message : $"the reader failed: {e.GetType().Name}: {e.Message}";
            return Exit.Unreadable;
        }
    }

    /// <summary>Reads a whole file without getting in the way of a recorder that is writing or replacing it.</summary>
    static byte[] ReadShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var ms = new MemoryStream();
        fs.CopyTo(ms);
        return ms.ToArray();
    }
}
