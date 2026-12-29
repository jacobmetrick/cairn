using System.Text;
using Cairn.Tape;

static partial class SelfTest
{
    static int _fails, _checks;

    static void Ok(bool cond, string what)
    {
        _checks++;
        if (!cond) { _fails++; Console.WriteLine("FAIL " + what); }
    }

    public static int Run()
    {
        Crc();
        Cbor();
        ClaimedSizes();
        WriteRead();
        BigRecords();
        CrashDuringCut();
        CrashDuringTailAppend();
        TruncateEverywhere();
        FlipBytes();
        ResumeAndRepack();
        Branch();
        Rejects();
        Limits();
        WriterLimits();
        PlayerIds();
        Capabilities();
        PlayerNames();
        IdScanChecks();
        Console.WriteLine(_fails == 0 ? $"selftest: {_checks} checks OK" : $"selftest: {_fails} of {_checks} checks FAILED");
        return _fails == 0 ? 0 : 1;
    }

    static void Crc()
    {
        Ok(Crc32C.Compute(Encoding.ASCII.GetBytes("123456789")) == 0xE3069283, "CRC-32C check value");
        Ok(Crc32C.Compute(ReadOnlySpan<byte>.Empty) == 0, "CRC-32C of nothing");
    }

    static void Cbor()
    {
        // RFC 8949 appendix A, and what the format writes
        (string diag, string hex)[] known =
        {
            ("0", "00"), ("23", "17"), ("24", "1818"), ("1000000", "1a000f4240"), ("18446744073709551615", "1bffffffffffffffff"),
            ("-1", "20"), ("-1000", "3903e7"), ("-18446744073709551616", "3bffffffffffffffff"),
            ("h'01020304'", "4401020304"), ("\"IETF\"", "6449455446"), ("\"\\u00fc\"", "62c3bc"),
            ("[1, [2, 3], [4, 5]]", "8301820203820405"), ("{1: 2, 3: 4}", "a201020304"),
            ("[_ 1, [2, 3], [_ 4, 5]]", "9f018202039f0405ffff"), ("{_ \"a\": 1}", "bf616101ff"),
            ("1.5_3", "fb3ff8000000000000"), ("1.5_1", "f93e00"), ("100000.0_2", "fa47c35000"),
            ("false", "f4"), ("true", "f5"), ("null", "f6"), ("undefined", "f7"), ("simple(16)", "f0"), ("simple(255)", "f8ff"),
            ("24(h'6449455446')", "d818456449455446"), ("(_ h'0102')", "5f420102ff"),
        };
        foreach (var (diag, hex) in known)
        {
            var v = CborDiag.Parse(diag);
            Ok(Convert.ToHexString(v.Encode()).ToLowerInvariant() == hex, $"CBOR encode {diag}");
            var back = CborDecoder.DecodeOne(Convert.FromHexString(hex));
            Ok(Convert.ToHexString(back.Encode()).ToLowerInvariant() == hex, $"CBOR decode/encode {hex}");
            Ok(CborDiag.Parse(back.ToDiag()).SameAs(back), $"CBOR diag round trip {diag}");
        }
        // non-preferred heads are read (writers SHOULD, readers MUST NOT require)
        Ok(CborDecoder.DecodeOne(Convert.FromHexString("1b0000000000000001")).U == 1, "CBOR long head read");
        foreach (var bad in new[] { "", "18", "62c3", "a1", "9f01", "ff", "1c", "62c328", "5f01ff", "f818" })
        {
            bool threw = false;
            try { CborDecoder.DecodeOne(Convert.FromHexString(bad)); } catch (CborException) { threw = true; }
            Ok(threw, $"CBOR rejects malformed {bad}");
            threw = false;
            try { int p = 0, items = 100; CborDecoder.Skip(Convert.FromHexString(bad), ref p, ref items); if (p != bad.Length / 2) throw new CborException("short"); }
            catch (CborException) { threw = true; }
            Ok(threw, $"CBOR skip rejects malformed {bad}");
        }
        // deep nesting fails cleanly
        var deep = new byte[100000];
        Array.Fill(deep, (byte)0x81);
        bool deepThrew = false;
        try { CborDecoder.DecodeOne(deep); } catch (CborException) { deepThrew = true; }
        Ok(deepThrew, "CBOR depth limit");
    }

    // ---- a generated run --------------------------------------------------------------------------------------------

    static CborValue Header() => CborDiag.Parse(
        "{1: \"SELFTEST0001\", 2: \"v0.114.0\", 3: [], 5: {1: [\"CHARACTER.IRONCLAD\"], 2: 0, 3: 1, 4: [], 5: false, 6: 1}, " +
        "6: [\"cairn-recorder\", \"selftest\"], 101: \"a7b9a9c0\", 103: \"net:v0.114.0\", 140: 1, 141: [1, 2, 3, 4, 5, 7]}");

