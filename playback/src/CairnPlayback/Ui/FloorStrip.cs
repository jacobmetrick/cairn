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
    private readonly List<ColorRect> _marks = new();
    private int _marked = -1;
    private readonly HBoxContainer _choices;
    private readonly Action<RoomGlyph, ReplaySession.Point> _onPick;
    private readonly Action<RoomGlyph>? _onChoose;
    private readonly bool _keepChooser;

    /// <param name="onChoose">Called when a floor with a chooser is selected, before a point is picked (the browser takes
    /// the floor at once, its room's start, and marks it; the overlay seeks only on a point).</param>
    /// <param name="keepChooser">The chooser stays up after a pick, the picked point in gold (the browser, 0.18.7); else a
    /// pick closes it (the overlay, whose pick seeks).</param>
    public FloorStrip(IReadOnlyList<RoomGlyph> rooms, Action<RoomGlyph, ReplaySession.Point> onPick, float width, Action<RoomGlyph>? onChoose = null, bool keepChooser = false)
    {
        _keepChooser = keepChooser;
        _rooms = rooms;
        _onPick = onPick;
        _onChoose = onChoose;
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
        _choices = new HBoxContainer { Visible = false, Name = "CairnPointChooser" };
        _choices.AddThemeConstantOverride("separation", 6);
        Root.AddChild(_choices);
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
                ExpandIcon = true,
                IconAlignment = HorizontalAlignment.Center,
                TooltipText = room.Describe(),
                Name = $"CairnFloor{room.Floor}",
            };
            button.AccessibilityName = room.Describe();
            button.AddThemeStyleboxOverride("focus", UiKit.FocusStyle());
            if (Icon(room) is { } icon) button.Icon = icon;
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
            _marks.Add(mark);
        }
    }

    /// <summary>
    /// A floor selected: one with a single point goes there; one with a fight's start or rewards besides the room's start
    /// opens the chooser under the strip (focused when the floor was chosen with the keys or a controller).
    /// </summary>
    public void Select(RoomGlyph room)
    {
        var points = ReplaySession.PointsOf(room);
        if (points.Count <= 1) { CloseChooser(); _onPick(room, ReplaySession.Point.Room); return; }
        _onChoose?.Invoke(room);
        foreach (var child in _choices.GetChildren()) { _choices.RemoveChild(child); child.QueueFree(); }
        var label = UiKit.Label(13, UiKit.Dim, wrap: false);
        label.Text = $"Floor {room.Floor}:";
        _choices.AddChild(label);
        // The browser keeps the chooser up after a pick, the picked point marked, so the other can be picked (0.18.7, the
        // user's look); another floor replaces it. The overlay's pick seeks at once and closes it.
        bool stay = _keepChooser;
        var buttons = new List<Button>();
        foreach (var point in points)
        {
            var p = point;
            string text = ReplaySession.Describe(p, room);
            var b = UiKit.TextButton(text, p switch
            {
                ReplaySession.Point.Fight => "go to the start of the fight",
                ReplaySession.Point.Rewards => "go to the reward screen after the fight",
                _ => "go to the start of the room",
            }, () => { if (stay) MarkPoint(buttons, p); else CloseChooser(); _onPick(room, p); });
            b.Name = $"CairnPoint{p}";
            _choices.AddChild(b);
            buttons.Add(b);
        }
        var floorButton = ButtonFor(room.Floor);
        bool keys = floorButton != null && floorButton.HasFocus();
        Choosing = room;
        _choices.Visible = true;
        if (stay && points.Count > 0) MarkPoint(buttons, points[0]);
        Callable.From(() =>
        {
            for (int i = 0; i < buttons.Count; i++)
            {
                var b = buttons[i];
                if (!GodotObject.IsInstanceValid(b) || !b.IsInsideTree()) return;
                b.FocusNeighborLeft = b.GetPathTo(buttons[Math.Max(0, i - 1)]);
                b.FocusNeighborRight = b.GetPathTo(buttons[Math.Min(buttons.Count - 1, i + 1)]);
                if (floorButton != null) b.FocusNeighborTop = b.GetPathTo(floorButton);
                b.FocusNeighborBottom = b.GetPathTo(b);
            }
            if (floorButton != null && buttons.Count > 0) floorButton.FocusNeighborBottom = floorButton.GetPathTo(buttons[0]);
            if (keys && buttons.Count > 0) buttons[0].GrabFocus();
        }).CallDeferred();
    }

    /// <summary>The picked point's button in gold, the others as they were.</summary>
    private static void MarkPoint(List<Button> buttons, ReplaySession.Point picked)
    {
        foreach (var b in buttons)
        {
            if (!GodotObject.IsInstanceValid(b)) continue;
            if (b.Name == $"CairnPoint{picked}") { b.AddThemeColorOverride("font_color", UiKit.Gold); b.AddThemeColorOverride("font_focus_color", UiKit.Gold); b.AddThemeColorOverride("font_hover_color", UiKit.Gold); }
            else { b.RemoveThemeColorOverride("font_color"); b.RemoveThemeColorOverride("font_focus_color"); b.RemoveThemeColorOverride("font_hover_color"); }
        }
    }

    public void CloseChooser()
    {
        Choosing = null;
        _choices.Visible = false;
    }

    /// <summary>After the strip is in the tree: left and right neighbours by path (paths need the tree).</summary>
    public void LinkNeighbours(Control? up, Control? down)
    {
        for (int i = 0; i < _buttons.Count; i++)
        {
            var b = _buttons[i];
            b.FocusNeighborLeft = b.GetPathTo(_buttons[Math.Max(0, i - 1)]);
            b.FocusNeighborRight = b.GetPathTo(_buttons[Math.Min(_buttons.Count - 1, i + 1)]);
            if (up != null) b.FocusNeighborTop = b.GetPathTo(up);
            if (down != null) b.FocusNeighborBottom = b.GetPathTo(down);
        }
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
        if (_marked >= 0 && _marked < _marks.Count) _marks[_marked].Visible = false;
        _marked = i;
        if (i < 0) return;
        _marks[i].Visible = true;
        var focus = Root.GetViewport()?.GuiGetFocusOwner();
        if (focus == null || !UiKit.Contains(Root, focus))
            Callable.From(() => { if (GodotObject.IsInstanceValid(Scroll) && GodotObject.IsInstanceValid(_buttons[i])) Scroll.EnsureControlVisible(_buttons[i]); }).CallDeferred();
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
