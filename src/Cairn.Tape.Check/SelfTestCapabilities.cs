using Cairn.Tape;

static partial class SelfTest
{
    /// <summary>Capability flags (format spec 5.10): the reader reads a tape with flags it does not know, and
    /// <see cref="TapeCapabilities"/> sorts the unknown ones by kind, from their number.</summary>
    static void Capabilities()
    {
        CborValue With(string caps) => Header().Set(141, CborDiag.Parse(caps));
        IReadOnlyList<ulong> Must(string caps) => TapeCapabilities.UnknownMustUnderstand(With(caps));
        IReadOnlyList<ulong> May(string caps) => TapeCapabilities.UnknownMayIgnore(With(caps));

        Ok(Must("[1, 2, 3, 4, 5, 7, 8, 9, 10, 11, 12, 13, 14]").Count == 0 && May("[1, 2, 3, 4, 5, 7, 8, 9, 10, 11, 12, 13, 14]").Count == 0,
            "capabilities: the first release's flags are all known");
        Ok(Must("[1, 13, 15]").SequenceEqual(new ulong[] { 15 }) && May("[1, 13, 15]").Count == 0, "capabilities: unknown 15 is must-understand");
        Ok(Must("[1, 13, 150]").Count == 0 && May("[1, 13, 150]").SequenceEqual(new ulong[] { 150 }), "capabilities: unknown 150 is may-ignore");
        Ok(Must("[99, 100]").SequenceEqual(new ulong[] { 99 }) && May("[99, 100]").SequenceEqual(new ulong[] { 100 }), "capabilities: 99 must, 100 may");
        Ok(Must("[6]").SequenceEqual(new ulong[] { 6 }), "capabilities: freed 6 is unknown, so must-understand");
        Ok(Must("[0]").SequenceEqual(new ulong[] { 0 }), "capabilities: 0 is unknown, so must-understand");
        Ok(Must("[40, 20, 40, 1000, 18446744073709551615]").SequenceEqual(new ulong[] { 20, 40 })
            && May("[40, 20, 40, 1000, 18446744073709551615]").SequenceEqual(new ulong[] { 1000, 18446744073709551615 }),
            "capabilities: sorted, each once, any size");
        Ok(Must("[\"x\", -1, 1.5_3, [16], 13]").Count == 0, "capabilities: an entry that is not an unsigned integer is no flag");
        Ok(Must("{1: 2}").Count == 0 && TapeCapabilities.Of(CborValue.NewMap()).Count == 0 && TapeCapabilities.Of(null).Count == 0,
            "capabilities: no array, no flags");
        Ok(TapeCapabilities.Has(With("[9, 14]"), 14) && !TapeCapabilities.Has(With("[9]"), 14), "capabilities: Has");

        // The reader itself reads such tapes (6.3): refusing is a replayer's call, and tools still list them.
        foreach (var caps in new[] { "[1, 13, 15]", "[1, 13, 150]" })
        {
            var s = new MemoryTapeStorage();
            using (var w = TapeWriter.Create(s, "c.cairn", With(caps))) { w.Append(CborDiag.Parse("{0: 1, 1: 1}")); w.Close(CborValue.NewMap()); }
            bool read;
            try { read = TapeCapabilities.Of(TapeReader.Read(s.Read("c.cairn")!).Header).SequenceEqual(TapeCapabilities.Of(With(caps))); }
            catch (TapeFormatException) { read = false; }
            Ok(read, $"capabilities: a tape promising {caps} reads, its flags intact");
        }
    }
}
