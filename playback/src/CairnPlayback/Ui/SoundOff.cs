using Godot;
using MegaCrit.Sts2.Core.Nodes.Audio;
using MegaCrit.Sts2.Core.Saves;

namespace CairnPlayback;

/// <summary>
/// The game's sound effects are silent while a cover is up (0.18.9, the user's look: a Back from a reward screen into
/// its fight played the fight's sounds under the still): a Back's still (<see cref="ScreenCover"/>) or the whole
/// loading screen. The game's own SFX volume is set to nothing through its audio manager and put back from the player's
/// setting (<c>SettingsSave.VolumeSfx</c>, never written) when the last cover goes, as <see cref="DrawingOff"/> does
/// for drawing: a cover freed or hidden by any path counts as gone. Music and ambience play on. A replay's fast-forward
/// holds them off too, whether or not a cover is up (0.20.1, the user's look: a turn seek's fast-forward from turn 2 to
/// 8 and a seek's replay to its turn were heard): <see cref="ReplaySession"/>'s FastOn and FastOff.
/// </summary>
internal static class SoundOff
{
    // A cover's layer, or anything else that holds the sound off (a replay's fast-forward, 0.20.1).
    private static readonly List<object> Covers = new();
    private static bool _off;

    public static void Begin(object cover)
    {
        try
        {
            if (!Covers.Contains(cover)) Covers.Add(cover);
            if (_off) return;
            SetSfx(0f);
            _off = true;
            ModEntry.Log($"sound effects off ({(cover is CanvasLayer l ? l.Name.ToString() : "the replay's fast-forward")})");
            ((SceneTree)Engine.GetMainLoop()).ProcessFrame += Watch;
        }
        catch (Exception ex) { ModEntry.LogError("sound off: " + ex.Message); Restore(); }
    }

    public static void End(object? cover)
    {
        if (cover == null) return;
        Covers.Remove(cover);
        if (Covers.Count == 0) Restore();
    }

    private static void Watch()
    {
        Covers.RemoveAll(c => c is CanvasLayer l && (!GodotObject.IsInstanceValid(l) || !l.IsInsideTree() || !l.Visible));
        if (Covers.Count == 0) { Restore(); return; }
        // Again each frame: a run's load sets the game's volumes from the player's settings on its way (0.18.11, the
        // user's look: a Back by load into ER0ZY92QYFGU floor 38 played its fight's sounds under the still).
        try { SetSfx(0f); }
        catch (Exception ex) { ModEntry.LogError("sound off: " + ex.Message); }
    }

    /// <summary>
    /// The game's sound-effect volume on both its paths, as its own settings slider sets it (<c>NSfxVolumeSlider</c>): FMOD
    /// through <c>NAudioManager</c>, and Godot's own SFX bus through <c>NDebugAudioManager</c>, where the card deals, attack
    /// hits and exhausts play (0.20.2, the user's look: a turn seek's fast-forward was still heard with FMOD's alone).
    /// </summary>
    private static void SetSfx(float volume)
    {
        NAudioManager.Instance?.SetSfxVol(volume);
        MegaCrit.Sts2.Core.Audio.Debug.NDebugAudioManager.Instance?.SetSfxAudioVolume(volume);
    }

    private static void Restore()
    {
        if (!_off) return;
        _off = false;
        try
        {
            ((SceneTree)Engine.GetMainLoop()).ProcessFrame -= Watch;
            SetSfx(SaveManager.Instance.SettingsSave.VolumeSfx);
            ModEntry.Log("sound effects back on");
        }
        catch (Exception ex) { ModEntry.LogError("sound back on: " + ex.Message); }
    }
}
