using System.Text;
using WorkshopText;

// workshop-text.ps1 builds and runs this: <repository> check | reviewed | show | verify | apply, then the mods' folders.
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
if (args[1] == "check") { Console.WriteLine("workshop-text: the Chinese texts fit the English ones (Steam not asked)"); return 0; }

try
{
    using var steam = new Steam();
    foreach (var item in items)
    {
        var english = steam.Read(item.Id, "english");
        var chinese = steam.Read(item.Id, "schinese");
        var wanted = new OnSteam(item.ChineseTitle, item.Chinese);
        Console.WriteLine($"{item.Name} (item {item.Id})");
        Console.WriteLine($"  English: \"{english.Title}\", {(english.Description == item.English ? "the same as" : "not the same as")} description.txt");
        Console.WriteLine($"  Chinese: \"{chinese.Title}\", {(chinese == wanted ? "up to date" : chinese == english ? "none yet (reads as the English)" : "not the same as the files here")}");
        if (args[1] == "verify" && (english.Description != item.English || chinese != wanted)) { Console.WriteLine($"  PROBLEM: Steam does not hold {item.Name}'s texts as they are here"); bad = true; }
        if (args[1] != "apply" || chinese == wanted) continue;

        Console.WriteLine("  setting the Chinese title and description");
        steam.Write(item.Id, "schinese", item.ChineseTitle, item.Chinese);
        // Steam can take a moment to give the new text back.
        for (int tries = 0; tries < 10 && chinese != wanted; tries++) { Thread.Sleep(2000); chinese = steam.Read(item.Id, "schinese"); }
        var after = steam.Read(item.Id, "english");
        Console.WriteLine(chinese == wanted ? "  read back: the Chinese is as in the files" : "  PROBLEM: the Chinese read back is not what was sent");
        Console.WriteLine(after == english ? "  read back: the English is unchanged" : "  PROBLEM: the English title or description CHANGED");
        if (chinese != wanted || after != english) return 1;   // before touching another item
    }
    if (args[1] != "apply") Console.WriteLine("Nothing was changed (-Apply changes it).");
    return bad ? 1 : 0;
}
catch (Exception e) when (e is InvalidOperationException or IOException or TimeoutException)
{
    Console.WriteLine($"PROBLEM: {e.Message}");
    return 1;
}
