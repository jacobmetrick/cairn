using System.Globalization;
using System.Text;
using Cairn.Client;
using Cairn.Mods;

namespace CairnSync;

/// <summary>
/// The game's own <c>.run</c> files of runs that have just ended, until they are sent: <c>outbox/modded-profile1/1765400000.run</c>. A mod can't read
/// the game's files of another profile, so the text is kept as the game writes it. Game-free.
/// </summary>
internal static class Outbox
{
    private const string Folder = "outbox", Extension = ".run";

    private static string FolderOf(GameProfile profile) => Folder + "/" + Connections.KeyOf(profile).Replace('/', '-');

    /// <param name="fileName">The game's name for it, its start time: <c>1765400000.run</c>.</param>
    public static bool Put(IModFiles files, GameProfile profile, string fileName, string content)
    {
        if (!IsName(fileName)) return false;
        files.Write(FolderOf(profile) + "/" + fileName, new UTF8Encoding(false).GetBytes(content));
        return true;
    }

    public static List<LocalFile> Of(IModFiles files, GameProfile profile) =>
        files.List(FolderOf(profile)).Where(n => IsName(n[(n.LastIndexOf('/') + 1)..]))
            .Select(n => new LocalFile { Kind = FileKind.RunFile, Name = n[(n.LastIndexOf('/') + 1)..], Read = () => files.Read(n) }).ToList();

    public static void Remove(IModFiles files, GameProfile profile, string fileName) => files.Delete(FolderOf(profile) + "/" + fileName);

    /// <summary>What a profile left when it was disconnected must not go to the next user it is connected to.</summary>
    public static void Clear(IModFiles files, GameProfile profile) { foreach (var file in Of(files, profile)) Remove(files, profile, file.Name); }

    private static bool IsName(string name) => name.EndsWith(Extension, StringComparison.Ordinal) && name.Length <= 24
        && long.TryParse(name[..^Extension.Length], NumberStyles.None, CultureInfo.InvariantCulture, out _);
}
