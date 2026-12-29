using Cairn.Mods;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.ModdingScreen;

namespace CairnSync;

/// <summary>
/// A few lines in the main menu while runs can't be sent without the player: nothing was ever connected, or the open profile is signed out, its storage
/// is full or the mod too old. It takes no focus and stops nothing. It is there until it is settled or put off (<see cref="Dismissals"/>); opening the
/// settings alone settles nothing. What passes by itself (no network) is only on the settings panel.
/// </summary>
internal static class Notice
{
    public const string PanelName = "CairnSyncNotice", TextName = "CairnNoticeText", OpenName = "CairnNoticeOpen", LaterName = "CairnNoticeLater", NeverName = "CairnNoticeNever";

    private static NMainMenu? _menu;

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
        if (What() is not var (key, text) || Syncing.Dismissals.IsHidden(key)) return;
        var panel = Build(key, text);
        panel.Visible = !menu.SubmenuStack.SubmenusOpen;
        menu.AddChild(panel);
        // Under the game's own pages and pop-ups.
        menu.MoveChild(panel, menu.SubmenuStack.GetParent() == menu ? menu.SubmenuStack.GetIndex() : 0);
    }

    /// <summary>What there is to say: under which key it can be put off, and the text's key.</summary>
    private static (string Key, string Text)? What()
    {
        if (!Syncing.Dismissals.EverConnected) return (Dismissals.First, "notice.first");
        if (Syncing.OpenProfile() is not { } profile || Syncing.Connections.Of(profile) is not { } connection) return null;
        if (!connection.Ended) Syncing.Dismissals.Settled(Dismissals.Key("sync.ended", profile));
        string? problem = connection.Ended ? "sync.ended" : Syncing.Syncer.StateOf(profile).Problem;
        return problem is "sync.ended" or "sync.full" or "sync.too_old" ? (Dismissals.Key(problem, profile), problem) : null;
    }

    private static Control Build(string key, string what)
    {
        var panel = new PanelContainer { Name = PanelName, Position = new Vector2(40, 120), CustomMinimumSize = new Vector2(380, 0), MouseFilter = Control.MouseFilterEnum.Stop };
        panel.AddThemeStyleboxOverride("panel", ModsScreenSettings.Style(new Color(0.06f, 0.08f, 0.12f, 0.92f), ModsScreenPanel.Gold, 14, 12));
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 8);
        panel.AddChild(box);
        box.AddChild(TextsInGame.Label("Cairn Sync", ModsScreenPanel.Bold, 20, ModsScreenPanel.Gold));
        var text = TextsInGame.Label(Texts.Get(what), ModsScreenPanel.Regular, 18, ModsScreenPanel.Cream, wrap: true);
        text.Name = TextName;
        text.CustomMinimumSize = new Vector2(350, 0);
        box.AddChild(text);
        // On two lines where they need it: the game's title begins right beside.
        var row = new HFlowContainer();
        foreach (string gap in new[] { "h_separation", "v_separation" }) row.AddThemeConstantOverride(gap, 8);
        box.AddChild(row);
        var buttons = new List<Button>
        {
            ModsScreenSettings.Button(OpenName, "notice.open", OpenSettings),
            ModsScreenSettings.Button(LaterName, "earlier.not_now", () => { Syncing.Dismissals.PutOff(key); ModsScreenSettings.Later(); }),
        };
        // Not connecting can be a choice. Runs that stay behind without a word can't, so the others only wait.
        if (key == Dismissals.First) buttons.Add(ModsScreenSettings.Button(NeverName, "notice.never", () => { Syncing.Dismissals.Never(key); ModsScreenSettings.Later(); }));
        foreach (var button in buttons)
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
