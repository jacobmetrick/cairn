using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cairn.Mods;

namespace CairnSync;

/// <summary>One of the game's profiles, connected to a user of a server.</summary>
internal sealed record Connection(string Server, string ServerId, string Token, string UserId, string UserName)
{
    /// <summary>When the profile was connected (Unix seconds): runs recorded from then on are sent without asking.</summary>
    public long Since { get; init; }
    /// <summary>The server no longer takes the token: the player has to sign in again, and nothing is sent until then.</summary>
    public bool Ended { get; init; }
    /// <summary>The player may make public links. False: they wanted to, and the server had none. Null: not asked for.</summary>
    public bool? Links { get; init; }

    /// <summary>Never the token, should a connection end up in a message.</summary>
    public override string ToString() => "a connection";
}

/// <summary>
/// Which profile is connected to what, and this computer's random ID: <c>connections.json</c> in the mod's storage. Apart from
/// <c>config.json</c> because of the tokens. They can't be hidden from other mods, so they only allow syncing (<c>RIGHT_RUNS</c>) and the
/// server lists them, where the player can end them. Game-free.
/// <code>{"version":1,"computer":"…","profiles":{"modded/profile1":{"server":"https://…","server_id":"…","token":"…","user_id":"…","user_name":"…"}}}</code>
/// </summary>
internal sealed class Connections
{
    public const string FileName = "connections.json";
    private const int Version = 1;

    private readonly IModFiles _files;
    private readonly Action<string> _log;
    private readonly object _lock = new();
    private JsonObject _root;
    /// <summary>The file is there but can't be used: from a newer version, or not readable now. It is left alone, so nothing is saved.</summary>
    private readonly bool _readOnly;

    public Connections(IModFiles files, Action<string> log)
    {
        (_files, _log) = (files, log);
        _root = new JsonObject { ["version"] = Version, ["computer"] = Guid.NewGuid().ToString(), ["profiles"] = new JsonObject() };
        try
        {
            byte[]? bytes = files.Read(FileName);
            if (bytes == null) { _readOnly = files.Exists(FileName); }
            else if (JsonNode.Parse(bytes) is JsonObject o && o["version"] is JsonValue v && v.TryGetValue(out int version))
            {
                if (version > Version) _readOnly = true;
                else if (Text(o["computer"]).Length > 0 && o["profiles"] is JsonObject) _root = o;
            }
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException) { log($"{FileName} was not understood. Please sign in again."); }
        catch (Exception e) when (IsStorage(e)) { _readOnly = true; }
        if (_readOnly) log($"{FileName} is from a newer version or can't be read now. It is left as it is, and nothing is synced.");
    }

    /// <summary>Random, no hardware ID. The server knows this computer by it.</summary>
    public string ComputerId { get { lock (_lock) return Text(_root["computer"]); } }

    /// <summary>The key of a profile here and on the server: the game's own name of its folder.</summary>
    public static string KeyOf(GameProfile profile) => profile.Folder;

    public Connection? Of(GameProfile profile)
    {
        lock (_lock)
        {
            if (Profiles[KeyOf(profile)] is not JsonObject p) return null;
            var c = new Connection(Text(p["server"]), Text(p["server_id"]), Text(p["token"]), Text(p["user_id"]), Text(p["user_name"]))
            {
                Since = p["since"] is JsonValue s && s.TryGetValue(out long since) ? since : long.MaxValue,
                Ended = p["ended"] is JsonValue e && e.TryGetValue(out bool ended) && ended,
                Links = p["links"] is JsonValue l && l.TryGetValue(out bool links) ? links : null,
            };
            return c.Server.Length > 0 && c.Token.Length > 0 && c.UserId.Length > 0 ? c : null;
        }
    }

    /// <summary>Every connected profile.</summary>
    public IReadOnlyList<(GameProfile Profile, Connection Connection)> All()
    {
        List<string> keys;
        lock (_lock) keys = Profiles.Select(p => p.Key).ToList();
        return keys.Select(GameProfile.FromFolder).Where(p => p != null).Select(p => (p!, Of(p!))).Where(c => c.Item2 != null).Select(c => (c.Item1, c.Item2!)).ToList();
    }

    /// <summary>Notes that a token has ended, unless the profile has another one by now.</summary>
    public void MarkEnded(GameProfile profile, string token)
    {
        lock (_lock) if (Of(profile) is { } c && c.Token == token) Set(profile, c with { Ended = true });
    }

    /// <summary>Connects the profile, or disconnects it with null. False: it could not be saved, and nothing changed.</summary>
    public bool Set(GameProfile profile, Connection? to)
    {
        lock (_lock)
        {
            if (_readOnly) return false;
            var next = (JsonObject)_root.DeepClone();
            var profiles = (JsonObject)next["profiles"]!;
            if (to == null) profiles.Remove(KeyOf(profile));
            else
                profiles[KeyOf(profile)] = new JsonObject
                {
                    ["server"] = to.Server, ["server_id"] = to.ServerId, ["token"] = to.Token, ["user_id"] = to.UserId, ["user_name"] = to.UserName,
                    ["since"] = to.Since, ["ended"] = to.Ended,
                };
            if (to?.Links is bool links) profiles[KeyOf(profile)]!["links"] = links;
            try { _files.Write(FileName, Encoding.UTF8.GetBytes(next.ToJsonString())); }
            catch (Exception e) when (IsStorage(e))
            {
                _log($"{FileName} could not be written: {e.GetType().Name}");
                return false;
            }
            _root = next;
            return true;
        }
    }

    private JsonObject Profiles => (JsonObject)_root["profiles"]!;
    private static string Text(JsonNode? value) => value is JsonValue v && v.TryGetValue(out string? s) ? s : "";
    private static bool IsStorage(Exception e) => e is IOException or UnauthorizedAccessException;
}
