using System.Globalization;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.HoverTips;

namespace CairnHistory;

/// <summary>Something runs can be asked for, as the picker shows it.</summary>
/// <param name="Runs">In how many runs it is, as it is asked now.</param>
/// <param name="Model">The game's. Null: the game doesn't have it now, such as a card of a mod that is off.</param>
/// <param name="Group">Cards: the character's ID, or empty. Fights: <c>boss</c>, <c>elite</c>, <c>monster</c> or <c>event</c>.</param>
internal sealed record PickChoice(PickKind Kind, string What, string Name, int Runs, AbstractModel? Model, string Group, int Order)
{
    /// <summary>As asked now, for badges (<see cref="RunPick.Least"/>).</summary>
    public int Least { get; init; }
    /// <summary>What it is called at each level that is asked for, for badges: Speedy, Speedier, Speediest. Else its name.</summary>
    public string Names { get; init; } = Name;
}

/// <summary>What can be chosen of one kind: the game's own cards, or pictures with names. Below each stands in how many runs it is.</summary>
internal sealed class PickTiles(PickKind kind, Func<PickChoice, bool> chosen) : TileView<PickChoice>("CairnPicks" + kind, Texts.Get(PickerScreen.TitleOf(kind)))
{
    private const float CardScale = 0.56f, Gap = 14, Margin = 6;

    private sealed class Tile(Control root, Panel back, Control place, TextureRect medal, TextureRect picture, Label name, Label runs) : Item
    {
        public override Control Root => root;
        public Panel Back => back;
        /// <summary>Where a card is put, by its middle.</summary>
        public Control Place => place;
        /// <summary>Behind a badge, when silver or gold is asked for.</summary>
        public TextureRect Medal => medal;
        public TextureRect Picture => picture;
        public Label Name => name;
        public Label Runs => runs;
        public NCard? Card;
    }

    private static readonly StyleBoxFlat Plain = Look.Box(new Color(1, 1, 1, 0.03f), Colors.Transparent, 0, 0, 0), Hovered = Look.Box(new Color(1, 1, 1, 0.10f), Colors.Transparent, 0, 0, 0),
        Focused = Look.Box(new Color(0.27f, 0.32f, 0.43f), Look.Cream, 0, 0, 3), Chosen = Look.Box(new Color(0.34f, 0.28f, 0.10f), Look.Gold, 0, 0, 3);

    private Control? _tipped;

    private bool Wide => kind is PickKind.Fight or PickKind.Badge;
    private Vector2 Size => kind == PickKind.Card ? new Vector2(NCard.defaultSize.X * CardScale + 16, NCard.defaultSize.Y * CardScale + 44) : Wide ? new Vector2(400, 62) : new Vector2(150, 142);

    protected override float LineHeight => Size.Y + Gap;
    protected override int PerLine => Math.Max(1, (int)((Content.Size.X - Margin * 2 + Gap) / (Size.X + Gap)));
    protected override float Width => Size.X;
    protected override float Left(int column) => Margin + (PerLine < 2 ? 0 : column * (Content.Size.X - Margin * 2 - Size.X) / (PerLine - 1));

    protected override bool Same(PickChoice one, PickChoice other) => one.What == other.What;
    protected override bool IsMarked(PickChoice its) => chosen(its);

