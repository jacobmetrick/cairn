using Cairn.Mods;
using HarmonyLib;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;

namespace CairnSync;

/// <summary>The mod's parts, made once as it loads, and what starts them in the game.</summary>
internal static class Syncing
{
    public static Connections Connections { get; private set; } = null!;
    public static Connector Connector { get; private set; } = null!;
    public static Syncer Syncer { get; private set; } = null!;

    public static void Start(string version)
    {
        var servers = new ServerConnection(version);
        Connections = new Connections(SyncStorage.Files, ModEntry.LogError);
        // The PC's name is what the server's page and its list of computers show, so that the player knows which is which.
        Connector = new Connector(Connections, servers, version, System.Environment.MachineName, ModEntry.Log);
        Syncer = new Syncer(SyncStorage.Files, () => ModFiles.SiblingStorage("CairnRecorder"), Connections, servers, ModEntry.Log);
        Connector.Changed += ModsScreenSettings.Later;
        Syncer.Changed += ModsScreenSettings.Later;
        Connector.Connected += _ => Syncer.Look(all: true);
        Connector.Disconnected += profile => Outbox.Clear(SyncStorage.Files, profile);
        // Once the game has loaded: the mods load before it does, in any order.
        _ = Task.Run(() => Syncer.RunAsync(TimeSpan.FromSeconds(20), CancellationToken.None));
    }

    /// <summary>The game's profile that is open, or null (logged). From the folder the game names for it, as the Recorder does.</summary>
    public static GameProfile? OpenProfile() => GameProfile.Read(() => UserDataPathProvider.GetProfileDir(SaveManager.Instance.CurrentProfileId), ModEntry.LogError);

    /// <summary>The game has written a run's <c>.run</c>, of the open profile.</summary>
    public static void OnHistorySaved(string path, string content)
    {
        if (OpenProfile() is not { } profile || Connections.Of(profile) == null) return;
        Outbox.Put(SyncStorage.Files, profile, path[(path.LastIndexOfAny(['/', '\\']) + 1)..], content);
        Syncer.RunEnded();
    }
}

/// <summary>Where the game writes a finished run's text, whatever ended the run. Only the text is taken.</summary>
[HarmonyPatch(typeof(RunHistorySaveManager), "SaveHistoryInternal")]
internal static class HistorySavedPatch
{
    private static void Postfix(string path, string content)
    {
        try { Syncing.OnHistorySaved(path, content); }
        catch (Exception ex) { ModEntry.LogError($"A finished run's .run could not be kept for sending: {ex.GetType().Name}"); }
    }
}
