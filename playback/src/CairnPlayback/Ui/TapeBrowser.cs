using CairnPlayback.Core;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;

namespace CairnPlayback;

/// <summary>
/// The way into a replay from the game (design 11.3 step 5): a "Replay tape" button on the main menu opens a list of
/// tapes from Playback's sources (<see cref="PlaybackStorage.Sources"/>: imported tapes, every <c>mod_data/*/tapes</c>,
/// Playback's working copies), each described from its header and index; the selected tape's floors show as a floor
/// strip to pick where to start (the first room unless another is picked). Import copies a tape the player picks in an
/// in-game file dialog (or the selected row, from another source) into Playback's own storage. No folder is opened in
/// another program (Workshop rule R2): the storage's path is shown and can be copied. Ported in spirit from
/// cairn-old-spgn <c>TapeBrowser</c>; works with a controller or the keyboard alone.
/// </summary>
internal static class TapeBrowser
{
    private static Button? _menuButton;
    private static PanelContainer? _panel;
    private static ItemList? _list;
    private static Label? _info, _status;
    private static VBoxContainer? _stripBox;
    private static FloorStrip? _strip;
    private static Button? _replay, _importSelected, _close;
    private static FileDialog? _dialog;
    private static FocusKeeper? _keeper;
    private static List<TapeRow> _rows = new();
    private static readonly Dictionary<string, IReadOnlyList<RoomGlyph>> RoomsCache = new();
    private static int? _startFloor;
    private static ReplaySession.Point _startPoint;
    private static int? _startTurn;
    private static readonly Dictionary<string, IReadOnlyList<FightSpan>> FightsCache = new();
    private static bool _frameConnected;

    public static bool IsOpen => _panel != null && GodotObject.IsInstanceValid(_panel);
    public static IReadOnlyList<TapeRow> Rows => _rows;
    public static FloorStrip? Strip => _strip;
    public static int? StartFloor => _startFloor;
    public static Button? MenuButton => _menuButton != null && GodotObject.IsInstanceValid(_menuButton) ? _menuButton : null;

    /// <summary>The main menu is ready: its "Replay tape" button.</summary>
    public static void OnMainMenu(NMainMenu menu)
    {
        _panel = null;
        // Pressed again with the browser open, it closes it (0.18.9, the user's look).
        var button = UiKit.TextButton("Replay tape…", "Replay a .cairn tape: pick a tape and where to start", () => { if (IsOpen) Close(); else Open(menu); }, Glyph.Play);
        button.AnchorLeft = 0; button.AnchorTop = 1; button.AnchorRight = 0; button.AnchorBottom = 1;
        button.OffsetLeft = 24; button.OffsetTop = -64; button.OffsetRight = 224; button.OffsetBottom = -24;
        button.Name = "CairnPlaybackButton";
        menu.AddChild(button);
        _menuButton = button;
        // Reachable from the menu's own buttons with a controller: below the last one, and back up to it.
        Callable.From(() => LinkMenu(menu, button)).CallDeferred();
    }

    private static void LinkMenu(NMainMenu menu, Button button)
    {
        if (!GodotObject.IsInstanceValid(button)) return;
        var buttons = menu.GetNodeOrNull<Control>("MainMenuTextButtons")?.GetChildren().OfType<Control>().Where(c => c.Visible && c.FocusMode != Control.FocusModeEnum.None).ToList();
        if (buttons is not { Count: > 0 }) return;
        var last = buttons[^1];
        last.FocusNeighborBottom = last.GetPathTo(button);
        button.FocusNeighborTop = button.GetPathTo(last);
        button.FocusNeighborBottom = button.GetPathTo(button);
    }

    public static void Open(Control parent)
    {
        Close();
        _rows = TapeShelf.List(PlaybackStorage.Sources());
        _startFloor = null;
        _startPoint = ReplaySession.Point.Room;
        _startTurn = null;
        _panel = new PanelContainer
        {
            AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0.5f, AnchorBottom = 0.5f,
            OffsetLeft = -480, OffsetRight = 480, OffsetTop = -340, OffsetBottom = 340,
            MouseFilter = Control.MouseFilterEnum.Stop,
            Name = "CairnTapeBrowser",
        };
        _panel.AddThemeStyleboxOverride("panel", UiKit.PanelStyle(0.96f, 16));
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 8);

        var title = UiKit.Label(24, UiKit.Gold, wrap: false);
        title.Text = "Replay a tape";
        box.AddChild(title);
        var notes = UiKit.Label(14, UiKit.Text);
        notes.Text = "The tape is copied first; the original is only read. The replay's run is not saved and does not count in "
            + "your profile (no run history, progress or achievements). A tape recorded on another game version may diverge.";
        box.AddChild(notes);

