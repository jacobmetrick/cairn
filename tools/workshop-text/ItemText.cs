using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace WorkshopText;

/// <summary>One mod's texts in the repository, and what can be checked about them without Steam.</summary>
sealed record ItemText(string Name, ulong Id, string English, string ChineseTitle, string Chinese, string ReviewedAgainst)
{
    // Steam's k_cchPublishedDocumentTitleMax and k_cchPublishedDocumentDescriptionMax, both with the ending zero.
    const int TitleMax = 129, DescriptionMax = 8000;

    public static ItemText Read(string root, string mod)
    {
        string At(string file) => Normal(File.ReadAllText(Path.Combine(root, mod, "workshop", file)));
        return new(mod, ulong.Parse(At("mod_id.txt")), At("description.txt"), At("title.schinese.txt"), At("description.schinese.txt"),
            File.Exists(Path.Combine(root, mod, "workshop", ReviewedFile)) ? At(ReviewedFile) : "");
    }

    /// <summary>Holds the SHA-256 of the English the Chinese was last reviewed against, so any later edit of it is noticed.</summary>
    const string ReviewedFile = "description.schinese.reviewed";

    string EnglishHash => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(English)));

    public bool Reviewed => ReviewedAgainst == EnglishHash;

    public void MarkReviewed(string root) => File.WriteAllText(Path.Combine(root, Name, "workshop", ReviewedFile), EnglishHash + "\n");

    public static string Normal(string text) => text.TrimStart('\uFEFF').Replace("\r\n", "\n").Trim();

    /// <summary>Why the Chinese text can't go up: too long, or no longer the same page as the English.</summary>
    public IEnumerable<string> Problems()
    {
        if (ChineseTitle.Length == 0 || ChineseTitle.Contains('\n')) yield return "title.schinese.txt is not one line";
        if (Encoding.UTF8.GetByteCount(ChineseTitle) >= TitleMax) yield return $"the Chinese title is not under {TitleMax} bytes";
        int bytes = Encoding.UTF8.GetByteCount(Chinese);
        if (bytes >= DescriptionMax) yield return $"description.schinese.txt is {bytes} bytes, Steam takes under {DescriptionMax}";
        // The first line is the note that the text is machine-translated; everything after it matches the English.
        int end = Chinese.IndexOf('\n');
        if (end < 0 || !Chinese[..end].Contains("机器自动翻译")) { yield return "description.schinese.txt does not begin with the machine translation note"; yield break; }
        string body = Chinese[end..];
        foreach (var (what, pattern) in new[] { ("BBCode tags and links", @"\[[^\]]*\]"), ("game versions", @"v\d+\.\d+") })
            if (!Found(English, pattern).SequenceEqual(Found(body, pattern)))
                yield return $"the {what} differ between description.txt and description.schinese.txt: was one changed without the other?";
    }

    static IEnumerable<string> Found(string text, string pattern) => Regex.Matches(text, pattern).Select(m => m.Value);
}
