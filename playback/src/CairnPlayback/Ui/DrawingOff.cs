using System.Diagnostics;
using Godot;

namespace CairnPlayback;

/// <summary>
/// While a cover is up (a Back's still, <see cref="ScreenCover"/>, or the seek's opaque <see cref="LoadingScreen"/>), the
/// game's own scene is not drawn: only Playback's kept layers are (the cover, the loading reel, the overlay with Quit).
/// Nothing else changes: every node still processes, tweens and animations run, game code sees its nodes as visible as
/// before. Only the root viewport's draw of them is skipped (0.17.0, <c>docs/REPLAY-SPEED.md</c>).
/// <para>
/// How: the root viewport's <see cref="Viewport.CanvasCullMask"/>. A viewport draws a canvas item only if the item and all
/// its parents share a bit with that mask. Playback's own layers carry <see cref="KeepBit"/> on every canvas item (beside
/// the default bit 1), the mask is set to that bit alone while a cover is up, and the player's mask (all bits, unless
/// something else set it) is written back when the last cover goes. The game neither reads nor sets the mask or any
/// visibility layer (v0.114's sts2.dll). Sub-viewports the game draws only when shown (card intents, the map's drawings,
/// set to update when visible) are not drawn either, as their textures are not used; one set to draw once (a monster's
/// death effect) still draws into its own texture.
/// </para>
/// <para>
/// Not chosen: <c>RenderingServer.RenderLoopEnabled</c> stops all drawing, the cover's turning reel included, and a
/// window not redrawn shows garbage when moved or uncovered, so a cover left up would freeze the player's screen; the
/// root viewport's update can't be turned off without the cover on it; hiding the scene's nodes (<c>Visible</c>) is game
/// state (<c>IsVisibleInTree</c>, <c>visibility_changed</c>, sub-viewports that update when visible) and a load builds a
/// new, visible scene under it.
/// </para>
/// <para>
/// Nothing is left undrawn: each frame while drawing is off, a cover that has left the tree (freed by its own time-out,
/// by an error's path or by anything else) counts as gone; and every way a cover comes off ends it. The log has
/// <c>drawing off under the cover (WHY)</c> and <c>drawing back on after N ms, F frames</c>. <c>draw_under_cover</c> in
/// Playback's <c>config.json</c> (false by default) keeps drawing on, for a windowed comparison.
/// </para>
/// </summary>
internal static class DrawingOff
{
    /// <summary>Visibility layer 20: Playback's own layers keep drawing while the game's do not.</summary>
    public const uint KeepBit = 1u << 19;

    private static readonly List<(CanvasLayer Layer, string Why)> Covers = new();
    private static readonly List<CanvasLayer> Kept = new();
    private static uint _playerMask = uint.MaxValue;
    private static bool _off;
    private static long _t0;
    private static ulong _frame0;

    /// <summary>Drawing is off now.</summary>
    public static bool Off => _off;

    /// <summary>Every canvas item under <paramref name="layer"/>, now and added later, keeps drawing while drawing is off.
    /// Harmless when it is on: the bit is added to the default one.</summary>
    public static void Keep(CanvasLayer layer)
    {
        Kept.RemoveAll(k => !GodotObject.IsInstanceValid(k));
        if (!Kept.Contains(layer)) Kept.Add(layer);
        Mark(layer);
    }

    /// <summary>The cover <paramref name="cover"/> is up: drawing goes off (if it is not already) until it comes off.</summary>
    public static void Begin(CanvasLayer cover, string why)
    {
        try
        {
            if (PlaybackConfig.Current.DrawUnderCover) return;
            Keep(cover);
            Covers.RemoveAll(c => c.Layer == cover);
            Covers.Add((cover, why));
            if (_off) return;
            // Nodes a kept layer took while drawing was on are marked now.
            Kept.RemoveAll(k => !GodotObject.IsInstanceValid(k));
            foreach (var k in Kept) Mark(k);
            var tree = (SceneTree)Engine.GetMainLoop();
            _playerMask = tree.Root.CanvasCullMask;
            tree.Root.CanvasCullMask = KeepBit;
            _off = true;
            _t0 = Stopwatch.GetTimestamp();
            _frame0 = Engine.GetProcessFrames();
            tree.NodeAdded += OnNodeAdded;
            tree.ProcessFrame += Watch;
            ModEntry.Log($"drawing off under the cover ({why})");
        }
        catch (Exception ex) { ModEntry.LogError("drawing off: " + ex.Message); Restore("an error"); }
    }

    /// <summary>The cover <paramref name="cover"/> comes off: drawing comes back on when no other cover is up.</summary>
    public static void End(CanvasLayer? cover)
    {
        if (cover == null) return;
        Covers.RemoveAll(c => c.Layer == cover);
        if (Covers.Count == 0) Restore("the cover came off");
    }

    /// <summary>Drawing back on whatever covers are up (the session ended).</summary>
    public static void EndAll(string why)
    {
        Covers.Clear();
        Restore(why);
    }

    private static void Watch()
    {
        // A cover freed, or taken off the tree, by any path counts as gone: drawing is never left off behind it.
        Covers.RemoveAll(c => !GodotObject.IsInstanceValid(c.Layer) || !c.Layer.IsInsideTree() || !c.Layer.Visible);
        if (Covers.Count == 0) Restore("no cover is up");
    }

    private static void Restore(string why)
    {
        if (!_off) return;
        _off = false;
        try
        {
            var tree = (SceneTree)Engine.GetMainLoop();
            tree.NodeAdded -= OnNodeAdded;
            tree.ProcessFrame -= Watch;
            tree.Root.CanvasCullMask = _playerMask;
            double ms = (Stopwatch.GetTimestamp() - _t0) * 1000.0 / Stopwatch.Frequency;
            ModEntry.Log($"drawing back on after {ms:0} ms, {Engine.GetProcessFrames() - _frame0} frames ({why})");
        }
        catch (Exception ex) { ModEntry.LogError("drawing back on: " + ex.Message); }
    }

    /// <summary>A canvas item added under a kept layer while drawing is off gets the bit too (a line or a row the overlay
    /// adds). The game's own nodes are passed by at the first canvas layer above them.</summary>
    private static void OnNodeAdded(Node node)
    {
        if (node is not CanvasItem item) return;
        for (Node? p = node.GetParent(); p != null; p = p.GetParent())
        {
            if (p is not CanvasLayer layer) continue;
            if (Kept.Contains(layer)) item.VisibilityLayer |= KeepBit;
            return;
        }
    }

    private static void Mark(Node node)
    {
        if (node is CanvasItem item) item.VisibilityLayer |= KeepBit;
        foreach (var child in node.GetChildren()) Mark(child);
    }
}
