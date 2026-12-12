using System.Globalization;
using Godot;

namespace CairnPlayback;

/// <summary>
/// What the top bar's charm looks like in a window, for a test (0.13.5, <see cref="PlaybackConfig.DebugCapture"/>): the
/// charm's place, its parents and neighbours in the log, and a picture of the window in Playback's own
/// <c>checks</c> folder (its storage). Headless the charm sits left of the map, 80 px square, yet in a window it was not seen.
/// </summary>
internal static class CharmCapture
{
    private const int MaxPictures = 6;
    private static int _pictures;

    /// <summary>The charm's place, its parents up to the window, its neighbours and its own drawings, in the log.</summary>
    public static void LogLayout(Control charm, string why)
    {
        static string Of(CanvasItem n) => n is Control c
            ? $"{n.Name} ({n.GetType().Name}) at {c.GlobalPosition} size {c.Size} visible {c.Visible}/{c.IsVisibleInTree()} modulate {c.Modulate}/{c.SelfModulate} z {c.ZIndex}{(c.ZAsRelative ? "" : " abs")} clip {c.ClipContents} {c.ClipChildren} top {c.TopLevel} material {n.Material?.GetType().Name ?? "-"} parentMat {n.UseParentMaterial}"
            : $"{n.Name} ({n.GetType().Name}) visible {n.Visible} material {n.Material?.GetType().Name ?? "-"}";
        ModEntry.Log($"charm layout ({why}): window {charm.GetViewport()?.GetVisibleRect().Size}");
        for (Node? n = charm; n != null; n = n.GetParent())
            ModEntry.Log("charm layout: " + (n is CanvasItem ci ? Of(ci) : $"{n.Name} ({n.GetType().Name})"));
        foreach (var s in charm.GetParent().GetChildren().OfType<CanvasItem>())
            ModEntry.Log("charm layout sibling: " + Of(s));
        foreach (var s in charm.GetChildren().OfType<CanvasItem>())
            ModEntry.Log("charm layout child: " + Of(s));
    }

    /// <summary>With the test setting on: the layout in the log and, after a frame is drawn, a picture of the window.</summary>
    public static void Take(Control? charm, string why)
    {
        if (!PlaybackConfig.Current.DebugCapture || charm == null || !GodotObject.IsInstanceValid(charm) || !charm.IsInsideTree()) return;
        LogLayout(charm, why);
        if (_pictures >= MaxPictures || DisplayServer.GetName() == "headless") return;
        _pictures++;
        RenderingServer.Singleton.Connect(RenderingServer.SignalName.FramePostDraw, Callable.From(() =>
        {
            try
            {
                var image = charm.GetViewport()?.GetTexture()?.GetImage();
                if (image == null) return;
                string file = "checks/" + $"charm-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}-{_pictures}.png";
                PlaybackStorage.Files.Write(file, image.SavePngToBuffer());
                ModEntry.Log($"charm picture ({why}): {WorkDir.Where(file)}");
            }
            catch (Exception ex)
            {
                ModEntry.LogError("charm picture: " + ex.Message);
            }
        }), (uint)GodotObject.ConnectFlags.OneShot);
    }
}
