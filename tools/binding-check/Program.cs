using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using HarmonyLib;

namespace BindingCheck;

/// <summary>
/// Whether a built mod DLL fits one game version, without starting the game (docs/design/game-versions.md 4.5; CLAUDE.md
/// here): the game's own sts2.dll is loaded in this process and .NET and Harmony are asked. One process per game and mod.
/// Usage: BindingCheck DATA_FOLDER GAME_LINE OPTIONAL_NAMES COMPILED_AGAINST MOD_DLL [USED_OPTIONAL_OUT]
/// (COMPILED_AGAINST: the sts2.dll the mod was built with; USED_OPTIONAL_OUT: optional file to append matched optional-names entries to).
/// Exit code 0 fits, 1 faults, 2 could not check.
/// </summary>
internal static class Program
{
    internal const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    private static int Main(string[] args)
    {
        if (args.Length is < 5 or > 6) { Console.Error.WriteLine("usage: BindingCheck DATA_FOLDER GAME_LINE OPTIONAL_NAMES COMPILED_AGAINST MOD_DLL [USED_OPTIONAL_OUT]"); return 2; }
        string data = Path.GetFullPath(args[0]);
        if (!File.Exists(Path.Combine(data, "sts2.dll"))) { Console.Error.WriteLine($"no sts2.dll in {data}"); return 2; }
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = Path.Combine(data, name.Name + ".dll");
            return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
        };
        return Run(data, args[1], args[2], Path.GetFullPath(args[3]), Path.GetFullPath(args[4]), args.Length == 6 ? Path.GetFullPath(args[5]) : null);
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // names Harmony: only once the resolver is set
    private static int Run(string data, string line, string optionalFile, string compiledAgainst, string dll, string? usedOut)
    {
        var report = new Report();
        var game = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(data, "sts2.dll"));
        var mod = AssemblyLoadContext.Default.LoadFromAssemblyPath(dll);
        var optional = new OptionalNames(optionalFile, mod.GetName().Name ?? Path.GetFileNameWithoutExtension(dll));

        // The game calls GetTypes on the whole DLL: one type it cannot load and the mod does not start at all.
        Type[] types;
        try { types = mod.GetTypes(); }
        catch (ReflectionTypeLoadException e)
        {
            foreach (string m in e.LoaderExceptions.Select(x => x!.Message).Distinct())
                report.Fault("load", "the whole mod", m);
            types = e.Types.Where(t => t != null).ToArray()!;
        }
        var facts = new Facts(mod, line, report);
        int compiled = Compile(types, facts, report);
        var references = new References(dll, mod, game, types, facts, optional, report);
        references.Check();
        Enums.Check(dll, Path.Combine(data, "sts2.dll"), compiledAgainst, optional, report);
        // Last: Harmony's detours must not stand in for the methods compiled above.
        var (applied, skipped) = new Patches(mod, types, facts, report).Apply();
        if (usedOut != null && optional.Used.Count > 0) File.AppendAllLines(usedOut, optional.Used.Order());

        foreach (string f in report.Faults) Console.WriteLine("FAULT " + f);
        Console.WriteLine($"{Path.GetFileNameWithoutExtension(dll)} on game {line}: {(report.Faults.Count == 0 ? "fits" : report.Faults.Count + " FAULT(S)")}; "
            + $"{compiled} methods compiled, {references.Count} references and {references.Names} names looked up, {applied} patch classes applied"
            + (skipped.Count > 0 ? $", skipped: {string.Join(", ", skipped)}" : "")
            + (facts.Excused.Count > 0 ? $"; not for this game: {string.Join(", ", facts.Excused.Order())}" : ""));
        return report.Faults.Count == 0 ? 0 : 1;
    }

    /// <summary>Every method that can be compiled without knowing type arguments, compiled as the game's .NET does it.</summary>
    private static int Compile(Type[] types, Facts facts, Report report)
    {
        int done = 0;
        foreach (var type in types.Where(t => !t.ContainsGenericParameters))
            foreach (var method in MethodsOf(type, report))
            {
                if (!HasBody(method) || method.ContainsGenericParameters) continue;
                try { RuntimeHelpers.PrepareMethod(method.MethodHandle); done++; }
                catch (Exception e)
                {
                    if (!facts.Excuse(type)) report.Fault("compile", Name(method), e.GetBaseException().Message);
                    report.Failed.Add(method.MetadataToken);
                }
            }
        return done;
    }

    internal static IEnumerable<MethodBase> MethodsOf(Type type, Report report)
    {
        try { return type.GetMethods(All).Cast<MethodBase>().Concat(type.GetConstructors(All)).ToList(); }
        catch (Exception e) { report.Fault("load", type.FullName!, e.GetBaseException().Message); return Array.Empty<MethodBase>(); }
    }

    internal static bool HasBody(MethodBase m) => !m.IsAbstract && (m.Attributes & MethodAttributes.PinvokeImpl) == 0
        && (m.MethodImplementationFlags & (MethodImplAttributes.CodeTypeMask | MethodImplAttributes.InternalCall)) == 0;

    internal static string Name(MethodBase m) => $"{m.DeclaringType?.FullName}::{m.Name}";
}

