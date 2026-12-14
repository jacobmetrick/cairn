using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic;

namespace CairnPlayback;

/// <summary>
/// A co-op chest's relic screen during a replay (docs/TREASURE-HANDS.md, the user's choice A of 2026-12-14). The game
/// hides the mouse cursor on that screen and makes the local player's hand the pointer (<c>NHandImageCollection</c>:
/// <c>UpdateHandVisibility</c> calls <c>NCursorManager.SetCursorShown(false)</c>, <c>_Input</c> moves the hand to the
/// mouse, <c>ProcessGuiFocus</c> to a controller's focus). In a replay the local hand is the recorded player's, and the
/// viewer needs the cursor for the overlay and the top bar: while a replay session drives the run (not after Take over),
/// the cursor stays shown, the hand follows neither the viewer's mouse nor focus, and every hand not frozen for the
/// awards is sent away, as a teammate's is with no peer to move it. The game still brings the hands in for the awards
/// (a grab, a contest's throws). Nothing recorded or replayed changes.
/// </summary>
[HarmonyPatch]
internal static class TreasureHands
{
    private static readonly AccessTools.FieldRef<NHandImage, Vector2> Desired = AccessTools.FieldRefAccess<NHandImage, Vector2>("_desiredPosition");
    private static readonly System.Reflection.FieldInfo? StateField = AccessTools.Field(typeof(NHandImage), "_state");
    private static readonly System.Reflection.FieldInfo? ShowCursorField = AccessTools.Field(typeof(MegaCrit.Sts2.Core.Nodes.CommonUi.NCursorManager), "_shouldShowCursor");

    /// <summary>A replay from the overlay holds the run: the viewer watches, the hands are the run's.</summary>
    internal static bool Watching => ReplaySession.Current is { Ended: false, TakenOver: false };

    [HarmonyPatch(typeof(NHandImageCollection), "_Input"), HarmonyPrefix]
    private static bool InputPrefix() => !Watching;

    [HarmonyPatch(typeof(NHandImageCollection), "ProcessGuiFocus"), HarmonyPrefix]
    private static bool FocusPrefix() => !Watching;

    [HarmonyPatch(typeof(NHandImageCollection), "UpdateHandVisibility"), HarmonyPostfix]
    private static void VisibilityPostfix(NHandImageCollection __instance)
    {
        if (!Watching) return;
        NGame.Instance?.CursorManager?.SetCursorShown(show: true);
        SendAway(__instance);
    }

    [HarmonyPatch(typeof(NHandImageCollection), "AnimateHandsIn"), HarmonyPostfix]
    private static void HandsInPostfix(NHandImageCollection __instance)
    {
        if (Watching) SendAway(__instance);
    }

    [HarmonyPatch(typeof(NHandImageCollection), "AfterNewRelicPickingRoundStarted"), HarmonyPostfix]
    private static void NewRoundPostfix(NHandImageCollection __instance)
    {
        if (Watching) SendAway(__instance);
    }

    /// <summary>
    /// The relic screen closes (the last round's relics obtained, 0.32.2): every hand goes off the screen, frozen or not.
    /// The game sends away only the hands it holds shown (<c>UpdateHandVisibility</c> as the local screen changes), and
    /// in a replay none is: they were sent away while the players picked, and the awards left them on the screen frozen,
    /// where they stayed after the screen had gone.
    /// </summary>
    [HarmonyPatch(typeof(NTreasureRoomRelicCollection), nameof(NTreasureRoomRelicCollection.AnimOut)), HarmonyPostfix]
    private static void ScreenOutPostfix(NTreasureRoomRelicCollection __instance)
    {
        if (!Watching || HandsOf(__instance) is not { } hands) return;
        foreach (var hand in hands.GetChildren().OfType<NHandImage>())
            if (GodotObject.IsInstanceValid(hand) && hand.IsInsideTree()) hand.AnimateAway();
    }

    private static readonly System.Reflection.FieldInfo? HandsField = AccessTools.Field(typeof(NTreasureRoomRelicCollection), "_hands");

    private static NHandImageCollection? HandsOf(NTreasureRoomRelicCollection c) =>
        HandsField?.GetValue(c) is NHandImageCollection h && GodotObject.IsInstanceValid(h) ? h : null;

    /// <summary>Every hand that is free to point (not frozen for the awards, not grabbing) goes off the screen's edge.</summary>
    private static void SendAway(NHandImageCollection hands)
    {
        foreach (var hand in hands.GetChildren().OfType<NHandImage>())
            if (GodotObject.IsInstanceValid(hand) && hand.IsInsideTree() && StateOf(hand) == 0) hand.AnimateAway();
    }

    private static int StateOf(NHandImage hand) => StateField?.GetValue(hand) is { } v ? Convert.ToInt32(v) : -1;

    /// <summary>For <c>--cairn-ui</c>'s <c>hands</c>: the cursor and each hand, one line each; null when no relic screen's hands are up.</summary>
    internal static List<string>? Describe(out NHandImageCollection? collection, out NHandImage? local)
    {
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        collection = Nodes(root).OfType<NHandImageCollection>().FirstOrDefault(c => c.IsVisibleInTree());
        local = null;
        if (collection == null) return null;
        var lines = new List<string> { $"cursor shown {ShowCursorField?.GetValue(NGame.Instance?.CursorManager)}, mouse mode {Input.MouseMode}, watching {Watching}" };
        foreach (var hand in collection.GetChildren().OfType<NHandImage>())
        {
            bool mine = LocalContext.IsMe(hand.Player);
            if (mine) local = hand;
            lines.Add($"hand of slot {hand.Index}{(mine ? " (local)" : "")}: shown {hand.IsShown}, state {StateOf(hand)}, desired {DesiredOf(hand)}");
        }
        return lines;
    }

    /// <summary>
    /// For <c>--cairn-ui</c>'s <c>handsgone</c>: every hand of the room's hand collection (shown or not), its state, where
    /// it is drawn and whether that is on the screen; <paramref name="onScreen"/> counts those drawn on it.
    /// </summary>
    internal static List<string>? DescribeAll(out int onScreen)
    {
        onScreen = 0;
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        var collection = Nodes(root).OfType<NHandImageCollection>().FirstOrDefault(c => c.IsInsideTree());
        if (collection == null) return null;
        var screen = collection.GetViewportRect();
        var lines = new List<string>();
        foreach (var hand in collection.GetChildren().OfType<NHandImage>())
        {
            // The hand is drawn by its texture child (an arm from the screen's edge), not by its own (small) rect.
            bool drawn = hand.IsVisibleInTree() && Nodes(hand).OfType<TextureRect>().Any(t => t.IsVisibleInTree() && t.Texture != null && screen.Intersects(t.GetGlobalRect()));
            if (drawn) onScreen++;
            lines.Add($"hand of slot {hand.Index}: shown {hand.IsShown}, state {StateOf(hand)}, at {hand.GlobalPosition}, desired {DesiredOf(hand)}, {(drawn ? "on the screen" : "off the screen")}");
        }
        return lines;
    }

    internal static Vector2 DesiredOf(NHandImage hand) => Desired(hand);

    internal static bool CursorShown => ShowCursorField?.GetValue(NGame.Instance?.CursorManager) is true;

    private static IEnumerable<Node> Nodes(Node n)
    {
        yield return n;
        foreach (var child in n.GetChildren()) foreach (var d in Nodes(child)) yield return d;
    }
}
