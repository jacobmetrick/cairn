#nullable enable
using System;
using Godot;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.Fonts;

namespace Cairn.Mods
{
    /// <summary>
    /// <see cref="Texts"/> in the game: its language, and the game's own font for it. Mods' plain controls have Godot's or the game's
    /// Latin font, without Chinese characters; Godot then borrows one from the system, which may have none (Linux).
    /// </summary>
    internal static class TextsInGame
    {
        /// <summary>Called as the mod starts. The game makes its <c>LocManager</c> after the mods, so nothing is read here.</summary>
        public static void Start(Func<bool> keepEnglish)
        {
            Texts.GameLanguage = () => LocManager.Instance?.Language ?? Texts.English;
            Texts.KeepEnglish = keepEnglish;
        }

        /// <summary>The game's font for its language when the mod has texts in it, else null (English: nothing changes). Also with
        /// "Keep this mod in English", as card names come from the game in its language.</summary>
        public static Font? Font(bool bold = false)
        {
            if (!Texts.HasTranslation) return null;
            try { return FontManager.GetSubstituteFont(Texts.GameLanguage(), bold ? FontType.Bold : FontType.Regular); }
            catch (Exception) { return null; }
        }

        /// <summary>A theme with that font for a control and all in it, its tooltips too; null when none is needed.</summary>
        public static Theme? Theme() => Font() is { } font ? new Theme { DefaultFont = font } : null;

        public static Label Label(string text, Font? font, int size, Color color, bool wrap = false)
        {
            var label = new Label { Text = text };
            if (font != null) label.AddThemeFontOverride("font", font);
            label.AddThemeFontSizeOverride("font_size", size);
            label.AddThemeColorOverride("font_color", color);
            if (wrap) label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            return label;
        }
    }
}
