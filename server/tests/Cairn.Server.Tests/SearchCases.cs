namespace Cairn.Server.Tests;

/// <summary>Runs that differ in what can be asked for, and what each question finds: asked of the server's database and of Cairn History's search in memory, which must answer the same.</summary>
internal static class SearchCases
{
    private const long Day = 24 * 3600;

    /// <summary>Their seeds are their names here.</summary>
    public static readonly MadeUp[] Runs =
    [
        new() { Story = true, Seed = "WON", Variant = 1, RunTime = 3000, Ascension = 20, Rooms = [1, 2, 3] },
        new() { Story = true, Seed = "LOST", Variant = 2, Start = MadeUp.Noon + Day, Win = false, Characters = ["CHARACTER.SILENT"], Ascension = 10, RunTime = 1200, Fight = "ENCOUNTER.AXEBOTS" },
        new() { Story = true, Seed = "OLD", Variant = 3, Start = MadeUp.Noon + 2 * Day, Game = "v0.109.1", Schema = 9, Offered = "CARD.BASH_THEM", Ascension = 0, Badge = "silver" },
        new() { Story = true, Seed = "MODDED", Variant = 4, Start = MadeUp.Noon + 3 * Day, Offered = "CARD.100%_Pure", Ascension = 15 },
        MadeUp.Coop(2, MadeUp.Noon + 4 * Day) with { Story = true, Seed = "COOP", Ascension = 15 },
    ];

    /// <summary>With OPEN, a co-op run of which nobody knows which player the user is, and PLAIN, from a Recorder that wrote less.</summary>
    public const string All = "WON LOST OLD MODDED COOP OPEN PLAIN";

    /// <summary>What is asked, what it finds, and what its opposite finds: together all but those of which it isn't known.</summary>
    public static readonly (string Query, string Fits, string Others)[] Asked =
    [
        ("char:silent", "LOST COOP", "WON OLD MODDED"),
        ("char:Silent,IRONCLAD", "WON LOST OLD MODDED COOP", ""),
        ("char:character.silent", "LOST COOP", "WON OLD MODDED"),
        ("anychar:ironclad", "WON OLD MODDED COOP OPEN PLAIN", "LOST"),
        ("anychar:sil*", "LOST COOP OPEN", "WON OLD MODDED PLAIN"),
        ("result:win", "WON LOST OLD MODDED COOP PLAIN", "OPEN"), // the tape's own account counts for the result, and it claims a victory
        ("mode:standard", All, ""),
        ("custom:yes", "", All),
        ("mode:custom", "", All),
        ("players:2-", "COOP OPEN", "WON LOST OLD MODDED PLAIN"),
        ("asc:10-15", "LOST MODDED COOP", "WON OLD OPEN PLAIN"),
        ("asc:0", "OLD", "WON LOST MODDED COOP OPEN PLAIN"),
        ("date:2025-12-12..2025-12-13", "LOST OLD", "WON MODDED COOP OPEN PLAIN"),
        ("version:v0.109*", "OLD", "WON LOST MODDED COOP OPEN PLAIN"),
        ("version:0.115.0", "WON LOST MODDED COOP OPEN PLAIN", "OLD"),
        ("seed:won,lost", "WON LOST", "OLD MODDED COOP OPEN PLAIN"),
        ("seed:*", All, ""),
        ("modifier:x*", "", All),
        ("time:45", "OPEN", ""), // only the run file says how long it took
        ("score:1000-", "WON LOST OLD MODDED COOP PLAIN", ""),
        ("floor:40-", "WON LOST OLD MODDED COOP PLAIN", "OPEN"),
        ("card:strike", "WON LOST OLD MODDED COOP", ""),
        ("card:mine_1", "WON LOST OLD MODDED", "COOP"),
        ("card:mine_1+", "WON LOST OLD MODDED", "COOP"),
        ("card:mine_1+2", "", "WON LOST OLD MODDED COOP"),
        ("card:sidestep", "OLD", "WON LOST MODDED COOP"), // by today's name
        ("card:left_one", "", "WON LOST OLD MODDED COOP"),
        ("skipped:left_one", "WON LOST COOP", "OLD MODDED"),
        ("skipped:left*", "WON LOST COOP", "OLD MODDED"),
        ("skipped:\"bash them\"", "OLD", "WON LOST MODDED COOP"),
        ("skipped:card.bash_them", "OLD", "WON LOST MODDED COOP"),
        ("skipped:relic.not_taken", "WON LOST OLD MODDED COOP", ""),
        ("skipped:100%_Pure", "MODDED", "WON LOST OLD COOP"), // as it was typed, though not all in capitals
        ("skipped:100%*", "MODDED", "WON LOST OLD COOP"),
        ("skipped:%*", "", "WON LOST OLD MODDED COOP"),
        ("skipped:1__%*", "", "WON LOST OLD MODDED COOP"),
        ("picked:mine_2", "COOP", "WON LOST OLD MODDED"),
        ("picked:scare", "WON LOST MODDED COOP", "OLD"), // bought is picked
        ("bought:mine_1", "", "WON LOST OLD MODDED COOP"),
        ("removed:curse", "WON LOST OLD MODDED COOP", ""),
        ("upgraded:mine_2", "COOP", "WON LOST OLD MODDED"),
        ("used:block_potion", "WON LOST OLD MODDED COOP", ""),
        ("had:mine_2", "COOP", "WON LOST OLD MODDED"),
        ("relic:mine_2", "COOP", "WON LOST OLD MODDED"),
        ("potion:fire_potion", "WON LOST OLD MODDED COOP", ""),
        ("badge:speedy", "WON LOST OLD MODDED COOP", ""),
        ("badge:speedy+gold", "WON LOST MODDED COOP", "OLD"),
        ("badge:Speedy+Silver", "WON LOST OLD MODDED COOP", ""),
        ("badge:speedy+bronze", "WON LOST OLD MODDED COOP", ""),
        ("badge:speedy+2", "WON LOST MODDED COOP", "OLD"),
        ("rest:smith", "WON LOST OLD MODDED COOP", ""),
        ("endedby:big_boss", "LOST OPEN", "WON OLD MODDED COOP"),
        ("met:axebots", "LOST", "WON OLD MODDED COOP OPEN"),
        ("met:ambush", "WON LOST OLD MODDED COOP OPEN", ""),
        ("tape:yes", "WON LOST OLD MODDED COOP PLAIN", "OPEN"),
        ("branch:no", All, ""),
        ("mine:no", "PLAIN", "WON LOST OLD MODDED COOP OPEN"),
        ("star:yes", "LOST", "WON OLD MODDED COOP OPEN PLAIN"),
        ("note:CLOSE", "LOST", "WON OLD MODDED COOP OPEN PLAIN"),
        ("note:100%", "LOST", "WON OLD MODDED COOP OPEN PLAIN"),
        ("note:1__%", "", All),
        ("computer:nowhere", "", All),
    ];
}
