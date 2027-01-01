using System.Globalization;
using Cairn.Runs;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;

namespace CairnHistory;

/// <summary>
/// The runs as faces: the character with the flame of the mode and its number, as on a run's page, outlined in the colour of the result (<see cref="Outline"/>). Co-op runs say how many
/// players there were. The game's own face, filled here, as the game fills it only from a whole run file.
/// </summary>
internal sealed class RunGrid : RunView
{
    public const string NodeName = "CairnRunGrid";
    private const float Tile = 104, Gap = 12;

    private sealed class Face(Control root, Panel back, Panel ring, NRunHistoryPlayerIcon icon, TextureRect line, Control coop, Label players, TextureRect star, TextureRect note, TextureRect tape) : Item
    {
        public override Control Root => root;
        public Panel Back => back;
        public Panel Ring => ring;
        public NRunHistoryPlayerIcon Icon => icon;
        public TextureRect Line => line;
        public Control Coop => coop;
        public Label Players => players;
        public TextureRect Star => star;
        public TextureRect Note => note;
        public TextureRect Tape => tape;
    }

    private static readonly StyleBoxFlat Focus = Look.Box(new Color(0, 0, 0, 0), Look.Cream, 0, 0, 3), Hovered = Look.Box(new Color(1, 1, 1, 0.08f), Colors.Transparent, 0, 0, 0),
        Chosen = Look.Box(new Color(0.22f, 0.19f, 0.10f), Colors.Transparent, 0, 0, 0), Plain = Look.Box(Colors.Transparent, Colors.Transparent, 0, 0, 0);

    public RunGrid() : base(NodeName) { }

    protected override float LineHeight => Tile + Gap;
    protected override int PerLine => Math.Max(1, (int)((Content.Size.X - Margin * 2 + Gap) / (Tile + Gap)));
    protected override float Width => Tile;
    // What is left over is shared between the tiles.
    protected override float Left(int column) => Margin + (PerLine < 2 ? 0 : column * (Content.Size.X - Margin * 2 - Tile) / (PerLine - 1));
    private const float Margin = 6;

    protected override Item New(int number)
    {
        var root = new Control { Name = "CairnFace" + number, Size = new Vector2(Tile, Tile), MouseFilter = Control.MouseFilterEnum.Ignore };
        Panel Full(float around)
        {
            var panel = new Panel { MouseFilter = Control.MouseFilterEnum.Ignore };
            root.AddChild(panel);
            // Below the line's top, so that the ring of the first line isn't cut off.
            (panel.Position, panel.Size) = (new Vector2(-around, Margin - around), new Vector2(Tile + around * 2, Tile + around * 2));
            return panel;
        }
        var (back, ring) = (Full(0), Full(2));
        ring.AddThemeStyleboxOverride("panel", Focus);
        var icon = PreloadManager.Cache.GetScene(NRunHistoryPlayerIcon.scenePath).Instantiate<NRunHistoryPlayerIcon>();
        root.AddChild(icon);
        // Only looked at: the grid takes the mouse and the focus.
        Deaf(icon);
        // Behind the head, and moved and scaled with it.
        var line = new TextureRect { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, ShowBehindParent = true, MouseFilter = Control.MouseFilterEnum.Ignore };
        icon.GetNode<TextureRect>("%Icon").AddChild(line);
        // On a dark ground, as some faces are as light as it is.
        var coop = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        coop.AddThemeStyleboxOverride("panel", Look.Box(new Color(0.03f, 0.04f, 0.06f, 0.88f), Look.Muted, 4, 0, 1));
        var its = Look.Row(2);
        its.MouseFilter = Control.MouseFilterEnum.Ignore;
        coop.AddChild(its);
        its.AddChild(new TextureRect { Texture = Look.Person, StretchMode = TextureRect.StretchModeEnum.KeepCentered, MouseFilter = Control.MouseFilterEnum.Ignore });
        var players = Look.Label("", 18, Look.Cream, bold: true);
        its.AddChild(players);
        coop.Position = new Vector2(6, Margin + Tile - 32);
        root.AddChild(coop);
        var (star, note) = (Look.Sign(Look.Star, Look.Gold), Look.Sign(Look.Page, Look.Cream));
        (star.Position, note.Position) = (new Vector2(4, Margin + 4), new Vector2(Tile - 26, Margin + 4));
        root.AddChild(star);
        root.AddChild(note);
        var tape = Look.Sign(Look.Tape, Look.Cream, Look.TapeGround);
        tape.Position = new Vector2(Tile - 26, Margin + 30);
        root.AddChild(tape);
        return new Face(root, back, ring, icon, line, coop, players, star, note, tape);
    }

