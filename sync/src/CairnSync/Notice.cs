using Cairn.Mods;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.ModdingScreen;

namespace CairnSync;

/// <summary>
/// A few lines in the main menu while the open profile's runs can't be sent without the player: signed out, storage full, mod too old. It takes no
/// focus and stops nothing; "Not now" hides it until the next launch. What passes by itself (no network) is only on the settings panel.
/// </summary>
internal static class Notice
{
    public const string PanelName = "CairnSyncNotice", TextName = "CairnNoticeText", OpenName = "CairnNoticeOpen", LaterName = "CairnNoticeLater";

    private static NMainMenu? _menu;
    private static readonly HashSet<(GameProfile, string)> Hidden = new();

    public static void OnMainMenu(NMainMenu menu)
    {
        _menu = menu;
        // Some of the game's pages let the menu show through.
        menu.SubmenuStack.StackModified += () => { if (menu.GetNodeOrNull<Control>(PanelName) is { } panel) panel.Visible = !menu.SubmenuStack.SubmenusOpen; };
        Refresh();
    }

    /// <summary>On the game's main thread. Outside the main menu it does nothing.</summary>
    public static void Refresh()
    {
        if (_menu is not { } menu || !GodotObject.IsInstanceValid(menu) || !menu.IsInsideTree()) return;
        if (menu.GetNodeOrNull(PanelName) is { } old) { menu.RemoveChild(old); old.QueueFree(); }
        if (Syncing.OpenProfile() is not { } profile || Syncing.Connections.Of(profile) is not { } connection) return;
        string? problem = connection.Ended ? "sync.ended" : Syncing.Syncer.StateOf(profile).Problem;
        if (problem is not ("sync.ended" or "sync.full" or "sync.too_old") || Hidden.Contains((profile, problem))) return;
        var panel = Build(profile, problem);
        panel.Visible = !menu.SubmenuStack.SubmenusOpen;
        menu.AddChild(panel);
        // Under the game's own pages and pop-ups.
        menu.MoveChild(panel, menu.SubmenuStack.GetParent() == menu ? menu.SubmenuStack.GetIndex() : 0);
    }

    private static Control Build(GameProfile profile, string problem)
    {
        var panel = new PanelContainer { Name = PanelName, Position = new Vector2(40, 120), CustomMinimumSize = new Vector2(380, 0), MouseFilter = Control.MouseFilterEnum.Stop };
        panel.AddThemeStyleboxOverride("panel", ModsScreenSettings.Style(new Color(0.06f, 0.08f, 0.12f, 0.92f), ModsScreenPanel.Gold, 14, 12));
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 8);
        panel.AddChild(box);
        box.AddChild(TextsInGame.Label("Cairn Sync", ModsScreenPanel.Bold, 20, ModsScreenPanel.Gold));
        var text = TextsInGame.Label(Texts.Get(problem), ModsScreenPanel.Regular, 18, ModsScreenPanel.Cream, wrap: true);
        text.Name = TextName;
        text.CustomMinimumSize = new Vector2(350, 0);
        box.AddChild(text);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        box.AddChild(row);
        foreach (var button in new[]
        {
            ModsScreenSettings.Button(OpenName, "notice.open", OpenSettings),
            ModsScreenSettings.Button(LaterName, "earlier.not_now", () => { Hidden.Add((profile, problem)); ModsScreenSettings.Later(); }),
        })
        {
            // Not in the way of the menu's own buttons for a controller, which reaches the page through Settings and Mods.
            button.FocusMode = Control.FocusModeEnum.None;
            row.AddChild(button);
        }
        return panel;
    }

    /// <summary>The Mods screen with this mod selected.</summary>
    private static void OpenSettings()
    {
        if (_menu is not { } menu || !GodotObject.IsInstanceValid(menu)) return;
        var screen = menu.SubmenuStack.PushSubmenuType<NModdingScreen>();
        // Its rows are there a moment later.
        Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(screen) && Rows(screen).FirstOrDefault(r => r.Mod?.manifest?.id == SyncStorage.ModId) is { } row) screen.OnRowSelected(row);
        }).CallDeferred();
    }

    private static IEnumerable<NModMenuRow> Rows(Node node) => node.GetChildren().SelectMany(c => c is NModMenuRow row ? [row] : Rows(c));
}

[HarmonyPatch(typeof(NMainMenu), nameof(NMainMenu._Ready))]
internal static class SyncMainMenuPatch
{
    private static void Postfix(NMainMenu __instance)
    {
        try { Notice.OnMainMenu(__instance); }
        catch (Exception ex) { ModEntry.LogError($"The notice in the main menu: {ex.GetType().Name}"); }
    }
}
