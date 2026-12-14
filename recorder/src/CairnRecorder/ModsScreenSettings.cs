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

    private static readonly Color Gold = new(0.94f, 0.78f, 0.32f);
    private static readonly Color Cream = new(1f, 0.96f, 0.89f);
    private static readonly Color Muted = new(0.74f, 0.8f, 0.78f, 0.9f);

    /// <summary>The rows: the check box's node name, its label, what it does, and the setting it reads and writes.</summary>
    private static readonly (string Name, string Label, string About, Func<RecorderConfig, bool> Get, Action<RecorderConfig, bool> Set, string Key)[] Rows =
    {
        ("CairnRecordRuns", "Record runs", "Record each run you play to a tape in the Recorder's storage.",
            c => c.Enabled, (c, v) => c.Enabled = v, "enabled"),
        ("CairnRecordTakeOver", "Record a taken-over run",
            "When you take over a replay in Cairn Playback, record what you play from there as a new tape branched from the replayed one.",
            c => c.RecordTakeOver, (c, v) => c.RecordTakeOver = v, "record_take_over"),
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
        panel ??= Build(container);
        panel.Visible = true;
        // The values as they are now (config.json, read at start, or changed here).
        foreach (var row in Rows)
            if (panel.FindChild(row.Name, true, false) is CheckBox box) box.SetPressedNoSignal(row.Get(RecorderConfig.Current));
    }

    public static void OnCleared(NModInfoContainer container)
    {
        if (container.GetNodeOrNull<Control>(PanelName) is { } panel) panel.Visible = false;
    }

    private static Control Build(NModInfoContainer container)
    {
        var bold = LoadFont("res://themes/kreon_bold_glyph_space_one.tres");
        var regular = LoadFont("res://themes/kreon_regular_glyph_space_one.tres");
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
        box.AddChild(MakeLabel("Cairn Recorder settings", bold, 20, Gold));
        foreach (var row in Rows)
        {
            var check = new CheckBox
            {
                Name = row.Name,
                Text = row.Label,
                FocusMode = Control.FocusModeEnum.All,
                ButtonPressed = row.Get(RecorderConfig.Current),
            };
            if (bold != null) check.AddThemeFontOverride("font", bold);
            check.AddThemeFontSizeOverride("font_size", 18);
            check.AddThemeColorOverride("font_color", Cream);
            var (name, key, set) = (row.Name, row.Key, row.Set);
            check.Toggled += on =>
            {
                set(RecorderConfig.Current, on);
                RecorderConfig.Save();
                ModEntry.Log($"Setting {key}: {(on ? "on" : "off")} (Mods screen, written to {RecorderStorage.ConfigName}).");
            };
            box.AddChild(check);
            var about = MakeLabel(row.About, regular, 14, Muted);
            about.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            box.AddChild(about);
        }
        box.AddChild(MakeLabel($"Kept in the Recorder's {RecorderStorage.ConfigName}; takes effect at once.", regular, 13, Muted));
        container.AddChild(panel);
        return panel;
    }

    private static Label MakeLabel(string text, Font? font, int size, Color color)
    {
        var label = new Label { Text = text };
        if (font != null) label.AddThemeFontOverride("font", font);
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }

    private static Font? LoadFont(string path) => ResourceLoader.Exists(path) ? GD.Load<Font>(path) : null;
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
