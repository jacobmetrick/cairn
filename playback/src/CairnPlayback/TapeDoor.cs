using System.Text.Json;
using System.Text.Json.Nodes;
using CairnPlayback.Core;
using Godot;
using MegaCrit.Sts2.Core.Saves;

namespace CairnPlayback;

/// <summary>
/// The way in for Cairn's other mods (Cairn History), which find it by name, as neither mod needs the other (docs/TAPE-DOOR.md). Only types that every mod
/// knows, called on the game's thread. What it is asked for and why something can't be is told in the player's language.
/// <para><b>Released mods call this:</b> keep the names, the types and what they mean. Something new raises <see cref="Version"/>.</para>
/// </summary>
public static class TapeDoor
{
    /// <summary>0: this Playback does not run on this game.</summary>
    public static int Version => ModEntry.Enabled ? 1 : 0;

    /// <summary>
    /// All runs with a tape, as Run History has them, read again now: <c>[{"run":"1765400000.run","start":1765400000,"seed":"…","run_file":true,"branch":null,"in_progress":false,
    /// "tapes":[{"tape":"mod_data/…","player":"1","size":44000,"own":false}]}]</c>. <c>run</c> is the game's file, or a name of Playback's own when there is
    /// none. <c>branch</c>: when it was taken over from another tape (Unix seconds). <c>player</c>: whose seat it is, as the tape's own run file names them. <c>own</c>: imported or downloaded.
    /// </summary>
    public static string Runs()
    {
        RunHistoryTapes.Rescan();
        return RunsNow();
    }

    /// <summary>The same, with the tapes read in the background. <c>done</c> is called on the game's thread.</summary>
    public static void RunsLater(Action<string> done) => RunHistoryTapes.RescanLater(() => done(RunsNow()));

    private static string RunsNow() =>
        new JsonArray(RunHistoryTapes.Runs.Select(r => (JsonNode)new JsonObject
        {
            ["run"] = r.Name, ["start"] = r.StartTime, ["seed"] = r.Seed, ["run_file"] = r.HasRunFile, ["branch"] = r.Branch ? r.SortTime : null, ["in_progress"] = r.Seats.All(s => s.InProgress),
            ["tapes"] = new JsonArray(r.Seats.Select(s => (JsonNode)new JsonObject
            {
                ["tape"] = s.Path, ["player"] = s.LocalNetId?.ToString(System.Globalization.CultureInfo.InvariantCulture), ["size"] = s.Size, ["own"] = s.Own,
            }).ToArray()),
        }).ToArray()).ToJsonString();

    /// <summary>What the game's run file of a run without one would say, from its tape. Null: it can't be made.</summary>
    public static string? RunFile(string run)
    {
        try { return SaveManager.ToJson(RunHistoryTapes.Build(run).History); }
        catch (Exception ex) { ModEntry.LogError($"The door: no run file from a tape: {ex.GetType().Name}"); return null; }
    }

    /// <summary>
    /// The tape to play for one of a run's players: <c>{"tape":"mod_data/…","watch":2,"why":null}</c>. <c>watch</c>: the player has no tape of their own, and this one is played
    /// as they saw it. <c>why</c>: it can't be played, and why. Null: no such run.
    /// </summary>
    /// <param name="players">All players' IDs, in the order of the run file.</param>
    public static string? Seat(string run, ulong[] players, ulong player)
    {
        if (RunHistoryShelf.Named(RunHistoryTapes.Runs, run) is not { } its || its.SeatForPage(player, players) is not { } seat) return null;
        int at = Array.IndexOf(players, player);
        int? watch = seat is { Coop: true, LocalNetId: not null } && at >= 0 && !its.IsSeatFor(seat, player, players) ? at + 1 : null;
        return new JsonObject { ["tape"] = seat.Path, ["watch"] = watch, ["why"] = RunHistoryTapes.RefusalOf(seat)?.Shown }.ToJsonString();
    }