internal sealed class Report
{
    public readonly List<string> Faults = new();
    /// <summary>Tokens of methods that did not compile: what they name is reported once.</summary>
    public readonly HashSet<int> Failed = new();

    public void Fault(string kind, string where, string what)
    {
        string text = $"{kind}: {where}: {what.Split('\n')[0].Trim()}";
        if (!Faults.Contains(text)) Faults.Add(text);
    }
}

/// <summary>
/// Entries from <c>optional-names.txt</c> that apply to one mod: plain <c>entry</c> for every mod, or <c>ModName: entry</c>
/// for one mod assembly alone. Records which entries were actually needed so stale ones can be reported.
/// </summary>
internal sealed class OptionalNames
{
    private readonly Dictionary<string, string> _entries = new(StringComparer.Ordinal);
    public readonly HashSet<string> Used = new(StringComparer.Ordinal);

    public OptionalNames(string path, string modName)
    {
        foreach (string raw in File.ReadAllLines(path))
        {
            string line = raw.Split('#')[0].Trim();
            if (line.Length == 0) continue;
            string entry = line;
            int colon = line.IndexOf(':');
            if (colon > 0 && (colon + 1 >= line.Length || line[colon + 1] != ':'))
            {
                string scope = line[..colon].Trim();
                if (!string.Equals(scope, modName, StringComparison.Ordinal)) continue;
                entry = line[(colon + 1)..].Trim();
            }
            _entries[entry] = line;
        }
    }

    public bool Use(string entry)
    {
        if (!_entries.TryGetValue(entry, out string? canonical)) return false;
        Used.Add(canonical);
        return true;
    }
}

/// <summary>The mod's own table of what differs between games (Cairn.Mods.GameHas) and the classes marked with it.</summary>
internal sealed class Facts
{
    private readonly MethodInfo _on;
    private readonly object _line;
    public readonly HashSet<string> Excused = new();

    public Facts(Assembly mod, string line, Report report)
    {
        var lineType = mod.GetType("Cairn.Mods.GameLine", true)!;
        var parse = lineType.GetMethod("Parse")!;
        _line = parse.Invoke(null, new object[] { line }) ?? throw new ArgumentException($"not a game line: {line}");
        var has = mod.GetType("Cairn.Mods.GameHas", true)!;
        _on = has.GetMethod("On")!;
        // The mod would ask the running game; here the game is not running. Set before anything of the mod's runs.
        (has.GetField("_line", BindingFlags.NonPublic | BindingFlags.Static) ?? throw new MissingFieldException("Cairn.Mods.GameHas._line")).SetValue(null, _line);

        // A fact that is the same on every game the mod is for is left over from one it no longer supports.
        var lines = (mod.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "CairnGameLines")?.Value ?? "")
            .Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(l => parse.Invoke(null, new object[] { l })!).ToList();
        foreach (string fact in (IEnumerable<string>)has.GetProperty("Facts")!.GetValue(null)!)
            if (lines.Select(l => (bool)_on.Invoke(null, new[] { fact, l })!).Distinct().Count() < 2)
                report.Fault("fact", fact, "the same on every game version the mod is for; take it out with the code it guards");
    }

    /// <summary>Whether a class, or one it stands in, is marked as not for this game: what it names may be missing.</summary>
    public bool Excuse(Type type)
    {
        for (Type? t = type; t != null; t = t.DeclaringType)
            foreach (var a in t.GetCustomAttributesData())
            {
                bool needs = a.AttributeType.FullName == "Cairn.Mods.GameNeedsAttribute", lacks = a.AttributeType.FullName == "Cairn.Mods.GameLacksAttribute";
                if (!needs && !lacks) continue;
                if ((bool)_on.Invoke(null, new[] { a.ConstructorArguments[0].Value!, _line })! == needs) continue;
                Excused.Add(t.Name);
                return true;
            }
        return false;
    }
}
