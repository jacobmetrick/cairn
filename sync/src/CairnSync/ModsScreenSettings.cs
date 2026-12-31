using Cairn.Mods;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.ModdingScreen;

namespace CairnSync;

/// <summary>
/// The panel on the game's Mods screen, as the Recorder's: connecting the open profile to a server. The part about the connection is made
/// again whenever something changes there; the rest stays.
/// </summary>
internal static class ModsScreenSettings
{
    public const string PanelName = "CairnSyncSettings", AddressName = "CairnServerAddress", CodeName = "CairnSignInCode", StateName = "CairnSyncState", WaitingName = "CairnSyncWaiting", EarlierName = "CairnEarlierRuns", SendEarlierName = "CairnSendEarlier", NotNowName = "CairnNotNow", UnmatchedName = "CairnUnmatched";
    public const string NewestName = "CairnOnlyNewest", AllowLinksName = "CairnAllowLinks";
    public const string ConnectName = "CairnConnect", CancelName = "CairnCancel", DisconnectName = "CairnDisconnect", OpenName = "CairnOpenPage", CopyName = "CairnCopyAddress";

    private static readonly Color Warning = new(1f, 0.62f, 0.45f);

    private static Mod? _mod;
    private static NModInfoContainer? _container;
    private static string _typed = "";
    /// <summary>The sign-in whose page was opened, so that it is opened once.</summary>
    private static Cairn.Client.SignInStarted? _opened;
    private static bool _didOpen, _copied;

    public static void OnFilled(NModInfoContainer container, Mod? mod)
    {
        var panel = container.GetNodeOrNull<Control>(PanelName);
        if (mod?.manifest?.id != SyncStorage.ModId)
        {
            if (panel != null) panel.Visible = false;
            return;
        }
        (_mod, _container) = (mod, container);
        ModsScreenPanel.TranslateDescription(container, mod.manifest.description);
        Syncing.Connector.Forget();
        panel ??= Build(container);
        panel.Visible = true;
        Refresh();
    }

    public static void OnCleared(NModInfoContainer container)
    {
        if (container.GetNodeOrNull<Control>(PanelName) is { } panel) panel.Visible = false;
    }

    /// <summary>Called on any thread when the sign-in goes on, or another profile is opened.</summary>
    public static void Later()
    {
        // Sending hundreds of files says so for each.
        if (Interlocked.Exchange(ref _queued, 1) == 0)
            Callable.From(() => ((SceneTree)Engine.GetMainLoop()).CreateTimer(0.1).Timeout += () => { _queued = 0; Refresh(); }).CallDeferred();
    }
    private static int _queued;

