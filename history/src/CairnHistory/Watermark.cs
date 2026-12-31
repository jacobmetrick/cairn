using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Debug;

namespace CairnHistory;

/// <summary>
/// The game's version, date and mod count at the top right, which lie where our buttons are. Away while one of our pages is shown, and back after it. The main menu has one and a run another.
/// </summary>
[HarmonyPatch(typeof(NDebugInfoLabelManager), nameof(NDebugInfoLabelManager._Ready))]
internal static class Watermark
{
    private static readonly List<NDebugInfoLabelManager> There = [];
    /// <summary>Those that were shown, and only those come back.</summary>
    private static readonly List<Control> Away = [];

    private static void Postfix(NDebugInfoLabelManager __instance)
    {
        There.RemoveAll(m => !GodotObject.IsInstanceValid(m));
        There.Add(__instance);
    }

    public static void Hide()
    {
        foreach (var manager in There.Where(m => GodotObject.IsInstanceValid(m) && m.IsInsideTree()))
            foreach (string name in new[] { "%ReleaseInfo", "%ModdedWarning", "%DebugSeed" })
                if (manager.GetNodeOrNull<Control>(name) is { Visible: true } label) { label.Visible = false; Away.Add(label); }
    }

    public static void Show()
    {
        foreach (var label in Away.Where(GodotObject.IsInstanceValid)) label.Visible = true;
        Away.Clear();
    }
}
