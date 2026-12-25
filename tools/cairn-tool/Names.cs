using Cairn.Tape;

namespace CairnTool;

/// <summary>Names for the numbers of format/registry.md, for reading. A number with no name here prints as itself;
/// nothing in this file changes how a tape is read.</summary>
public static class Names
{
    static readonly Dictionary<long, string> Kinds = new()
    {
        [1] = "Action", [2] = "Choice", [3] = "Boundary", [4] = "Session", [5] = "Aux", [6] = "Fault", [7] = "Checksum",
        [8] = "RewardClaim", [9] = "ShopBuy", [10] = "RestOption", [12] = "PlayResolved", [13] = "NetMessage",
        [14] = "ModState", [15] = "ConsoleCommand", [16] = "ModChoice", [17] = "ConsoleResult", [19] = "Opened", [20] = "Checkpoint",
        [21] = "ChoiceReserved", [22] = "RewardSetBegun", [23] = "RunEnd",
    };

    public static string Kind(long k) => k < 0 ? "Malformed" : Kinds.TryGetValue(k, out var n) ? n : "Kind" + k;

    /// <summary>A kind from its name (any case, dashes and underscores ignored) or number; "malformed" is -1.</summary>
    public static long? ParseKind(string s)
    {
        if (long.TryParse(s, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n)) return n;
        s = s.Replace("-", "").Replace("_", "");
        if (s.Equals("malformed", StringComparison.OrdinalIgnoreCase)) return -1;
        foreach (var p in Kinds)
            if (p.Value.Equals(s, StringComparison.OrdinalIgnoreCase)) return p.Key;
        return null;
    }

    static Dictionary<ulong, string> Keys(params (ulong key, string name)[] k) => k.ToDictionary(p => p.key, p => p.name);

    static readonly Dictionary<long, Dictionary<ulong, string>> RecordKeys = new()
    {
        [1] = Keys((2, "typeId"), (3, "owner"), (4, "data"), (5, "type"), (6, "actionId")),
        [2] = Keys((2, "choiceId"), (3, "owner"), (4, "data"), (5, "choiceType"), (6, "eventPage")),
        [3] = Keys((2, "type"), (3, "runRng"), (4, "playerRng"), (5, "floor"), (6, "act"), (7, "room"), (8, "data"),
            (9, "anchor"), (10, "event"), (11, "restOptions"), (12, "anchors"), (30, "modStateDigest"), (41, "checkpoint")),
        [4] = Keys((2, "time"), (3, "runRng"), (4, "playerRng"), (10, "acts"), (20, "unlocks"), (30, "mods"),
            (32, "console"), (42, "resume"), (43, "from")),
        [5] = Keys((2, "type"), (3, "owner"), (4, "data"), (5, "index"), (6, "data2"), (7, "gold"), (8, "actionId"),
            (9, "hookId"), (10, "actionType")),
        [6] = Keys((2, "message")),
        [7] = Keys((2, "id"), (3, "value"), (4, "context"), (5, "fullState")),
        [8] = Keys((2, "setIndex"), (3, "type"), (4, "model"), (5, "upgraded"), (6, "skipped"), (7, "gold"),
            (8, "deckIndices"), (9, "owner"), (10, "setId"), (11, "position")),
        [9] = Keys((2, "entry"), (3, "slot"), (4, "model"), (5, "price"), (6, "upgraded"), (7, "deckIndices"), (8, "buyer")),
        [10] = Keys((2, "option"), (3, "deckIndices"), (4, "success"), (5, "player")),
        [12] = Keys((2, "cardIndex"), (3, "model")),
        [13] = Keys((2, "sender"), (3, "type"), (4, "data"), (5, "typeId"), (6, "deferred"), (7, "mod"), (8, "releasedBeforeRun")),
        [14] = Keys((2, "occasion"), (3, "saveEntries"), (4, "config"), (5, "reserved"), (6, "leftOut"), (7, "removed"), (8, "scannedMods")),
        [15] = Keys((2, "command"), (3, "args"), (4, "issuer"), (5, "actionId"), (6, "networked"), (7, "debugOnly")),
        [16] = Keys((2, "owner"), (5, "screen"), (6, "completionField"), (8, "result"), (9, "runRng"), (10, "outcome"), (11, "playerRng")),
        [17] = Keys((2, "success"), (3, "message"), (4, "encounterSeed"), (5, "exception")),
        [20] = Keys((1, "point"), (2, "floor"), (3, "encoding"), (4, "save"), (5, "counters"), (6, "playerCombat"),
            (7, "modState"), (8, "saveSchema")),
        [21] = Keys((1, "owner"), (2, "choiceId"), (3, "actionId"), (4, "resumeActionId")),
        [22] = Keys((1, "owner"), (2, "setId")),
    };

