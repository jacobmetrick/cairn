using System.Text.Json;

namespace Cairn.Cli;

/// <summary>What the tool remembers between calls: the server last signed in to, and a token for each. In the user's own settings folder, readable only by them.</summary>
public sealed class Settings
{
    public string Server { get; set; } = "";
    /// <summary>Random, made once: tells the server which computer this is. No hardware ID.</summary>
    public string ComputerId { get; set; } = Guid.NewGuid().ToString("N");
    public Dictionary<string, string> Tokens { get; set; } = [];

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static string PathIn(string? folder) => Path.Combine(folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), "cairn-cli"), "settings.json");

    public static Settings Load(string? folder)
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(PathIn(folder))) ?? new Settings(); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return new Settings(); }
        catch (JsonException) { throw new UsageException($"{PathIn(folder)} can't be read. Delete it and sign in again."); }
    }

    public void Save(string? folder)
    {
        string path = PathIn(folder);
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(Path.GetDirectoryName(path)!); // under the user's profile, which others can't read
        else Directory.CreateDirectory(Path.GetDirectoryName(path)!, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        string next = path + ".new";
        File.Delete(next);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var file = new FileStream(next, options)) JsonSerializer.Serialize(file, this, Json);
        File.Move(next, path, overwrite: true);
    }
}
