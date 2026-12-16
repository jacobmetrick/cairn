using System.Globalization;
using System.Text;

namespace CairnPlayback.Core;

/// <summary>
/// Text from a tape, made plain (docs/design/reports-and-sharing.md 6.4): a tape can come from anyone. Control characters
/// (line breaks included), text-direction and other invisible format characters and broken surrogates go, and the length is cut.
/// </summary>
public static class TapeText
{
    public const int MaxLine = 200;

    public static string Plain(string? text, int max = MaxLine)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(Math.Min(text.Length, max + 1));
        // Never more than a few times the length kept: a tape's string may be megabytes.
        int end = Math.Min(text.Length, max * 4);
        for (int i = 0; i < end; i++)
        {
            char c = text[i];
            int size = char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 2 : 1;
            if (size == 1 && char.IsSurrogate(c)) continue;
            var category = CharUnicodeInfo.GetUnicodeCategory(size == 2 ? char.ConvertToUtf32(c, text[i + 1]) : c);
            if (category is UnicodeCategory.Control or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator) { sb.Append(' '); continue; }
            if (category is UnicodeCategory.Format or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned) continue;
            if (sb.Length + size > max) { sb.Append('…'); return sb.ToString(); }
            sb.Append(text, i, size);
            i += size - 1;
        }
        if (end < text.Length) sb.Append('…');
        return sb.ToString();
    }
}
