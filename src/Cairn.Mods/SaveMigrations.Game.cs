#nullable enable
using System.IO;
using System.Linq;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Migrations;

namespace Cairn.Mods;

/// <summary>
/// Reads a save the game wrote, possibly on another version, as the game reads its own files: through the viewing game's
/// registered migrations for that save type (<c>MigrationManager</c>'s chain, as <c>LoadSave</c> runs it for a <c>.run</c>),
/// but from a string and with nothing written. The game's <c>LoadSave</c> takes only a path in its own save store, and
/// on a bad file, or one of a newer game version, renames it to <c>.corrupt</c> there; our mods never write into the game's
/// saves (rule R5), so they run the same migrations themselves, from a <c>MigrationManager</c> of their own (the constructor only
/// registers the game's migrations; no file is touched).
/// </summary>
internal static class SaveMigrations
{
    private static MigrationManager? _manager;

    private static MigrationManager Manager => _manager ??= new MigrationManager(null!);

    /// <summary>Whether a newer version of the game wrote it, in a form this one doesn't know whole.</summary>
    public static bool IsNewer<T>(string json) where T : ISaveSchema, new() =>
        new MigratingData(json) is var data && data.Has("schema_version") && data.GetInt("schema_version") > Manager.GetLatestVersion<T>();

    /// <summary>
    /// <paramref name="json"/> as the viewing game's <typeparamref name="T"/>. <paramref name="how"/> says what was done
    /// beyond a plain read (migrated from an older version; read from a newer one, its unknown fields left out, as the
    /// game's own recovery of a future-version save does), else null. Throws when no migration path leads to this game's
    /// version or the JSON does not read.
    /// </summary>
    public static T Read<T>(string json, out string? how) where T : ISaveSchema, new()
    {
        how = null;
        var data = new MigratingData(json);
        int latest = Manager.GetLatestVersion<T>();
        int version = data.Has("schema_version") ? data.GetInt("schema_version") : latest;
        if (version > latest) how = $"is from a newer game ({typeof(T).Name} v{version}, this game v{latest}): read with the fields this game knows";
        else if (version < latest)
        {
            var steps = Manager.GetMigrationsForType(typeof(T)).ToList();
            int from = version;
            while (from < latest)
            {
                var step = steps.FirstOrDefault(m => m.FromVersion == from)
                    ?? throw new InvalidDataException($"{typeof(T).Name} v{from} has no migration towards v{latest} in this game");
                data = step.Migrate(data);
                from = step.ToVersion;
            }
            how = $"was migrated from {typeof(T).Name} v{version} to v{latest}";
        }
        var value = data.ToObject<T>();
        if (value == null) throw new InvalidDataException($"the {typeof(T).Name} does not read");
        return value;
    }
}
