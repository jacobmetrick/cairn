using System.Text;
using WorkshopText;

// workshop-text.ps1 builds and runs this: <repository> check | reviewed | show | verify | apply | apply-both | video=ID, then the mods' folders.
Console.OutputEncoding = Encoding.UTF8;
var items = args[2..].Select(mod => ItemText.Read(args[0], mod)).ToList();
bool bad = false;
foreach (var item in items)
    foreach (string problem in item.Problems()) { Console.WriteLine($"PROBLEM: {item.Name}: {problem}"); bad = true; }
if (args[1] == "reviewed" && !bad)
{
    foreach (var item in items) { item.MarkReviewed(args[0]); Console.WriteLine($"{item.Name}: the Chinese is marked as reviewed against today's description.txt"); }
    return 0;
}
foreach (var item in items.Where(item => !item.Reviewed))
{
    Console.WriteLine($"PROBLEM: {item.Name}: description.txt changed since the Chinese was reviewed: update description.schinese.txt, then run workshop-text.ps1 -Reviewed");
    bad = true;
}
if (bad) return 1;
// Before its first upload a mod has texts, but no item.
if (args[1] != "check" && items.Find(item => item.Id == 0) is { } none) { Console.WriteLine($"PROBLEM: {none.Name}: not on the Workshop yet (no workshop\\mod_id.txt)"); return 1; }
if (args[1] == "check") { Console.WriteLine("workshop-text: the Chinese texts fit the English ones (Steam not asked)"); return 0; }

try
{
    using var steam = new Steam();
    if (args[1].StartsWith("video=", StringComparison.Ordinal))
    {
        string id = args[1][6..];
        foreach (var item in items)
        {
            var before = steam.Read(item.Id, "english");
            var previews = steam.Previews(item.Id);
            Console.WriteLine($"{item.Name} (item {item.Id}): {previews.Count} pictures and videos: {string.Join(", ", previews.Select(p => p.Kind))}");
            bool Has() => previews.Any(p => p.Kind == Steamworks.EItemPreviewType.k_EItemPreviewType_YouTubeVideo && p.Source.Contains(id, StringComparison.Ordinal));
            if (Has()) { Console.WriteLine("  the video is there already"); continue; }
            int count = previews.Count;
            steam.AddVideo(item.Id, id);
            for (int tries = 0; tries < 10 && !Has(); tries++) { Thread.Sleep(2000); previews = steam.Previews(item.Id); }
            bool good = Has() && previews.Count == count + 1 && steam.Read(item.Id, "english") == before;
            Console.WriteLine(good ? "  read back: the video is there, the rest unchanged" : $"  PROBLEM: read back {previews.Count} pictures and videos: {string.Join(", ", previews.Select(p => p.Kind))}");
            if (!good) return 1;   // before touching another item
        }
        return 0;
    }
    foreach (var item in items)
    {
        var english = steam.Read(item.Id, "english");
        var chinese = steam.Read(item.Id, "schinese");
        var wanted = new OnSteam(item.ChineseTitle, item.Chinese);
        var wantedEnglish = new OnSteam(item.EnglishTitle, item.English);
        bool both = args[1] == "apply-both";
        Console.WriteLine($"{item.Name} (item {item.Id})");
        Console.WriteLine($"  English: \"{english.Title}\", {(english == wantedEnglish ? "the same as" : "not the same as")} workshop.json's title and description.txt");
        Console.WriteLine($"  Chinese: \"{chinese.Title}\", {(chinese == wanted ? "up to date" : chinese == english ? "none yet (reads as the English)" : "not the same as the files here")}");
        if (args[1] == "verify" && (english != wantedEnglish || chinese != wanted)) { Console.WriteLine($"  PROBLEM: Steam does not hold {item.Name}'s texts as they are here"); bad = true; }
        if (both && english != wantedEnglish)
        {
            Console.WriteLine("  setting the English title and description");
            steam.Write(item.Id, "english", item.EnglishTitle, item.English);
            for (int tries = 0; tries < 10 && english != wantedEnglish; tries++) { Thread.Sleep(2000); english = steam.Read(item.Id, "english"); }
            Console.WriteLine(english == wantedEnglish ? "  read back: the English is as in the files" : "  PROBLEM: the English read back is not what was sent");
            if (english != wantedEnglish) return 1;
            chinese = steam.Read(item.Id, "schinese");
        }
        if (!both && args[1] != "apply" || chinese == wanted) continue;

        Console.WriteLine("  setting the Chinese title and description");
        steam.Write(item.Id, "schinese", item.ChineseTitle, item.Chinese);
        // Steam can take a moment to give the new text back.
        for (int tries = 0; tries < 10 && chinese != wanted; tries++) { Thread.Sleep(2000); chinese = steam.Read(item.Id, "schinese"); }
        var after = steam.Read(item.Id, "english");
        Console.WriteLine(chinese == wanted ? "  read back: the Chinese is as in the files" : "  PROBLEM: the Chinese read back is not what was sent");
        Console.WriteLine(after == english ? "  read back: the English is unchanged" : "  PROBLEM: the English title or description CHANGED");
        if (chinese != wanted || after != english) return 1;   // before touching another item
    }
    if (args[1] is not ("apply" or "apply-both")) Console.WriteLine("Nothing was changed (-Apply changes it).");
    return bad ? 1 : 0;
}
catch (Exception e) when (e is InvalidOperationException or IOException or TimeoutException)
{
    Console.WriteLine($"PROBLEM: {e.Message}");
    return 1;
}
