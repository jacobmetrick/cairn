#nullable disable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Cairn.Mods
{
    /// <summary>
    /// The mod's texts in the game's language (docs/research/LOCALIZATION.md). Each language is one JSON file of keys and texts in the
    /// DLL (<c>Texts.eng.json</c>, <c>Texts.zhs.json</c>, the game's three-letter codes). A key, a text or a language that is
    /// missing falls back to English. Logs and test output stay English: <see cref="UiText.English"/>.
    /// Game-free: <c>Texts.Game.cs</c> says which language the game is in.
    /// </summary>
    public static class Texts
    {
        public const string English = "eng";

        /// <summary>The game's language now. Asked each time a text is made, so there is nothing to refresh after a switch.</summary>
        public static Func<string> GameLanguage { get; set; } = () => English;

        /// <summary>The player's "Keep this mod in English".</summary>
        public static Func<bool> KeepEnglish { get; set; } = () => false;

        /// <summary>The mod has a translation for the game's language, used or not.</summary>
        public static bool HasTranslation => GameLanguage() is { } g && g != English && Table(g).Count > 0;

        /// <summary>The language the texts are shown in.</summary>
        public static string Language => HasTranslation && !KeepEnglish() ? GameLanguage() : English;

        /// <summary>The text of <paramref name="key"/> in the language shown, its <c>{0}</c> places filled.</summary>
        public static string Get(string key, params object[] args) => In(Language, key, args);

        /// <summary>A text that can be shown and logged: shown in the player's language, logged in English.</summary>
        public static UiText Of(string key, params object[] args) => new UiText(key, args);

        public static string In(string language, string key, params object[] args)
        {
            string text = Table(language).TryGetValue(key, out var t) && !string.IsNullOrEmpty(t) ? t
                : Table(English).TryGetValue(key, out var e) ? e : key;
            if (args == null || args.Length == 0) return text;
            var filled = args.Select(a => a is UiText u ? u.In(language) : a).ToArray();
            try { return string.Format(CultureInfo.InvariantCulture, text, filled); }
            catch (FormatException) { return language == English ? text : In(English, key, args); }
        }

        private static readonly ConcurrentDictionary<string, Dictionary<string, string>> Tables = new ConcurrentDictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

        private static Dictionary<string, string> Table(string language) => Tables.GetOrAdd(language, l =>
        {
            try
            {
                using Stream s = typeof(Texts).Assembly.GetManifestResourceStream("Texts." + l + ".json");
                return (s == null ? null : JsonSerializer.Deserialize<Dictionary<string, string>>(s)) ?? new Dictionary<string, string>();
            }
            catch (JsonException) { return new Dictionary<string, string>(); }
        });
    }

    /// <summary>A text by its key and what fills it (which may be other such texts), made when it is read.</summary>
    public sealed class UiText
    {
        private readonly string _key, _raw;
        private readonly object[] _args;

        internal UiText(string key, object[] args) { _key = key; _args = args; }
        private UiText(string raw) { _raw = raw; }

        /// <summary>A text with no translation (a technical one, a name), the same in every language.</summary>
        public static UiText Raw(string text) => new UiText(text ?? "");

        /// <summary>Sentences one after the other, with the space the language puts between them.</summary>
        public static UiText Sentences(IEnumerable<UiText> parts) => parts.Aggregate((a, b) => Texts.Of("join.sentences", a, b));

        internal string In(string language) => _raw ?? Texts.In(language, _key, _args);

        /// <summary>In the language the player sees.</summary>
        public string Shown => In(Texts.Language);

        /// <summary>For logs and tests.</summary>
        public string English => In(Texts.English);

        public override string ToString() => Shown;

        private const string DataKey = "CairnUiText";

        /// <summary>Attaches the text to an exception whose reason the player is told.</summary>
        public T On<T>(T exception) where T : Exception { exception.Data[DataKey] = this; return exception; }

        /// <summary>What an exception tells the player: the text attached to it, else <paramref name="plain"/> of its message.</summary>
        public static UiText Of(Exception exception, Func<string, string> plain) =>
            exception.Data[DataKey] as UiText ?? Raw(plain(exception.Message));
    }
}
