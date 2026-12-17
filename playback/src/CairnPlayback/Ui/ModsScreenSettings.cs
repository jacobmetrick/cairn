using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes.Screens.ModdingScreen;

namespace CairnPlayback;

/// <summary>
/// Playback's settings on the game's own Mods screen (main menu → Mods): when Cairn Playback is selected, a small panel
/// under its name lets the player choose the replay overlay skin ("Slay the Spire 2" or "VHS"). Plain Godot controls,
/// no other mod needed; each pick writes <c>config.json</c> at once via <see cref="PlaybackConfig.SetSkin"/>.
/// </summary>
internal static class ModsScreenSettings
{
    public const string PanelName = "CairnPlaybackSettings";

    private static readonly Color Gold = new(0.94f, 0.78f, 0.32f);
    private static readonly Color Cream = new(1f, 0.96f, 0.89f);
    private static readonly Color Muted = new(0.74f, 0.8f, 0.78f, 0.9f);

    private static readonly (OverlaySkin Skin, string Name)[] Skins =
    {
        (OverlaySkin.SlayTheSpire2, "CairnSkinSts2"),
        (OverlaySkin.Vhs, "CairnSkinVhs"),
    };

    public static void OnFilled(NModInfoContainer container, Mod? mod)
    {
        var panel = container.GetNodeOrNull<Control>(PanelName);
        if (mod?.manifest?.id != PlaybackStorage.ModId)
        {
            if (panel != null) panel.Visible = false;
            return;
        }
        panel ??= Build(container);
        panel.Visible = true;
        RefreshButtons(panel);
    }

    public static void OnCleared(NModInfoContainer container)
    {
        if (container.GetNodeOrNull<Control>(PanelName) is { } panel) panel.Visible = false;
    }

    private static Control Build(NModInfoContainer container)
    {
        var bold = LoadFont("res://themes/kreon_bold_glyph_space_one.tres");
        var regular = LoadFont("res://themes/kreon_regular_glyph_space_one.tres");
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
        box.AddChild(MakeLabel("Cairn Playback settings", bold, 20, Gold));
        box.AddChild(MakeLabel("Overlay skin", bold, 16, Cream));

        var row = new HBoxContainer { Name = "CairnSkinChoices" };
        row.AddThemeConstantOverride("separation", 10);
        foreach (var (skin, name) in Skins)
        {
            var s = skin;
            var btn = new Button
            {
                Name = name,
                Text = skin.DisplayName(),
                FocusMode = Control.FocusModeEnum.All,
                CustomMinimumSize = new Vector2(140, 36),
            };
            btn.AccessibilityName = $"Overlay skin: {skin.DisplayName()}";
            if (bold != null) btn.AddThemeFontOverride("font", bold);
            btn.AddThemeFontSizeOverride("font_size", 16);
            btn.AddThemeStyleboxOverride("focus", UiKit.FocusStyle());
            btn.Pressed += () =>
            {
                PlaybackConfig.SetSkin(s);
                RefreshButtons(panel);
            };
            row.AddChild(btn);
        }
        box.AddChild(row);

        var about = MakeLabel(
            "Choose between the game's tooltip style (Slay the Spire 2) and an 80s/90s VHS deck faceplate with a neon-green counter (VHS). You can also switch live inside the replay overlay's Details menu.",
            regular, 14, Muted);
        about.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(about);

        container.AddChild(panel);
        return panel;
    }

    private static void RefreshButtons(Control panel)
    {
        var active = PlaybackConfig.Current.Skin;
        foreach (var (skin, name) in Skins)
        {
            if (panel.FindChild(name, true, false) is not Button btn) continue;
            bool selected = skin == active;
            var s = new StyleBoxFlat
            {
                BgColor = selected ? new Color(0.14f, 0.16f, 0.22f, 1f) : new Color(0.08f, 0.10f, 0.14f, 0.95f),
                BorderColor = selected ? Gold : new Color(0.32f, 0.38f, 0.46f, 0.9f),
                ContentMarginLeft = 14, ContentMarginRight = 14, ContentMarginTop = 6, ContentMarginBottom = 6,
            };
            s.SetBorderWidthAll(selected ? 2 : 1);
            s.SetCornerRadiusAll(5);
            btn.AddThemeStyleboxOverride("normal", s);
            btn.AddThemeStyleboxOverride("hover", s);
            btn.AddThemeStyleboxOverride("pressed", s);
            btn.AddThemeColorOverride("font_color", selected ? Gold : Cream);
            btn.AddThemeColorOverride("font_hover_color", selected ? Gold : Colors.White);
            btn.AddThemeColorOverride("font_pressed_color", Gold);
        }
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
internal static class PlaybackModInfoFillPatch
{
    private static void Postfix(NModInfoContainer __instance, Mod mod)
    {
        try { ModsScreenSettings.OnFilled(__instance, mod); }
        catch (Exception ex) { ModEntry.LogError($"Mods screen settings panel (the screen is unaffected): {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(NModInfoContainer), nameof(NModInfoContainer.Clear))]
internal static class PlaybackModInfoClearPatch
{
    private static void Postfix(NModInfoContainer __instance)
    {
        try { ModsScreenSettings.OnCleared(__instance); }
        catch (Exception ex) { ModEntry.LogError($"Mods screen settings panel (the screen is unaffected): {ex.Message}"); }
    }
}