    protected override Item New(int number)
    {
        var root = new Control { Name = "CairnPick" + number, Size = new Vector2(Size.X, Size.Y + Margin), MouseFilter = Control.MouseFilterEnum.Ignore };
        var back = new Panel { Position = new Vector2(0, Margin), Size = Size, MouseFilter = Control.MouseFilterEnum.Ignore };
        root.AddChild(back);
        var place = new Control { Position = new Vector2(Size.X / 2, Margin + 8 + NCard.defaultSize.Y * CardScale / 2), Scale = new Vector2(CardScale, CardScale), MouseFilter = Control.MouseFilterEnum.Ignore };
        root.AddChild(place);
        TextureRect Shown() { var its = new TextureRect { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = Control.MouseFilterEnum.Ignore }; root.AddChild(its); return its; }
        var (medal, picture) = (Shown(), Shown());
        var (name, runs) = (Look.Label("", Wide ? 21 : 17, Look.Cream), Look.Label("", 17, Look.Muted));
        foreach (var label in new[] { name, runs })
        {
            (label.ClipText, label.TextOverrunBehavior, label.VerticalAlignment, label.HorizontalAlignment) = (true, TextServer.OverrunBehavior.TrimEllipsis, VerticalAlignment.Center, Wide ? HorizontalAlignment.Left : HorizontalAlignment.Center);
            root.AddChild(label);
        }
        if (Wide)
        {
            (picture.Position, picture.Size) = (new Vector2(10, Margin + 9), new Vector2(44, 44));
            (medal.Position, medal.Size) = (new Vector2(5, Margin + 4), new Vector2(54, 54));
            (name.Position, name.Size) = (new Vector2(66, Margin), new Vector2(Size.X - 66 - 62, Size.Y));
            (runs.Position, runs.Size, runs.HorizontalAlignment) = (new Vector2(Size.X - 62, Margin), new Vector2(50, Size.Y), HorizontalAlignment.Right);
        }
        else
        {
            (picture.Position, picture.Size) = (new Vector2((Size.X - 72) / 2, Margin + 10), new Vector2(72, 72));
            (name.Position, name.Size) = (new Vector2(6, Margin + (kind == PickKind.Card ? Size.Y / 2 - 14 : 86)), new Vector2(Size.X - 12, 28));
            (runs.Position, runs.Size) = (new Vector2(6, Margin + Size.Y - 30), new Vector2(Size.X - 12, 26));
        }
        return new Tile(root, back, place, medal, picture, name, runs);
    }

    protected override void Write(Item item, PickChoice its)
    {
        var tile = (Tile)item;
        tile.Runs.Text = its.Runs.ToString(CultureInfo.CurrentCulture);
        tile.Name.Text = its.Name;
        if (kind == PickKind.Badge) tile.Medal.Texture = GameNames.MedalOf(its.Least);
        if (kind != PickKind.Card) { tile.Picture.Texture = GameNames.PictureOf(its); return; }
        var card = its.Model as CardModel;
        // The card says its name itself. One that isn't in the game now has only that.
        (tile.Name.Visible, tile.Place.Visible) = (card == null, card != null);
        if (card == null) return;
        if (tile.Card == null)
        {
            if (NCard.Create(card) is not { } made) return;
            tile.Place.AddChild(tile.Card = made);
            made.Position = Vector2.Zero;
            RunGrid.Deaf(made);
        }
        else tile.Card.Model = card;
        tile.Card.UpdateVisuals(PileType.None, CardPreviewMode.Normal);
    }

    protected override void Paint(Item item, bool focused, bool hovered, bool marked)
    {
        var tile = (Tile)item;
        tile.Back.AddThemeStyleboxOverride("panel", focused ? Focused : marked ? Chosen : hovered ? Hovered : Plain);
        // The focus covers the colour that says it is chosen, so the number says it too.
        tile.Runs.AddThemeColorOverride("font_color", marked ? Look.Gold : Look.Muted);
        if ((focused || hovered) && kind is PickKind.Relic or PickKind.Potion && item.At < All.Count) Tip(tile, All[item.At]);
        else if (_tipped == tile.Back) Untip();
    }

    /// <summary>What the relic or potion does, as the game says it.</summary>
    private void Tip(Tile tile, PickChoice its)
    {
        if (_tipped == tile.Back) return;
        Untip();
        IEnumerable<IHoverTip>? tips = its.Model switch { RelicModel relic => relic.HoverTips, PotionModel potion => potion.HoverTips, _ => null };
        if (tips == null) return;
        _tipped = tile.Back;
        HistoryScreen.Safely("a tooltip", () => NHoverTipSet.CreateAndShow(tile.Back, tips)?.SetGlobalPosition(tile.Back.GlobalPosition + new Vector2(tile.Back.Size.X + 10, 0)));
    }

    public void Untip()
    {
        if (_tipped is not { } tipped) return;
        _tipped = null;
        if (GodotObject.IsInstanceValid(tipped)) NHoverTipSet.Remove(tipped);
    }
}
