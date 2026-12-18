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

    /// <summary>What the names of this run's tapes start with whatever start time they carry (a co-op joiner's own).</summary>
    public string StemAnyStart => Stem[..^Clean($"{StartTime}").Length];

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

internal sealed record ResumePlan(ResumeAction Action, string? TapeName, long? Checkpoint, string Why)
{
    /// <summary>The start time in the header of the tape to go on with (run params key 9); 0 for a new tape.</summary>
    public long TapeStart { get; init; }
}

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
    /// <para><paramref name="joinerRunTime"/>: this machine is a co-op joiner, and the loaded save's <c>run_time</c>. Every
    /// machine stamps a new run's start with its own clock and a continued run has the host's stamp, so a joiner's tape
    /// can carry another start time than the save (1.27.1). It is this run's when it already went on from a save with this
    /// start time, else when <see cref="SameRunOtherStart"/> says so of the checkpoint the save matches. Null for the host and
    /// single player, whose start time is always the save's.</para>
    /// </summary>
    public static ResumePlan PlanResume(ITapeStorage storage, IEnumerable<string> names, RunKey key, string loadedSaveHash,
                                        Func<byte[], string>? asLoaded = null, long? joinerRunTime = null)
    {
        var all = names as ICollection<string> ?? names.ToList();
        // The header decides (the key below); a name only narrows the search, by this Recorder's stem or an older one's.
        string stem = key.Stem, legacy = key.LegacyStem;
        foreach (var name in all.Where(n => (n.StartsWith(stem, StringComparison.Ordinal) || n.StartsWith(legacy, StringComparison.Ordinal))
                                              && n.EndsWith(Extension, StringComparison.Ordinal))
                     .OrderByDescending(n => n, StringComparer.Ordinal))
        {
            Tape tape;
            try { tape = TapeReader.Read(storage.Read(name), storage.Read(name + TapeFormat.TailSuffix)); }
            catch (TapeFormatException) { continue; }
            if (RunKey.FromHeader(tape.Header) != key) continue;
            if (!MayGoOn(tape)) continue;
            // A tape from before the Opened record (1.22.0) cannot go on with it: its header promises nothing of the kind.
            if (!HasCapability(tape.Header, OpenedCapability))
                return new ResumePlan(ResumeAction.NewTape, null, null, $"{name} is from an older Cairn Recorder; a new tape starts mid-run");
            // Nor one from before the stand-ins (1.23.0, format spec 5.14): its records hold the players' real IDs.
            if (!PlayerNumbers.Promised(tape.Header))
                return new ResumePlan(ResumeAction.NewTape, null, null, $"{name} is from a Cairn Recorder before the players' stand-ins; a new tape starts mid-run");
            if (tape.Damaged) return new ResumePlan(ResumeAction.NewTape, null, null, $"{name} is damaged; a new tape starts mid-run");
            return PlanIn(name, tape, loadedSaveHash, asLoaded);
        }
        return (joinerRunTime is { } runTime ? PlanOtherStart(storage, all, key, loadedSaveHash, asLoaded, runTime) : null)
               ?? new ResumePlan(ResumeAction.NewTape, null, null, "no in-progress tape of this run");
    }

    /// <summary>A joiner's tapes whose header has another start time than the host's save; null when none is this run's for sure.</summary>
    private static ResumePlan? PlanOtherStart(ITapeStorage storage, IEnumerable<string> names, RunKey key, string loadedSaveHash,
                                              Func<byte[], string>? asLoaded, long runTime)
    {
        var first = new List<ResumePlan>();
        foreach (var name in names.Where(n => n.StartsWith(key.StemAnyStart, StringComparison.Ordinal) && n.EndsWith(Extension, StringComparison.Ordinal))
                     .OrderByDescending(n => n, StringComparer.Ordinal))
        {
            Tape tape;
            try { tape = TapeReader.Read(storage.Read(name), storage.Read(name + TapeFormat.TailSuffix)); }
            catch (TapeFormatException) { continue; }
            if (RunKey.FromHeader(tape.Header) is not { } own || own.StartTime == key.StartTime || own with { StartTime = key.StartTime } != key) continue;
            if (!MayGoOn(tape) || tape.Damaged || !HasCapability(tape.Header, OpenedCapability) || !PlayerNumbers.Promised(tape.Header)) continue;
            // It went on from this run's save before: the checkpoint written there has the host's start time.
            if (tape.BuiltIndex.Checkpoints.Any(c => c.Point == Records.PointStart && Clocks(SaveOf(tape, c.Record)).Start == key.StartTime))
                return PlanIn(name, tape, loadedSaveHash, asLoaded);
            var plan = PlanIn(name, tape, loadedSaveHash, asLoaded);
            if (plan.Checkpoint is not { } cp || Clocks(SaveOf(tape, cp)).Run is not { } ownRunTime) continue;
            if (SameRunOtherStart(key.StartTime - own.StartTime, runTime, ownRunTime))
                first.Add(plan with { Why = $"{plan.Why}; its start time is this machine's, {Math.Abs(key.StartTime - own.StartTime)} s from the host's" });
        }
        // Two tapes that fit: nothing tells which run it is.
        return first.Count switch
        {
            0 => null,
            1 => first[0],
            _ => new ResumePlan(ResumeAction.NewTape, null, null, $"{first.Count} in-progress tapes fit the loaded save and none has its start time"),
        };
    }

    /// <summary>Start times this near are one run's: another run of the seed takes a new lobby first.</summary>
    public const int NearStart = 10;

    /// <summary>How far apart two machines' run timers are at the same save, in seconds, at most.</summary>
    public const int NearRunTime = 10;

    /// <summary>Below this run time two runs of a seed can have the same save at the same time (a quit at Neow).</summary>
    public const int TellingRunTime = 120;

    /// <summary>
    /// Whether a joiner's tape holding the loaded save's very state is of the same run though its start time is
    /// <paramref name="apart"/> seconds off the host's. Near stamps: yes. Further apart (a clock that is wrong), the run timers
    /// decide, which no clock setting moves: far enough into the run to tell, and the same on both machines.
    /// </summary>
    public static bool SameRunOtherStart(long apart, long hostRunTime, long ownRunTime) =>
        Math.Abs(hostRunTime - ownRunTime) <= NearRunTime && (Math.Abs(apart) <= NearStart || Math.Min(hostRunTime, ownRunTime) >= TellingRunTime);

    /// <summary>A save's <c>start_time</c> and <c>run_time</c>, null where it has none.</summary>
    public static (long? Start, long? Run) Clocks(byte[]? json)
    {
        if (json == null) return (null, null);
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 512 });
            long? Of(string key) => doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(key, out var v)
                                    && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long n) ? n : null;
            return (Of("start_time"), Of("run_time"));
        }
        catch (JsonException) { return (null, null); }
    }

    /// <summary>A closed tape is never resumed, nor a branched one (Take over, spec 5.11): its checkpoints are its source's, and
    /// the save the game loads is the player's own run's, which the branch never wrote.</summary>
    private static bool MayGoOn(Tape tape) => tape.Status != TapeStatus.Closed && BranchInfo.Of(tape.Header) == null;

    /// <summary>How the session goes on in this tape of the run: by the checkpoint the loaded save is.</summary>
    private static ResumePlan PlanIn(string name, Tape tape, string loadedSaveHash, Func<byte[], string>? asLoaded)
    {
        ResumePlan Plan(ResumeAction action, long? checkpoint, string why) =>
            new(action, name, checkpoint, why) { TapeStart = RunKey.FromHeader(tape.Header)?.StartTime ?? 0 };
        // Only the game's own saves can be loaded back: an event fight's start (point 4) is a save the game never
        // makes, so a save and quit inside that fight continues from the event's room entry (spec 5.6).
        var live = tape.BuiltIndex.Checkpoints.Where(c => c.Point != Records.PointEventFightStart).ToList();
        if (live.Count == 0) return Plan(ResumeAction.Gap, null, "the tape has no checkpoint");
        var last = live[^1];
        if (HashOf(tape, last.Record, asLoaded) == loadedSaveHash)
            return Plan(ResumeAction.Continue, last.Record, "the loaded save is the tape's last checkpoint");
        for (int i = live.Count - 2; i >= 0; i--)
            if (HashOf(tape, live[i].Record, asLoaded) == loadedSaveHash)
                return Plan(ResumeAction.Rollback, live[i].Record, "the loaded save is an earlier checkpoint");
        return Plan(ResumeAction.Gap, null, "no checkpoint matches the loaded save");
    }

    private static bool HasCapability(CborValue header, int capability) =>
        header.Get(141) is { Type: CborType.Array } caps && caps.Items.Any(c => c.Type == CborType.UInt && c.U == (ulong)capability);

    private static byte[]? SaveOf(Tape tape, long record) =>
        tape.Records.FirstOrDefault(x => x.Number == record)?.Value.Get(4) is { Type: CborType.Bytes } save ? save.Bytes : null;

    private static string? HashOf(Tape tape, long record, Func<byte[], string>? asLoaded)
    {
        if (SaveOf(tape, record) is not { } save) return null;
        if (asLoaded != null)
        {
            try { return SaveHash.Of(asLoaded(save)); }
            catch (Exception) { /* a save this game cannot read is compared as written */ }
        }
        return SaveHash.Of(save);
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
/// (1.22.5): over the net it arrives as <c>none</c>, where a Steam joiner's own save says <c>steam</c>. Nor the run's start time
/// (1.27.1): a joiner's own stamp until it goes on from the host's save; which run a tape is of is decided apart (<see cref="TapeCatalog.PlanResume"/>).
/// </summary>
internal static class SaveHash
{
    private static readonly string[] Ignored = { "save_time", "num_reloads", "map_drawings", "run_time", "platform_type", "start_time" };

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
