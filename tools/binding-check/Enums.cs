using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace BindingCheck;

/// <summary>
/// Enum values are compiled into the mod as plain numbers. A number that has another name on this game than on the one the
/// mod was compiled against would be read as the wrong thing, with nothing to fail: reported for every game enum the mod
/// names. A value this game lacks is not (it never comes up there).
/// </summary>
internal static class Enums
{
    public static void Check(string dll, string game, string compiledAgainst, string optionalFile, Report report)
    {
        var optional = File.ReadAllLines(optionalFile).Select(l => l.Split('#')[0].Trim()).ToHashSet(StringComparer.Ordinal);
        var here = Read(game);
        var there = Read(compiledAgainst);
        foreach (string name in Named(dll).Order())
        {
            if (!here.TryGetValue(name, out var now) || !there.TryGetValue(name, out var compiled)) continue;
            var changed = compiled.Where(c => now.TryGetValue(c.Key, out string? other) && other != c.Value)
                .Select(c => $"{c.Key} is {now[c.Key]}, not {c.Value}").ToList();
            if (changed.Count > 0 && !optional.Contains($"{name.Split('.')[^1]}::numbers"))
                report.Fault("enum", name, $"numbered differently on this game: {string.Join(", ", changed)}");
        }
    }

    /// <summary>Every enum of an assembly: number to name (the first of names that share one).</summary>
    private static Dictionary<string, Dictionary<string, string>> Read(string path)
    {
        using var pe = new PEReader(File.OpenRead(path));
        var metadata = pe.GetMetadataReader();
        var enums = new Dictionary<string, Dictionary<string, string>>();
        foreach (var type in metadata.TypeDefinitions.Select(metadata.GetTypeDefinition))
        {
            if (type.BaseType.Kind != HandleKind.TypeReference
                || metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)type.BaseType).Name) != "Enum") continue;
            var values = new Dictionary<string, string>();
            foreach (var field in type.GetFields().Select(metadata.GetFieldDefinition))
            {
                if (field.GetDefaultValue().IsNil) continue;
                var constant = metadata.GetConstant(field.GetDefaultValue());
                values.TryAdd(metadata.GetBlobReader(constant.Value).ReadConstant(constant.TypeCode)!.ToString()!, metadata.GetString(field.Name));
            }
            enums[$"{metadata.GetString(type.Namespace)}.{metadata.GetString(type.Name)}"] = values;
        }
        return enums;
    }

    private static HashSet<string> Named(string dll)
    {
        using var pe = new PEReader(File.OpenRead(dll));
        var metadata = pe.GetMetadataReader();
        return metadata.TypeReferences.Select(metadata.GetTypeReference).Select(t => $"{metadata.GetString(t.Namespace)}.{metadata.GetString(t.Name)}").ToHashSet();
    }
}
