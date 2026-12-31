using System.Globalization;
using Cairn.Runs;
using Godot;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Modifiers;
using MegaCrit.Sts2.Core.Saves;

namespace CairnHistory;

/// <summary>What the game calls the things in a run file, in its language, and its pictures of them. A name it doesn't know gives its own stand-in for old ones.</summary>
internal static class GameNames
{
    // Names and models, never pictures: the game disposes of those it no longer needs when it goes between the menu and a run, and asked again it loads them again.
    private static readonly Dictionary<string, (string Name, CharacterModel? Model)> Characters = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, (string Name, ModifierModel? Model)> Modifiers = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> Ends = new(StringComparer.Ordinal);
    private static string _language = "";

    /// <summary>Asked for each row that is shown, so it is kept. Another language starts again.</summary>
    private static void Fresh()
    {
        if (LocManager.Instance?.Language is not { } now || now == _language) return;
        _language = now;
        Characters.Clear();
        Modifiers.Clear();
        Things.Clear();
        Ends.Clear();
    }

    public static (string Name, Texture2D? Icon) Character(string id)
    {
        Fresh();
        if (!Characters.TryGetValue(id, out var known))
        {
            try
            {
                var asked = ModelId.Deserialize(id);
                var model = SaveUtil.CharacterOrDeprecated(asked);
                known = (model.Id == asked ? model.Title.GetFormattedText() : Entry(id), model);
            }
            catch (Exception e) { ModEntry.LogError($"No name for a character: {e.GetType().Name}"); known = (Entry(id), null); }
            Characters[id] = known;
        }
        return (known.Name, Picture(() => known.Model?.IconTexture));
    }

    /// <summary>A custom modifier.</summary>
    public static (string Name, Texture2D? Icon) Modifier(string id)
    {
        Fresh();
        if (!Modifiers.TryGetValue(id, out var known))
        {
            try
            {
                // The one that adds a character's cards is named after that character.
                string[] parts = id.Split('|');
                var asked = ModelId.Deserialize(parts[0]);
                var model = SaveUtil.ModifierOrDeprecated(asked);
                known = (model is CharacterCards ? parts.Length > 1 ? CardsOf(parts[1]) : Texts.Get("modifiers.character_cards") : model.Id == asked ? model.Title.GetFormattedText().StripBbCode() : Entry(id), model.Id == asked ? model : null);
            }
            catch (Exception e) { ModEntry.LogError($"No name for a modifier: {e.GetType().Name}"); known = (Entry(id), null); }
            Modifiers[id] = known;
        }
        return (known.Name, known.Model == null ? null : PictureOf(known.Model));
    }

    private static readonly Dictionary<(PickKind, string), PickChoice> Things = [];

