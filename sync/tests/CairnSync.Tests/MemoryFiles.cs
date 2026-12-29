using Cairn.Mods;

namespace CairnSync.Tests;

/// <summary>A mod's storage in memory, which can also fail as a disk does.</summary>
internal sealed class MemoryFiles : IModFiles
{
    public readonly Dictionary<string, byte[]> All = new(StringComparer.Ordinal);
    public bool FailsWriting, HidesReads;
    public int Reads;

    public string Label => "memory";
    public byte[]? Read(string name) => ++Reads < 0 || HidesReads ? null : All.GetValueOrDefault(name);
    public bool Exists(string name) => All.ContainsKey(name);
    public void Append(string name, byte[] data) => Write(name, [.. All.GetValueOrDefault(name) ?? [], .. data]);
    public void Write(string name, byte[] data) { if (FailsWriting) throw new IOException("disk full"); All[name] = data; }
    public void Delete(string name) => All.Remove(name);
    public IReadOnlyList<string> List(string folder) => All.Keys.Where(k => k.StartsWith(folder + "/", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();
    public void CreateFolder(string folder) { }
}
