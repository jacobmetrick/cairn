#nullable enable
using System;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Cairn.Runs;

/// <summary>Text and numbers from a file, made harmless: no control characters, which Postgres, terminals and the game's labels don't take, and not too long.</summary>
public static class Plain
{
    public const int MaxItems = 64;

    public static string Text(string? text, int most = 200)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var kept = new StringBuilder(Math.Min(text.Length, most));
        foreach (var rune in text.EnumerateRunes())
        {
            if (kept.Length + rune.Utf16SequenceLength > most) break;
            if (rune.Value != 0xFFFD && !Rune.IsControl(rune) && Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)) kept.Append(rune);
        }
        return kept.ToString();
    }

    /// <summary>What a user wrote themselves: with its new lines.</summary>
    public static string Note(string text, int most) => string.Join('\n', text.ReplaceLineEndings("\n").Split('\n').Select(line => Text(line, most))).Trim();

    public static int Number(long? value, int least = 0, int most = 1_000_000) => (int)Math.Clamp(value ?? 0, least, most);

    /// <summary>A time a calendar and the database have: 2000 to 2200.</summary>
    public static bool IsTime(long unix) => unix is > 946_684_800 and < 7_258_118_400;
}