    /// <summary>A card, relic, potion, fight or badge, by its ID.</summary>
    /// <param name="least">The level a badge is asked for by, as the game has a name for each: Speedy, and in gold Speediest.</param>
    public static PickChoice Choice(PickKind kind, string id, int runs, int least = 0)
    {
        Fresh();
        if (kind == PickKind.Badge) return new PickChoice(kind, id, BadgeName(id, least).StripBbCode(), runs, null, "", 0) { Least = least, Names = string.Join(" / ", Enumerable.Range(least, 3 - least).Select(l => BadgeName(id, l).StripBbCode()).Distinct()) };
        if (Things.TryGetValue((kind, id), out var known)) return known with { Runs = runs };
        AbstractModel? model = null;
        (string name, string group, int order) = (Entry(id), "", 0);
        try
        {
            var asked = ModelId.Deserialize(id);
            model = kind switch
            {
                PickKind.Card => SaveUtil.CardOrDeprecated(asked),
                PickKind.Relic => SaveUtil.RelicOrDeprecated(asked),
                PickKind.Potion => SaveUtil.PotionOrDeprecated(asked),
                _ => id.StartsWith("EVENT.", StringComparison.Ordinal) ? SaveUtil.EventOrDeprecated(asked) : SaveUtil.EncounterOrDeprecated(asked),
            };
            if (model?.Id != asked) model = null;
            (name, group, order) = model switch
            {
                CardModel card => (card.TitleLocString.GetFormattedText(), OwnerOf(card), (int)card.Rarity),
                RelicModel relic => (relic.Title.GetFormattedText(), "", (int)relic.Rarity),
                PotionModel potion => (potion.Title.GetFormattedText(), "", (int)potion.Rarity),
                EventModel its => (its.Title.GetFormattedText(), "event", 4),
                EncounterModel fight => (fight.Title.GetFormattedText(), fight.RoomType.ToString().ToLowerInvariant() is "boss" or "elite" ? fight.RoomType.ToString().ToLowerInvariant() : "monster", 1),
                _ => (name, group, 99),
            };
            // To show it, the game needs one that may change.
            if (model is CardModel or RelicModel or PotionModel) model = model switch { CardModel c => c.ToMutable(), RelicModel r => r.ToMutable(), _ => ((PotionModel)model).ToMutable() };
        }
        catch (Exception e) { ModEntry.LogError($"No name for a {kind}: {e.GetType().Name}"); model = null; }
        known = new PickChoice(kind, id, name.StripBbCode(), 0, model, group, order);
        Things[(kind, id)] = known;
        return known with { Runs = runs };
    }

    /// <summary>Whatever an ID names.</summary>
    public static string Of(string id) => id[..Math.Max(0, id.IndexOf('.'))] switch
    {
        "CARD" => Choice(PickKind.Card, id, 0).Name,
        "RELIC" => Choice(PickKind.Relic, id, 0).Name,
        "POTION" => Choice(PickKind.Potion, id, 0).Name,
        "ENCOUNTER" or "EVENT" => Choice(PickKind.Fight, id, 0).Name,
        _ => Entry(id),
    };

    /// <summary>The character whose card it is. Empty: nobody's, such as colorless ones and curses.</summary>
    private static string OwnerOf(CardModel card) => ModelDb.AllCharacters.FirstOrDefault(c => c.CardPool.Id == card.Pool.Id)?.Id.ToString() ?? "";

    private static string BadgeName(string id, int least)
    {
        string[] levels = [".bronzeTitle", ".silverTitle", ".goldTitle"];
        foreach (string key in levels.Select(l => id + l).Prepend(id + levels[least]).Prepend(id + ".title"))
            if (LocString.Exists("badges", key)) return new LocString("badges", key).GetFormattedText();
        return Entry(id);
    }

    public static Texture2D? PictureOf(PickChoice its) => Picture(() => its.Model switch
    {
        RelicModel relic => relic.Icon,
        PotionModel potion => potion.Image,
        _ when its.Kind == PickKind.Badge => Loaded("ui/game_over_screen/badge_" + its.What.ToLowerInvariant() + ".png"),
        _ when its.Kind == PickKind.Fight => (its.Group == "boss" ? Loaded("ui/run_history/" + its.What[(its.What.IndexOf('.') + 1)..].ToLowerInvariant() + ".png") : null) ?? Loaded("ui/run_history/" + (its.Group.Length > 0 ? its.Group : "monster") + ".png"),
        _ => null,
    });

    /// <summary>What the game draws a badge of that level on. Null: any level is asked for.</summary>
    public static Texture2D? MedalOf(int least) => least == 0 ? null : Picture(() => Loaded("ui/game_over_screen/badge_" + (least == 1 ? "silver" : "gold") + ".png"));

    private static Texture2D? Loaded(string image) => ImageHelper.GetImagePath(image) is var path && ResourceLoader.Exists(path) ? PreloadManager.Cache.GetTexture2D(path) : null;

    private static string CardsOf(string character)
    {
        var asked = ModelId.Deserialize(character);
        var model = SaveUtil.CharacterOrDeprecated(asked);
        return model.Id == asked ? model.CardsModifierTitle.GetFormattedText().StripBbCode() : Texts.Get("modifiers.cards_of", Entry(character));
    }