        _list = new ItemList
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            SelectMode = ItemList.SelectModeEnum.Single,
            FocusMode = Control.FocusModeEnum.All,
            Name = "CairnTapeList",
        };
        _list.AccessibilityName = "Tapes";
        _list.AddThemeFontSizeOverride("font_size", 15);
        _list.AddThemeStyleboxOverride("focus", UiKit.FocusStyle());
        foreach (var row in _rows) _list.AddItem(row.Line);
        if (_rows.Count == 0) _list.AddItem("No .cairn tapes found. Import one, or record a run with a recorder that keeps its tapes in mod_data.");
        _list.ItemSelected += i => Select((int)i);
        _list.ItemActivated += i => { Select((int)i); StartSelected(); };
        _list.GuiInput += e =>
        {
            // The game's confirm (a controller's face button) starts the selected tape, as Enter does.
            if (e is InputEventMouse || !e.IsActionPressed(MegaCrit.Sts2.Core.ControllerInput.MegaInput.select, allowEcho: false)) return;
            _list.AcceptEvent();
            StartSelected();
        };
        box.AddChild(_list);

        _info = UiKit.Label(14, UiKit.Text);
        box.AddChild(_info);
        _stripBox = new VBoxContainer();
        box.AddChild(_stripBox);
        _status = UiKit.Label(14, UiKit.Warn);
        box.AddChild(_status);

        var row1 = new HBoxContainer();
        row1.AddThemeConstantOverride("separation", 8);
        _replay = UiKit.TextButton("Replay", "Start the selected tape at the chosen floor (the first room unless one is picked below)", StartSelected, Glyph.Play);
        var import = UiKit.TextButton("Import tape…", "Pick a .cairn file to copy into Playback's own storage", OpenImportDialog, Glyph.Import);
        _importSelected = UiKit.TextButton("Import selected", "Copy the selected tape into Playback's own storage", ImportSelected, Glyph.Import);
        var copy = UiKit.TextButton("Copy path", "Copy the path of Playback's tape folder (put .cairn files there to list them)", CopyPath, Glyph.Copy);
        _close = UiKit.TextButton("Close", "Close this list", Close, Glyph.Close);
        _replay.Name = "CairnReplay"; import.Name = "CairnImport"; _importSelected.Name = "CairnImportSelected"; copy.Name = "CairnCopyPath"; _close.Name = "CairnClose";
        foreach (var b in new[] { _replay, import, _importSelected, copy, _close }) row1.AddChild(b);
        box.AddChild(row1);
        var where = UiKit.Label(12, UiKit.Dim);
        where.Text = "Imported tapes are kept in â€¦/" + PlaybackStorage.Files.Label + "/" + PlaybackStorage.TapesFolder;
        box.AddChild(where);

        _panel.AddChild(box);
        parent.AddChild(_panel);
        _keeper = new FocusKeeper(_panel, () => _list);
        var tree = (SceneTree)Engine.GetMainLoop();
        tree.ProcessFrame += OnFrame;
        _frameConnected = true;
        if (_rows.Count > 0) { _list.Select(0); Select(0); }
        else Select(-1);
        _list.GrabFocus();
    }

    public static void Close()
    {
        if (_frameConnected) ((SceneTree)Engine.GetMainLoop()).ProcessFrame -= OnFrame;
        _frameConnected = false;
        bool wasOpen = IsOpen;
        if (IsOpen) _panel!.QueueFree();
        if (_dialog != null && GodotObject.IsInstanceValid(_dialog)) _dialog.QueueFree();
        _panel = null;
        _dialog = null;
        _strip = null;
        _keeper = null;
        if (wasOpen && MenuButton is { } b && FocusKeeper.WantsFocus()) b.GrabFocus();
    }

    private static void OnFrame()
    {
        if (_keeper == null) return;
        _keeper.Enabled = _dialog == null || !GodotObject.IsInstanceValid(_dialog) || !_dialog.Visible;
        _keeper.Frame();
    }

    private static TapeRow? Selected =>
        _list != null && _list.GetSelectedItems() is { Length: > 0 } s && s[0] < _rows.Count ? _rows[s[0]] : null;

    /// <summary>A row selected: its facts, and its floors as a strip to pick where to start.</summary>
    public static void Select(int index)
    {
        if (_info == null || _stripBox == null) return;
        foreach (var child in _stripBox.GetChildren()) child.QueueFree();
        _strip = null;
        _startFloor = null;
        _startPoint = ReplaySession.Point.Room;
        _startTurn = null;
        _status!.Text = "";
        var row = index >= 0 && index < _rows.Count ? _rows[index] : null;
        _replay!.Disabled = row == null || row.Error != null;
        _importSelected!.Disabled = row == null || row.Own;
        if (row == null) { _info.Text = ""; LinkFocus(); return; }
        if (row.Error != null) { _info.Text = $"{row.FileName}: cannot be read ({row.Error})."; LinkFocus(); return; }
        _info.Text = $"{row.FileName} ({row.Source}): {row.Characters}{(row.Coop ? $", co-op seat of {row.Players}" : "")}, {row.Result}"
            + (row.LastFloor > 0 ? $", floors to {row.LastFloor}" : "") + ". Start at:";
        var rooms = Rooms(row);
        if (rooms.Count > 0)
        {
            var fights = Fights(row);
            _strip = new FloorStrip(rooms, (room, point) => PickStart(room.Floor, point), 920, room => PickStart(room.Floor), keepChooser: true,
                turnsOf: room => room.FightStart is long s && fights.FirstOrDefault(x => x.Start == s) is { Turns.Count: > 0 } fight ? fight : null,
                onTurn: (fight, turn) => PickStart(fight.Floor, ReplaySession.Point.Room, turn));
            _stripBox.AddChild(_strip.Root);
            var first = rooms.FirstOrDefault(r => r.Seekable);
            if (first != null) _strip.Mark(first.Floor);
        }
        Callable.From(LinkFocus).CallDeferred();
    }

    /// <summary>The floor to start the selected tape at (a glyph of the strip selected).</summary>
    /// <param name="turn">A turn of the floor's fight (0.20.1, the user's look); 1 is the fight's start.</param>
    public static void PickStart(int floor, ReplaySession.Point point = ReplaySession.Point.Room, int? turn = null)
    {
        _startFloor = floor;
        _startPoint = point;
        _startTurn = turn;
        _strip?.Mark(floor);
        string where = turn is int t ? $" (turn {t})" : point == ReplaySession.Point.Room ? "" : $" ({point.ToString().ToLowerInvariant()})";
        if (_info != null && Selected is { } row) _info.Text = _info.Text.Split(" Start at:")[0] + $" Start at: floor {floor}{where}.";
    }

    /// <summary>The tape's fights and their turns (<see cref="FightTurns"/>), for the chooser's turn ticks.</summary>
    private static IReadOnlyList<FightSpan> Fights(TapeRow row)
    {
        string key = row.Path + "|" + row.Size;
        if (FightsCache.TryGetValue(key, out var cached)) return cached;
        IReadOnlyList<FightSpan> fights;
        try { fights = FightTurns.Of(ReplaySession.ScriptOf(TapeFiles.Open(row.Path))); }
        catch (Exception ex)
        {
            ModEntry.LogError($"tape browser: turns of {row.FileName}: {ex.Message}");
            fights = Array.Empty<FightSpan>();
        }
        FightsCache[key] = fights;
        return fights;
    }

    private static IReadOnlyList<RoomGlyph> Rooms(TapeRow row)
    {
        string key = row.Path + "|" + row.Size;
        if (RoomsCache.TryGetValue(key, out var cached)) return cached;
        IReadOnlyList<RoomGlyph> rooms;
        try { rooms = RoomStrip.Of(TapeFiles.Open(row.Path)); }
        catch (Exception ex)
        {
            ModEntry.LogError($"tape browser: floors of {row.FileName}: {ex.Message}");
            rooms = Array.Empty<RoomGlyph>();
        }
        RoomsCache[key] = rooms;
        return rooms;
    }

    /// <summary>List, strip and buttons linked for a controller: down from the list to the strip, then to the buttons.</summary>
    private static void LinkFocus()
    {
        if (_list == null || _replay == null || !GodotObject.IsInstanceValid(_list)) return;
        Control below = (Control?)_strip?.ButtonFor(_startFloor ?? _strip.Marked) ?? _replay;
        _list.FocusNeighborBottom = _list.GetPathTo(below);
        _list.FocusNeighborRight = _list.GetPathTo(below);
        _strip?.LinkNeighbours(_list, _replay);
        foreach (var b in _replay.GetParent().GetChildren().OfType<Control>())
            b.FocusNeighborTop = b.GetPathTo(below);
    }

    public static void StartSelected()
    {
        if (Selected is not { } row || row.Error != null) { if (_status != null) _status.Text = "Select a tape first."; return; }
        try
        {
            var rooms = Rooms(row);
            int? floor = _startFloor is int f && (_startPoint != ReplaySession.Point.Room || _startTurn > 1 || rooms.FirstOrDefault(r => r.Seekable)?.Floor != f) ? f : null;
            ReplaySession.Start(row.Path, floor, floor == null ? ReplaySession.Point.Room : _startPoint, floor == null ? null : _startTurn);
            Close();
        }
        catch (Exception ex)
        {
            ModEntry.LogError(ex.ToString());
            if (_status != null) _status.Text = $"Cannot replay this tape: {ex.Message}";
        }
    }

    private static void OpenImportDialog()
    {
        if (_panel == null) return;
        if (_dialog == null || !GodotObject.IsInstanceValid(_dialog))
        {
            _dialog = new FileDialog
            {
                FileMode = FileDialog.FileModeEnum.OpenFile,
                Access = FileDialog.AccessEnum.Filesystem,
                Filters = new[] { "*" + TapeShelf.Extension + " ; Cairn tapes" },
                UseNativeDialog = false,
                Title = "Import a tape",
                Name = "CairnImportDialog",
            };
            // The player's own choice: the only file outside the mod's storage an import reads.
            _dialog.FileSelected += path => { Cairn.Mods.OutsideFiles.Current.Pick(path); Import(path); };
            _panel.AddChild(_dialog);
        }
        _dialog.PopupCentered(new Vector2I(900, 600));
    }

    private static void ImportSelected()
    {
        if (Selected is { } row && !row.Own) Import(row.Path);
    }

    /// <summary>Copies <paramref name="path"/> into Playback's storage and selects it in the refreshed list.</summary>
    public static void Import(string path)
    {
        try
        {
            string copy = PlaybackStorage.Import(path);
            Reload(copy);
            if (_status != null) _status.Text = $"Imported {Path.GetFileName(copy)}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (_status != null) _status.Text = $"Could not import {Path.GetFileName(path)}: {ex.Message}";
        }
    }

    private static void Reload(string select)
    {
        if (_list == null) return;
        _rows = TapeShelf.List(PlaybackStorage.Sources());
        _list.Clear();
        foreach (var row in _rows) _list.AddItem(row.Line);
        int i = _rows.FindIndex(r => r.Path.Equals(select, StringComparison.OrdinalIgnoreCase));
        if (i < 0) i = 0;
        if (_rows.Count > 0) { _list.Select(i); _list.EnsureCurrentIsVisible(); Select(i); }
    }

    private static void CopyPath()
    {
        PlaybackStorage.Files.CreateFolder(PlaybackStorage.TapesFolder);
        DisplayServer.ClipboardSet(PlaybackStorage.TapesDirForPlayer);
        if (_status != null) _status.Text = "Copied the path of Playback's tape folder.";
    }

    /// <summary>A path from its <c>mod_data</c> on (the part before holds the OS user name and account ID).</summary>
    private static string ShortPath(string path)
    {
        int i = path.Replace('\\', '/').IndexOf("/mod_data/", StringComparison.Ordinal);
        return i >= 0 ? "…" + path[i..] : path;
    }

    /// <summary>The browser as text (for the headless UI check).</summary>
    public static string Describe()
    {
        if (!IsOpen) return "browser: closed";
        var focus = _panel!.GetViewport()?.GuiGetFocusOwner();
        var sel = Selected;
        return $"browser: {_rows.Count} tape(s); selected {(sel == null ? "none" : sel.FileName)}; start {(_startFloor?.ToString() ?? "first room")}; "
            + $"strip {_strip?.Buttons.Count ?? 0} floor(s), marked {_strip?.Marked ?? 0}{(_strip?.Choosing != null ? ", chooser open" : "")}; point {_startPoint}{(_startTurn is int startTurn ? $", turn {startTurn}" : "")}; {_strip?.TicksFacts() ?? "no strip"}; focus {(focus == null ? "none" : UiKit.Contains(_panel, focus) ? focus.Name : "outside:" + focus.Name)}"
            + (_status?.Text is { Length: > 0 } st ? $"; status \"{st}\"" : "");
    }
}

/// <summary>The main menu is ready: the browser's button (the unattended check starts from here too, <see cref="CheckRun"/>).</summary>
[HarmonyPatch(typeof(NMainMenu), nameof(NMainMenu._Ready))]
internal static class TapeBrowserMenu
{
    [HarmonyPostfix]
    public static void Postfix(NMainMenu __instance)
    {
        ReplaySession.OnMainMenu();
        TapeBrowser.OnMainMenu(__instance);
        UiCheck.OnMainMenu(__instance);
    }
}
