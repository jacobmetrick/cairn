using System.Diagnostics;
using System.Globalization;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Runs;

namespace CairnPlayback;

/// <summary>
/// <c>--cairn-check-scene</c> (a test switch, with <c>--cairn-check-back</c>): the whole fight scene (<see cref="SceneLook"/>) noted at
/// each decision and compared after a Back to it by fight copy. What moves by itself is left out: the scene is given time to come
/// to rest, then looked at three times, and only what stayed the same counts, on both sides. <c>=now</c>: one look at once on each
/// side, at what lasts only (<see cref="SceneLook.TakeLasting"/>), as a player's Back would have to do it. Every difference is a row in
/// <c>checks/scene-TIME.tsv</c>, every Back a row in <c>checks/scene-backs-TIME.tsv</c>. A
/// difference is a divergence, but for effects passing by and the layout of a health bar; with <c>=now</c>, and where the game played to the target itself, it is
/// only reported.
/// </summary>
internal static class SceneCheck
{
    public const string Argument = "--cairn-check-scene";
    private static readonly string? Given = OS.GetCmdlineArgs().Concat(OS.GetCmdlineUserArgs()).FirstOrDefault(a => a == Argument || a.StartsWith(Argument + "=", StringComparison.Ordinal));
    public static bool On { get; } = Given != null;
    private static readonly bool Now = Given == Argument + "=now";

    /// <summary>A rest's length and the two further looks' distance, in frames.</summary>
    private const int Rest = 120, Apart = 13;

    private static readonly Dictionary<int, Dictionary<string, string>> Noted = new();
    private static string? _tape, _room, _stamp;
    private static double _tookMs, _lastingMs;
    private static int _lastingCount;

    private static async Task<Dictionary<string, string>> LookAsync(ReplayController rc)
    {
        if (!Now)
        {
            // The game itself can leave a card's glow as before the last thing that happened; both sides are drawn anew, at rest.
            for (int i = 0; i < Rest; i++)
            {
                if (i == Rest / 2) LastingLook.DrawGlows();
                await rc.NextFrameAsync();
            }
        }
        long t0 = Stopwatch.GetTimestamp();
        var look = SceneLook.Take();
        _tookMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
        t0 = Stopwatch.GetTimestamp();
        var lasting = SceneLook.TakeLasting();
        _lastingMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
        _lastingCount = lasting.Count;
        if (Now) return lasting;
        // What moves is marked, not dropped: a thing that moves on one side is then not taken for missing.
        for (int k = 0; k < 2; k++)
        {
            for (int i = 0; i < Apart + k * 4; i++) await rc.NextFrameAsync();
            var again = SceneLook.Take();
            foreach (string key in look.Keys.Union(again.Keys).ToList())
                if (look.GetValueOrDefault(key) != again.GetValueOrDefault(key)) look[key] = Moves;
        }
        return look;
    }

    private const string Moves = "(moves)";

    private static readonly System.Text.RegularExpressions.Regex Number = new(@"-?\d+(\.\d+)?");

    /// <summary>The same but for a rounding: a pixel or two of a place or size, a hundredth of anything else.</summary>
    private static bool Near(string key, string? a, string? b)
    {
        if (a == null || b == null || a.Length == 0 || a[0] != '(' || Number.Replace(a, "n") != Number.Replace(b, "n")) return false;
        var x = Number.Matches(a).Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToList();
        var y = Number.Matches(b).Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToList();
        // The game moves an intent a little by itself, the first time its creature's standing animation has played through.
        double least = key.EndsWith("/Intents|position", StringComparison.Ordinal) ? 15 : x.Concat(y).Max(Math.Abs) > 10 ? 1 : 0.011;
        return x.Zip(y).All(p => Math.Abs(p.First - p.Second) <= least);
    }