    /// <summary>A run: rooms of a checkpoint, a room entry and some actions and checksums, with a cut before each
    /// room's checkpoint. Returns the records with the record numbers before which the writer cuts.</summary>
    static List<(byte[] rec, bool cutBefore)> Run(int rooms, int seed, int saveBytes = 3000)
    {
        var rnd = new Random(seed);
        var list = new List<(byte[], bool)>();
        long n = 0;
        void Add(CborValue v, bool cut = false) { list.Add((v.Encode(), cut)); n++; }
        var save = new byte[saveBytes];
        Add(CborDiag.Parse("{0: 3, 2: 0, 5: 0, 6: 0, 7: \"\"}"));
        for (int room = 1; room <= rooms; room++)
        {
            // a save that changes a little each room, as the game's does
            for (int i = 0; i < 40; i++) save[rnd.Next(save.Length)] = (byte)rnd.Next(32, 127);
            long cp = n;
            Add(CborValue.NewMap().Set(0, (ulong)Kind.Checkpoint).Set(1, 1).Set(2, (ulong)room).Set(3, 0).Set(4, CborValue.Bin((byte[])save.Clone()))
                .Set(5, CborDiag.Parse($"{{1: {room * 10}, 2: {room * 3}, 3: {{1: [{room}, {room}]}}}}")), cut: room > 1);
            Add(CborValue.NewMap().Set(0, (ulong)Kind.Boundary).Set(2, BoundaryType.RoomEnter).Set(5, (ulong)room).Set(6, 0)
                .Set(7, room % 3 == 0 ? "RestSiteRoom" : "CombatRoom").Set(41, (ulong)cp));
            int actions = rnd.Next(1, 12);
            for (int a = 0; a < actions; a++)
            {
                var payload = new byte[rnd.Next(2, 30)];
                rnd.NextBytes(payload);
                Add(CborValue.NewMap().Set(0, (ulong)Kind.Action).Set(2, 5).Set(3, 1).Set(4, CborValue.Bin(payload)).Set(5, "NetPlayCardAction").Set(6, (ulong)(room * 100 + a)));
                Add(CborValue.NewMap().Set(0, (ulong)Kind.Checksum).Set(2, (ulong)a).Set(3, (ulong)rnd.Next()).Set(4, "after action"));
            }
        }
        Add(CborDiag.Parse("{0: 3, 2: 7, 5: 99, 6: 2, 7: \"\"}"));
        return list;
    }

    static void Write(TapeWriter w, List<(byte[] rec, bool cutBefore)> run, int from = 0, int to = int.MaxValue)
    {
        for (int i = from; i < Math.Min(to, run.Count); i++)
        {
            if (run[i].cutBefore) w.Cut();
            w.Append(run[i].rec);
        }
    }

    static bool SameRecords(Tape t, List<(byte[] rec, bool)> run, int count)
    {
        if (t.Records.Count != count) return false;
        for (int i = 0; i < count; i++)
            if (!t.Records[i].Bytes.AsSpan().SequenceEqual(run[i].rec) || t.Records[i].Number != i) return false;
        return true;
    }

    static bool IsPrefix(Tape t, List<(byte[] rec, bool)> run)
    {
        if (t.Records.Count > run.Count) return false;
        for (int i = 0; i < t.Records.Count; i++)
            if (!t.Records[i].Bytes.AsSpan().SequenceEqual(run[i].rec)) return false;
        return true;
    }

    /// <summary>Maps inside one another that each claim as many pairs as the data could hold: reading them makes room for what is there, not for what is claimed
    /// (a security review of the server, 2026-12-29: 2 MB took 1.5 GB).</summary>
    static void ClaimedSizes()
    {
        var data = new byte[2 << 20];
        for (int level = 0; level < 90; level++)
        {
            int at = level * 6;
            uint pairs = (uint)Math.Min(990_000, (data.Length - at - 5) / 2 - 10);
            data[at] = 0xBA; // a map with a 32-bit count, whose first key is 0
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(at + 1), pairs);
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        try { CborDecoder.DecodeOne(data, 1000); Ok(false, "claimed sizes: more items than allowed were read"); }
        catch (CborException) { }
        long took = GC.GetAllocatedBytesForCurrentThread() - before;
        Ok(took < 8 << 20, $"claimed sizes: {took / 1024} KB for a map of maps that holds nothing");
    }

    static void WriteRead()
    {
        var run = Run(30, 1);
        var s = new MemoryTapeStorage();
        using (var w = TapeWriter.Create(s, "a.cairn", Header()))
        {
            Write(w, run);
            var idx = w.Close(CborDiag.Parse("{1: 0, 2: 30, 3: 100, 4: 2}"));
            Ok(idx.RecordCount == run.Count, "writer index count");
        }
        var file = s.Read("a.cairn")!;
        var t = TapeReader.Read(file, s.Read("a.cairn.tail"));
        Ok(t.Status == TapeStatus.Closed && !t.Damaged && t.Problems.Count == 0, "closed tape reads clean: " + string.Join("; ", t.Problems));
        Ok(SameRecords(t, run, run.Count), "closed tape records");
        Ok(t.Index.Checkpoints.Count == 30 && t.Index.Rooms.Count == 30, "index lists 30 checkpoints and rooms");
        Ok(t.Index.Rooms.All(r => r.Checkpoint == r.Record - 1), "rooms point at their checkpoints");
        Ok(t.Index.ToCbor().SameAs(t.BuiltIndex.ToCbor()), "stored index equals built index");
        Ok(t.Chunks.Count(c => c.Kind == (byte)ChunkKind.Body) == 30, "one body chunk per room");
        var (h, ix) = TapeReader.ReadSummary(file);
        Ok(h.SameAs(Header()) && ix != null && ix.ToCbor().SameAs(t.Index.ToCbor()), "summary read without the body");
        // each checkpoint's index offset finds the checkpoint in its decoded segment
        foreach (var c in t.Index.Checkpoints)
        {
            var r = t.Records[(int)c.Record];
            Ok(r.Segment == c.Segment && r.Offset == c.Offset && r.Kind == Kind.Checkpoint, $"checkpoint {c.Record} located");
        }
        Ok(s.Read("a.cairn.tail") == null, "tail deleted on close");

        // FileTapeStorage also deletes .tail on close, and Repack cleans up any leftover .tail.
        string diskDir = Path.Combine(Path.GetTempPath(), "cairn-selftest-tail-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(diskDir);
            var fs = new FileTapeStorage(diskDir);
            using (var w = TapeWriter.Create(fs, "disk.cairn", Header()))
            {
                Write(w, run);
                Ok(File.Exists(Path.Combine(diskDir, "disk.cairn.tail")), "disk tail exists while in progress");
                w.Close(null);
            }
            Ok(!File.Exists(Path.Combine(diskDir, "disk.cairn.tail")), "disk tail deleted on close");
            fs.WriteAtomic("disk.cairn.tail", TapeFormat.Lead(TapeFormat.LeadFlagTailFile));
            TapeRepack.Repack(fs, "disk.cairn");
            Ok(!File.Exists(Path.Combine(diskDir, "disk.cairn.tail")), "repack deletes leftover disk tail");
            fs.Delete("missing.cairn.tail");
        }
        finally { try { Directory.Delete(diskDir, true); } catch (IOException) { } }
    }


