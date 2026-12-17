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

    /// <summary>
    /// A run history entry (JSON) whose texts the game will draw on labels that read markup (<c>[img]</c>, <c>[url]</c>, sizes and
    /// colours): control and format characters gone from every string and its square brackets round. Null when nothing had to change,
    /// as on every real tape without a mod's own texts.
    /// </summary>
    public static string? WithoutMarkup(string json)
    {
        bool changed = false;
        System.Text.Json.Nodes.JsonNode? Visit(System.Text.Json.Nodes.JsonNode? node)
        {
            switch (node)
            {
                case System.Text.Json.Nodes.JsonObject o:
                    foreach (var (name, value) in o.ToList()) if (Visit(value) is { } now) o[name] = now;
                    return null;
                case System.Text.Json.Nodes.JsonArray a:
                    for (int i = 0; i < a.Count; i++) if (Visit(a[i]) is { } now) a[i] = now;
                    return null;
                case System.Text.Json.Nodes.JsonValue v when v.GetValueKind() == System.Text.Json.JsonValueKind.String:
                    string text = v.GetValue<string>(), plain = Plain(text, int.MaxValue).Replace('[', '(').Replace(']', ')');
                    if (plain == text) return null;
                    changed = true;
                    return System.Text.Json.Nodes.JsonValue.Create(plain);
                default: return null;
            }
        }
        var root = System.Text.Json.Nodes.JsonNode.Parse(json);
        Visit(root);
        return changed ? root!.ToJsonString() : null;
    }

    public static string Plain(string? text, int max = MaxLine)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(Math.Min(text.Length, max));
        // Never more than a few times the length kept: a tape's string may be megabytes.
        int end = (int)Math.Min(text.Length, max * 4L);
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