    /// <summary>A page shows this run from now on: its players have their names as in Run History, wherever the game asks for them. Null: it is closed.</summary>
    /// <param name="players">As for <see cref="Seat"/>.</param>
    public static void Show(string? run, ulong[] players) => RunHistoryTapes.ShownElsewhere(run, players);

    /// <summary>
    /// Where a tape can be played from: <c>[{"floor":7,"points":[{"point":"Room","name":"Fight"},{"point":"Rewards","name":"Rewards"}],"turns":5,"turns_from":"Room"}]</c>. A floor
    /// that isn't there can't be played from. <c>turns</c>: its fight has so many, each of which is a place of its own with <c>turns_from</c> as the point.
    /// </summary>
    public static string Floors(string tape)
    {
        var floors = new JsonArray();
        if (SeatAt(tape) is { } seat)
            foreach (var room in RunHistoryTapes.RoomsOf(seat).Where(r => r.Seekable))
            {
                var points = ReplaySession.PointsOf(room);
                int turns = room.FightStart is long start ? RunHistoryTapes.FightsOf(seat).FirstOrDefault(f => f.Start == start)?.Turns.Count ?? 0 : 0;
                floors.Add(new JsonObject
                {
                    ["floor"] = room.Floor, ["turns"] = turns, ["turns_from"] = (room.FightInRoom ? ReplaySession.Point.Fight : ReplaySession.Point.Room).ToString(),
                    // Turn 1 is the fight's start, as in Run History's own chooser.
                    ["points"] = new JsonArray(points.Where(p => turns == 0 || p != ReplaySession.Point.Fight && (room.FightInRoom || p != ReplaySession.Point.Room))
                        .Select(p => (JsonNode)new JsonObject { ["point"] = p.ToString(), ["name"] = ReplaySession.Describe(p, room) }).ToArray()),
                });
            }
        return floors.ToJsonString();
    }

    /// <summary>Plays a tape. Null: it starts. Else why not.</summary>
    /// <param name="floor">0: from its start.</param>
    /// <param name="point">One of the floor's points.</param>
    /// <param name="turn">0: the point itself.</param>
    /// <param name="watch">0: as the player whose tape it is.</param>
    /// <param name="back">Called with the tape when the replay has ended and the compendium is open again, to show the run. False: it can't, and Run History does.</param>
    public static string? Play(string tape, int floor, string point, int turn, int watch, Func<string, bool>? back)
    {
        if (SeatAt(tape) is not { } seat) return Texts.Get("door.gone");
        if (RunHistoryTapes.RefusalOf(seat) is { } refused) return refused.Shown;
        if (!Enum.TryParse<ReplaySession.Point>(point, out var from)) from = ReplaySession.Point.Room;
        RunHistoryTapes.ReturnTo(back);
        return RunHistoryTapes.Start(seat, floor > 0 ? floor : null, from, turn > 0 ? turn : null, watch > 0 ? watch : null);
    }

    /// <summary>The game's file dialog, to bring in a tape.</summary>
    /// <param name="on">The page that asks.</param>
    /// <param name="done">Called with the tape, or null if it was refused, and what is to be said. Not called if the player goes back.</param>
    public static void Import(Node on, Action<string?, string> done)
    {
        RunHistoryTapes.BroughtIn = done;
        RunHistoryTapes.OpenImportDialog(on);
    }

    /// <summary>The box for a link to a tape.</summary>
    public static void OpenLink(Node on, Action<string?, string> done)
    {
        RunHistoryTapes.BroughtIn = done;
        LinkBox.Open(on);
    }

    /// <summary>Shows a tape's file in the system's file manager, or copies its folder's path. Says which.</summary>
    public static string ShowFile(string tape) => SeatAt(tape) is { } seat ? RunHistoryTapes.ShowFile(seat, openInOs: true) : Texts.Get("door.gone");

    private static TapeRow? SeatAt(string tape) => RunHistoryTapes.Runs.SelectMany(r => r.Seats).FirstOrDefault(s => s.Path == tape);
}