    /// <summary>Records larger than the reader's decode buffer (incompressible, 70 KB to 1 MB), and a header that
    /// decodes to exactly its buffer: .NET's decoder says NeedMoreData when its output fills exactly with more pending,
    /// which the reader must treat as "more room" (found on real recorder tapes, 2026-12-11).</summary>
    static void BigRecords()
    {
        var rnd = new Random(7);
        foreach (int size in new[] { 70_000, 131_063, 200_000, 1_000_000 })
        {
            var s = new MemoryTapeStorage();
            var sent = new List<byte[]>();
            using (var w = TapeWriter.Create(s, "b.cairn", Header()))
            {
                for (int room = 0; room < 4; room++)
                {
                    w.Cut();
                    var b = new byte[size + room]; rnd.NextBytes(b);
                    var r = CborValue.NewMap().Set(0, (ulong)Kind.Checkpoint).Set(1, 1ul).Set(2, (ulong)room).Set(4, CborValue.Bin(b)).Encode();
                    sent.Add(r); w.Append(r);
                }
                w.Close(null);
            }
            var t = TapeReader.Read(s.Read("b.cairn")!);
            Ok(t.Problems.Count == 0 && t.Records.Count == sent.Count && t.Records.Select(r => r.Bytes).Zip(sent).All(p => p.First.AsSpan().SequenceEqual(p.Second)),
                $"{size}-byte records read back: " + string.Join("; ", t.Problems));
        }
        // A header whose decoded size is exactly the reader's first buffer (4 × the compressed size).
        for (int n = 0; n < 400; n++)
        {
            var h = CborValue.NewMap().Set(1, "S").Set(110, new string('x', 900 + n * 37));
            var payload = TapeFormat.HeaderPayload(h, out var hf);
            if (hf == 0) continue;
            var s = new MemoryTapeStorage();
            using (var w = TapeWriter.Create(s, "h.cairn", h)) w.Close(null);
            Ok(TapeReader.Read(s.Read("h.cairn")!).Header.SameAs(h), $"compressed header of {payload.Length} bytes reads back");
        }
    }
    /// <summary>A crash while the body chunk is being appended: the tape ends in part of the chunk, the tail still
    /// holds the chunk's records. Every record must come back, and the writer must resume.</summary>
    static void CrashDuringCut()
    {
        var run = Run(6, 2);
        int cutAt = run.FindLastIndex(r => r.cutBefore);
        var s = new MemoryTapeStorage();
        using (var w = TapeWriter.Create(s, "c.cairn", Header())) Write(w, run, 0, cutAt);
        var tapeBefore = s.Read("c.cairn")!;
        var tailBefore = s.Read("c.cairn.tail")!;
        // the chunk the cut appends
        using (var w = TapeWriter.Resume(s, "c.cairn")) w.Cut();
        var chunk = s.Read("c.cairn")!.AsSpan(tapeBefore.Length).ToArray();
        int bad = 0;
        for (int k = 0; k <= chunk.Length; k++)
        {
            var tape = tapeBefore.Concat(chunk.Take(k)).ToArray();
            var t = TapeReader.Read(tape, tailBefore);
            if (!SameRecords(t, run, cutAt) || t.Damaged) { bad++; continue; }
            var st = new MemoryTapeStorage();
            st.WriteAtomic("c.cairn", tape);
            st.WriteAtomic("c.cairn.tail", tailBefore);
            using (var w = TapeWriter.Resume(st, "c.cairn"))
            {
                Write(w, run, cutAt);
                w.Close(null);
            }
            var t2 = TapeReader.Read(st.Read("c.cairn")!);
            if (!SameRecords(t2, run, run.Count) || t2.Damaged || t2.Status != TapeStatus.Closed || st.Read("c.cairn.tail") != null) bad++;
        }
        Ok(bad == 0, $"crash during a cut: every record back and resumable at all {chunk.Length + 1} cut points ({bad} bad)");
    }

    /// <summary>A crash while a record is appended to the tail: at most that record is lost.</summary>
    static void CrashDuringTailAppend()
    {
        var run = Run(3, 3);
        int last = run.Count - 1;
        var s = new MemoryTapeStorage();
        using (var w = TapeWriter.Create(s, "d.cairn", Header())) Write(w, run, 0, last);
        var tape = s.Read("d.cairn")!;
        var tailBefore = s.Read("d.cairn.tail")!;
        var chunk = Chunk.Encode(ChunkKind.Tail, 0, (uint)last, run[last].rec);
        int bad = 0;
        for (int k = 0; k <= chunk.Length; k++)
        {
            var tail = tailBefore.Concat(chunk.Take(k)).ToArray();
            var t = TapeReader.Read(tape, tail);
            int want = k == chunk.Length ? run.Count : last;
            if (!SameRecords(t, run, want) || t.Damaged) bad++;
        }
        Ok(bad == 0, $"crash during a tail append: at most the last record lost at all {chunk.Length + 1} points ({bad} bad)");
    }