    /// <summary>Null: the game has none for it. It would show its stand-in for missing pictures.</summary>
    public static Texture2D? PictureOf(ModifierModel modifier) => Picture(() => modifier.Icon) is { } icon && !icon.ResourcePath.Contains("missing_", StringComparison.Ordinal) ? icon : null;

    /// <summary>One that can't be had takes nothing else with it.</summary>
    private static Texture2D? Picture(Func<Texture2D?> of)
    {
        try { return of() is { } picture && GodotObject.IsInstanceValid(picture) ? picture : null; }
        catch (Exception e) { ModEntry.LogError($"No picture: {e.GetType().Name}"); return null; }
    }

    /// <summary>The fight or event that ended a run.</summary>
    public static string End(string id)
    {
        Fresh();
        if (Ends.TryGetValue(id, out string? known)) return known;
        try
        {
            var model = ModelId.Deserialize(id);
            known = id.StartsWith("EVENT.", StringComparison.Ordinal) ? SaveUtil.EventOrDeprecated(model).Title.GetFormattedText() : SaveUtil.EncounterOrDeprecated(model).Title.GetFormattedText();
        }
        catch (Exception e) { ModEntry.LogError($"No name for what ended a run: {e.GetType().Name}"); known = Entry(id); }
        return Ends[id] = known;
    }

    /// <summary>From the ID, for what isn't in the game now, such as a character of a mod that is off: <c>CHARACTER.MOD-THE_HERO</c> is "The Hero".</summary>
    public static string Entry(string id) => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(id[(id.LastIndexOfAny(['.', '-']) + 1)..].Replace('_', ' ').ToLowerInvariant());

    public static string Mode(LocalRun run) => run.Summary.Custom && run.Summary.Mode != "standard" ? Texts.Get("mode.custom_of", ModeValue(run.Summary.Mode)) : ModeValue(RunFilter.ModeOf(run));

    /// <summary>The game's word for a mode where this version of it has the mode, else ours.</summary>
    public static string ModeValue(string mode) => Texts.Language == LocManager.Instance?.Language && mode is "standard" or "daily" or "dread" or "blitz" && LocString.Exists("run_history", "GAME_MODE." + mode)
        ? new LocString("run_history", "GAME_MODE." + mode).GetFormattedText().StripBbCode() : mode switch
    {
        "standard" => Texts.Get("mode.standard"),
        "daily" => Texts.Get("mode.daily"),
        "dread" => Texts.Get("mode.dread"),
        "blitz" => Texts.Get("mode.blitz"),
        RunFilter.CustomMode => Texts.Get("mode.custom"),
        _ => Texts.Get("mode.unknown"),
    };

    public static (string Text, Color Color) Result(LocalRun run) => run.Summary.Outcome switch
    {
        _ when run.Unfinished => (Texts.Get("result.unfinished"), Look.Gold),
        RunOutcome.Victory => (Texts.Get("result.victory"), Look.Green),
        RunOutcome.Abandoned => (Texts.Get("result.abandoned"), Look.Muted),
        _ => (Texts.Get("result.defeat"), Look.Red),
    };

    public static string Players(int players) => players == 1 ? Texts.Get("players.solo") : Texts.Get("players.coop", players);

    /// <summary>As the game's Run History writes dates and times.</summary>
    public static string Date(long unix) => When(unix, "INFO.DATE_FORMAT");
    public static string Clock(long unix) => When(unix, "INFO.TIME_FORMAT");

    private static string When(long unix, string format) =>
        DateTimeOffset.FromUnixTimeSeconds(unix).ToLocalTime().DateTime.ToString(new LocString("run_history", format).GetRawText(), LocManager.Instance?.CultureInfo.DateTimeFormat ?? CultureInfo.InvariantCulture.DateTimeFormat);

    public static string Time(int seconds) => TimeFormatting.Format(seconds);
}
