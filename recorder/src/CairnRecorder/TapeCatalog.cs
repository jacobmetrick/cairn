using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cairn.Tape;

namespace CairnRecorder;

/// <summary>A run's identity (design 3.4): what a tape and a loaded save must share to be the same run.</summary>
internal sealed record RunKey(string Seed, long StartTime, string Character, int GameMode)
{
    public const int MaxStem = 50;

    /// <summary>
    /// The tape's file name stem, <c>SEED_CHARACTER_MODE_STARTTIME</c>: letters, digits and underscores only, at most
    /// <see cref="MaxStem"/> characters, so the name with a <c>_N</c> suffix, the extension and the tail's stays under
    /// ModStorage's 72. When it is too long the seed and character are shortened (the character's end first), never the
    /// mode and start time (1.13.1: a long character ID, such as a mod's <c>CHARACTER.HEXAGHOST-HEXAGHOST</c>, cut the
    /// start time off the end).
    /// </summary>
    public string Stem
    {
        get
        {
            string tail = Clean($"_{GameMode}_{StartTime}");
            string head = Clean($"{Seed}_{Character}");
            if (head.Length + tail.Length > MaxStem) head = head[..Math.Max(0, MaxStem - tail.Length)];
            return head + tail;
        }
    }

    /// <summary>The stem Cairn Recorder before 1.13.1 named tapes by (the whole name cut at 50 characters), so a resume
    /// still finds an in-progress tape it named.</summary>
    public string LegacyStem
    {
        get
        {
            string s = Clean($"{Seed}_{Character}_{GameMode}_{StartTime}");
            return s.Length > MaxStem ? s[..MaxStem] : s;
        }
    }

    private static string Clean(string raw) => new(raw.Select(c => char.IsLetterOrDigit(c) || c == '_' ? c : '_').ToArray());

    /// <summary>The key of a tape's header (keys 1, 5.1, 5.3, 5.9); null when the header lacks one of them.</summary>
    public static RunKey? FromHeader(CborValue header)
    {
        var seed = header.GetText(1);
        var p = header.Get(5);
        if (seed == null || p == null || !p.IsMap) return null;
        var chars = p.Get(1);
        string ch = chars is { IsArray: true, Items.Count: > 0 } && chars.Items[0].Type == CborType.Text ? chars.Items[0].Text : "";
        long start = p.GetInt(9) ?? -1;
        long mode = p.GetInt(3) ?? -1;
        return new RunKey(seed, start, ch, (int)mode);
    }
}

/// <summary>What the recorder writes when a run starts from a save (design 3.4's table, spec 5.6).</summary>
internal enum ResumeAction { NewTape, Continue, Rollback, Gap }

internal sealed record ResumePlan(ResumeAction Action, string? TapeName, long? Checkpoint, string Why);

/// <summary>
/// Finds the tapes of a run in the recorder's storage and decides how a session continues it. Pure (no game types):
/// it works on an <see cref="ITapeStorage"/> and a list of names, so it is unit-tested with Cairn.Tape's memory storage.
/// </summary>
internal static class TapeCatalog
{
    public const string Extension = ".cairn";

    /// <summary>Capability 13 (registry 6): every opening is an Opened record (Recorder 1.22.0 on).</summary>
    public const int OpenedCapability = 13;

    /// <summary>
    /// Compares a loaded save with the in-progress tapes of the same run (newest name first) and plans the session.
    /// A closed or damaged tape is never resumed (spec 3.3): the session starts a new, mid-run tape.
    /// <para><paramref name="asLoaded"/> turns a checkpoint's save into the JSON the game holds after loading it. The
    /// game's load is not a faithful round trip (v0.114.0: a map point saved without <c>can_modify</c> loads with it
    /// true), and the recorder sees the loaded save only as the game deserialized it, so both sides are compared after
    /// the same round trip. Null (unit tests): checkpoints are compared as written.</para>
    /// </summary>
    public static ResumePlan PlanResume(ITapeStorage storage, IEnumerable<string> names, RunKey key, string loadedSaveHash,
                                        Func<byte[], string>? asLoaded = null)
    {
        // The header decides (the key below); a name only narrows the search, by this Recorder's stem or an older one's.
        string stem = key.Stem, legacy = key.LegacyStem;
        foreach (var name in names.Where(n => (n.StartsWith(stem, StringComparison.Ordinal) || n.StartsWith(legacy, StringComparison.Ordinal))
                                              && n.EndsWith(Extension, StringComparison.Ordinal))
                     .OrderByDescending(n => n, StringComparer.Ordinal))
        {
            Tape tape;
            try { tape = TapeReader.Read(storage.Read(name), storage.Read(name + TapeFormat.TailSuffix)); }
            catch (TapeFormatException) { continue; }
            if (RunKey.FromHeader(tape.Header) != key) continue;
            if (tape.Status == TapeStatus.Closed) continue;
            // A branched tape (Take over, spec 5.11) is never resumed: its checkpoints are its source's, and the save the
            // game loads is the player's own run's, which the branch never wrote.
            if (BranchInfo.Of(tape.Header) != null) continue;
            // A tape from before the Opened record (1.22.0) cannot go on with it: its header promises nothing of the kind.
            if (!HasCapability(tape.Header, OpenedCapability))
                return new ResumePlan(ResumeAction.NewTape, null, null, $"{name} is from an older Cairn Recorder; a new tape starts mid-run");
            // Nor one from before the stand-ins (1.23.0, format spec 5.14): its records hold the players' real IDs.
            if (!PlayerNumbers.Promised(tape.Header))
                return new ResumePlan(ResumeAction.NewTape, null, null, $"{name} is from a Cairn Recorder before the players' stand-ins; a new tape starts mid-run");
            if (tape.Damaged) return new ResumePlan(ResumeAction.NewTape, null, null, $"{name} is damaged; a new tape starts mid-run");
            // Only the game's own saves can be loaded back: an event fight's start (point 4) is a save the game never
            // makes, so a save and quit inside that fight continues from the event's room entry (spec 5.6).
            var live = tape.BuiltIndex.Checkpoints.Where(c => c.Point != Records.PointEventFightStart).ToList();
            if (live.Count == 0) return new ResumePlan(ResumeAction.Gap, name, null, "the tape has no checkpoint");
            var last = live[^1];
            if (HashOf(tape, last.Record, asLoaded) == loadedSaveHash)
                return new ResumePlan(ResumeAction.Continue, name, last.Record, "the loaded save is the tape's last checkpoint");
            for (int i = live.Count - 2; i >= 0; i--)
                if (HashOf(tape, live[i].Record, asLoaded) == loadedSaveHash)
                    return new ResumePlan(ResumeAction.Rollback, name, live[i].Record, "the loaded save is an earlier checkpoint");
            return new ResumePlan(ResumeAction.Gap, name, null, "no checkpoint matches the loaded save");
        }
        return new ResumePlan(ResumeAction.NewTape, null, null, "no in-progress tape of this run");
    }

