#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cairn.Tape;
using TapeRecord = CairnPlayback.Core.TapeRecord;

namespace CairnPlayback.Core
{
    /// <summary>
    /// The whole of a tape looked at before it is kept (docs/SAFE-TO-OPEN.md section 3): Import reads it through the reader and its
    /// limits, checks every save in it and does all that Run History will do with it, so a tape that cannot be shown or
    /// replayed is refused at the import, with the reason, and never copied. Game-free.
    /// </summary>
    public static class TapeVet
    {
        /// <summary>Throws <see cref="InvalidDataException"/> with a plain reason, or returns the tape.</summary>
        public static PlaybackTape Require(byte[] file, byte[] tail, string path)
        {
            PlaybackTape tape;
            try { tape = PlaybackTape.Open(file, tail, path); }
            catch (TapeFormatException e) { throw new InvalidDataException(TapeText.Plain(e.Message)); }
            // A newer Recorder's tape (format spec 5.10): refused before anything else is tried on it, with the plain reason.
            if (ModBuildCheck.NewerTape(tape.Tape.Header) is { } newer) throw NewerTape(newer, ModBuildCheck.UnknownFlags(tape.Tape.Header));
            if (SavesProblem(tape) is string bad) throw new InvalidDataException(bad);
            try { TryAll(tape, file); }
            catch (Exception e) when (e is not OutOfMemoryException) { throw new InvalidDataException("the tape does not hold together: " + TapeText.Plain(e.Message), e); }
            return tape;
        }

        /// <summary>The key of a refusal's <c>Data</c> that holds the unknown capability flags, for the log (format spec 5.10).</summary>
        public const string FlagsKey = "CairnUnknownFlags";

        private static InvalidDataException NewerTape(UiText why, string flags)
        {
            var e = why.On(new InvalidDataException(why.English));
            e.Data[FlagsKey] = flags;
            return e;
        }

        /// <summary>The first save of the tape that must not be loaded, and why; null when all may.</summary>
        public static string SavesProblem(PlaybackTape tape, SaveCheck.Measured measured = null)
        {
            foreach (var r in tape.Tape.Records)
            {
                if (r.Kind == Kind.Checkpoint && r.Value.Get(4) is { Type: CborType.Bytes } save && (r.Value.GetUInt(3) ?? 0) == 0)
                {
                    if (SaveCheck.Problem(System.Text.Encoding.UTF8.GetString(save.Bytes), measured) is string why) return $"the save at record {r.Number} can't be loaded: {why}";
                }
                else if (r.Kind == Kind.RunEnd)
                    foreach (var (json, run) in RunEndJson(r.Value))
                        if ((run ? SaveCheck.Problem(json, measured) : SaveCheck.HistoryProblem(json, measured)) is string why) return $"the run's end at record {r.Number} can't be read: {why}";
            }
            return null;
        }

        private static IEnumerable<(string Json, bool Run)> RunEndJson(CborValue v)
        {
            if (TapeHistory.FinalSave(v) is string save) yield return (save, true);
            if (TapeHistory.HistoryEntry(v) is string entry) yield return (entry, false);
        }

        private static void TryAll(PlaybackTape tape, byte[] file)
        {
            TapeShelf.Fill(new TapeRow { Path = tape.Path ?? "", Source = "" }, tape.Tape.Header, TapeReader.ReadSummary(file).index, false);
            if (tape.Floors.Count == 0) return;
            var rooms = RoomStrip.Of(tape);
            TapeHistory.Of(tape, rooms);
            // The script, as a replay from the start and the turns of its fights read it.
            var records = tape.Tape.Records.Where(r => !r.Superseded).Select(TapeRecord.From).ToList();
            var first = tape.RoomCheckpoints.OrderBy(c => c.Record).First();
            var players = tape.Multiplayer ? SaveFacts.FromSaveJson(tape.Load(first).SaveJson).Players.Select(p => p.NetId).ToList() : null;
            FightTurns.Of(ReplayScript.Build(records, players, tape.Multiplayer ? tape.LocalNetId : null));
            if (tape.Tape.Header.GetText(110) is { Length: > 0 } table) NetIdTable.Parse(table);
            _ = new RecordedTime(tape.Tape.Header, tape.Tape.Records);
        }
    }
}
