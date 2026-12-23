using Cairn.Mods;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes.Screens.ModdingScreen;

namespace CairnPlayback;

/// <summary>
/// Playback's settings on the game's own Mods screen (main menu → Mods): when Cairn Playback is selected, a small panel
/// under its name lets the player choose the replay overlay skin ("Slay the Spire 2" or "VHS"), and shortcut mode with its
/// "Never show the overlay" (0.54.0). Plain Godot controls,
/// no other mod needed; each pick writes <c>config.json</c> at once via <see cref="PlaybackConfig.SetSkin"/>.
/// </summary>
internal static class ModsScreenSettings
{
    public const string PanelName = "CairnPlaybackSettings";

    private static readonly Color Gold = ModsScreenPanel.Gold, Cream = ModsScreenPanel.Cream;

    private static Mod? _mod;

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
        ModsScreenPanel.TranslateDescription(container, mod.manifest.description);
        _mod = mod;
        panel ??= Build(container);
        panel.Visible = true;
        // Shortcut mode may have been switched from a replay's Details since the panel was made.
        (panel.FindChild("CairnShortcutMode", true, false) as CheckBox)?.SetPressedNoSignal(PlaybackConfig.Current.ShortcutMode);
        ShowNeverShow(panel, PlaybackConfig.Current.ShortcutMode);
        RefreshButtons(panel);
    }

    public static void OnCleared(NModInfoContainer container)
    {
        if (container.GetNodeOrNull<Control>(PanelName) is { } panel) panel.Visible = false;
    }

    private static Control Build(NModInfoContainer container)
    {
        var bold = ModsScreenPanel.Bold;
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
        box.AddChild(TextsInGame.Label(Texts.Get("settings.title"), bold, 20, Gold));
        box.AddChild(TextsInGame.Label(Texts.Get("settings.look"), bold, 16, Cream));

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
            btn.AccessibilityName = Texts.Get("settings.look_name", skin.DisplayName());
            if (bold != null) btn.AddThemeFontOverride("font", bold);
            btn.AddThemeFontSizeOverride("font_size", 16);
            // Wired as the overlay's buttons, so the game's confirm (a controller, the keyboard) picks it too, not only the mouse.
            UiKit.Wire(btn, () =>
            {
                PlaybackConfig.SetSkin(s);
                RefreshButtons(panel);
            });
            row.AddChild(btn);
        }
        box.AddChild(row);

        box.AddChild(TextsInGame.Label(Texts.Get("settings.look_about"), ModsScreenPanel.Regular, 14, ModsScreenPanel.Muted, wrap: true));
        box.AddChild(ModsScreenPanel.Check("CairnShortcutMode", Texts.Get("settings.shortcuts"), PlaybackConfig.Current.ShortcutMode, on =>
        {
            PlaybackConfig.SetShortcutMode(on);
            ShowNeverShow(panel, on);
        }));
        box.AddChild(TextsInGame.Label(Texts.Get("settings.shortcuts_about"), ModsScreenPanel.Regular, 14, ModsScreenPanel.Muted, wrap: true));
        // Only with shortcut mode on: without the overlay and the shortcuts a replay could not be controlled at all.
        var never = new VBoxContainer { Name = NeverShowName };
        never.AddThemeConstantOverride("separation", 8);
        never.AddChild(ModsScreenPanel.Check("CairnNeverShow", Texts.Get("settings.never_show"), PlaybackConfig.Current.NeverShowOverlay, PlaybackConfig.SetNeverShowOverlay));
        never.AddChild(TextsInGame.Label(Texts.Get("settings.never_show_about"), ModsScreenPanel.Regular, 14, ModsScreenPanel.Muted, wrap: true));
        box.AddChild(never);
        ShowNeverShow(panel, PlaybackConfig.Current.ShortcutMode);
        ModsScreenPanel.AddLanguage(box, PlaybackConfig.Current.KeepEnglish, on =>
        {
            PlaybackConfig.Current.KeepEnglish = on;
            PlaybackConfig.Save();
            ModEntry.Log($"keep this mod in English: {(on ? "on" : "off")}");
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

    private const string NeverShowName = "CairnNeverShowRow";

    private static void ShowNeverShow(Control panel, bool shown)
    {
        if (panel.FindChild(NeverShowName, true, false) is Control row) row.Visible = shown;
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
