using Godot;

namespace CairnHistory;

/// <summary>
/// The line around a character's head, white, to be coloured where it is shown, with a dark gap to the head, as a green line on a green head can't be seen.
/// Made from the head's own picture, so that every character has one, of the same width, also those of mods. Made once each: these pictures are ours, and
/// the game doesn't dispose of them.
/// </summary>
internal static class Outline
{
    /// <summary>The longer side of the picture it is made from. Larger ones are made smaller first.</summary>
    private const int Most = 128;
    /// <summary>How far the gap and the line go from the head, of the picture's longer side.</summary>
    private const float Gap = 0.022f, Reach = 0.085f;

    private static readonly Dictionary<string, (ImageTexture Line, Vector2 Around)?> Made = new(StringComparer.Ordinal);

    /// <returns>The line, and how far it goes beyond the picture on each side, of the picture's width and height. Null: it can't be made.</returns>
    public static (ImageTexture Line, Vector2 Around)? Of(string character, Texture2D head)
    {
        if (Made.TryGetValue(character, out var known)) return known;
        try { known = Make(head); }
        catch (Exception e) { ModEntry.LogError($"No outline: {e.GetType().Name}"); }
        return Made[character] = known;
    }

    private static (ImageTexture, Vector2)? Make(Texture2D picture)
    {
        using var image = picture.GetImage();
        if (image == null || image.IsEmpty()) return null;
        if (image.IsCompressed() && image.Decompress() != Error.Ok) return null;
        image.ClearMipmaps();
        image.Convert(Image.Format.Rgba8);
        int longer = Math.Max(image.GetWidth(), image.GetHeight());
        if (longer > Most) image.Resize(Math.Max(1, image.GetWidth() * Most / longer), Math.Max(1, image.GetHeight() * Most / longer), Image.Interpolation.Lanczos);
        int width = image.GetWidth(), height = image.GetHeight();
        longer = Math.Max(width, height);
        float reach = longer * Reach;
        int pad = (int)Math.Ceiling(reach) + 1;
        byte[] head = image.GetData(), outer = Grown(head, width, height, pad, reach), inner = Grown(head, width, height, pad, longer * Gap), line = new byte[outer.Length * 4];
        for (int i = 0; i < outer.Length; i++) (line[i * 4], line[i * 4 + 1], line[i * 4 + 2], line[i * 4 + 3]) = ((byte)(255 - inner[i]), (byte)(255 - inner[i]), (byte)(255 - inner[i]), outer[i]);
        return (ImageTexture.CreateFromImage(Image.CreateFromData(width + pad * 2, height + pad * 2, false, Image.Format.Rgba8, line)), new Vector2(pad / (float)width, pad / (float)height));
    }

    /// <summary>The head's shape, grown by so much on all sides.</summary>
    /// <param name="head">RGBA, a byte each.</param>
    /// <returns>How much of each place is in it, a byte each, with the padding around.</returns>
    private static byte[] Grown(byte[] head, int width, int height, int pad, float reach)
    {
        int wide = width + pad * 2, high = height + pad * 2;
        var grown = new byte[wide * high];
        var near = new List<(int X, int Y, float Share)>();
        for (int y = -pad; y <= pad; y++)
            for (int x = -pad; x <= pad; x++)
                // The outermost ring only in part, for a smooth edge.
                if (Math.Clamp(reach + 0.5f - MathF.Sqrt(x * x + y * y), 0, 1) is > 0 and var share) near.Add((x, y, share));
        for (int y = 0; y < high; y++)
            for (int x = 0; x < wide; x++)
            {
                float most = 0;
                foreach (var (dx, dy, share) in near)
                {
                    int fromX = x - pad + dx, fromY = y - pad + dy;
                    if (fromX < 0 || fromY < 0 || fromX >= width || fromY >= height) continue;
                    most = Math.Max(most, head[(fromY * width + fromX) * 4 + 3] * share);
                    if (most >= 255) break;
                }
                grown[y * wide + x] = (byte)most;
            }
        return grown;
    }
}