    private static bool HasCapability(CborValue header, int capability) =>
        header.Get(141) is { Type: CborType.Array } caps && caps.Items.Any(c => c.Type == CborType.UInt && c.U == (ulong)capability);

    private static string? HashOf(Tape tape, long record, Func<byte[], string>? asLoaded)
    {
        var r = tape.Records.FirstOrDefault(x => x.Number == record);
        if (r == null) return null;
        var save = r.Value.Get(4);
        if (save?.Type != CborType.Bytes) return null;
        if (asLoaded != null)
        {
            try { return SaveHash.Of(asLoaded(save.Bytes)); }
            catch (Exception) { /* a save this game cannot read is compared as written */ }
        }
        return SaveHash.Of(save.Bytes);
    }

    /// <summary>A free name for a new tape of this run: the stem, then <c>_2</c>, <c>_3</c>… when one is taken.</summary>
    public static string NewName(RunKey key, ICollection<string> existing)
    {
        string name = key.Stem + Extension;
        for (int i = 2; existing.Contains(name); i++) name = $"{key.Stem}_{i}{Extension}";
        return name;
    }

    /// <summary>A free name for a branched tape of this run (Take over): the stem, then <c>_take1</c>, <c>_take2</c>…</summary>
    public static string BranchName(RunKey key, ICollection<string> existing)
    {
        string name = "";
        for (int i = 1; i == 1 || existing.Contains(name); i++) name = $"{key.Stem}_take{i}{Extension}";
        return name;
    }
}

/// <summary>
/// The hash a resume compares saves by (design 3.4): SHA-256 of the save's JSON with the fields a load or a later
/// write changes left out (<c>save_time</c>, <c>num_reloads</c>), re-serialized compactly. The players' drawings on the map
/// too (1.21.1): no part of the run's state, and in co-op each machine writes them its own way, so a joiner's resume from the
/// host's save was taken for a gap. Nor the run's clock (1.21.2): a joiner's is often a second off the host's. Nor the
/// texts an event's choice is shown with in the run's history (1.22.1): each machine writes them for its own player alone. Keys are
/// sorted (1.22.2): a joiner gets the host's save over the net, which lists the relic pools in another order. Nor the platform
/// (1.22.5): over the net it arrives as <c>none</c>, where a Steam joiner's own save says <c>steam</c>.
/// </summary>
internal static class SaveHash
{
    private static readonly string[] Ignored = { "save_time", "num_reloads", "map_drawings", "run_time", "platform_type" };

    public static string Of(byte[] json) => Of(Encoding.UTF8.GetString(json));

    public static string Of(string json)
    {
        string canonical;
        try
        {
            var node = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { MaxDepth = 512 });
            if (node is JsonObject o)
            {
                foreach (var k in Ignored) o.Remove(k);
                RemoveAll(o["map_point_history"], "variables");
            }
            canonical = Sorted(node)?.ToJsonString() ?? "";
        }
        catch (JsonException)
        {
            canonical = json;
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    private static JsonNode? Sorted(JsonNode? node) => node switch
    {
        JsonObject o => new JsonObject(o.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, Sorted(p.Value)))),
        JsonArray a => new JsonArray(a.Select(Sorted).ToArray()),
        _ => node?.DeepClone(),
    };

    private static void RemoveAll(JsonNode? node, string key)
    {
        if (node is JsonArray list)
            foreach (var item in list) RemoveAll(item, key);
        if (node is not JsonObject o) return;
        o.Remove(key);
        foreach (var (_, value) in o) RemoveAll(value, key);
    }
}

/// <summary>
/// Spec 3.4: a closed tape whose repack did not happen (the game quit first) is repacked at the next launch. Runs on a
/// background thread; a tape that cannot be read or repacked is left as it is (just as valid).
/// </summary>
internal static class PendingRepacks
{
    public static int Run(ITapeStorage storage, IEnumerable<string> names, Action<string> log)
    {
        int done = 0;
        foreach (var name in names)
        {
            try
            {
                var file = storage.Read(name);
                if (file == null) continue;
                var (_, index) = TapeReader.ReadSummary(file);
                if (index == null || index.Repacked) continue;
                TapeRepack.Repack(storage, name);
                done++;
            }
            catch (Exception ex)
            {
                log($"Could not repack {name} (it stays as it is, just as valid): {ex.Message}");
            }
        }
        return done;
    }
}
