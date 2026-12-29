using Cairn.Mods;
using MegaCrit.Sts2.Core.Saves;

namespace CairnSync;

/// <summary>The mod's parts, made once as it loads.</summary>
internal static class Syncing
{
    public static Connections Connections { get; private set; } = null!;
    public static Connector Connector { get; private set; } = null!;

    public static void Start(string version)
    {
        Connections = new Connections(SyncStorage.Files, ModEntry.LogError);
        // The PC's name is what the server's page and its list of computers show, so that the player knows which is which.
        Connector = new Connector(Connections, new ServerConnection(version), version, System.Environment.MachineName, ModEntry.Log);
        Connector.Changed += ModsScreenSettings.Later;
    }

    /// <summary>The game's profile that is open, or null (logged). From the folder the game names for it, as the Recorder does.</summary>
    public static GameProfile? OpenProfile() => GameProfile.Read(() => UserDataPathProvider.GetProfileDir(SaveManager.Instance.CurrentProfileId), ModEntry.LogError);
}