    static readonly Dictionary<ulong, string> AnyRecordKeys = Keys((22, "thinkMs"), (23, "sinceMs"), (24, "clockStart"),
        (25, "pausedMs"), (26, "unfocusedMs"), (27, "inputLag"), (28, "gameSpeed"), (33, "attention"), (34, "offers"));

    public static string? RecordKey(long kind, ulong key) =>
        RecordKeys.TryGetValue(kind, out var m) && m.TryGetValue(key, out var n) ? n : AnyRecordKeys.GetValueOrDefault(key);

    static readonly Dictionary<ulong, string> HeaderKeys = Keys((1, "seed"), (2, "gameVersion"), (3, "mods"), (5, "run"),
        (6, "recorder"), (8, "recordingStart"), (10, "multiplayer"), (100, "modelIdHash"), (101, "commit"),
        (103, "vocabulary"), (104, "lockedEpochs"), (105, "unseenEncounters"), (106, "firstRunProfile"),
        (110, "netIdTable"), (120, "unlocks"), (121, "branchedFrom"), (122, "build"), (130, "modBuilds"),
        (131, "unattributedPatches"), (133, "console"), (140, "schema"), (141, "capabilities"), (142, "localNetId"), (147, "playerName"),
        (143, "startsMidRun"), (145, "modConfig"));

    public static string? HeaderKey(ulong key) => HeaderKeys.GetValueOrDefault(key);

    static string? At(string[] names, ulong v) => v < (ulong)names.Length && names[v].Length > 0 ? names[v] : null;

    static readonly string[] BoundaryTypes = { "run-start", "room-enter", "room-exit", "act-enter", "combat-start", "combat-end", "turn-start", "run-end" };
    static readonly string[] Points = { "start/resume", "room-entry", "fight-end", "ancient-end" };
    static readonly string[] Resumes = { "continue", "rollback", "gap" };
    static readonly string[] RewardTypes = { "", "card", "gold", "potion", "relic", "card-removal", "special-card", "card-upgrade" };
    static readonly string[] ShopEntries = { "character-card", "colorless-card", "relic", "potion", "card-removal" };
    static readonly string[] Results = { "victory", "defeat", "abandoned" };
    static readonly string[] Capabilities = { "", "action-ids", "hook-ids", "choice-ids", "reward-set-ids", "checkpoints",
        "", "checksums", "full-dumps", "timing", "attention", "mod-state", "coop-seats", "openings", "stand-ins" };

    public static string Point(long p) => At(Points, (ulong)p) ?? p.ToString();
    public static string Result(ulong r) => At(Results, r) ?? r.ToString();
    /// <summary>A flag's name (registry 6); one this reader does not know (6 is free) by its number and the kind its number gives it (format spec 5.10).</summary>
    public static string Capability(ulong c) => At(Capabilities, c) is { } name && TapeCapabilities.IsKnown(c) ? name
        : $"{c} (unknown, {(TapeCapabilities.MustUnderstand(c) ? "must-understand" : "may-ignore")})";

    /// <summary>The name of an enum value at a record key, or null when the key is no enum or the value is unknown.</summary>
    public static string? Enum(long kind, ulong key, ulong value) => (kind, key) switch
    {
        (3, 2) => At(BoundaryTypes, value),
        (4, 42) => At(Resumes, value),
        (8, 3) => At(RewardTypes, value),
        (9, 2) => At(ShopEntries, value),
        (20, 1) => At(Points, value),
        _ => null,
    };
}
