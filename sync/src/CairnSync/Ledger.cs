using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cairn.Mods;

namespace CairnSync;

/// <summary>What became of a tape, for one user. The names are in the file, so they never change.</summary>
internal enum TapeMark
{
    None,
    /// <summary>The server has it.</summary>
    Sent,
    /// <summary>The server has its run in the trash.</summary>
    Trash,
    /// <summary>The player deleted it for good there.</summary>
    Purged,
    /// <summary>The server can't use it.</summary>
    Refused,
    /// <summary>From before the profile was connected: only sent when the player says so.</summary>
    Earlier,
    /// <summary>Being played as the profile was connected: new once it is finished.</summary>
    Open,
    /// <summary>The server was put back from a backup and may not have it any more.</summary>
    Again,
}

/// <summary>
/// What this computer has sent for one user: <c>sent/&lt;user&gt;.json</c>. Only a shortcut: without it the server is asked again, and it takes
/// nothing twice. Game-free.
/// <code>{"version":1,"server_id":"…","tapes":{"SEED_CHARACTER_IRONCLAD_1_1765400000.cairn":"sent"}}</code>
/// </summary>
internal sealed class Ledger
{
    public const string Folder = "sent";
    private const int Version = 1;

    private readonly IModFiles _files;
    private readonly string _name;
    private readonly JsonObject _root, _tapes;
    private bool _changed;

    private Ledger(IModFiles files, string name, JsonObject root)
    {
        (_files, _name, _root) = (files, name, root);
        _tapes = (JsonObject)root["tapes"]!;
    }

    /// <summary>Null: the file is from a newer version or can't be read now, so it is left alone and nothing may be sent.</summary>
    public static Ledger? Open(IModFiles files, string userId)
    {
        // The ID comes from the server, so it is never a part of a file's name as it is.
        string name = Folder + "/" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(userId)))[..32].ToLowerInvariant() + ".json";
        try
        {
            byte[]? bytes = files.Read(name);
            if (bytes == null) { if (files.Exists(name)) return null; }
            else if (JsonNode.Parse(bytes) is JsonObject o && o["version"] is JsonValue v && v.TryGetValue(out int version))
            {
                if (version > Version) return null;
                if (o["tapes"] is JsonObject t && t.Count >= 0) return new Ledger(files, name, o);
            }
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        return new Ledger(files, name, new JsonObject { ["version"] = Version, ["server_id"] = "", ["tapes"] = new JsonObject() });
    }

    public TapeMark this[string tape]
    {
        get => _tapes[tape] is JsonValue v && v.TryGetValue(out string? s) && Enum.TryParse(s, ignoreCase: true, out TapeMark m) ? m : TapeMark.None;
        set
        {
            if (this[tape] == value) return;
            if (value == TapeMark.None) _tapes.Remove(tape);
            else _tapes[tape] = value.ToString().ToLowerInvariant();
            _changed = true;
        }
    }

    /// <summary>A server that was put back from a backup has a new ID. What it had may be missing there, so it is offered again; what the player
    /// deleted for good is not.</summary>
    public void UseServer(string serverId)
    {
        string known = _root["server_id"] is JsonValue v && v.TryGetValue(out string? s) ? s : "";
        if (serverId.Length == 0 || known == serverId) return;
        if (known.Length > 0)
            foreach (string tape in _tapes.Select(t => t.Key).ToList())
                if (this[tape] is TapeMark.Sent or TapeMark.Trash) this[tape] = TapeMark.Again;
        _root["server_id"] = serverId;
        _changed = true;
    }

    /// <summary>Throws what the storage throws.</summary>
    public void Save()
    {
        if (!_changed) return;
        _files.Write(_name, Encoding.UTF8.GetBytes(_root.ToJsonString()));
        _changed = false;
    }
}
