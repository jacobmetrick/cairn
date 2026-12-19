#nullable enable
using System;
using Godot;

namespace Cairn.Mods
{
    /// <summary>What both mods' settings panels on the game's Mods screen share: the fonts, a check box, the language rows and the mod's
    /// own description in the player's language.</summary>
    internal static class ModsScreenPanel
    {
        public static readonly Color Gold = new(0.94f, 0.78f, 0.32f);
        public static readonly Color Cream = new(1f, 0.96f, 0.89f);
        public static readonly Color Muted = new(0.74f, 0.8f, 0.78f, 0.9f);

        public const string KeepEnglishName = "CairnKeepEnglish";

        public static Font? Bold => TextsInGame.Font(bold: true) ?? Load("res://themes/kreon_bold_glyph_space_one.tres");
        public static Font? Regular => TextsInGame.Font() ?? Load("res://themes/kreon_regular_glyph_space_one.tres");

        private static Font? Load(string path) => ResourceLoader.Exists(path) ? GD.Load<Font>(path) : null;

        public static CheckBox Check(string name, string text, bool on, Action<bool> set)
        {
            var check = new CheckBox { Name = name, Text = text, FocusMode = Control.FocusModeEnum.All, ButtonPressed = on };
            if (Bold is { } bold) check.AddThemeFontOverride("font", bold);
            // The default check box icons are faint on this dark panel (the user's look, 2026-12-13): drawn here.
            check.AddThemeIconOverride("unchecked", Box(false));
            check.AddThemeIconOverride("checked", Box(true));
            check.AddThemeIconOverride("unchecked_disabled", Box(false));
            check.AddThemeIconOverride("checked_disabled", Box(true));
            check.AddThemeConstantOverride("h_separation", 10);
            check.AddThemeFontSizeOverride("font_size", 18);
            check.AddThemeColorOverride("font_color", Cream);
            // The game's confirm (a controller, the keyboard) too; Godot's own is ui_accept.
            check.GuiInput += e =>
            {
                if (!e.IsActionPressed(MegaCrit.Sts2.Core.ControllerInput.MegaInput.select, allowEcho: false) || e.IsActionPressed("ui_accept")) return;
                check.AcceptEvent();
                check.ButtonPressed = !check.ButtonPressed;
            };
            check.Toggled += now => set(now);
            return check;
        }

        /// <summary>Only when the mod has a translation for the game's language: that it is made by a machine and where to report
        /// mistakes, and "Keep this mod in English" (in both languages, to be found from either).</summary>
        public static void AddLanguage(Container box, bool keepEnglish, Action<bool> set)
        {
            if (!Texts.HasTranslation) return;
            string own = Texts.In(Texts.GameLanguage(), "settings.keep_english"), english = Texts.In(Texts.English, "settings.keep_english");
            box.AddChild(Check(KeepEnglishName, own + " (" + english + ")", keepEnglish, set));
            if (!keepEnglish) box.AddChild(TextsInGame.Label(Texts.Get("settings.machine_translated"), Regular, 14, Muted, wrap: true));
        }

        /// <summary>The info panel's text with the manifest's description in the player's language. The game shows the manifest's as it is.</summary>
        public static void TranslateDescription(Node container, string? manifestDescription)
        {
            if (Texts.Language == Texts.English || string.IsNullOrEmpty(manifestDescription)) return;
            if (container.GetNodeOrNull<RichTextLabel>("ModDescription") is { } shown)
                shown.Text = shown.Text.Replace(manifestDescription, Texts.Get("mod.description"), StringComparison.Ordinal);
        }

        private static Texture2D? _unticked, _ticked;

        /// <summary>A 28-pixel check box: a cream outline on the panel's dark, and when ticked a gold box with a dark tick.</summary>
        public static Texture2D Box(bool ticked)
        {
            if ((ticked ? _ticked : _unticked) is { } cached) return cached;
            const int size = 28, ss = 4;
            var image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
            var dark = new Color(0.06f, 0.08f, 0.12f);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float r = 0, g = 0, b = 0, a = 0;
                    for (int sy = 0; sy < ss; sy++)
                        for (int sx = 0; sx < ss; sx++)
                        {
                            float px = (x + (sx + 0.5f) / ss) / size, py = (y + (sy + 0.5f) / ss) / size;
                            Color? c = BoxPixel(px, py, ticked, dark);
                            if (c is not { } col) continue;
                            r += col.R; g += col.G; b += col.B; a += 1;
                        }
                    int n = ss * ss;
                    image.SetPixel(x, y, a == 0 ? new Color(0, 0, 0, 0) : new Color(r / a, g / a, b / a, a / n));
                }
            var texture = ImageTexture.CreateFromImage(image);
            if (ticked) _ticked = texture; else _unticked = texture;
            return texture;
        }

        private static Color? BoxPixel(float x, float y, bool ticked, Color dark)
        {
            const float outer = 0.08f, frame = 0.2f;
            if (x < outer || x > 1 - outer || y < outer || y > 1 - outer) return null;
            bool inFrame = x < frame || x > 1 - frame || y < frame || y > 1 - frame;
            if (!ticked) return inFrame ? Cream : dark;
            // Ticked: gold all through, and a dark tick (two strokes) across it.
            static float Dist(float px, float py, float ax, float ay, float bx, float by)
            {
                float dx = bx - ax, dy = by - ay;
                float t = Math.Clamp(((px - ax) * dx + (py - ay) * dy) / (dx * dx + dy * dy), 0, 1);
                float qx = ax + t * dx - px, qy = ay + t * dy - py;
                return MathF.Sqrt(qx * qx + qy * qy);
            }
            bool tick = Dist(x, y, 0.27f, 0.52f, 0.43f, 0.7f) < 0.075f || Dist(x, y, 0.43f, 0.7f, 0.75f, 0.3f) < 0.075f;
            return tick ? dark : Gold;
        }
    }
}
