using System.Reflection;
using Cairn.Mods;
using Godot;

namespace CairnHistory;

/// <summary>
/// Cairn Playback, which knows all about tapes. Found by name (<c>CairnPlayback.TapeDoor</c>, its docs/TAPE-DOOR.md), whichever mod loads first, as neither
/// needs the other. Everything on the game's thread.
/// </summary>
internal static class PlaybackDoor
{
    public const string ModId = "CairnPlayback";

    /// <summary>Not there, too old to have the door, not for this version of the game, or ready.</summary>
    public enum State { Missing, Old, Off, Ready }

    private static Type? _door;

    public static State Look()
    {
        bool there = false;
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.GetName().Name != ModId) continue;
            there = true;
            if (assembly.GetType(ModId + ".TapeDoor", throwOnError: false) is { } door) _door = door;
        }
        if (_door == null) return there ? State.Old : State.Missing;
        return _door.GetProperty("Version")?.GetValue(null) is int version && version >= 1 ? State.Ready : State.Off;
    }

    public static IReadOnlyList<TapedRun> Runs() => TapedRun.Read(Of<Func<string>>("Runs")());
    /// <summary>The same as text, looked at in the background.</summary>
    public static void RunsLater(Action<string> done) => Of<Action<Action<string>>>("RunsLater")(done);
    public static string? RunFile(string run) => Of<Func<string, string?>>("RunFile")(run);
    public static SeatTape? Seat(string run, ulong[] players, ulong player) => SeatTape.Read(Of<Func<string, ulong[], ulong, string?>>("Seat")(run, players, player));
    public static void Show(string? run, ulong[] players) => Of<Action<string?, ulong[]>>("Show")(run, players);
    public static IReadOnlyDictionary<int, TapeFloor> Floors(string tape) => TapeFloor.Read(Of<Func<string, string>>("Floors")(tape));
    public static string? Play(string tape, int floor, string point, int turn, int watch, Func<string, bool> back) => Of<Func<string, int, string, int, int, Func<string, bool>?, string?>>("Play")(tape, floor, point, turn, watch, back);
    public static void Import(Node on, Action<string?, string> done) => Of<Action<Node, Action<string?, string>>>("Import")(on, done);
    public static void OpenLink(Node on, Action<string?, string> done) => Of<Action<Node, Action<string?, string>>>("OpenLink")(on, done);
    public static string ShowFile(string tape) => Of<Func<string, string>>("ShowFile")(tape);

    private static T Of<T>(string name) where T : Delegate => _door!.GetMethod(name, BindingFlags.Public | BindingFlags.Static)!.CreateDelegate<T>();

    /// <summary>The names of the Recorder's tapes, which it gives them itself: enough to say that a run has one when there is no Playback to ask.</summary>
    public static IReadOnlyList<string> RecordersTapes()
    {
        try { return ModFiles.SiblingStorage("CairnRecorder")?.List("tapes").Select(n => n[(n.LastIndexOf('/') + 1)..]).Where(n => n.EndsWith(TapeProfiles.TapeExtension, StringComparison.OrdinalIgnoreCase)).ToList() ?? []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }
}