    /// <summary>Any truncation, tail or not: never an exception but a rejection, always a prefix of the records.</summary>
    static void TruncateEverywhere()
    {
        var run = Run(8, 4);
        var s = new MemoryTapeStorage();
        using (var w = TapeWriter.Create(s, "e.cairn", Header()))
        {
            Write(w, run, 0, run.Count - 5);
        }
        var tape = s.Read("e.cairn")!;
        var tail = s.Read("e.cairn.tail")!;
        int bad = 0, rejected = 0;
        int headerEnd = (int)TapeReader.Read(tape).Chunks[0].End;
        for (int k = 0; k <= tape.Length; k++)
        {
            try
            {
                var t = TapeReader.Read(tape.AsSpan(0, k).ToArray(), tail);
                if (!IsPrefix(t, run)) bad++;
            }
            catch (TapeFormatException) { rejected++; if (k >= headerEnd) bad++; }
            catch (Exception) { bad++; }
        }
        Ok(bad == 0 && rejected == headerEnd, $"tape truncated at every length: prefix or rejected before the header ends ({bad} bad)");
        bad = 0;
        for (int k = 0; k <= tail.Length; k++)
        {
            try { if (!IsPrefix(TapeReader.Read(tape, tail.AsSpan(0, k).ToArray()), run)) bad++; }
            catch (Exception) { bad++; }
        }
        Ok(bad == 0, $"tail truncated at every length: prefix ({bad} bad)");

        // a closed tape truncated anywhere
        var c = new MemoryTapeStorage();
        using (var w = TapeWriter.Create(c, "f.cairn", Header())) { Write(w, run); w.Close(null); }
        var closed = c.Read("f.cairn")!;
        bad = 0;
        for (int k = headerEnd; k < closed.Length; k++)
        {
            try
            {
                var t = TapeReader.Read(closed.AsSpan(0, k).ToArray());
                if (!IsPrefix(t, run) || t.Status != TapeStatus.InProgress) bad++;
            }
            catch (Exception) { bad++; }
        }
        Ok(bad == 0, $"closed tape truncated at every length: an in-progress prefix ({bad} bad)");
    }

    static void FlipBytes()
    {
        var run = Run(8, 5);
        var s = new MemoryTapeStorage();
        using (var w = TapeWriter.Create(s, "g.cairn", Header())) { Write(w, run); w.Close(null); }
        var file = s.Read("g.cairn")!;
        var rnd = new Random(7);
        int bad = 0, n = 3000;
        for (int i = 0; i < n; i++)
        {
            var f = (byte[])file.Clone();
            int flips = 1 + rnd.Next(3);
            for (int j = 0; j < flips; j++) f[rnd.Next(f.Length)] ^= (byte)(1 + rnd.Next(255));
            try
            {
                var t = TapeReader.Read(f);
                if (!IsPrefix(t, run)) bad++;
            }
            catch (TapeFormatException) { }
            catch (Exception e) { bad++; if (bad < 3) Console.WriteLine("  flip: " + e.GetType().Name + " " + e.Message); }
        }
        Ok(bad == 0, $"{n} damaged copies: no exception but a rejection, records always a prefix ({bad} bad)");
    }

