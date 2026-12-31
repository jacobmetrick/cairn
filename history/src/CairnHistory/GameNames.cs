using System.Globalization;
using Cairn.Runs;
using Godot;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves;

namespace CairnHistory;

/// <summary>What the game calls the things in a run file, in its language, and its pictures of them. A name it doesn't know gives its own stand-in for old ones.</summary>
internal static class GameNames
{
    private static readonly Dictionary<string, (string Name, Texture2D? Icon)> Characters = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> Ends = new(StringComparer.Ordinal);
    private static string _language = "";

    /// <summary>Asked for each row that is shown, so it is kept. Another language starts again.</summary>
    private static void Fresh()
    {
        if (LocManager.Instance?.Language is not { } now || now == _language) return;
        _language = now;
        Characters.Clear();
        Ends.Clear();
    }

    public static (string Name, Texture2D? Icon) Character(string id)
    {
        Fresh();
        if (Characters.TryGetValue(id, out var known)) return known;
        try
        {
            var model = SaveUtil.CharacterOrDeprecated(ModelId.Deserialize(id));
            known = (model.Title.GetFormattedText(), model.IconTexture);
        }
        catch (Exception e) { ModEntry.LogError($"No name for a character: {e.GetType().Name}"); known = (Entry(id), null); }
        return Characters[id] = known;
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

    private static string Entry(string id) => id[(id.IndexOf('.') + 1)..];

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

    public static (string Text, Color Color) Result(RunOutcome outcome) => outcome switch
    {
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
