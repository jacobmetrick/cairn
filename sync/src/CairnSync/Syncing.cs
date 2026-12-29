using System.Globalization;
using System.Text;
using Cairn.Mods;
using HarmonyLib;
using MegaCrit.Sts2.Core.Exceptions;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;

namespace CairnSync;

/// <summary>The mod's parts, made once as it loads, and what starts them in the game.</summary>
internal static class Syncing
{
    public static Connections Connections { get; private set; } = null!;
    public static Connector Connector { get; private set; } = null!;
    public static Syncer Syncer { get; private set; } = null!;
    public static Dismissals Dismissals { get; private set; } = null!;

    public static void Start(string version)
    {
        var servers = new ServerConnection(version);
        Connections = new Connections(SyncStorage.Files, ModEntry.LogError);
        Dismissals = new Dismissals(SyncStorage.Files, ModEntry.LogError);
        if (Connections.All().Count > 0) Dismissals.Connected();
        // The PC's name is what the server's page and its list of computers show, so that the player knows which is which.
        Connector = new Connector(Connections, servers, version, System.Environment.MachineName, ModEntry.Log);
        Syncer = new Syncer(SyncStorage.Files, () => ModFiles.SiblingStorage("CairnRecorder"), new GameHistory(), Connections, servers, ModEntry.Log);
        Connector.Changed += ModsScreenSettings.Later;
        Syncer.Changed += ModsScreenSettings.Later;
        Connector.Connected += Dismissals.Connected;
        Connector.Connected += () => Syncer.Look(all: true);
        Connector.Disconnected += old => Syncer.Forget(old.UserId);
        // Once the game has loaded: the mods load before it does, in any order.
        _ = Task.Run(() => Syncer.RunAsync(TimeSpan.FromSeconds(20), CancellationToken.None));
    }

    /// <summary>The game's profile that is open, or null (logged).</summary>
    public static GameProfile? OpenProfile() => Cairn.Mods.OpenProfile.Now(ModEntry.LogError);

    /// <summary>The game has written a run's <c>.run</c>, of the open profile.</summary>
    public static void OnHistorySaved(RunHistory run)
    {
        if (OpenProfile() is { } profile && Connections.Of(profile) != null) Syncer.RunEnded(profile, run.StartTime.ToString(CultureInfo.InvariantCulture) + ".run");
    }
}

/// <summary>
/// The game's run history through the game's own store, for each of its profiles. The game gives a mod only the open profile's, and those read and
/// written again; the server wants the file as it is.
/// </summary>
internal sealed class GameHistory : IRunHistory
{
    /// <summary>The game has three.</summary>
    private const int Count = 3;

    private static ISaveStore Store => (ISaveStore)AccessTools.Field(typeof(SaveManager), "_saveStore").GetValue(SaveManager.Instance)!;

    public IReadOnlyList<GameProfile> Profiles => Enumerable.Range(1, Count).Select(n => GameProfile.FromFolder(UserDataPathProvider.GetProfileDir(n))).Where(p => p != null).ToList()!;

    /// <summary>Empty also for a profile of the set (with or without mods) that isn't in use now.</summary>
    public IReadOnlyList<string> Names(GameProfile profile) => FolderOf(profile) is { } folder && Store.DirectoryExists(folder)
        ? Store.GetFilesInDirectory(folder).Where(n => n.EndsWith(".run", StringComparison.Ordinal)).ToList() : [];

    public byte[]? Read(GameProfile profile, string name)
    {
        if (FolderOf(profile) is not { } folder) return null;
        try { return Store.ReadFile(folder + "/" + name) is { } text ? new UTF8Encoding(false).GetBytes(text) : null; }
        catch (SaveException) { return null; }
    }

    private static string? FolderOf(GameProfile profile) =>
        UserDataPathProvider.GetProfileDir(profile.Number) == Connections.KeyOf(profile) ? RunHistorySaveManager.GetHistoryPath(profile.Number) : null;
}

/// <summary>Where the game writes a finished run's history, whatever ended the run.</summary>
[HarmonyPatch(typeof(RunHistorySaveManager), nameof(RunHistorySaveManager.SaveHistory))]
internal static class HistorySavedPatch
{
    private static void Postfix(RunHistory history)
    {
        try { Syncing.OnHistorySaved(history); }
        catch (Exception ex) { ModEntry.LogError($"The end of a run was not noticed: {ex.GetType().Name}"); }
    }
}