    /// <summary>Tapes past each of <see cref="TapeLimits"/> (format spec 6.4): refused with the reader's own exception, in a moment
    /// and without the memory they ask for; just inside, they read.</summary>
    static void Limits()
    {
        byte[] h = Craft.Header(Header());
        byte seg = TapeFormat.ChunkFlagSegmentStart;
        byte[] Record(int bytes)
        {
            var head = CborValue.NewMap().Set(0, (ulong)Kind.Aux).Set(4, CborValue.Bin(new byte[70000])).Encode();
            var r = new byte[bytes];
            head.AsSpan(0, 9).CopyTo(r); // {0: 5, 4: h'…'} with a 4-byte length
            int data = bytes - 9;
            r[4] = 0x5A; r[5] = (byte)(data >> 24); r[6] = (byte)(data >> 16); r[7] = (byte)(data >> 8); r[8] = (byte)data;
            return r;
        }
        byte[] Items(int items) // {0: 5, 4: [0, 0, …]}: five items and the zeros
        {
            int n = items - 5;
            var r = new byte[9 + n];
            new byte[] { 0xA2, 0x00, 0x05, 0x04, 0x9A, (byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n }.CopyTo(r, 0);
            return r;
        }
        byte[] Deep(int levels) => new byte[] { 0xA2, 0x00, 0x05, 0x04 }.Concat(Enumerable.Repeat((byte)0x81, levels - 1)).Append((byte)0).ToArray();
        byte[] small = { 0xA1, 0x00, 0x05 };
        void Refused(string what, byte[] file, byte[] tail = null)
        {
            GC.Collect();
            long before = GC.GetTotalAllocatedBytes(true);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            string got = "read";
            try { TapeReader.Read(file, tail); }
            catch (TapeLimitException e) { got = e.Message; }
            catch (Exception e) { got = e.GetType().Name; }
            long mb = (GC.GetTotalAllocatedBytes(true) - before) >> 20;
            Ok(got.StartsWith("over the limit"), $"limit: {what}: {got}");
            Ok(sw.ElapsedMilliseconds < 5000 && mb < 900, $"limit: {what}: {sw.ElapsedMilliseconds} ms, {mb} MB allocated");
        }
        void Reads(string what, byte[] file, int records)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Tape t = null; string why = "";
            try { t = TapeReader.Read(file); } catch (Exception e) { why = e.Message; }
            Ok(t is { Damaged: false } && t.Records.Count == records && sw.ElapsedMilliseconds < 10000, $"limit: just inside: {what} ({sw.ElapsedMilliseconds} ms) {why}{t?.Problems.FirstOrDefault()}");
        }
        Refused("file", new byte[TapeLimits.FileBytes + 1]);
        Refused("tail", Craft.Tape(h), new byte[TapeLimits.FileBytes + 1]);
        var bigHeader = Craft.Brotli(new Craft.Part(new byte[] { 0xA1, 0x01, 0x5A, 0x10, 0, 0, 0 }), new Craft.Part(new byte[1 << 20], 256));
        Refused("header", Craft.Tape(Chunk.Encode(ChunkKind.Header, TapeFormat.ChunkFlagHeaderBrotli, 0, bigHeader)));
        Refused("header items", Craft.Tape(Chunk.Encode(ChunkKind.Header, 0, 0, Items(TapeLimits.RecordItems + 1))));
        Refused("body in one chunk", Craft.Tape(h, Craft.Body(0, seg, new Craft.Part(new byte[1 << 20], 1000))));
        Refused("body over many records", Craft.Tape(h, Craft.Body(0, seg, new Craft.Part(Record(TapeLimits.RecordBytes), 33))));
        Refused("one record", Craft.Tape(h, Craft.Body(0, seg, new Craft.Part(Record(TapeLimits.RecordBytes + 1)))));
        Reads("body", Craft.Tape(h, Craft.Body(0, seg, new Craft.Part(Record(TapeLimits.RecordBytes), 32))), 32);
        Refused("records", Craft.Tape(h, Craft.Body(0, seg, new Craft.Part(small, TapeLimits.Records + 1))));
        Refused("a record's items", Craft.Tape(h, Craft.Body(0, seg, new Craft.Part(Items(TapeLimits.RecordItems + 1)))));
        Refused("items", Craft.Tape(h, Craft.Body(0, seg, new Craft.Part(Items(TapeLimits.RecordItems), 11))));
        Reads("items", Craft.Tape(h, Craft.Body(0, seg, new Craft.Part(Items(TapeLimits.RecordItems), 10))), 10);
        Refused("depth", Craft.Tape(h, Craft.Body(0, seg, new Craft.Part(Deep(TapeLimits.Depth + 1)))));
        Reads("depth", Craft.Tape(h, Craft.Body(0, seg, new Craft.Part(Deep(TapeLimits.Depth)))), 1);
        Refused("chunks", Craft.Tape(Enumerable.Repeat(Chunk.Encode((ChunkKind)99, 0, 0, default), TapeLimits.Chunks).Prepend(h).ToArray()));
        Refused("segments", Craft.Tape(Enumerable.Range(0, TapeLimits.Segments + 1).Select(i => Craft.Body((uint)i, seg, new Craft.Part(small))).Prepend(h).ToArray()));
        var tail = TapeFormat.Lead(TapeFormat.LeadFlagTailFile).Concat(Chunk.Encode(ChunkKind.Tail, 0, 0, Items(TapeLimits.RecordItems + 1))).ToArray();
        Refused("a tail record's items", Craft.Tape(h), tail);
        // A tape that claims a resume at every other record, each back to the first checkpoint.
        var cp = CborDiag.Parse("{0: 20, 1: 1, 2: 1, 3: 0, 4: h'7b7d'}").Encode();
        var back = CborDiag.Parse("{0: 4, 42: 1, 43: 0}").Encode();
        Reads("resumes", Craft.Tape(h, Craft.Body(0, seg, new Craft.Part(cp), new Craft.Part(back, 140_000))), 140_001);
        // An index that names what is not there: the one built from the records is used.
        var lies = TapeReader.Read(Craft.Close(Craft.Tape(h, Craft.Body(0, seg, new Craft.Part(cp))), 1,
            CborDiag.Parse("{1: 1, 2: [[0, 0, 0]], 3: [[4000000000, 7, 0, 1, 1]], 4: [[9, 0, 0, 1, \"CombatRoom\", 77]]}").Encode()));
        Ok(lies.Damaged && lies.Index.Checkpoints.Single().Record == 0 && lies.Index.Rooms.Count == 0, "a lying index is not used");
        foreach (string odd in new[] { "{2: 5}", "{3: [[1]]}", "{4: [[1, 2, 3, 4, 5, 6]]}", "{1: \"x\"}", "{3: [[1, 99999999999999, 2, 3, 4]]}", "[1]" })
        {
            var file = Craft.Close(Craft.Tape(h), 0, CborDiag.Parse(odd).Encode());
            Ok(TapeReader.Read(file).Problems.Any(p => p.Damage), $"index {odd}: damage, the tape still reads");
            bool threw = false;
            try { TapeReader.ReadSummary(file); } catch (TapeFormatException) { threw = true; } catch (Exception e) { Ok(false, $"index {odd}: the summary threw {e.GetType().Name}"); }
            Ok(threw || odd.StartsWith("{4") || odd.StartsWith("{3: [[1, 9"), $"index {odd}: the summary refuses it");
        }
    }

