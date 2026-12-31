using System.Text;
using Cairn.Mods;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace CairnSync;

/// <summary>
/// The game's own Run History also shows the runs of the player's other computers, among those of this one. Nothing is written into the game's folder: while the page opens, their
/// names are in the list it asks for, and a page of one of them is read from the copy here. A run that is there already, also one that Cairn Playback draws from its tape, isn't added.
/// </summary>
internal static class InRunHistory
{
    /// <summary>The page is asking for its runs. Whoever else asks gets the game's own.</summary>
    internal static bool Opening;
    /// <summary>What was added the last time: the page goes on asking by these names.</summary>
    private static readonly Dictionary<string, (GameProfile Profile, string Run)> Added = new(StringComparer.Ordinal);

    private static List<HistoryCopy> Copies(out GameProfile? profile) =>
        (profile = Syncing.OpenProfile()) is { } open && Syncing.Connections.Of(open) is { } c && Syncing.Syncer.CopiesOf(c.UserId) is { } copies ? copies.InHistory() : [];

    internal static bool Any() => Copies(out _).Count > 0;

    internal static List<string> With(List<string> names)
    {
        var copies = Copies(out var profile);
        Added.Clear();
        if (copies.Count == 0) return names;
        var (all, added) = HistoryList.Merge(names, copies);
        foreach (var copy in added) Added[copy.Name] = (profile!, copy.Run);
        ModEntry.Log($"Run History: {added.Count} run(s) of other computers among {all.Count}.");
        return all;
    }

    internal static ReadSaveResult<RunHistory> Load(string name)
    {
        try
        {
            if (Added.TryGetValue(name, out var its) && SyncDoor.RunFile(its.Profile.Folder, its.Run) is { } file) return new ReadSaveResult<RunHistory>(SaveMigrations.Read<RunHistory>(Encoding.UTF8.GetString(file), out _));
            return new ReadSaveResult<RunHistory>(ReadSaveStatus.Unrecoverable, "the copy isn't there any more");
        }
        catch (Exception ex)
        {
            ModEntry.LogError($"A run of another computer can't be read: {ex.GetType().Name}");
            return new ReadSaveResult<RunHistory>(ReadSaveStatus.Unrecoverable, ex.GetType().Name);
        }
    }
}

/// <summary>After Cairn Playback's own, which lists the tapes.</summary>
[HarmonyPatch(typeof(NRunHistory), nameof(NRunHistory.OnSubmenuOpened))]
internal static class RunHistoryOpens
{
    [HarmonyPriority(Priority.Last)]
    private static void Prefix() => InRunHistory.Opening = true;
    private static void Finalizer() => InRunHistory.Opening = false;
}

/// <summary>After Cairn Playback's own, so that what it adds is seen.</summary>
[HarmonyPatch(typeof(SaveManager), nameof(SaveManager.GetAllRunHistoryNames))]
internal static class RunHistoryNames
{
    [HarmonyPriority(Priority.Last)]
    private static void Postfix(ref List<string> __result)
    {
        if (!InRunHistory.Opening) return;
        try { __result = InRunHistory.With(__result); }
        catch (Exception ex) { ModEntry.LogError($"Run History is without the runs of other computers: {ex.GetType().Name}"); }
    }
}

[HarmonyPatch(typeof(SaveManager), nameof(SaveManager.LoadRunHistory))]
internal static class RunHistoryLoads
{
    private static bool Prefix(string fileName, ref ReadSaveResult<RunHistory> __result)
    {
        if (!fileName.StartsWith(HistoryList.Prefix, StringComparison.Ordinal)) return true;
        __result = InRunHistory.Load(fileName);
        return false;
    }
}

/// <summary>A computer without a finished run of its own shows no button for the page.</summary>
[HarmonyPatch(typeof(NRunHistory), nameof(NRunHistory.CanBeShown))]
internal static class RunHistoryCanBeShown
{
    private static void Postfix(ref bool __result)
    {
        if (__result) return;
        try { __result = InRunHistory.Any(); }
        catch (Exception ex) { ModEntry.LogError($"Run History stays hidden: {ex.GetType().Name}"); }
    }
}