    /// <summary>A card in its place in the hand: what a fast replay leaves off it is put right elsewhere (<see cref="LeftoverCardVfx"/>).</summary>
    private static readonly System.Text.RegularExpressions.Regex InHand = new(@"/hand card(#\d+)?/card [A-Z_0-9]+\|(position|scale)$");

    /// <summary>Effects passing by, what bobs, the layout of labels and bars, and the ping button (it comes half a second of real time late).</summary>
    private static bool Passes(string key) => InHand.IsMatch(key) || new[] { "CombatVfxContainer/", "/HpBarContainer", "/IntentHolder|", "/CardVfxContainer/", "/CountContainer", "_blade.tscn/Trail", "/PingButton" }
        .Any(p => key.Contains(p, StringComparison.Ordinal));

    public static async Task NoteAsync(ReplayController rc, int record)
    {
        if (!On || !CombatManager.Instance.IsInProgress) return;
        string room = $"{rc.TapePath}|{RunManager.Instance.DebugOnlyGetState()?.TotalFloor}";
        if (room != _room) { Noted.Clear(); _room = room; _tape = rc.TapePath; }
        // Each copy taken at a decision is taken at rest, also one taken anew after a Back; copies in the middle of a move are what
        // the check without this switch makes.
        if (!Noted.ContainsKey(record)) Noted[record] = await LookAsync(rc);
        else if (!Now && !FightCopies.HasFight(record)) for (int i = 0; i < Rest; i++) await rc.NextFrameAsync();
    }

    public static async Task CompareAsync(ReplayController rc, int record, string path)
    {
        if (!On || _tape != rc.TapePath || !Noted.TryGetValue(record, out var was)) return;
        var now = await LookAsync(rc);
        var state = RunManager.Instance.DebugOnlyGetState();
        string where = string.Join("\t", Path.GetFileNameWithoutExtension(rc.TapePath), state?.TotalFloor,
            (state?.CurrentRoom as MegaCrit.Sts2.Core.Rooms.CombatRoom)?.Encounter.Id.Entry ?? "?", record);
        var rows = new List<string>();
        foreach (string key in was.Keys.Union(now.Keys).OrderBy(k => k, StringComparer.Ordinal))
        {
            string? a = was.GetValueOrDefault(key), b = now.GetValueOrDefault(key);
            if (a == b || a == Moves || b == Moves || Near(key, a, b)) continue;
            // A node that is gone or new is one row, not one for each of its properties and children.
            int bar = key.IndexOf('|');
            bool Missing(string node) => was.ContainsKey(node + "|there") != now.ContainsKey(node + "|there");
            string self = key[..bar];
            if (Missing(self) && (key[bar..] != "|there" || self.LastIndexOf('/') is > 0 and var up && Missing(self[..up]))) continue;
            rows.Add($"{where}\t{key}\t{a ?? "-"}\t{b ?? "-"}");
        }
        _stamp ??= DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        WorkDir.AppendLine($"checks/scene-backs-{_stamp}.tsv", string.Join("\t", where, path, was.Count,
            was.Values.Count(v => v == Moves), rows.Count, _tookMs.ToString("0.00", CultureInfo.InvariantCulture),
            _lastingCount, _lastingMs.ToString("0.00", CultureInfo.InvariantCulture)));
        // Where the game played to the target itself (a load, or on from an earlier copy), fast, what differs is its own doing.
        var wrong = Now || !path.EndsWith("fight-copy", StringComparison.Ordinal) ? new List<string>() : rows.Select(r => r.Split('\t')).Where(r => !Passes(r[4])).Select(r => $"{r[4]} is {r[6]}, was {r[5]}").ToList();
        if (wrong.Count > 0) rc.Divergences.Add(new Divergence(record, 0, "Back scene", string.Join("; ", wrong.Take(8)) + (wrong.Count > 8 ? $"; {wrong.Count - 8} more" : "")));
        foreach (string row in rows) WorkDir.AppendLine($"checks/scene-{_stamp}.tsv", row.Replace("\n", "\\n"));
    }
}
