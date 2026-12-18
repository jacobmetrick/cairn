using System.Reflection;
using System.Runtime.CompilerServices;
using Cairn.Mods;
using MegaCrit.Sts2.Core.Entities.TreasureRelicPicking;
using MegaCrit.Sts2.Core.Multiplayer.Game;

namespace CairnRecorder;

/// <summary>The game's event for the relics a chest gives out, which on newer games also says whether a round follows.</summary>
internal static class RelicAwards
{
    /// <summary>Subscribes, and returns what ends it.</summary>
    public static Action Subscribe(TreasureRoomRelicSynchronizer treasure, Action<List<RelicPickingResult>> awarded) =>
        GameHas.TreasureRounds ? WithRounds.Subscribe(treasure, awarded) : OneRound.Subscribe(treasure, awarded);

    [GameNeeds(nameof(GameHas.TreasureRounds))]
    private static class WithRounds
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Action Subscribe(TreasureRoomRelicSynchronizer treasure, Action<List<RelicPickingResult>> awarded)
        {
            Action<List<RelicPickingResult>, bool> handler = (results, _) => awarded(results);
            treasure.RelicsAwarded += handler;
            return () => treasure.RelicsAwarded -= handler;
        }
    }

    [GameLacks(nameof(GameHas.TreasureRounds))]
    private static class OneRound
    {
        private static readonly EventInfo? Awarded = typeof(TreasureRoomRelicSynchronizer).GetEvent("RelicsAwarded");

        public static Action Subscribe(TreasureRoomRelicSynchronizer treasure, Action<List<RelicPickingResult>> awarded)
        {
            if (Awarded == null) throw new MissingMemberException(nameof(TreasureRoomRelicSynchronizer), "RelicsAwarded");
            Awarded.AddEventHandler(treasure, awarded);
            return () => Awarded.RemoveEventHandler(treasure, awarded);
        }
    }
}
