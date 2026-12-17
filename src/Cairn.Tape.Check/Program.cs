using System.Diagnostics;
using Cairn.Tape;

// Cairn.Tape checks. Usage:
//   selftest                 CBOR, CRC, writer and reader, crash recovery, fuzzed torn and damaged files
//   vectors check <dir>      the format's vectors read and write as committed
//   vectors gen <dir>        write the vectors' files and expectations from their build steps
//   size <spgn> <saves dir> <out dir>   tape-size measure (see src/CLAUDE.md); test data copies only
//   check <tape>...          recorded tapes (and their .tail sidecars) read clean; sizes and counts only
//   timing <tape>...         what record keys 22-28 cost each tape (written again with and without them, q11), and its times
//   timing-stretch <in> <out> <factor>   a test tape: a re-record's timing stretched, pauses and time away added
//   attention <tape>...      what record keys 33 and 34 cost each tape (written again with and without them, q11)
//   measure <tapes or folders>   the largest of each size the reader limits, over many tapes
//   opened <out dir> <tape>...   copies of tapes from before Recorder 1.22.0 with their Opened records written in
//   ids <tapes or folders> [--run FILE.run]... [--id N]...   no player account ID anywhere in the decoded bytes (format spec 5.14); counts only
//   scan-ids [--from <tape-or-run>]... <tape>...   scan unpacked tapes for SteamID64s or known IDs (text, CBOR, saves, bit-packed payloads)
var sw = Stopwatch.StartNew();
int rc;
try
{
    rc = args.Length switch
    {
        >= 1 when args[0] == "selftest" => SelfTest.Run(),
        >= 3 when args[0] == "vectors" && args[1] == "check" => Vectors.Check(args[2]),
        >= 3 when args[0] == "vectors" && args[1] == "gen" => Vectors.Gen(args[2]),
        >= 4 when args[0] == "size" => SizeMeasure.Run(args[1], args[2], args[3]),
        >= 2 when args[0] == "check" => TapeCheck.Run(args.Skip(1)),
        >= 2 when args[0] == "timing" => TimingCost.Run(args.Skip(1)),
        >= 4 when args[0] == "timing-stretch" => TimingStretch.Run(args[1], args[2], double.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture)),
        >= 2 when args[0] == "attention" => AttentionCost.Run(args.Skip(1)),
        >= 2 when args[0] == "measure" => Measure.Run(args.Skip(1)),
        >= 3 when args[0] == "opened" => OpenedConvert.Run(args[1], args.Skip(2)),
        >= 2 when args[0] == "ids" => IdsCheck.Run(args.Skip(1)),
        >= 2 when args[0] == "scan-ids" => IdScan.Run(args.Skip(1)),
        _ => Usage(),
    };
}
catch (Exception e)
{
    Console.WriteLine("FAIL: " + e);
    rc = 1;
}
Console.WriteLine($"({sw.ElapsedMilliseconds} ms)");
return rc;

static int Usage()
{
    Console.WriteLine("usage: selftest | vectors check <dir> | vectors gen <dir> | size <spgn> <saves dir> <out dir> | check <tape>... | timing <tape>... | attention <tape>... | scan-ids [--from <tape-or-run>]... <tape>...");
    return 2;
}
