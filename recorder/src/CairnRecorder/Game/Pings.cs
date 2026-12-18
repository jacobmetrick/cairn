using System.Reflection;
using System.Runtime.CompilerServices;
using Cairn.Mods;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Multiplayer.Game;

namespace CairnRecorder;

/// <summary>Teammates' pings. Without <see cref="GameHas.PingEvents"/> the game raises an event only for the one at the
/// turn's end, under another name: pings on the map are then not recorded.</summary>
internal static class Pings
{
    /// <summary>Subscribes, and returns what ends it.</summary>
    public static Action Subscribe(FlavorSynchronizer flavor, Action<ulong> endTurn, Action<Player, MapCoord> map) =>
        GameHas.PingEvents ? Both.Subscribe(flavor, endTurn, map) : EndTurnOnly.Subscribe(flavor, endTurn);

    [GameNeeds(nameof(GameHas.PingEvents))]
    private static class Both
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Action Subscribe(FlavorSynchronizer flavor, Action<ulong> endTurn, Action<Player, MapCoord> map)
        {
            flavor.EndTurnPingReceived += endTurn;
            flavor.MapPingReceived += map;
            return () =>
            {
                flavor.EndTurnPingReceived -= endTurn;
                flavor.MapPingReceived -= map;
            };
        }
    }

    [GameLacks(nameof(GameHas.PingEvents))]
    private static class EndTurnOnly
    {
        private static readonly EventInfo? EndTurn = typeof(FlavorSynchronizer).GetEvent("OnEndTurnPingReceived");

        public static Action Subscribe(FlavorSynchronizer flavor, Action<ulong> endTurn)
        {
            if (EndTurn == null) throw new MissingMemberException(nameof(FlavorSynchronizer), "OnEndTurnPingReceived");
            EndTurn.AddEventHandler(flavor, endTurn);
            return () => EndTurn.RemoveEventHandler(flavor, endTurn);
        }
    }
}
