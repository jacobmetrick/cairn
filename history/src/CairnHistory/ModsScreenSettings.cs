using Cairn.Mods;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes.Screens.ModdingScreen;

namespace CairnHistory;

/// <summary>On the game's Mods screen: the description in the player's language, and "Keep this mod in English". In English there is nothing to set.</summary>
internal static class ModsScreenSettings
{
    public const string PanelName = "CairnHistorySettings";

    public static void OnFilled(NModInfoContainer container, Mod? mod)
    {
        if (container.GetNodeOrNull<Control>(PanelName) is { } old) { container.RemoveChild(old); old.QueueFree(); }
        if (mod?.manifest?.id != HistoryStorage.ModId) return;
        ModsScreenPanel.TranslateDescription(container, mod.manifest.description);
        if (!Texts.HasTranslation) return;
        var panel = Look.Panel(PanelName, 14);
        panel.SetAnchorsPreset(Control.LayoutPreset.BottomWide);
        (panel.OffsetLeft, panel.OffsetRight, panel.OffsetBottom, panel.GrowVertical) = (24, -24, -24, Control.GrowDirection.Begin);
        var box = Look.Column(8);
        panel.AddChild(box);
        ModsScreenPanel.AddLanguage(box, HistoryConfig.Current.KeepEnglish, on =>
        {
            HistoryConfig.Current.KeepEnglish = on;
            HistoryConfig.Save();
            // The whole page again in the other language, once this click is over.
            Callable.From(() =>
            {
                if (!GodotObject.IsInstanceValid(container)) return;
                container.Fill(mod);
                (container.FindChild(ModsScreenPanel.KeepEnglishName, true, false) as Control)?.GrabFocus();
            }).CallDeferred();
        });
        container.AddChild(panel);
    }
}

[HarmonyPatch(typeof(NModInfoContainer), nameof(NModInfoContainer.Fill))]
internal static class HistoryModInfoFillPatch
{
    private static void Postfix(NModInfoContainer __instance, Mod mod)
    {
        try { ModsScreenSettings.OnFilled(__instance, mod); }
        catch (Exception ex) { ModEntry.LogError($"Settings panel (the screen is unaffected): {ex.GetType().Name}"); }
    }
}
