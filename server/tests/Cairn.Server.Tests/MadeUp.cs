using System.Text;
using System.Text.Json;
using Cairn.Tape;

namespace Cairn.Server.Tests;

/// <summary>Tapes and run files of runs nobody played.</summary>
internal sealed record MadeUp
{
    public const long Noon = 1_765_454_400; // 2025-12-11 12:00 UTC

    public string Seed { get; init; } = "SEED1";
    public long Start { get; init; } = Noon;
    public string[] Characters { get; init; } = ["CHARACTER.IRONCLAD"];
    public int Ascension { get; init; } = 5;
    /// <summary>Net IDs of the players. The recording one is at <see cref="Seat"/>.</summary>
    public ulong[] Players { get; init; } = [1];
    public int Seat { get; init; } = 1;
    public string[] Acts { get; init; } = ["ACT.OVERGROWTH"];
    /// <summary>Makes another recording of the same run.</summary>
    public int Variant { get; init; }
    public string Game { get; init; } = "v0.115.0";
    public long Mode { get; init; } = 1;
    public int Floor { get; init; } = 48;
    public long[] Capabilities { get; init; } = [1, 2, 3, 4, 5, 7, 14];

    /// <summary>A co-op run of Ironclad and Silent, seen from one seat.</summary>
    public static MadeUp Coop(int seat, long start = Noon) => new() { Characters = ["CHARACTER.IRONCLAD", "CHARACTER.SILENT"], Players = [1, 2], Seat = seat, Start = start, Variant = seat };

    private static CborValue Texts(IEnumerable<string> texts) => CborValue.Arr(texts.Select(CborValue.Str).ToArray());

    private CborValue Header()
    {
        var run = CborValue.NewMap().Set(1, Texts(Characters)).Set(2, (ulong)Ascension).Set(3, (ulong)Mode).Set(4, Texts([])).Set(6, (ulong)Characters.Length).Set(9, (ulong)Start).Set(10, Texts(Acts));
        var players = CborValue.NewMap();
        foreach (ulong id in Players) players.Set(id, CborValue.NewMap());
        return CborValue.NewMap().Set(1, Seed).Set(2, Game).Set(3, CborValue.Arr()).Set(5, run).Set(6, Texts(["cairn-recorder", "1.30.0"])).Set(8, (ulong)Start)
            .Set(10, CborValue.Bool(Characters.Length > 1)).Set(120, players).Set(140, 1UL).Set(141, CborValue.Arr(Capabilities.Select(c => CborValue.UInt((ulong)c)).ToArray())).Set(142, Players[Seat - 1]);
    }

    public byte[] Tape(bool closed = true, bool recompressed = false)
    {
        var storage = new MemoryTapeStorage();
        using (var writer = TapeWriter.Create(storage, "a", Header())) Finish(writer, closed);
        return recompressed ? TapeRepack.Repack(storage.Read("a")) : storage.Read("a");
    }

    /// <summary>The run taken over from this one's tape, some time later.</summary>
    public byte[] Branch(byte[] source, string sourceName, int variant = 1, byte[]? otherHash = null)
    {
        var header = TapeReader.Read(source).Header;
        header.Set(BranchInfo.HeaderKey, new BranchInfo { SourceName = sourceName, SourceHash = otherHash ?? TapeReader.ReadSummary(source).index.Sha256, Copied = 1, SourceRecords = 2, Reason = "the player took over", Unix = Start + 100_000 + variant, RecorderName = "cairn-recorder", RecorderVersion = "1.30.0" }.ToCbor());
        var storage = new MemoryTapeStorage();
        using (var writer = TapeWriter.Create(storage, "a", header)) (this with { Variant = 1000 + variant }).Finish(writer, true);
        return storage.Read("a");
    }

    private void Finish(TapeWriter writer, bool closed)
    {
        writer.Append(CborDiag.Parse("{0: 3, 2: 0, 5: 0, 6: 0, 7: \"\"}"));
        // Enough that compressing it again makes other bytes.
        for (int i = 0; i < 40; i++) writer.Append(CborDiag.Parse($"{{0: 7, 2: {i}, 3: {Variant * 1000 + i}, 4: \"finished action {i} of variant {Variant} of {Seed} at {Start}\"}}"));
        if (closed) writer.Close(CborDiag.Parse($"{{1: 0, 2: {Floor}, 3: 1234, 4: 2}}"));
    }

    /// <param name="note">Makes other bytes of the same history, as the mod does when it writes one again.</param>
    public byte[] RunFile(string note = "", bool win = true) => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new Dictionary<string, object>
    {
        ["schema_version"] = 9, ["platform_type"] = "steam", ["game_mode"] = "standard", ["is_custom_game"] = false, ["win"] = win, ["seed"] = Seed, ["start_time"] = Start, ["run_time"] = 2712.5, ["ascension"] = Ascension,
        ["build_id"] = Game, ["was_abandoned"] = false, ["acts"] = Acts, ["modifiers"] = Array.Empty<object>(), ["note"] = note,
        ["players"] = Characters.Select((c, i) => new Dictionary<string, object> { ["id"] = 76561190000000000UL + (ulong)i, ["character"] = c }),
        ["map_point_history"] = new[] { new int[17], new int[16], new int[15] },
    }));
}