    /// <summary>The writer stops where the reader would refuse, and what it wrote reads.</summary>
    static void WriterLimits()
    {
        var s = new MemoryTapeStorage();
        bool Refuses(TapeWriter w, CborValue record) { try { w.Append(record); return false; } catch (TapeLimitException) { return true; } }
        var zeros = CborValue.NewMap().Set(0, (ulong)Kind.Aux).Set(4, CborValue.Bin(new byte[3 << 20]));
        using (var w = TapeWriter.Create(s, "w.cairn", Header()))
        {
            Ok(Refuses(w, CborValue.NewMap().Set(0, (ulong)Kind.Aux).Set(4, CborValue.Bin(new byte[TapeLimits.RecordBytes]))), "writer: a record too large");
            int n = 0;
            while (n < 100 && !Refuses(w, zeros)) n++;
            Ok(n == TapeLimits.BodyBytes / zeros.Encode().Length, $"writer: stops at the body's limit ({n} records)");
            // The tail would have outgrown its limit long before: its records went to the body early.
            Ok(s.Read("w.cairn.tail").Length <= TapeLimits.FileBytes, "writer: the tail stays inside its limit");
            var t = TapeReader.Read(s.Read("w.cairn"), s.Read("w.cairn.tail"));
            Ok(!t.Damaged && t.Records.Count == n, $"writer: what it wrote reads ({t.Records.Count})");
        }
        // Incompressible: the file's limit comes first, and the tape still closes inside it.
        var rnd = new Random(5);
        using (var w = TapeWriter.Create(s, "x.cairn", Header()))
        {
            int n = 0;
            while (n < 100) { var b = new byte[1 << 20]; rnd.NextBytes(b); if (Refuses(w, CborValue.NewMap().Set(0, (ulong)Kind.Aux).Set(4, CborValue.Bin(b)))) break; w.Cut(); n++; }
            w.Close(null);
            var t = TapeReader.Read(s.Read("x.cairn"));
            Ok(n is > 1 and < 8 && t.Status == TapeStatus.Closed && !t.Damaged && t.Records.Count == n, $"writer: the file's limit ({n} MB)");
        }
    }

    static void ResumeAndRepack()
    {
        var run = Run(12, 6);
        var s = new MemoryTapeStorage();
        int quit = run.FindIndex(r => r.cutBefore) + 7; // inside room 2
        using (var w = TapeWriter.Create(s, "h.cairn", Header())) Write(w, run, 0, quit);
        // save and quit: the game resumes from room 2's checkpoint
        long cp = run.FindIndex(r => r.cutBefore);
        var session = CborValue.NewMap().Set(0, (ulong)Kind.Session).Set(2, 1765400000).Set(42, ResumeKind.Continue).Set(43, (ulong)cp);
        using (var w = TapeWriter.Resume(s, "h.cairn"))
        {
            w.Append(session);
            Write(w, run, (int)cp + 1); // the room again from its checkpoint, then the rest
            w.Close(CborDiag.Parse("{1: 0}"));
        }
        var t = TapeReader.Read(s.Read("h.cairn")!);
        Ok(!t.Damaged && t.Status == TapeStatus.Closed, "resumed tape reads clean: " + string.Join("; ", t.Problems));
        Ok(t.Index.Segments.Count == 2, "a resume starts a segment");
        int superseded = t.Records.Count(r => r.Superseded);
        Ok(superseded == quit - cp - 1, $"records after the checkpoint and before the session are superseded ({superseded})");
        var live = t.Records.Where(r => !r.Superseded && r.Kind != Kind.Session).Select(r => r.Bytes).ToList();
        Ok(live.Count == run.Count && live.Zip(run).All(p => p.First.AsSpan().SequenceEqual(p.Second.rec)), "live records are the run");
        Ok(t.Index.Rooms.Count == 12 && t.Index.Checkpoints.Count == 12, "superseded rooms leave the index");
        Ok(t.Index.Integrity.GetUInt(3) == (ulong)superseded && t.Index.Integrity.GetUInt(1) == 2, "integrity counts");

        var before = s.Read("h.cairn")!;
        Ok(s.Read("h.cairn.tail") == null, "resumed tape tail deleted on close");
        TapeRepack.Repack(s, "h.cairn");
        var after = s.Read("h.cairn")!;
        var r2 = TapeReader.Read(after);
        Ok(!r2.Damaged && r2.Index.Repacked && r2.Index.Segments.Count == 1, "repacked: one segment, flagged");
        Ok(r2.Records.Count == t.Records.Count && r2.Records.Zip(t.Records).All(p => p.First.Bytes.AsSpan().SequenceEqual(p.Second.Bytes) && p.First.Superseded == p.Second.Superseded),
            "repacked: same records, same superseded");
        Ok(after.Length < before.Length, $"repacked is smaller ({before.Length} -> {after.Length})");
        bool threw = false;
        try { TapeWriter.Resume(s, "h.cairn"); } catch (InvalidOperationException) { threw = true; }
        Ok(threw, "a closed tape is never resumed");

        // rollback to the first checkpoint, then a gap
        var s2 = new MemoryTapeStorage();
        using (var w = TapeWriter.Create(s2, "i.cairn", Header())) Write(w, run, 0, quit);
        using (var w = TapeWriter.Resume(s2, "i.cairn"))
        {
            w.Append(CborValue.NewMap().Set(0, (ulong)Kind.Session).Set(42, ResumeKind.Rollback).Set(43, 1));
            w.Append(CborValue.NewMap().Set(0, (ulong)Kind.Session).Set(42, ResumeKind.Gap));
            w.Append(CborDiag.Parse("{0: 20, 1: 0, 2: 9, 3: 0, 4: h'7b7d'}"));
        }
        var t3 = TapeReader.Read(s2.Read("i.cairn")!, s2.Read("i.cairn.tail"));
        Ok(t3.Status == TapeStatus.InProgress && !t3.Damaged, "rollback and gap tape reads");
        Ok(t3.Records.Count(r => r.Superseded) == quit - 2, "rollback supersedes everything after its checkpoint");
        Ok(t3.Index.Integrity.GetUInt(2) == 1 && t3.Index.Integrity.GetUInt(10) == 1 && t3.Index.Integrity.Get(6)!.IsTrue, "rollback and gap counted, gap marks incomplete");
        Ok(t3.Index.Checkpoints.Select(c => c.Floor).SequenceEqual(new long[] { 1, 9 }), "live checkpoints after rollback and gap");
    }

