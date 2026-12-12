using System.Diagnostics;
using Godot;

namespace CairnRecorder;

/// <summary>
/// Waits for the tape writers before the game's process ends (1.9.2). Every way the game quits ends in
/// <c>SceneTree.Quit</c>: the menu's Quit, the window's close button and Alt-F4 (the close request, which
/// <c>NGame._Notification</c> answers with <c>NGame.Quit</c>), the game's own error quits, and other mods' quits (the
/// Cairn Playback check). After the frame, Godot takes the scene tree down on the main thread, while .NET still runs,
/// and every node gets <c>tree_exiting</c>. A plain node of ours under the root (no script of ours, so nothing to
/// register with Godot) hears it, ends the open session as a save and quit would (its held records written, the tape
/// in progress), and waits for every sink's backlog, close and repack
/// (<see cref="TapeSink.FinishAll(TimeSpan, TimeSpan, Action{string})"/>) as long as they make progress: at most
/// <see cref="Stall"/> without a step done, <see cref="Cap"/> in all. The node is added after the game's own
/// (deferred), so it leaves the tree before them, while the game's state is whole. A crash or a killed process gets
/// none of this; the format's tail sidecar and torn chunk check cover it (spec 3.3).
/// </summary>
internal static class GameExit
{
    /// <summary>The quit gives up on the writers once none has finished a step for this long (a stuck disk).</summary>
    public static readonly TimeSpan Stall = TimeSpan.FromSeconds(5);

    /// <summary>The quit waits for the writers at most this long in all (about 1.5 ms a record on a healthy disk).</summary>
    public static readonly TimeSpan Cap = TimeSpan.FromSeconds(30);

    private static int _done;

    public static void Watch()
    {
        if (Engine.GetMainLoop() is not SceneTree tree || tree.Root == null)
        {
            ModEntry.LogError("No scene tree at start: the game's quit will not wait for the tape writer.");
            return;
        }
        var node = new Node { Name = "CairnRecorderExit" };
        node.TreeExiting += OnTreeExiting;
        tree.Root.CallDeferred(Node.MethodName.AddChild, node);
    }

    private static void OnTreeExiting()
    {
        if (Interlocked.Exchange(ref _done, 1) != 0) return;
        try
        {
            RecordingSession.Current?.Detach("the game is quitting; the tape stays in progress");
        }
        catch (Exception ex) { ModEntry.LogError($"Ending the session at the quit failed: {ex.Message}"); }
        try
        {
            var clock = Stopwatch.StartNew();
            if (TapeSink.FinishAll(Stall, Cap, ModEntry.LogError))
                ModEntry.Log($"The game is quitting: every tape is written ({clock.ElapsedMilliseconds} ms).");
        }
        catch (Exception ex) { ModEntry.LogError($"Waiting for the tape writer at the quit failed: {ex.Message}"); }
    }
}
