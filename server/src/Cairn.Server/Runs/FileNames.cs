namespace Cairn.Server.Runs;

/// <summary>Names of uploaded files. Other computers write files under them, Windows ones too, so nothing that means something else there is taken.</summary>
internal static class FileNames
{
    private static readonly HashSet<string> Devices = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static bool IsPlain(string name, string extension) =>
        name.Length > extension.Length && name.Length <= 150 && name.EndsWith(extension, StringComparison.Ordinal)
        && !name.StartsWith('.') && !name.StartsWith(' ') && Plain.Text(name) == name && name.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) < 0
        && !Devices.Contains(name.Split('.')[0].TrimEnd());
}