    /// <summary>A branched tape (format spec 5.11): a resumed tape's records copied up to a point after its Session, the
    /// header with key 121, then live records; numbers, superseded records and the source's hash kept.</summary>
    static void Branch()
    {
        var run = Run(8, 9);
        var s = new MemoryTapeStorage();
        int quit = run.FindIndex(r => r.cutBefore) + 5;
        long cp = run.FindIndex(r => r.cutBefore);
        using (var w = TapeWriter.Create(s, "src.cairn", Header())) Write(w, run, 0, quit);
        using (var w = TapeWriter.Resume(s, "src.cairn"))
        {
            w.Append(CborValue.NewMap().Set(0, (ulong)Kind.Session).Set(42, ResumeKind.Continue).Set(43, (ulong)cp));
            Write(w, run, (int)cp + 1);
            w.Close(CborDiag.Parse("{1: 1}"));
        }
        var src = TapeReader.Read(s.Read("src.cairn")!);
        long copyEnd = src.Records.Count - 6;
        var b = TapeBranch.Build(s.Read("src.cairn")!, s.Read("src.cairn.tail"), "src.cairn", copyEnd, "the player took over", 1797100000, "cairn-recorder", "selftest");
        Ok(b.Records.Count == copyEnd, "branch: records before the copy end copied");
        Ok(b.Info.SourceHash.AsSpan().SequenceEqual(src.Index.Sha256), "branch: the source's content hash is index key 5's");
        Ok(src.Header.Get(BranchInfo.HeaderKey) == null, "branch: the source's header is not changed");
        using (var w = TapeWriter.Create(s, "br.cairn", b.Header))
        {
            foreach (var r in b.Records) w.Append(r);
            w.Cut();
            w.Append(CborDiag.Parse("{0: 1, 2: 9, 3: 1, 5: \"NetPlayCardAction\", 6: 999}"));
            w.Append(CborDiag.Parse("{0: 3, 2: 7, 5: 99, 6: 2, 7: \"\"}"));
            w.Close(CborDiag.Parse("{1: 2}"));
        }
        var t = TapeReader.Read(s.Read("br.cairn")!);
        Ok(!t.Damaged && t.Status == TapeStatus.Closed, "branch reads clean: " + string.Join("; ", t.Problems));
        Ok(t.Records.Count == copyEnd + 2, "branch: copied records and the live ones");
        bool same = true;
        for (int i = 0; i < copyEnd; i++)
            same &= t.Records[i].Number == src.Records[i].Number && t.Records[i].Bytes.AsSpan().SequenceEqual(src.Records[i].Bytes) && t.Records[i].Superseded == src.Records[i].Superseded;
        Ok(same, "branch: copied records keep their bytes, numbers and superseded marks");
        Ok(t.Records.Count(r => r.Superseded) == src.Records.Count(r => r.Superseded), "branch: the source's superseded records stay superseded");
        var info = BranchInfo.Of(t.Header);
        Ok(info != null && info.Copied == copyEnd && info.SourceRecords == src.Records.Count && info.SourceName == "src.cairn"
            && info.Reason == "the player took over" && info.Unix == 1797100000 && info.RecorderVersion == "selftest", "branch: key 121 reads back");
        Ok(t.Header.GetText(1) == src.Header.GetText(1) && t.Header.Get(6)!.Items[1].Text == "selftest", "branch: the rest of the header is the source's");
        var bb = TapeBranch.Build(s.Read("br.cairn")!, null, "br.cairn", 3, "again", 1797100001);
        Ok(BranchInfo.Of(bb.Header)!.SourceName == "br.cairn" && bb.Header.Pairs.Count(p => p.Key.U == BranchInfo.HeaderKey) == 1, "branch of a branch: key 121 replaced");

        // Headbutt (34) with two cards clicked behind it (35, 36), gone on as 37; taken over before they ran.
        var q = new MemoryTapeStorage();
        using (var w = TapeWriter.Create(q, "q.cairn", Header()))
        {
            foreach (string r in new[] { "{0: 1, 2: 5, 3: 1, 5: \"NetPlayCardAction\", 6: 34}", "{0: 5, 2: \"action_resumed\", 3: 1, 8: 34}",
                "{0: 1, 2: 5, 3: 1, 5: \"NetPlayCardAction\", 6: 35}", "{0: 5, 2: \"action_cancelled\", 3: 1, 4: \"PlayCardAction\", 8: 36}",
                "{0: 1, 2: 5, 3: 1, 5: \"NetPlayCardAction\", 6: 38}", "{0: 10, 42: 3}", "{0: 1, 2: 5, 3: 1, 5: \"NetPlayCardAction\", 6: 3}" })
                w.Append(CborDiag.Parse(r.Replace("{0: 10,", $"{{0: {Kind.Session},")));
        }
        var left = TapeBranch.Build(q.Read("q.cairn")!, q.Read("q.cairn.tail"), "q.cairn", 2, "again", 1797100002);
        Ok(left.LeftBehind(38).SequenceEqual(new[] { (35ul, "PlayCardAction"), (36ul, "PlayCardAction") }), "branch: cards queued at the hand-off are left behind; a later one and another session's are not");
        Ok(left.LeftBehind(35).Count == 0, "branch: none left behind when nothing was queued");
    }

