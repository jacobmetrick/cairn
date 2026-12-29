using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cairn.Mods;

namespace CairnSync;

/// <summary>
/// Which notices of the main menu the player has put off: <c>notices.json</c> in the mod's storage. "Not now" lasts four days, "Don't show again" for
/// good. Game-free.
/// <code>{"version":1,"connected":true,"never":["first"],"until":{"sync.ended modded/profile1":1765800000}}</code>
/// </summary>
internal sealed class Dismissals
{
    public const string FileName = "notices.json";
    /// <summary>The notice for somebody who has never connected a profile.</summary>
    public const string First = "first";
    public static readonly TimeSpan NotNow = TimeSpan.FromDays(4);

    private readonly IModFiles _files;
    private readonly Action<string> _log;
    private readonly Func<long> _now;
    private readonly object _lock = new();
    private readonly HashSet<string> _never = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _until = new(StringComparer.Ordinal);
    private bool _connected;

    public Dismissals(IModFiles files, Action<string> log, Func<long>? now = null)
    {
        (_files, _log, _now) = (files, log, now ?? (() => DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        try
        {
            if (files.Read(FileName) is not { } bytes || JsonNode.Parse(bytes) is not JsonObject o) return;
            _connected = o["connected"] is JsonValue c && c.TryGetValue(out bool b) && b;
            if (o["never"] is JsonArray never) foreach (var n in never) if (n is JsonValue v && v.TryGetValue(out string? s)) _never.Add(s);
            if (o["until"] is JsonObject until) foreach (var (key, value) in until) if (value is JsonValue v && v.TryGetValue(out long t)) _until[key] = t;
        }
        // The worst that comes of it is a notice too many.
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException) { log($"{FileName} could not be read: {e.GetType().Name}"); }
    }

    /// <summary>A notice about one profile.</summary>
    public static string Key(string problem, GameProfile profile) => problem + " " + profile.Folder;

    /// <summary>Whether a profile was ever connected here. Whoever disconnected it knows what the mod needs.</summary>
    public bool EverConnected { get { lock (_lock) return _connected; } }

    public bool IsHidden(string key)
    {
        lock (_lock)
        {
            if (_never.Contains(key)) return true;
            // A clock that was wrong when the button was pressed must not hide it for years.
            return _until.TryGetValue(key, out long until) && _now() < until && until <= _now() + (long)NotNow.TotalSeconds;
        }
    }

    public void PutOff(string key) => Change(() => { _until[key] = _now() + (long)NotNow.TotalSeconds; return true; });

    public void Never(string key) => Change(() => _never.Add(key));

    /// <summary>What it was about is settled: should it happen again, it is said again.</summary>
    public void Settled(string key) => Change(() => _until.Remove(key));

    public void Connected() => Change(() => !_connected && (_connected = true));

    /// <summary>If it can't be saved, it holds for this launch.</summary>
    private void Change(Func<bool> change)
    {
        lock (_lock)
        {
            if (!change()) return;
            var until = new JsonObject();
            foreach (var (key, t) in _until) if (t > _now()) until[key] = t;
            var root = new JsonObject { ["version"] = 1, ["connected"] = _connected, ["never"] = new JsonArray(_never.Order(StringComparer.Ordinal).Select(n => (JsonNode)n).ToArray()), ["until"] = until };
            try { _files.Write(FileName, Encoding.UTF8.GetBytes(root.ToJsonString())); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _log($"{FileName} could not be written: {e.GetType().Name}"); }
        }
    }
}
