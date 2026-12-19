using Cairn.Mods;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes.Screens.ModdingScreen;

namespace CairnRecorder;

/// <summary>
/// The Recorder's settings on the game's own Mods screen (main menu → Mods, 1.16.0): when this mod is the selected one, a
/// small panel under its name, as Run History Plus and Run Resumer show theirs (`docs/research/REPLAY-MODS-TIER2.md`).
/// Plain Godot controls, no other mod needed (the user's choice of 2026-12-13 over BaseLib's screen: a mod that subclasses
/// BaseLib's config class does not load without BaseLib, since the game reads every type of a mod's DLL). Each change is
/// written to <c>config.json</c> at once (<see cref="RecorderConfig.Save"/>), which stays where the settings live.
/// </summary>
internal static class ModsScreenSettings
{
    public const string PanelName = "CairnRecorderSettings";

    /// <summary>The rows: the check box's node name, the keys of its label and of what it does, and the setting it reads and writes.</summary>
    private static readonly (string Name, string Label, string About, Func<RecorderConfig, bool> Get, Action<RecorderConfig, bool> Set, string Key)[] Rows =
    {
        ("CairnRecordTakeOver", "settings.take_over", "settings.take_over_about",
            c => c.RecordTakeOver, (c, v) => c.RecordTakeOver = v, "record_take_over"),
        ("CairnRecordAttention", "settings.attention", "settings.attention_about",
            c => c.RecordAttention, (c, v) => c.RecordAttention = v, "record_attention"),
    };

    /// <summary>The info panel shows a mod: this one gets the settings panel, any other hides it.</summary>
    public static void OnFilled(NModInfoContainer container, Mod? mod)
    {
        var panel = container.GetNodeOrNull<Control>(PanelName);
        if (mod?.manifest?.id != RecorderStorage.ModId)
        {
            if (panel != null) panel.Visible = false;
            return;
        }
        ModsScreenPanel.TranslateDescription(container, mod.manifest.description);
        panel ??= Build(container);
        panel.Visible = true;
        // The values as they are now (config.json, read at start, or changed here).
        foreach (var row in Rows)
            if (panel.FindChild(row.Name, true, false) is CheckBox box) box.SetPressedNoSignal(row.Get(RecorderConfig.Current));
        _mod = mod;
    }

    private static Mod? _mod;

    public static void OnCleared(NModInfoContainer container)
    {
        if (container.GetNodeOrNull<Control>(PanelName) is { } panel) panel.Visible = false;
    }

    private static Control Build(NModInfoContainer container)
    {
        // Where the mod's picture would be (this mod has none), under its name: as the other mods' panels sit.
        float top = container.GetNodeOrNull<Control>("ModImage") is { } image && image.Position.Y > 40 ? image.Position.Y : 108;
        var panel = new PanelContainer
        {
            Name = PanelName,
            AnchorLeft = 0, AnchorRight = 1, AnchorTop = 0, AnchorBottom = 0,
            OffsetLeft = 24, OffsetRight = -24, OffsetTop = top,
            GrowHorizontal = Control.GrowDirection.Both,
            MouseFilter = Control.MouseFilterEnum.Stop,
        };
        var style = new StyleBoxFlat { BgColor = new Color(0.06f, 0.08f, 0.12f, 0.92f), BorderColor = new Color(0.35f, 0.42f, 0.5f) };
        style.SetBorderWidthAll(1);
        style.SetCornerRadiusAll(6);
        style.ContentMarginLeft = style.ContentMarginRight = 14;
        style.ContentMarginTop = style.ContentMarginBottom = 12;
        panel.AddThemeStyleboxOverride("panel", style);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 8);
        panel.AddChild(box);
        box.AddChild(TextsInGame.Label(Texts.Get("settings.title"), ModsScreenPanel.Bold, 20, ModsScreenPanel.Gold));
        foreach (var row in Rows)
        {
            var (key, set) = (row.Key, row.Set);
            box.AddChild(ModsScreenPanel.Check(row.Name, Texts.Get(row.Label), row.Get(RecorderConfig.Current), on =>
            {
                set(RecorderConfig.Current, on);
                RecorderConfig.Save();
                ModEntry.Log($"Setting {key}: {(on ? "on" : "off")} (Mods screen, written to {RecorderStorage.ConfigName}).");
            }));
            box.AddChild(TextsInGame.Label(Texts.Get(row.About), ModsScreenPanel.Regular, 14, ModsScreenPanel.Muted, wrap: true));
        }
        ModsScreenPanel.AddLanguage(box, RecorderConfig.Current.KeepEnglish, on =>
        {
            RecorderConfig.Current.KeepEnglish = on;
            RecorderConfig.Save();
            ModEntry.Log($"Setting keep_english: {(on ? "on" : "off")} (Mods screen, written to {RecorderStorage.ConfigName}).");
            // The whole page again in the other language, once this click is over.
            Callable.From(() =>
            {
                if (!GodotObject.IsInstanceValid(container) || _mod == null) return;
                container.RemoveChild(panel);
                panel.QueueFree();
                container.Fill(_mod);
                (container.FindChild(ModsScreenPanel.KeepEnglishName, true, false) as Control)?.GrabFocus();
            }).CallDeferred();
        });
        container.AddChild(panel);
        return panel;
    }
}

[HarmonyPatch(typeof(NModInfoContainer), nameof(NModInfoContainer.Fill))]
internal static class ModInfoFillPatch
{
    private static void Postfix(NModInfoContainer __instance, Mod mod)
    {
        try { ModsScreenSettings.OnFilled(__instance, mod); }
        catch (Exception ex) { ModEntry.LogError($"Mods screen settings panel (the screen is unaffected): {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(NModInfoContainer), nameof(NModInfoContainer.Clear))]
internal static class ModInfoClearPatch
{
    private static void Postfix(NModInfoContainer __instance)
    {
        try { ModsScreenSettings.OnCleared(__instance); }
        catch (Exception ex) { ModEntry.LogError($"Mods screen settings panel (the screen is unaffected): {ex.Message}"); }
    }
}