    static void Rejects()
    {
        var s = new MemoryTapeStorage();
        using (var w = TapeWriter.Create(s, "j.cairn", Header())) { }
        var file = s.Read("j.cairn")!;
        bool Rejected(byte[] f) { try { TapeReader.Read(f); return false; } catch (TapeFormatException) { return true; } }
        var m = (byte[])file.Clone(); m[0] = (byte)'X';
        Ok(Rejected(m), "wrong magic rejected");
        var v = (byte[])file.Clone(); v[5] = 1;
        Ok(Rejected(v), "major 1 rejected");
        Ok(Rejected(s.Read("j.cairn.tail")!), "a tail sidecar is not a tape");
        var minor = (byte[])file.Clone(); minor[6] = 9;
        Ok(!Rejected(minor), "a later minor is read");
        bool arg = false;
        using (var w = TapeWriter.Create(s, "k.cairn", Header()))
        {
            try { w.Append(CborDiag.Parse("[1, 2]")); } catch (ArgumentException) { arg = true; }
        }
        Ok(arg, "the writer refuses a record that is not a map with key 0");
    }

    static void IdScanChecks()
    {
        // Synthetic SteamID64s (not real accounts) and a custom non-Steam 64-bit ID.
        const ulong steam1 = IdScan.SteamFirst + 12345678UL;
        const ulong steam2 = IdScan.SteamFirst + 87654321UL;
        const ulong custom = 0x00001234_56789ABCUL;

        // 1. Clean stand-in tape has 0 hits.
        var s = new MemoryTapeStorage();
        using (var w = TapeWriter.Create(s, "clean.cairn", Header()))
        {
            w.Append(CborDiag.Parse("{0: 1, 3: 1, 5: h'0102030405060708090a'}"));
            w.Append(CborDiag.Parse("{0: 7, 2: \"Player 1 used potion\"}"));
            w.Append(CborValue.NewMap().Set(0, 20UL).Set(1, 0UL).Set(4, CborValue.Bin(Encoding.UTF8.GetBytes("{\"players\":[{\"net_id\":1},{\"net_id\":2}]}"))));
            w.Close(CborDiag.Parse("{1: 1}"));
        }
        var clean = TapeReader.Read(s.Read("clean.cairn")!);
        Ok(IdScan.Scan(clean, new[] { steam1, steam2, custom }).Hits.Count == 0, "idscan: stand-in tape is clean");

        // 2. Pack steam1 at every bit offset 0..7 in LSB-first little-endian (PacketWriter order) and MSB-first big-endian.
        static byte[] PackLsbLe(ulong value, int bitOffset)
        {
            var buf = new byte[12];
            var src = new byte[8];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(src, value);
            for (int bit = 0; bit < 64; bit++)
                if (((src[bit / 8] >> (bit % 8)) & 1) != 0)
                    buf[(bitOffset + bit) / 8] |= (byte)(1 << ((bitOffset + bit) % 8));
            return buf;
        }
        static byte[] PackMsbBe(ulong value, int bitOffset)
        {
            var buf = new byte[12];
            var src = new byte[8];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(src, value);
            for (int bit = 0; bit < 64; bit++)
                if (((src[bit / 8] >> (7 - (bit % 8))) & 1) != 0)
                    buf[(bitOffset + bit) / 8] |= (byte)(1 << (7 - ((bitOffset + bit) % 8)));
            return buf;
        }
        static byte[] Gzip(byte[] raw)
        {
            using var ms = new MemoryStream();
            using (var gz = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
                gz.Write(raw, 0, raw.Length);
            return ms.ToArray();
        }

        // 3. Tape with leaks in header uint/key, checksum text, JSON save, gzipped map_drawings, and bit-shifted packets.
        var h = Header();
        h.Set(142, steam1);
        h.Set(120, CborValue.NewMap().Set(steam2, CborValue.NewMap()));
        using (var w = TapeWriter.Create(s, "leaky.cairn", h))
        {
            w.Append(CborValue.NewMap().Set(0, 7UL).Set(2, $"Player {steam1} undid end turn"));
            string gzB64 = Convert.ToBase64String(Gzip(PackLsbLe(steam2, 3)));
            string saveJson = $"{{\"players\":[{{\"net_id\":{steam1}}}],\"map_drawings\":\"{gzB64}\"}}";
            w.Append(CborValue.NewMap().Set(0, 20UL).Set(1, 0UL).Set(4, CborValue.Bin(Encoding.UTF8.GetBytes(saveJson))));
            for (int bit = 0; bit < 8; bit++)
            {
                w.Append(CborValue.NewMap().Set(0, 1UL).Set(3, 1UL).Set(5, CborValue.Bin(PackLsbLe(steam1, bit))));
                w.Append(CborValue.NewMap().Set(0, 13UL).Set(2, 2UL).Set(4, CborValue.Bin(PackMsbBe(custom, bit))));
            }
            w.Close(CborDiag.Parse("{1: 1}"));
        }
        var leaky = TapeReader.Read(s.Read("leaky.cairn")!);
        var res = IdScan.Scan(leaky, new[] { custom });
        Ok(res.DistinctIds == 3, $"idscan: found all 3 distinct IDs (got {res.DistinctIds})");
        Ok(res.Hits.Any(x => x.Where == "header.142" && x.How == "uint"), "idscan: header uint");
        Ok(res.Hits.Any(x => x.Where == "header.120.<id>" && x.How == "key"), "idscan: header map key");
        Ok(res.Hits.Any(x => x.Where == "Checksum.2" && x.How == "text"), "idscan: checksum label text");
        Ok(res.Hits.Any(x => x.Where == "Checkpoint.4" && x.How == "utf8"), "idscan: save JSON UTF-8");
        Ok(res.Hits.Any(x => x.Where == "Checkpoint.4(gzip)" && x.How == "gzip-bits-le"), "idscan: gzipped save payload");
        Ok(res.Hits.Count(x => x.Where == "Action.5" && x.How == "bits-le") == 8, "idscan: LE bit-shifted offsets 0..7");
        Ok(res.Hits.Count(x => x.Where == "NetMessage.4" && x.How == "bits-be") == 8, "idscan: BE bit-shifted offsets 0..7");
    }
}
