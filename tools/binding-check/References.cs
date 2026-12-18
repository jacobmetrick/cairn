using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace BindingCheck;

/// <summary>
/// Reads every method's code, generic ones too, for what compiling and patching do not report: a game member that is there
/// but not public on this version (it compiles, and throws when called), what generic code names, and members looked up by a
/// string (<c>typeof(T).GetField("x")</c>, <c>AccessTools.Method(typeof(T), "x")</c>, <c>FieldRefAccess&lt;T, F&gt;("x")</c>,
/// <c>TypeByName("x")</c>). A lookup on a type only known at run time is not seen.
/// </summary>
internal sealed class References
{
    private static readonly Dictionary<short, OpCode> Codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!).ToDictionary(c => c.Value);

    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    private readonly string _dll;
    private readonly Assembly _mod, _game;
    private readonly Type[] _types;
    private readonly Facts _facts;
    private readonly Report _report;
    private readonly string _optionalFile;
    private readonly HashSet<string> _optional;

    public int Count { get; private set; }
    public int Names { get; private set; }

    public References(string dll, Assembly mod, Assembly game, Type[] types, Facts facts, string optional, Report report)
    {
        (_dll, _mod, _game, _types, _facts, _report, _optionalFile) = (dll, mod, game, types, facts, report, optional);
        _optional = File.ReadAllLines(optional).Select(l => l.Split('#')[0].Trim()).Where(l => l.Length > 0).ToHashSet(StringComparer.Ordinal);
    }

    public void Check()
    {
        using var pe = new PEReader(File.OpenRead(_dll));
        var metadata = pe.GetMetadataReader();
        foreach (var type in _types)
            foreach (var method in Program.MethodsOf(type, _report))
            {
                if (!Program.HasBody(method)) continue;
                int rva = metadata.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(method.MetadataToken)).RelativeVirtualAddress;
                if (rva != 0) Read(type, method, pe.GetMethodBody(rva).GetILBytes()!);
            }
    }

    private void Read(Type type, MethodBase method, byte[] il)
    {
        var typeArgs = type.IsGenericType ? type.GetGenericArguments() : null;
        var methodArgs = method.IsGenericMethodDefinition ? method.GetGenericArguments() : null;
        Type? named = null;                         // the typeof just loaded
        (Type? On, string Name)? text = null;       // the string loaded last, with the typeof before it
        for (int at = 0; at < il.Length;)
        {
            short value = il[at++];
            if (value == 0xFE) value = (short)(0xFE00 | il[at++]);
            var code = Codes[value];
            int operand = at;
            at += code.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, at),
                _ => 4,
            };
            if (code.OperandType == OperandType.InlineString)
            {
                text = (named, _mod.ManifestModule.ResolveString(BitConverter.ToInt32(il, operand)));
                named = null;
                continue;
            }
            if (code.OperandType is not (OperandType.InlineMethod or OperandType.InlineField or OperandType.InlineType or OperandType.InlineTok)) continue;
            MemberInfo? member;
            try { member = _mod.ManifestModule.ResolveMember(BitConverter.ToInt32(il, operand), typeArgs, methodArgs); }
            catch (Exception e)
            {
                // Compiling said so already, where it could compile the method.
                if (!_report.Failed.Contains(method.MetadataToken) && !_facts.Excuse(type))
                    _report.Fault("reference", Program.Name(method), e.GetBaseException().Message);
                continue;
            }
            if (member == null) continue;
            Count++;
            if (NotOpen(type, member) is { } why && !_facts.Excuse(type)) _report.Fault("access", Program.Name(method), why);
            if (code == OpCodes.Ldtoken) { named = member as Type; continue; }
            if (code.OperandType != OperandType.InlineMethod || member is not MethodBase called) continue;
            if (called.DeclaringType == typeof(Type) && called.Name == nameof(Type.GetTypeFromHandle)) continue;
            named = null;
            if (text is { } looked && Lookup(called, looked.On) is { } on)
            {
                Names++;
                Find(type, method, on.Type, looked.Name, on.TypeName);
                text = null;
            }
        }
    }

    /// <summary>Why the mod's class may not use a game member on this version, or null.</summary>
    private string? NotOpen(Type from, MemberInfo member)
    {
        var home = member as Type ?? member.DeclaringType;
        while (home is { HasElementType: true }) home = home.GetElementType();
        if (home == null || home.IsGenericParameter || home.Assembly != _game) return null;
        if (!home.IsVisible && !(home.IsNestedFamily && Derives(from, home.DeclaringType!))) return $"{home.FullName} is not public on this game";
        bool open = member switch
        {
            MethodBase m => m.IsPublic || ((m.IsFamily || m.IsFamilyOrAssembly) && Derives(from, home)),
            FieldInfo f => f.IsPublic || ((f.IsFamily || f.IsFamilyOrAssembly) && Derives(from, home)),
            _ => true,
        };
        return open ? null : $"{home.FullName}.{member.Name} is not public on this game";
    }

    private static bool Derives(Type from, Type home)
    {
        if (home.IsGenericType) home = home.GetGenericTypeDefinition();
        for (Type? outer = from; outer != null; outer = outer.DeclaringType)
            for (Type? t = outer; t != null; t = t.BaseType)
                if ((t.IsGenericType ? t.GetGenericTypeDefinition() : t) == home) return true;
        return false;
    }

    /// <summary>For a call that looks something up by the string before it: the type it looks on, or that it names a type.</summary>
    private static (Type? Type, bool TypeName)? Lookup(MethodBase called, Type? before)
    {
        string home = called.DeclaringType?.FullName ?? "";
        if (home == "HarmonyLib.AccessTools")
        {
            if (called.Name == "TypeByName") return (null, true);
            if (called.Name is "FieldRefAccess" or "StaticFieldRefAccess" && called.IsGenericMethod && called.GetGenericArguments() is { Length: 2 } args
                && called.GetParameters() is { Length: 1 }) return (args[0], false);
            return before != null && called.Name is "Method" or "DeclaredMethod" or "Field" or "DeclaredField" or "Property" or "DeclaredProperty"
                or "PropertyGetter" or "PropertySetter" or "DeclaredPropertyGetter" or "DeclaredPropertySetter" or "FieldRefAccess" ? (before, false) : null;
        }
        return before != null && home == "System.Type" && called.Name is "GetField" or "GetMethod" or "GetProperty" or "GetEvent" or "GetNestedType" ? (before, false) : null;
    }

    private void Find(Type type, MethodBase method, Type? on, string name, bool typeName)
    {
        if (typeName)
        {
            if (!name.StartsWith("MegaCrit.", StringComparison.Ordinal) || _game.GetType(name) != null) return;
            if (!_optional.Contains(name) && !_facts.Excuse(type)) _report.Fault("name", Program.Name(method), $"the game has no type {name}");
            return;
        }
        if (on == null || on.IsGenericParameter || on.Assembly != _game) return;
        for (Type? t = on; t != null; t = t.BaseType)
            if (t.GetMember(name, Any).Length > 0) return;
        if (!_optional.Contains($"{on.Name}::{name}") && !_facts.Excuse(type))
            _report.Fault("name", Program.Name(method), $"{on.FullName} has no member \"{name}\"");
    }
}
