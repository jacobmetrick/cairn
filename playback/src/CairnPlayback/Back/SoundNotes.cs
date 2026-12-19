using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Audio;

namespace CairnPlayback;

/// <summary>
/// What the game last told its sound engine that goes on sounding: the loops playing, and the settings of the fight's music. The
/// game keeps neither (it sends them and forgets), so they are noted as they are sent, for a Back (<see cref="LastingLook"/>).
/// </summary>
internal static class SoundNotes
{
    /// <summary>Loops: each with the settings it was given, and how it was started.</summary>
    public sealed class Sounds
    {
        public Dictionary<string, (Dictionary<string, float> Settings, bool UsesLoop)> Loops = new(StringComparer.Ordinal);
        public Dictionary<string, float> Music = new(StringComparer.Ordinal);
    }

    private static readonly Sounds Live = new();

    public static Sounds Now() => new()
    {
        Loops = Live.Loops.ToDictionary(kv => kv.Key, kv => (new Dictionary<string, float>(kv.Value.Settings, StringComparer.Ordinal), kv.Value.UsesLoop), StringComparer.Ordinal),
        Music = new(Live.Music, StringComparer.Ordinal),
    };

    /// <summary>The music settings that are not as noted. One not set yet then goes to 0, where the game's fights start.</summary>
    public static List<(string Label, float Value)> MusicToPut(Sounds was) => Live.Music.Keys.Union(was.Music.Keys)
        .Select(label => (Label: label, Value: was.Music.GetValueOrDefault(label))).Where(x => Live.Music.GetValueOrDefault(x.Label) != x.Value).ToList();

    public static IEnumerable<string> Differences(Sounds was) =>
        MusicToPut(was).Select(x => $"the music's {x.Label} is not {x.Value}")
            .Concat(Live.Loops.Keys.Except(was.Loops.Keys).Select(p => $"{p} still sounds"))
            .Concat(was.Loops.Keys.Except(Live.Loops.Keys).Select(p => $"{p} is silent"));

    [HarmonyPatch(typeof(NAudioManager), nameof(NAudioManager.PlayLoop))]
    private static class PlayLoop
    {
        private static void Prefix(string path, bool usesLoopParam) => Live.Loops[path] = (new(StringComparer.Ordinal), usesLoopParam);
    }

    [HarmonyPatch(typeof(NAudioManager), nameof(NAudioManager.StopLoop))]
    private static class StopLoop { private static void Prefix(string path) => Live.Loops.Remove(path); }

    [HarmonyPatch(typeof(NAudioManager), nameof(NAudioManager.SetParam))]
    private static class SetParam
    {
        private static void Prefix(string path, string param, float value) { if (Live.Loops.TryGetValue(path, out var loop)) loop.Settings[param] = value; }
    }

    [HarmonyPatch(typeof(NAudioManager), nameof(NAudioManager.StopAllLoops))]
    private static class StopAllLoops { private static void Prefix() => Live.Loops.Clear(); }

    [HarmonyPatch(typeof(NRunMusicController), nameof(NRunMusicController.UpdateMusicParameter))]
    private static class MusicParameter { private static void Prefix(string label, float trackIndex) => Live.Music[label] = trackIndex; }

    [HarmonyPatch(typeof(NRunMusicController), nameof(NRunMusicController.PlayCustomMusic))]
    private static class CustomMusic { private static void Prefix() => Live.Music.Clear(); }
}