    public static void Deaf(Node node)
    {
        if (node is Control control) (control.MouseFilter, control.FocusMode) = (Control.MouseFilterEnum.Ignore, Control.FocusModeEnum.None);
        foreach (var child in node.GetChildren()) Deaf(child);
    }

    protected override void Write(Item item, LocalRun run)
    {
        var face = (Face)item;
        var icon = face.Icon;
        icon.Position = new Vector2((Tile - icon.Size.X) / 2, Margin + (Tile - icon.Size.Y) / 2);
        var head = icon.GetNode<TextureRect>("%Icon");
        head.Texture = GameNames.Character(run.Character).Icon;
        Draw(face.Line, head, run);
        // In its colours. It would also show the flame, but only of a run it was given itself.
        icon.Select();
        icon.GetNode<Control>("%AchievementLock").Visible = false;
        string number = run.FaceNumber;
        var label = icon.GetNode<MegaLabel>("%AscensionLabel");
        label.SetTextAutoSize(number);
        label.Visible = number.Length > 0;
        string mode = run.Summary.Mode;
        bool won = run.Summary.Outcome == RunOutcome.Victory && !run.Unfinished || run.Summary.Custom;
        Flame("%AscensionIconStandard", mode is not ("blitz" or "dread") && number.Length > 0);
        Flame("%AscensionIconDread", mode == "dread" && won);
        Flame("%AscensionIconDreadLoss", mode == "dread" && !won);
        Flame("%AscensionIconBlitz", mode == "blitz");
        // v0.111 has one flame for all of them.
        Flame("%AscensionIcon", number.Length > 0);
        // Blue in co-op, as the game has it.
        AccessTools.Method(typeof(NRunHistoryPlayerIcon), run.Players > 1 ? "SetFireBlue" : "SetFireRed")?.Invoke(icon, null);
        face.Coop.Visible = run.Players > 1;
        var mark = AllRuns.Kept.Of(run);
        (face.Star.Visible, face.Note.Visible) = (mark.Star, mark.Note.Length > 0);
        // With no note above it, in the corner.
        (face.Tape.Visible, face.Tape.Position) = (AllRuns.HasTape(run), new Vector2(Tile - 26, Margin + (mark.Note.Length > 0 ? 30 : 4)));
        face.Players.Text = run.Players.ToString(CultureInfo.InvariantCulture);

        void Flame(string name, bool shown) { if (icon.GetNodeOrNull<Control>(name) is { } flame) flame.Visible = shown; }
    }

    private static void Draw(TextureRect line, TextureRect head, LocalRun run)
    {
        var made = head.Texture is { } picture ? Outline.Of(run.Character, picture) : null;
        line.Visible = made != null;
        if (made is not { } its) return;
        // By anchors, as the head fills its place and gets its size only with the next frame.
        (line.Texture, line.AnchorLeft, line.AnchorTop, line.AnchorRight, line.AnchorBottom) = (its.Line, -its.Around.X, -its.Around.Y, 1 + its.Around.X, 1 + its.Around.Y);
        (line.OffsetLeft, line.OffsetTop, line.OffsetRight, line.OffsetBottom) = (0, 0, 0, 0);
        line.SelfModulate = GameNames.Result(run).Color;
    }

    protected override void Paint(Item item, bool focused, bool hovered, bool open)
    {
        var face = (Face)item;
        face.Ring.Visible = focused;
        face.Back.AddThemeStyleboxOverride("panel", focused || hovered ? Hovered : open ? Chosen : Plain);
    }
}