    private static Control Build(NModInfoContainer container)
    {
        float top = container.GetNodeOrNull<Control>("ModImage") is { } image && image.Position.Y > 40 ? image.Position.Y : 108;
        var panel = new PanelContainer
        {
            Name = PanelName, AnchorLeft = 0, AnchorRight = 1, AnchorTop = 0, AnchorBottom = 0, OffsetLeft = 24, OffsetRight = -24, OffsetTop = top,
            GrowHorizontal = Control.GrowDirection.Both, MouseFilter = Control.MouseFilterEnum.Stop,
        };
        panel.AddThemeStyleboxOverride("panel", Style(new Color(0.06f, 0.08f, 0.12f, 0.92f), new Color(0.35f, 0.42f, 0.5f), 14, 12));
        var box = Box("CairnSyncRows");
        panel.AddChild(box);
        box.AddChild(TextsInGame.Label(Texts.Get("settings.title"), ModsScreenPanel.Bold, 20, ModsScreenPanel.Gold));
        box.AddChild(Box("CairnConnection"));
        ModsScreenPanel.AddLanguage(box, SyncConfig.Current.KeepEnglish, on =>
        {
            SyncConfig.Current.KeepEnglish = on;
            SyncConfig.Save();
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
        panel.Resized += () => MakeRoom(container, panel);
        panel.VisibilityChanged += () => MakeRoom(container, panel);
        return panel;
    }

    private static void Refresh()
    {
        try
        {
            Notice.Refresh();
            if (_container is not { } container || !GodotObject.IsInstanceValid(container)) return;
            if (container.GetNodeOrNull<Control>(PanelName) is not { Visible: true } panel || panel.FindChild("CairnConnection", true, false) is not VBoxContainer box) return;
            // Not under the player's typing: another profile may be syncing.
            if (Syncing.Connector is { Step: ConnectStep.Idle, Problem: null } && box.FindChild(AddressName, true, false) is LineEdit field && field.IsEditing()) return;
            string? focused = panel.GetViewport()?.GuiGetFocusOwner() is { } owner && box.IsAncestorOf(owner) ? owner.Name : null;
            foreach (var old in box.GetChildren()) { box.RemoveChild(old); old.QueueFree(); }
            Fill(box);
            // The button that was pressed is gone: a controller goes on from the next one.
            if (focused != null) ((box.FindChild(focused, true, false) ?? FirstButton(box)) as Control)?.GrabFocus();
        }
        catch (Exception ex) { ModEntry.LogError($"Settings panel: {ex.GetType().Name}"); }
    }

    private static void Fill(VBoxContainer box)
    {
        var connector = Syncing.Connector;
        if (Syncing.OpenProfile() is not { } profile)
        {
            Line(box, "connect.no_profile", Warning);
            return;
        }
        if (connector.Step != ConnectStep.Idle && connector.Profile is { } its)
        {
            Head(box, Texts.Get("connect.for", its.Number));
            if (connector.Started is { } started) Waiting(box, started);
            else Line(box, "connect.starting", ModsScreenPanel.Cream);
            var row = Row(box);
            if (connector.Started is { } s)
            {
                if (GameHas.OpenLink) row.AddChild(Button(OpenName, "connect.open", () => { Browser.Open(s.SignInUrl); }));
                row.AddChild(Button(CopyName, _copied ? "connect.copied" : "connect.copy", () => { DisplayServer.ClipboardSet(s.SignInUrl); _copied = true; Later(); }));
            }
            row.AddChild(Button(CancelName, "connect.cancel", connector.Cancel));
            return;
        }
        if (Syncing.Connections.Of(profile) is { } connection)
        {
            Head(box, Texts.Get(connection.Ended ? "connect.was" : "connect.done", profile.Number, connection.UserName));
            box.AddChild(Named(TextsInGame.Label(Texts.Get("connect.server", new Uri(connection.Server).Authority), ModsScreenPanel.Regular, 16, ModsScreenPanel.Cream, wrap: true), "CairnServer"));
            var state = Syncing.Syncer.StateOf(profile);
            string? wrong = connection.Ended ? "sync.ended" : state.Problem;
            if (wrong != null) Named(Line(box, wrong, Warning), StateName);
            else if (state.Waiting == 0) Named(Line(box, "sync.done", ModsScreenPanel.Cream), StateName);
            if (state.Waiting > 0) box.AddChild(Named(TextsInGame.Label(Texts.Get("sync.waiting", state.Waiting), ModsScreenPanel.Regular, 16, ModsScreenPanel.Cream, wrap: true), WaitingName));
            if (state.Earlier > 0) Earlier(box, profile, state);
            if (state.Unmatched > 0) box.AddChild(Named(TextsInGame.Label(Texts.Get("earlier.unmatched", state.Unmatched), ModsScreenPanel.Regular, 14, ModsScreenPanel.Muted, wrap: true), UnmatchedName));
            box.AddChild(ModsScreenPanel.Check(NewestName, Texts.Get("copies.only_newest", Copies.Newest), SyncConfig.Current.OnlyNewest, on =>
            {
                SyncConfig.Current.OnlyNewest = on;
                SyncConfig.Save();
                Syncing.Syncer.Look();
            }));
            Line(box, "copies.only_newest_about", ModsScreenPanel.Muted);
            Line(box, "connect.copies", ModsScreenPanel.Muted);
            Line(box, "connect.other_profiles", ModsScreenPanel.Muted);
            var row = Row(box);
            if (connection.Ended) row.AddChild(Button(ConnectName, "connect.sign_in", () => { (_opened, _didOpen, _copied) = (null, false, false); _ = connector.ConnectAsync(profile, connection.Server); }));
            else if (connection.Links == null) row.AddChild(Button(AllowLinksName, "links.allow", () => { (_opened, _didOpen, _copied) = (null, false, false); _ = connector.ConnectAsync(profile, connection.Server, links: true); }));
            row.AddChild(Button(DisconnectName, "connect.disconnect", () => _ = connector.DisconnectAsync(profile)));
        }
        else
        {
            Head(box, Texts.Get("connect.for", profile.Number));
            Line(box, "connect.about", ModsScreenPanel.Muted);
            var field = new NMegaLineEdit
            {
                Name = AddressName, PlaceholderText = Texts.Get("connect.address"), MaxLength = 300, ClearButtonEnabled = true, Text = _typed,
                CustomMinimumSize = new Vector2(0, 40), FocusMode = Control.FocusModeEnum.All, AccessibilityName = Texts.Get("connect.address"),
            };
            if (ModsScreenPanel.Regular is { } font) field.AddThemeFontOverride("font", font);
            field.AddThemeFontSizeOverride("font_size", 18);
            field.TextChanged += text => _typed = text;
            box.AddChild(field);
            void Connect()
            {
                (_opened, _didOpen, _copied, _typed) = (null, false, false, field.Text);
                _ = connector.ConnectAsync(profile, field.Text);
            }
            field.TextSubmitted += _ => Connect();
            Row(box).AddChild(Button(ConnectName, "connect.sign_in", Connect));
        }
        if (connector.Problem is { } problem) Named(Line(box, problem, Warning, connector.ProblemDetail), "CairnProblem");
    }

    /// <summary>Asked once after connecting. After "Not now" only the button stays.</summary>
    private static void Earlier(VBoxContainer box, GameProfile profile, SyncState state)
    {
        box.AddChild(Named(TextsInGame.Label(Texts.Get(state.Asked ? "earlier.kept" : "earlier.ask", state.Earlier), ModsScreenPanel.Regular, 16, ModsScreenPanel.Cream, wrap: true), EarlierName));
        var row = Row(box);
        row.AddChild(Button(SendEarlierName, "earlier.send", () => Syncing.Syncer.Answer(profile, true)));
        if (!state.Asked) row.AddChild(Button(NotNowName, "earlier.not_now", () => Syncing.Syncer.Answer(profile, false)));
    }

    private static void Waiting(VBoxContainer box, Cairn.Client.SignInStarted started)
    {
        if (_opened != started) (_opened, _didOpen) = (started, Browser.Open(started.SignInUrl));
        Line(box, _didOpen ? "connect.opened" : "connect.open_yourself", ModsScreenPanel.Cream);
        if (!_didOpen) box.AddChild(Named(TextsInGame.Label(started.ShortUrl, ModsScreenPanel.Bold, 20, ModsScreenPanel.Cream, wrap: true), "CairnShortAddress"));
        box.AddChild(Named(TextsInGame.Label(started.UserCode, ModsScreenPanel.Bold, 28, ModsScreenPanel.Gold), CodeName));
        Line(box, "connect.only_this_code", ModsScreenPanel.Muted);
    }

    // ---- Small parts ----

    private static VBoxContainer Box(string name)
    {
        var box = new VBoxContainer { Name = name };
        box.AddThemeConstantOverride("separation", 8);
        return box;
    }

    private static HBoxContainer Row(Container box)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        box.AddChild(row);
        return row;
    }

    private static T Named<T>(T node, string name) where T : Node { node.Name = name; return node; }

    private static void Head(Container box, string text) => box.AddChild(TextsInGame.Label(text, ModsScreenPanel.Bold, 18, ModsScreenPanel.Cream, wrap: true));

    private static Label Line(Container box, string key, Color color, string detail = "")
    {
        var label = TextsInGame.Label(Texts.Get(key, detail), ModsScreenPanel.Regular, color == ModsScreenPanel.Muted ? 14 : 16, color, wrap: true);
        box.AddChild(label);
        return label;
    }

    private static Button? FirstButton(Node node) => node is Button b ? b : node.GetChildren().Select(FirstButton).FirstOrDefault(b => b != null);

    /// <summary>Pressed by the mouse, and by the game's confirm (a controller, the keyboard) as ui_accept is Godot's own.</summary>
    internal static Button Button(string name, string key, Action pressed)
    {
        var button = new Button { Name = name, Text = Texts.Get(key), AccessibilityName = Texts.Get(key), FocusMode = Control.FocusModeEnum.All, CustomMinimumSize = new Vector2(120, 36) };
        if (ModsScreenPanel.Bold is { } bold) button.AddThemeFontOverride("font", bold);
        button.AddThemeFontSizeOverride("font_size", 16);
        var (normal, bright) = (Style(new Color(0.08f, 0.10f, 0.14f, 0.95f), new Color(0.32f, 0.38f, 0.46f, 0.9f), 14, 6), Style(new Color(0.14f, 0.16f, 0.22f), ModsScreenPanel.Gold, 14, 6));
        button.AddThemeStyleboxOverride("normal", normal);
        foreach (string look in new[] { "hover", "pressed", "focus" }) button.AddThemeStyleboxOverride(look, bright);
        button.AddThemeColorOverride("font_color", ModsScreenPanel.Cream);
        button.Pressed += pressed;
        button.GuiInput += e =>
        {
            if (!e.IsActionPressed(MegaInput.select, allowEcho: false) || e.IsActionPressed("ui_accept")) return;
            button.AcceptEvent();
            pressed();
        };
        return button;
    }

    internal static StyleBoxFlat Style(Color back, Color border, int sides, int ends)
    {
        var style = new StyleBoxFlat { BgColor = back, BorderColor = border, ContentMarginLeft = sides, ContentMarginRight = sides, ContentMarginTop = ends, ContentMarginBottom = ends };
        style.SetBorderWidthAll(1);
        style.SetCornerRadiusAll(6);
        return style;
    }

    private static float? _descriptionTop;

    /// <summary>The mod's author, version and description under the panel however tall it is, and where the game has them for any other mod (as the Recorder's).</summary>
    private static void MakeRoom(NModInfoContainer container, Control panel)
    {
        if (!GodotObject.IsInstanceValid(container) || container.GetNodeOrNull<Control>("ModDescription") is not { } text) return;
        float top = _descriptionTop ??= text.OffsetTop;
        float over = panel.Visible ? panel.Position.Y + panel.Size.Y + 8 - (text.Position.Y - (text.OffsetTop - top)) : 0;
        float to = top + Math.Max(0, over);
        if (Math.Abs(text.OffsetTop - to) > 0.5f) text.OffsetTop = to;
    }
}

[HarmonyPatch(typeof(NModInfoContainer), nameof(NModInfoContainer.Fill))]
internal static class SyncModInfoFillPatch
{
    private static void Postfix(NModInfoContainer __instance, Mod mod)
    {
        try { ModsScreenSettings.OnFilled(__instance, mod); }
        catch (Exception ex) { ModEntry.LogError($"Settings panel (the screen is unaffected): {ex.GetType().Name}"); }
    }
}

[HarmonyPatch(typeof(NModInfoContainer), nameof(NModInfoContainer.Clear))]
internal static class SyncModInfoClearPatch
{
    private static void Postfix(NModInfoContainer __instance)
    {
        try { ModsScreenSettings.OnCleared(__instance); }
        catch (Exception ex) { ModEntry.LogError($"Settings panel (the screen is unaffected): {ex.GetType().Name}"); }
    }
}
