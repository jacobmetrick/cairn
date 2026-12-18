using System.Reflection;
using System.Runtime.CompilerServices;
using Cairn.Mods;
using Godot;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Runs;

namespace CairnPlayback;

/// <summary>The Blitz mode and its merchant, on games that have them; elsewhere no run is one and nothing is on offer.</summary>
internal static class BlitzShop
{
    public static bool IsRun(RunState? state) => GameHas.Blitz && state != null && Typed.IsRun(state);

    public static bool Is(MerchantInventory? inventory) => GameHas.Blitz && inventory != null && Typed.Is(inventory);

    public static IReadOnlyList<MerchantEntry> Entries(MerchantInventory inventory) =>
        GameHas.Blitz ? Typed.Entries(inventory) : Array.Empty<MerchantEntry>();

    /// <summary>An entry's type as the game names it (for the test runs).</summary>
    public static string TypeOf(MerchantEntry entry) => GameHas.Blitz ? Typed.TypeOf(entry) : "";

    public static string[] AllTypes() => GameHas.Blitz ? Typed.AllTypes() : Array.Empty<string>();

    public static int ChoicesLeft(MerchantInventory inventory) => GameHas.Blitz ? Typed.ChoicesLeft(inventory) : 0;

    /// <summary>The slots of a merchant's table that show a Blitz entry.</summary>
    public static List<NMerchantSlot> Slots(Node rug) => GameHas.Blitz ? Typed.Slots(rug) : new List<NMerchantSlot>();

    /// <summary>The Blitz merchant's table in the room had turned to its finished look (green fire); null without one.</summary>
    public static bool? TableDone() => GameHas.Blitz ? Table.Done() : null;

    /// <summary>The table's tokens from the stock as it is, its red fire again when <paramref name="notDone"/> and it had turned green.</summary>
    public static void RebuildTable(bool notDone)
    {
        if (GameHas.Blitz) Table.Rebuild(notDone);
    }

    /// <summary>The table's "choices left" line.</summary>
    public static void RebuildChoicesText(NMerchantInventory rug)
    {
        if (GameHas.Blitz) Table.ChoicesText(rug);
    }

    [GameNeeds(nameof(GameHas.Blitz))]
    private static class Typed
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool IsRun(RunState state) => state.GameMode == GameMode.Blitz;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool Is(MerchantInventory inventory) => inventory.IsBlitzShop;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static IReadOnlyList<MerchantEntry> Entries(MerchantInventory inventory) => inventory.BlitzEntries;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static string TypeOf(MerchantEntry entry) => ((BlitzMerchantEntry)entry).MerchantEntryType.ToString();

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static string[] AllTypes() => Enum.GetNames(typeof(BlitzMerchantEntryType));

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int ChoicesLeft(MerchantInventory inventory) => inventory.BlitzChoicesRemaining;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static List<NMerchantSlot> Slots(Node rug) =>
            UiDriver.FindAll<NMerchantSlot>(rug).Where(s => s is NBlitzMerchantSlot && s.Entry != null).ToList();
    }

    [GameNeeds(nameof(GameHas.Blitz))]
    private static class Table
    {
        private const BindingFlags Inst = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private static readonly FieldInfo? Green = typeof(NBlitzMerchantButton).GetField("_hasSwitchedToGreen", Inst);
        private static readonly MethodInfo? Tokens = typeof(NBlitzMerchantButton).GetMethod("UpdateTokens", Inst, null, Type.EmptyTypes, null);
        private static readonly MethodInfo? Red = typeof(NBlitzMerchantButton).GetMethod("ShowRed", Inst);
        private static readonly MethodInfo? Text = typeof(NMerchantInventory).GetMethod("UpdateBlitzSelectionText", Inst);

        /// <summary>The merchant's table in the room (its tokens, one per entry still on offer), or null.</summary>
        private static NBlitzMerchantButton? InRoom() =>
            NMerchantRoom.Instance is { } shop && GodotObject.IsInstanceValid(shop) && shop.IsInsideTree() ? shop.MerchantButton as NBlitzMerchantButton : null;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool? Done() => InRoom() is { } table ? Green?.GetValue(table) is true : null;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Rebuild(bool notDone)
        {
            if (InRoom() is not { } table) return;
            Tokens?.Invoke(table, null);
            if (!notDone || Green?.GetValue(table) is not true) return;
            foreach (var name in new[] { "_redTween", "_greenTween" })
                (typeof(NBlitzMerchantButton).GetField(name, Inst)?.GetValue(table) as Tween)?.Kill();
            Green.SetValue(table, false);
            Red?.Invoke(table, null);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void ChoicesText(NMerchantInventory rug) => Text?.Invoke(rug, null);
    }
}
