using CairnPlayback.Core;
using Godot;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;

namespace CairnPlayback;

/// <summary>
/// A horizontal, scrollable strip of the run's floors, each drawn with the icon the game's run-history screen uses for
/// it (<see cref="ImageHelper.GetRoomIconPath"/>; a boss's or an ancient's own icon), in order, acts apart, the current
/// floor marked. Scrolled by the mouse wheel (the container scrolls sideways when it has no vertical bar), and by focus:
/// a controller's stick or the arrow keys move along it and the container follows the focus. Selecting a floor calls
/// back (the overlay seeks there; the browser takes it as the floor to start at). A floor with no room checkpoint on the
/// tape is shown dimmed and does nothing.
/// </summary>
internal sealed class FloorStrip
{
    /// <summary>The strip and, under it, the chooser of a floor's points (a fight's start, its rewards).</summary>
    public VBoxContainer Root { get; }
    public ScrollContainer Scroll { get; }

    /// <summary>The floor whose points the chooser offers, else null.</summary>
    public RoomGlyph? Choosing { get; private set; }
    public IReadOnlyList<Button> Buttons => _buttons;

    private readonly IReadOnlyList<RoomGlyph> _rooms;
    private readonly List<Button> _buttons = new();
    private readonly List<TextureRect?> _icons = new();
    private readonly List<ColorRect> _marks = new();
    private readonly List<Label> _numbers = new();
    private int _marked = -1;
    private OverlaySkin _skin = OverlaySkin.SlayTheSpire2;
    private readonly HBoxContainer _choices;
    private readonly ScrollContainer _chooser;
    private readonly Action<RoomGlyph, ReplaySession.Point> _onPick;
    private readonly Action<RoomGlyph>? _onChoose;
    private readonly bool _keepChooser;
    private readonly Func<RoomGlyph, FightSpan?>? _turnsOf;
    private readonly Action<FightSpan, int>? _onTurn;
    private readonly List<Button> _ticks = new();
    private FightSpan? _tickFight;
    private int _tickMarked = -1;

