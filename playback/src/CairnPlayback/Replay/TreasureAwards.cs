using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using CairnPlayback.Core;
using MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic;

namespace CairnPlayback;

/// <summary>
/// Tracks the treasure room's award animation (<c>NTreasureRoomRelicCollection.AnimateRelicAwards</c>). The relics of a
/// pick round are obtained at its end, and only then does the collection drop the awarded relics' holders and number
/// the rest for the next round (a Blitz chest has two rounds). A player cannot pick again before then, but a replay
/// can: a second round awarded while the first one's animation runs looks its relics up in the first round's
/// holders, hits one already taken away, and throws before it obtains anything (UKZK8EKNGQ67 floor 6 after a Back's
/// load: no Mango, HP 64 for 78 at #484). Treasure picks wait for <see cref="InProgress"/> to clear.
/// </summary>
[HarmonyPatch(typeof(NTreasureRoomRelicCollection), "AnimateRelicAwards")]
internal static class TreasureAwards
{
    private static readonly List<(NTreasureRoomRelicCollection Collection, Task Animation)> Running = new();

    /// <summary>True while an award animation of a collection still in the scene has not finished.</summary>
    public static bool InProgress
    {
        get
        {
            Running.RemoveAll(r => r.Animation.IsCompleted || !GodotObject.IsInstanceValid(r.Collection) || !r.Collection.IsInsideTree());
            return Running.Count > 0;
        }
    }

    private static void Postfix(NTreasureRoomRelicCollection __instance, Task __result)
    {
        if (__result is { IsCompleted: false }) Running.Add((__instance, __result));
    }

    /// <summary>The players whose pick of the current round the tape has before the relic pick the overlay waits at (a player may change theirs: GF3JAA623YPV #474), or null when it waits at something else.</summary>
    internal static int? PicksBeforeWait()
    {
        static bool IsPick(ReplayStep s) => s.Record is ActionRecord { TypeName: "NetPickRelicAction" };
        if (ReplaySession.Current?.Controller is not { PausedAt: { } at } c || !IsPick(at)) return null;
        int players = MegaCrit.Sts2.Core.Runs.RunManager.Instance.DebugOnlyGetState()?.Players.Count ?? 1;
        var picked = new HashSet<ulong>();
        foreach (var s in c.Script.Steps)
        {
            if (ReferenceEquals(s, at)) break;
            if (s.Record is ActionRecord { TypeName: "NetVoteForMapCoordAction" }) picked.Clear();
            else if (s.Record is ActionRecord { TypeName: "NetPickRelicAction" } pick)
            {
                picked.Add(pick.Owner);
                if (picked.Count == players) picked.Clear();
            }
        }
        return picked.Count;
    }

    /// <summary>For <c>--cairn-ui</c>'s <c>chest</c>: whether the room's relics are on offer on screen, and how many of the current round's picks are made.</summary>
    internal static string Describe(out bool open, out int picks)
    {
        var sync = MegaCrit.Sts2.Core.Runs.RunManager.Instance.TreasureRoomRelicSynchronizer;
        var players = MegaCrit.Sts2.Core.Runs.RunManager.Instance.DebugOnlyGetState()?.Players;
        int shown = UiDriver.ShownTreasureRelics();
        open = shown > 0 && sync.CurrentRelics != null;
        picks = sync.CurrentRelics == null || players == null ? 0 : players.Count(p => sync.GetPlayerVote(p).voteReceived);
        return $"chest: {(open ? "open" : "closed")}, {shown} relic(s) shown of {sync.CurrentRelics?.Count ?? 0} "
            + $"({string.Join(", ", sync.CurrentRelics?.Select(r => r.Id.ToString()) ?? [])}), round {TapeDecoder.TreasureRound()}, {picks} pick(s) made, awards {(InProgress ? "running" : "done")}";
    }
}
