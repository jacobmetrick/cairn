using System.Globalization;
using CairnPlayback.Core;
using Godot;

namespace CairnPlayback;

/// <summary>
/// The UI check's <c>duringplay:COUNT[:SEED[:BUTTONS]]</c>: COUNT times, Play at one of several speeds (and as played, on
/// a timed tape), then after a random while Back, Back three times in a row, the previous or next turn, or this floor on the
/// strip pressed while the replay plays. BUTTONS (letters <c>b</c> Back, <c>t</c> Back three times, <c>p</c> previous turn,
/// <c>n</c> next turn, <c>f</c> floor, repeated for more of one; default <c>bbbtpnf</c>) says which. Half the presses wait for a step under way
/// (an animation, the enemies' turn, a room change), where a button that only works at a decision does nothing. After each:
/// the replay must wait, paused, at the decision the press asks for, stay there, and have no new divergence.
/// </summary>
internal static partial class UiCheck
{
    private static async Task<string?> DuringPlayAsync(string arg)
    {
        var bits = arg.Split(':');
        int count = int.Parse(bits[0], CultureInfo.InvariantCulture);
        var random = new Random(bits.Length > 1 ? int.Parse(bits[1], CultureInfo.InvariantCulture) : 1);
        string buttons = bits.Length > 2 ? bits[2] : "bbbtpnf";
        var problems = new List<string>();
        int running = 0, waiting = 0;
        for (int i = 0; i < count; i++)
        {
            if (ReplaySession.Current is not { } s) return "no replay";
            if (s.Controller is not { } rc || rc.Stuck != null) { problems.Add($"{i}: {(s.Controller == null ? "no replay runs" : "stuck: " + s.Controller.Stuck)}"); break; }
            // At the end: back into the tape by a seek, so there is something to play.
            if (rc.AtEnd)
            {
                int floor = s.Rooms.Where(r => r.Seekable).Select(r => r.Floor).OrderBy(_ => random.Next()).First();
                s.SeekTo(floor);
                await Frames(3);
                if (await SettledAsync() is { } noSeek) return noSeek;
                rc = s.Controller!;
            }
            double speed = new[] { 0.5, 2, 4, 16, 16, 16 }[random.Next(6)];
            bool tempo = s.HasTiming && random.Next(4) == 0;
            s.Speed = speed;
            int before = rc.Divergences.Count;
            if (tempo) s.ToggleRecordedTempo(); else Press(Find<Button>("CairnPlay"));
            await WaitAsync(() => s.Controller is not { AtEnd: false, Stuck: null }, random.Next(50, 4000) / 1000.0);
            bool wantRunning = random.Next(2) == 0;
            if (wantRunning) await WaitAsync(() => s.Controller is not { AtEnd: false, PausedAt: null, Stuck: null } ? s.Controller is null or { AtEnd: true } : true, 20);
            if (s.Controller is not { } now || now.AtEnd || now.Stuck != null) { if (s.Playing) s.Pause(); i--; if (s.Controller?.AtEnd != true) { problems.Add($"stuck while playing: {s.Controller?.Stuck}"); break; } continue; }

            char what = buttons[random.Next(buttons.Length)];
            bool ran = now.PausedAt == null;
            if (ran) running++; else waiting++;
            var at = now.PausedAt ?? now.Current;
            int floorNow = s.Floor;
            string where = $"{i}: '{what}' at {(ran ? "the running" : "the waiting")} step {at?.Number} (#{at?.Record.Index}, floor {floorNow}, {Screen()}), {(tempo ? "as played" : speed.ToString(CultureInfo.InvariantCulture) + "/s")}";
            int rows = StepBack.Backs.Count;
            var took = System.Diagnostics.Stopwatch.StartNew();
            string name = what switch { 'p' => "CairnPrevTurn", 'n' => "CairnNextTurn", 'f' => "CairnFloor" + floorNow, _ => "CairnBack" };
            bool lost = false;
            if (what == 'f') s.SeekTo(floorNow);
            else
            {
                ReplayOverlay.Refresh();
                for (int k = 0; k < (what == 't' ? 3 : 1); k++)
                {
                    // A disabled button takes no click. A turn button is off where there is no turn to go to.
                    if (Find<Button>(name) is { Disabled: false } b) Press(b);
                    else if (k == 0) lost = true;
                    await Frames(1);
                }
            }
            if (lost)
            {
                // Nothing to go to (no fight) is no failure; the same press with the replay waiting says which it was.
                bool noTurn = what is 'p' or 'n' && s.CurrentTurn == null;
                s.Pause();
                await Frames(3);
                string? hung = await SettledAsync();
                Write($"  {where}: {name} was off{(noTurn ? " (no fight)" : "")}");
                if (hung != null) { problems.Add($"{where}: {hung}"); break; }
                if (!noTurn && what is 'b' or 't') problems.Add($"{where}: the press did nothing ({name} was off)");
                continue;
            }
            await Frames(2);
            if (await SettledAsync() is { } late) { problems.Add($"{where}: {late}"); break; }
            double ms = took.Elapsed.TotalMilliseconds;
            var landed = s.Controller?.PausedAt;
            await Frames(20);
            string? bad = null;
            if (s.Playing) bad = "still playing";
            else if (s.Controller?.PausedAt != landed) bad = $"went on by itself from #{landed?.Record.Index} to #{s.Controller?.PausedAt?.Record.Index}";
            int after = s.Controller?.Divergences.Count ?? 0;
            if (after > 0 && after != before) bad = $"{after} divergence(s), first: {s.Controller!.Divergences[0]}";
            var made = StepBack.Backs.Skip(rows).ToList();
            if (what == 'f') { if (s.Floor != floorNow) bad ??= $"landed on floor {s.Floor}"; }
            // From an open choice a Back goes to its options, with no Back made when only the replay's own view was up.
            else if (made.Count == 0 && s.Controller?.AtOptions == true && what is 'b' or 't') { }
            else if (made.Count == 0 && !(s.Notice?.Contains("first decision") ?? false) && what != 'n') bad ??= "no Back was made";
            else if (made.Count > 0)
            {
                if (landed?.Record.Index != made[^1].Target && !(s.Controller?.AtEnd ?? false)) bad ??= $"at #{landed?.Record.Index}, the Back's target was #{made[^1].Target}";
                // From the decision on screen: the one the replay waited at, or the next after the step that ran.
                var full = s.WholeScript.Steps;
                int from = full.FirstOrDefault(x => x.Record.Index == made[0].From)?.Number ?? 0;
                if (at != null && from != 0 && (from < at.Number || from > at.Number + 1)) bad ??= $"went back from decision {from}, not from {at.Number}{(ran ? " or the next" : "")}";
            }
            Write($"  {where}: {string.Join(", ", made.Select(m => $"#{m.From} to #{m.Target} {m.Path} {m.Ms:0} ms"))}{(what == 'f' ? $"floor {s.Floor}" : "")}; waits at #{landed?.Record.Index} after {ms:0} ms{(bad != null ? " BAD: " + bad : "")}");
            if (bad != null) problems.Add($"{where}: {bad}");
            if (after > 0) break;
        }
        Write($"  during play: {running} press(es) while a step ran, {waiting} while it waited, {problems.Count} problem(s)");
        return problems.Count == 0 ? null : $"{problems.Count} problem(s), first: {problems[0]}";
    }
}