    /// <param name="onChoose">Called when a floor with a chooser is selected, before a point is picked (the browser takes
    /// the floor at once, its room's start, and marks it; the overlay seeks only on a point).</param>
    /// <param name="keepChooser">The chooser stays up after a pick, the picked point in gold (the browser, 0.18.7); else a
    /// pick closes it (the overlay, whose pick seeks).</param>
    /// <param name="turnsOf">The overlay's: a fight floor's turns, offered in the chooser as ticks between the fight's
    /// start and its rewards (<see cref="FightTurns"/>); <paramref name="onTurn"/> is called with the turn picked.</param>
    public FloorStrip(IReadOnlyList<RoomGlyph> rooms, Action<RoomGlyph, ReplaySession.Point> onPick, float width, Action<RoomGlyph>? onChoose = null, bool keepChooser = false,
        Func<RoomGlyph, FightSpan?>? turnsOf = null, Action<FightSpan, int>? onTurn = null)
    {
        _keepChooser = keepChooser;
        _rooms = rooms;
        _onPick = onPick;
        _onChoose = onChoose;
        _turnsOf = turnsOf;
        _onTurn = onTurn;
        Root = new VBoxContainer { Name = "CairnFloorStripBox" };
        Root.AddThemeConstantOverride("separation", 4);
        Scroll = new ScrollContainer
        {
            CustomMinimumSize = new Vector2(width, 74),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Auto,
            VerticalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true,
            Name = "CairnFloorStrip",
        };
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 2);
        Scroll.AddChild(row);
        Root.AddChild(Scroll);
        _choices = new HBoxContainer { Name = "CairnPointChooser" };
        _choices.AddThemeConstantOverride("separation", 6);
        // Scrolled sideways when a long fight's turn ticks are wider than the panel, following the focus.
        _chooser = new ScrollContainer
        {
            Visible = false,
            CustomMinimumSize = new Vector2(width, 52),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Auto,
            VerticalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true,
            Name = "CairnPointChooserScroll",
        };
        _chooser.AddChild(_choices);
        Root.AddChild(_chooser);
        int act = rooms.Count > 0 ? rooms[0].Act : 0;
        foreach (var room in rooms)
        {
            if (room.Act != act)
            {
                act = room.Act;
                row.AddChild(new VSeparator { CustomMinimumSize = new Vector2(8, 0) });
            }
            var cell = new VBoxContainer();
            cell.AddThemeConstantOverride("separation", 1);
            var button = new Button
            {
                Flat = true,
                CustomMinimumSize = new Vector2(40, 40),
                TooltipText = TapeText.Plain(room.Describe()),
                Name = $"CairnFloor{room.Floor}",
            };
            button.AccessibilityName = room.Describe();
            button.AddThemeStyleboxOverride("focus", UiKit.FocusStyle());
            TextureRect? iconRect = null;
            if (Icon(room) is { } icon)
            {
                iconRect = new TextureRect
                {
                    Name = "Icon",
                    Texture = icon,
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                };
                iconRect.SetAnchorsPreset(Control.LayoutPreset.FullRect);
                iconRect.OffsetLeft = iconRect.OffsetTop = 3;
                iconRect.OffsetRight = iconRect.OffsetBottom = -3;
                button.AddChild(iconRect);
            }
            else button.Text = room.Floor.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!room.Seekable) button.Modulate = new Color(1, 1, 1, 0.35f);
            var r = room;
            UiKit.Wire(button, () => { if (r.Seekable) Select(r); });
            cell.AddChild(button);
            var mark = new ColorRect { Color = UiKit.Gold, CustomMinimumSize = new Vector2(40, 3), Visible = false };
            cell.AddChild(mark);
            var number = UiKit.Label(11, UiKit.Dim, wrap: false);
            number.Text = room.Floor.ToString(System.Globalization.CultureInfo.InvariantCulture);
            number.HorizontalAlignment = HorizontalAlignment.Center;
            cell.AddChild(number);
            row.AddChild(cell);
            _buttons.Add(button);
            _icons.Add(iconRect);
            _marks.Add(mark);
            _numbers.Add(number);
        }
    }

    /// <summary>
    /// A floor selected: one with a single point goes there; one with a fight's start or rewards besides the room's start
    /// opens the chooser under the strip (focused when the floor was chosen with the keys or a controller). In the
    /// overlay a fight's turns are ticks in it too, between the fight's start and its rewards: Fight, 1 … N, Rewards, so
    /// left and right move by turn; a tick picked leaves the chooser up, the turn marked, for the next one.
    /// </summary>
    public void Select(RoomGlyph room)
    {
        var points = ReplaySession.PointsOf(room);
        var fight = room.Seekable && _onTurn != null ? _turnsOf?.Invoke(room) : null;
        if (points.Count <= 1 && fight == null) { CloseChooser(); _onPick(room, ReplaySession.Point.Room); return; }
        // Turn 1 is the fight's start (0.20.3, the user's look: "Fight" and "1" went to the same place): with the ticks,
        // a combat room's start and an event's Fight point are left out.
        if (fight != null) points = points.Where(p => p != ReplaySession.Point.Fight && (room.FightInRoom || p != ReplaySession.Point.Room)).ToList();
        _onChoose?.Invoke(room);
        foreach (var child in _choices.GetChildren()) { _choices.RemoveChild(child); child.QueueFree(); }
        _ticks.Clear();
        _tickFight = fight;
        _tickMarked = -1;
        var label = UiKit.Label(13, OverlaySkins.DimTextColor(_skin), wrap: false);
        label.Text = $"Floor {room.Floor}:";
        _choices.AddChild(label);
        // The browser keeps the chooser up after a pick, the picked point marked, so the other can be picked (0.18.7, the
        // user's look); another floor replaces it. The overlay's pick seeks at once and closes it.
        bool stay = _keepChooser;
        var buttons = new List<Button>();
        void AddTicks()
        {
            if (fight == null || _onTurn == null) return;
            for (int k = 1; k <= fight.Turns.Count; k++)
            {
                int turn = k;
                var tick = UiKit.TextButton(k.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    k == 1 ? "Turn 1: go to the start of the fight" : $"Turn {k}: go to the start of turn {k} of the fight",
                    () => { if (stay) { MarkPoint(buttons, null); _tickMarked = -1; MarkTurn((fight, turn)); } _onTurn!(fight, turn); });
                tick.CustomMinimumSize = new Vector2(34, 40);
                tick.Name = $"CairnPointTurn{k}";
                tick.AccessibilityName = $"Turn {k}";
                OverlaySkins.ApplyCompactButton(tick, _skin);
                _choices.AddChild(tick);
                buttons.Add(tick);
                _ticks.Add(tick);
            }
        }
        foreach (var point in points)
        {
            var p = point;
            if (p == ReplaySession.Point.Rewards) AddTicks();
            string text = ReplaySession.Describe(p, room);
            var b = UiKit.TextButton(text, p switch
            {
                ReplaySession.Point.Fight => "go to the start of the fight",
                ReplaySession.Point.Rewards => "go to the end of the fight: its rewards, or the event going on",
                _ => "go to the start of the room",
            }, () => { if (stay) { MarkPoint(buttons, p); _tickMarked = -1; MarkTurn(null); } else CloseChooser(); _onPick(room, p); });
            b.Name = $"CairnPoint{p}";
            OverlaySkins.ApplyCompactButton(b, _skin);
            _choices.AddChild(b);
            buttons.Add(b);
        }
        if (!points.Contains(ReplaySession.Point.Rewards)) AddTicks();
        var floorButton = ButtonFor(room.Floor);
        bool keys = floorButton != null && floorButton.HasFocus();
        Choosing = room;
        _chooser.Visible = true;
        if (stay && fight != null && !points.Contains(ReplaySession.Point.Room)) { _tickMarked = -1; MarkTurn((fight, 1)); } // the room's start is turn 1
        else if (stay && points.Count > 0) { MarkPoint(buttons, points[0]); _tickMarked = -1; MarkTurn(null); }
        else MarkTurn(_current);
        Callable.From(() =>
        {
            for (int i = 0; i < buttons.Count; i++)
            {
                var b = buttons[i];
                if (!GodotObject.IsInstanceValid(b) || !b.IsInsideTree()) return;
                b.FocusNeighborLeft = b.GetPathTo(buttons[Math.Max(0, i - 1)]);
                b.FocusNeighborRight = b.GetPathTo(buttons[Math.Min(buttons.Count - 1, i + 1)]);
            }
            LinkChooser();
            // With the keys, the focus starts on the current turn's tick when the chooser is the current fight's.
            var first = _tickMarked >= 0 && _tickMarked < _ticks.Count ? _ticks[_tickMarked] : buttons.Count > 0 ? buttons[0] : null;
            if (keys && first != null) first.GrabFocus();
        }).CallDeferred();
    }

    private Control? _below;

    /// <summary>The open chooser between its floor's button and the row under the strip.</summary>
    private void LinkChooser()
    {
        if (Choosing is not { } room || ButtonFor(room.Floor) is not { } floor) return;
        var buttons = _choices.GetChildren().OfType<Button>().ToList();
        if (buttons.Count == 0 || !buttons[0].IsInsideTree()) return;
        floor.FocusNeighborBottom = floor.GetPathTo(buttons[0]);
        foreach (var b in buttons)
        {
            b.FocusNeighborTop = b.GetPathTo(floor);
            b.FocusNeighborBottom = b.GetPathTo(_below ?? b);
        }
    }

    private (FightSpan Fight, int Turn)? _current;

    /// <summary>The replay's fight and turn now: that turn's tick is drawn in gold when the chooser shows that fight.</summary>
    public void MarkTurn((FightSpan Fight, int Turn)? current)
    {
        _current = current;
        int want = current is { } c && c.Fight == _tickFight && _chooser.Visible ? c.Turn - 1 : -1;
        if (want == _tickMarked) return;
        if (_tickMarked >= 0 && _tickMarked < _ticks.Count && GodotObject.IsInstanceValid(_ticks[_tickMarked])) Gold(_ticks[_tickMarked], false);
        _tickMarked = want;
        if (want >= 0 && want < _ticks.Count && GodotObject.IsInstanceValid(_ticks[want])) Gold(_ticks[want], true);
    }

    /// <summary>For the UI check: the turn ticks the chooser shows, and the marked one.</summary>
    public string TicksFacts() => !_chooser.Visible ? "no turn ticks" : (_ticks.Count == 0 ? "no turn ticks" : $"{_ticks.Count} turn ticks, turn {_tickMarked + 1} marked")
        + $"; chooser [{string.Join(" ", _choices.GetChildren().OfType<Button>().Select(b => b.Text))}]";

    private void Gold(Button b, bool on)
    {
        if (_skin == OverlaySkin.Vhs)
        {
            OverlaySkins.ApplyCompactButton(b, _skin, on);
            return;
        }
        if (on) { b.AddThemeColorOverride("font_color", UiKit.Gold); b.AddThemeColorOverride("font_focus_color", UiKit.Gold); b.AddThemeColorOverride("font_hover_color", UiKit.Gold); }
        else { b.RemoveThemeColorOverride("font_color"); b.RemoveThemeColorOverride("font_focus_color"); b.RemoveThemeColorOverride("font_hover_color"); }
    }


    /// <summary>The picked point's button in the skin's accent colour, the others as they were.</summary>
    private void MarkPoint(List<Button> buttons, ReplaySession.Point? picked)
    {
        foreach (var b in buttons)
        {
            if (!GodotObject.IsInstanceValid(b)) continue;
            Gold(b, b.Name == $"CairnPoint{picked}");
        }
    }

    /// <summary>Applies <paramref name="skin"/> to every floor cell and any open chooser controls.</summary>
    public void ApplySkin(OverlaySkin skin)
    {
        _skin = skin;
        for (int i = 0; i < _buttons.Count; i++)
            OverlaySkins.ApplyFloorCell(_buttons[i], _icons[i], _marks[i], _numbers[i], _skin, i == _marked, _rooms[i].Seekable);
        foreach (var child in _choices.GetChildren())
        {
            if (child is Label lbl) lbl.AddThemeColorOverride("font_color", OverlaySkins.DimTextColor(_skin));
            else if (child is Button b)
            {
                int tickIdx = _ticks.IndexOf(b);
                Gold(b, tickIdx >= 0 && tickIdx == _tickMarked);
            }
        }
    }

    public void CloseChooser()
    {
        Choosing = null;
        _chooser.Visible = false;
        MarkTurn(_current);
    }

    /// <summary>After the strip is in the tree: left and right neighbours by path (paths need the tree).</summary>
    public void LinkNeighbours(Control? up, Control? down)
    {
        for (int i = 0; i < _buttons.Count; i++)
        {
            var b = _buttons[i];
            b.FocusNeighborLeft = b.GetPathTo(_buttons[Math.Max(0, i - 1)]);
            b.FocusNeighborRight = b.GetPathTo(_buttons[Math.Min(_buttons.Count - 1, i + 1)]);
            b.FocusNeighborTop = b.GetPathTo(up ?? b);
            b.FocusNeighborBottom = b.GetPathTo(down ?? b);
        }
        _below = down;
        LinkChooser(); // open while the rows round it change
    }

    /// <summary>The button of <paramref name="floor"/>'s glyph (or the nearest floor below), else the first.</summary>
    public Button? ButtonFor(int floor)
    {
        if (_buttons.Count == 0) return null;
        int i = RoomStrip.IndexOf(_rooms, floor);
        return _buttons[Math.Max(0, i)];
    }

    /// <summary>Marks <paramref name="floor"/> as the current one and, unless the player is moving along the strip,
    /// scrolls it into view.</summary>
    public void Mark(int floor)
    {
        int i = RoomStrip.IndexOf(_rooms, floor);
        if (i == _marked) return;
        int prev = _marked;
        if (prev >= 0 && prev < _marks.Count) _marks[prev].Visible = false;
        _marked = i;
        if (prev >= 0 && prev < _buttons.Count)
            OverlaySkins.ApplyFloorCell(_buttons[prev], _icons[prev], _marks[prev], _numbers[prev], _skin, active: false, _rooms[prev].Seekable);
        if (i < 0) return;
        _marks[i].Visible = _skin != OverlaySkin.Vhs;
        OverlaySkins.ApplyFloorCell(_buttons[i], _icons[i], _marks[i], _numbers[i], _skin, active: true, _rooms[i].Seekable);
        var focus = Root.GetViewport()?.GuiGetFocusOwner();
        if (focus == null || !UiKit.Contains(Root, focus))
            ShowOnceLaidOut(i);
    }

    private int _toShow = -1, _laidOutFrames;
    private bool _watching;

    /// <summary>
    /// Scrolls floor cell <paramref name="i"/> into view once the strip is on screen and laid out. A replay opened from Run
    /// History marks its floor before that (the loading screen still covers the run), and scrolled then the strip ended at the
    /// run's last floors (0.50.10).
    /// </summary>
    private void ShowOnceLaidOut(int i)
    {
        _toShow = i;
        _laidOutFrames = 0;
        if (_watching || Engine.GetMainLoop() is not SceneTree tree) return;
        _watching = true;
        tree.ProcessFrame += Tick;
        void Tick()
        {
            if (GodotObject.IsInstanceValid(Scroll) && _toShow >= 0 && _toShow < _buttons.Count && GodotObject.IsInstanceValid(_buttons[_toShow]))
            {
                if (!Scroll.IsVisibleInTree() || Scroll.Size.X < 1) { _laidOutFrames = 0; return; }
                if (++_laidOutFrames < 3) return;
                Scroll.EnsureControlVisible(_buttons[_toShow]);
            }
            _watching = false;
            tree.ProcessFrame -= Tick;
        }
    }

    public int Marked => _marked >= 0 && _marked < _rooms.Count ? _rooms[_marked].Floor : 0;

    /// <summary>The game's run-history icon for a floor, or null (the floor's number is shown then).</summary>
    private static Texture2D? Icon(RoomGlyph room)
    {
        try
        {
            if (!TryEnum(room.MapPointType, out MapPointType point)) return null;
            if (!TryEnum(room.RoomType.Length > 0 ? room.RoomType : room.MapPointType, out RoomType type)) return null;
            ModelId? model = point is MapPointType.Boss or MapPointType.Ancient && room.ModelId is { } id && id.IndexOf('.') is int dot and > 0
                ? new ModelId(id[..dot], id[(dot + 1)..])
                : null;
            string? path = ImageHelper.GetRoomIconPath(point, type, model);
            return path != null && ResourceLoader.Exists(path) ? ResourceLoader.Load<Texture2D>(path) : null;
        }
        catch (Exception ex)
        {
            ModEntry.LogError($"floor strip: no icon for floor {room.Floor} ({room.MapPointType}/{room.RoomType}): {ex.Message}");
            return null;
        }
    }

    /// <summary>The save's snake_case names (<c>rest_site</c>) as the game's enums (<c>RestSite</c>).</summary>
    private static bool TryEnum<T>(string name, out T value) where T : struct, Enum =>
        Enum.TryParse(name.Replace("_", ""), ignoreCase: true, out value);
}
