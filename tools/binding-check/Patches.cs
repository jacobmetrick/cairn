using System.Reflection;
using HarmonyLib;

namespace BindingCheck;

/// <summary>
/// Applies every patch of the mod to the game's methods, as its start does: target names, overloads, parameter names, result
/// types, transpilers and <c>Prepare</c>. Then the patches a class applies by hand, through its static <c>Install(Harmony)</c>.
/// Those log what fails and go on, so what they print as an error counts as a fault.
/// </summary>
internal sealed class Patches
{
    private static readonly List<string> Errors = new();
    private readonly Assembly _mod;
    private readonly Type[] _types;
    private readonly Facts _facts;
    private readonly Report _report;

    public Patches(Assembly mod, Type[] types, Facts facts, Report report) { _mod = mod; _types = types; _facts = facts; _report = report; }

    public (int Applied, List<string> Skipped) Apply()
    {
        var harmony = new Harmony("cairn.binding-check");
        MuteGodot(harmony);
        int applied = 0;
        var skipped = new List<string>();
        foreach (var type in _types)
        {
            try
            {
                if (!type.IsDefined(typeof(HarmonyAttribute), false)
                    && !type.GetMethods(Program.All).Any(m => m.IsDefined(typeof(HarmonyAttribute), false))) continue;
                if (_facts.Excuse(type)) continue; // as the mods leave it out (Cairn.Mods.GamePatches)
                if (harmony.CreateClassProcessor(type).Patch() is { Count: > 0 }) applied++;
                else skipped.Add(type.Name);
            }
            catch (Exception e) { _report.Fault("patch", type.FullName!, Deepest(e)); }
        }
        foreach (var install in _types.Where(t => !t.ContainsGenericParameters && !_facts.Excuse(t))
                     .Select(t => t.GetMethod("Install", Program.All, null, new[] { typeof(Harmony) }, null)).Where(m => m is { IsStatic: true }))
        {
            Errors.Clear();
            try { install!.Invoke(null, new object[] { harmony }); applied++; }
            catch (Exception e) { _report.Fault("patch", Program.Name(install!), Deepest(e)); }
            foreach (string error in Errors) _report.Fault("patch", Program.Name(install!), error);
        }
        return (applied, skipped);
    }

    private static string Deepest(Exception e)
    {
        while (e.InnerException != null) e = e.InnerException;
        return e.Message;
    }

    /// <summary>Godot's prints need the running engine (they crash without it): swallowed, the errors kept.</summary>
    private static void MuteGodot(Harmony harmony)
    {
        Type? gd;
        try { gd = Assembly.Load("GodotSharp").GetType("Godot.GD"); }
        catch (FileNotFoundException) { return; } // the self-test's game has none
        foreach (var m in gd!.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            if (m.Name.StartsWith("Print", StringComparison.Ordinal) || m.Name.StartsWith("Push", StringComparison.Ordinal))
                harmony.Patch(m, prefix: new HarmonyMethod(typeof(Patches), m.Name.Contains("Err") ? nameof(KeepError) : nameof(Swallow)));
    }

    private static bool Swallow() => false;

    private static bool KeepError(object[] __args)
    {
        Errors.Add(string.Concat(__args.SelectMany(a => a is object[] many ? many : new[] { a })));
        return false;
    }
}
