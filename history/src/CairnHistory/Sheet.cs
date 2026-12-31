using Godot;

namespace CairnHistory;

/// <summary>
/// The parts of a run's page, laid out at once and drawn as small as it takes to have all of them on the screen, so that one picture shows the whole run.
/// A run that is too long even at <see cref="Smallest"/> can be scrolled. Laid out here and not by Godot's containers, which need a frame for each try.
/// </summary>
internal sealed class Sheet
{
    private const float Smallest = 0.62f, Step = 0.02f, RowGap = 18, BlockGap = 56, LineGap = 6;

    /// <param name="Whole">One wide thing, drawn smaller if it doesn't fit, instead of things that go on in the next line.</param>
    private sealed record Block(Control? Title, IReadOnlyList<Control> Items, float Gap, bool Whole);

    private readonly List<List<Block>> _rows = [];
    private readonly Control _frame = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
    private readonly Control _inner = new() { MouseFilter = Control.MouseFilterEnum.Pass };
    private bool _asked;

    public ScrollContainer Root { get; } = new() { SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };

    public Sheet()
    {
        Root.AddChild(_frame);
        _frame.AddChild(_inner);
        Root.Resized += Lay;
    }

    public void Clear()
    {
        _rows.Clear();
        Look.Empty(_inner);
        Root.ScrollVertical = 0;
    }

    /// <summary>The next parts go into a row of their own.</summary>
    public void Row() => _rows.Add([]);

    /// <param name="whole">See <see cref="Block"/>.</param>
    public void Add(string? title, IReadOnlyList<Control> items, float gap = 6, bool whole = false, string? name = null)
    {
        if (items.Count == 0) return;
        var label = title == null ? null : Look.Label(title, 22, Look.Gold, bold: true);
        if (label != null && name != null) label.Name = name;
        if (label != null) _inner.AddChild(label);
        foreach (var item in items)
        {
            // The game's nodes write their texts as they enter the tree, and only then know their size.
            if (item.GetParent() == null) _inner.AddChild(item);
            item.MinimumSizeChanged += LaySoon;
        }
        if (_rows.Count == 0) Row();
        _rows[^1].Add(new Block(label, items, gap, whole));
    }

    private void LaySoon()
    {
        if (_asked) return;
        _asked = true;
        Callable.From(() => { _asked = false; if (GodotObject.IsInstanceValid(Root)) Lay(); }).CallDeferred();
    }

    public void Lay()
    {
        var room = Root.Size;
        if (room.X < 1 || room.Y < 1) return;
        float scale = 1, height = Place(room.X);
        while (height * scale > room.Y && scale > Smallest)
        {
            scale = Math.Max(Smallest, scale - Step);
            height = Place(room.X / scale);
        }
        _inner.Scale = new Vector2(scale, scale);
        _frame.CustomMinimumSize = new Vector2(0, height * scale > room.Y ? height * scale : 0);
    }

    private static Vector2 SizeOf(Control item) => item.GetCombinedMinimumSize();

    private static float Natural(Block block) => Math.Max(block.Title == null ? 0 : SizeOf(block.Title).X, block.Items.Sum(i => SizeOf(i).X) + block.Gap * (block.Items.Count - 1));

    /// <returns>The height of all of it.</returns>
    private float Place(float width)
    {
        float y = 0;
        foreach (var row in _rows)
        {
            float x = 0, tallest = 0, left = width;
            for (int i = 0; i < row.Count; i++)
            {
                // The ones after it get what they need, up to a third of the row each, and this one the rest.
                float later = row.Skip(i + 1).Sum(b => Math.Min(Natural(b), width / 3) + BlockGap), its = Math.Min(Natural(row[i]) + 1, left - later);
                tallest = Math.Max(tallest, Place(row[i], x, y, its));
                x += its + BlockGap;
                left -= its + BlockGap;
            }
            if (tallest > 0) y += tallest + RowGap;
        }
        return Math.Max(0, y - RowGap);
    }

    private static float Place(Block block, float x, float y, float width)
    {
        float top = y;
        if (block.Title is { } title)
        {
            (title.Position, title.Size) = (new Vector2(x, y), new Vector2(width, 0));
            y += SizeOf(title).Y + 4;
        }
        if (block.Whole)
        {
            var size = SizeOf(block.Items[0]);
            float scale = size.X < 1 ? 1 : Math.Min(1, width / size.X);
            (block.Items[0].Position, block.Items[0].Size, block.Items[0].Scale) = (new Vector2(x, y), size, new Vector2(scale, scale));
            return y + size.Y * scale - top;
        }
        float at = 0, line = 0;
        foreach (var item in block.Items)
        {
            var size = SizeOf(item);
            if (at > 0 && at + size.X > width) { at = 0; y += line + Math.Min(block.Gap, LineGap); line = 0; }
            (item.Position, item.Size) = (new Vector2(x + at, y), size);
            at += size.X + block.Gap;
            line = Math.Max(line, size.Y);
        }
        return y + line - top;
    }
}
