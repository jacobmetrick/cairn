using Godot;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Saves;

namespace CairnPlayback;

/// <summary>
/// The texts in another language (docs/research/LOCALIZATION.md):
/// <c>language:CODE</c> switches the game from its main menu as its language list does; <c>fits</c> fails when a text of Cairn's
/// own controls has a character its font lacks, or a control is off the screen or narrower than its text; <c>loading</c> puts the loading screen up for a picture;
/// <c>tooltip:NAME</c> rests
/// the mouse on a control until Godot shows its tooltip, and checks that too (a picture of it with <c>-Windowed</c>).
/// </summary>
internal static partial class UiCheck
{
    private static async Task<string?> SwitchLanguageAsync(string code)
    {
        if (!LocManager.Languages.Contains(code)) return $"the game has no language {code}";
        if (MainMenuHook.Menu is not { } before || NGame.Instance is not { } game) return "no main menu";
        SaveManager.Instance.SettingsSave.Language = code;
        LocManager.Instance.SetLanguage(code);
        game.Relocalize();
        if (!await WaitAsync(() => MainMenuHook.Menu is { } now && now != before && GodotObject.IsInstanceValid(now) && now.IsInsideTree(), 30)) return "the main menu did not come back";
        await Frames(60);
        Write($"  the game is in {LocManager.Instance.Language}, Cairn in {Texts.Language}");
        return null;
    }

    private static string? TextProblem()
    {
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        var screen = root.GetVisibleRect().Grow(1);
        int texts = 0;
        foreach (var c in All(root).OfType<Control>())
        {
            if (!c.IsVisibleInTree() || !Ours(c)) continue;
            string text = c switch { Label l => l.Text, Button b => b.Text, _ => "" };
            if (text.Trim().Length == 0) continue;
            texts++;
            var font = c.GetThemeFont("font");
            string missing = string.Concat(text.Where(ch => !char.IsControl(ch) && !char.IsSurrogate(ch) && !font.HasChar(ch)).Distinct());
            if (missing.Length > 0) return $"{c.Name} \"{text}\": its font {font.GetFontName()} lacks {missing}";
            // The strip scrolls: its floors off to the side are not on the screen, and need not be.
            if (InScroll(c)) continue;
            if (!screen.Encloses(c.GetGlobalRect())) return $"{c.Name} \"{text}\" is off the screen: {c.GetGlobalRect()}";
            var need = c.GetCombinedMinimumSize();
            if (c.Size.X + 1 < need.X || c.Size.Y + 1 < need.Y) return $"{c.Name} \"{text}\" is {c.Size}, its text needs {need}";
        }
        Write($"  {texts} text(s) of Cairn's on the screen fit");
        return texts > 0 ? null : "no text of Cairn's on the screen";
    }

    /// <summary>The loading screen with its longest line, which is gone before a script can look at a real one.</summary>
    private static async Task<string?> LoadingAsync()
    {
        if (LoadingScreen.Shown) return "a loading screen is up already";
        LoadingScreen.Show(Texts.Get("session.going_to_floor", Texts.Of("session.the_turn", 12, 48), 48), "4D01K392AJNX_CHARACTER_REGENT_1_1797652012");
        try
        {
            await Frames(5);
            if (TextProblem() is { } bad) return bad;
            return await DoAsync(null!, "picture", "");
        }
        finally { LoadingScreen.Hide(); }
    }

    private static bool Ours(Node? n)
    {
        for (; n != null; n = n.GetParent()) if (n.Name.ToString().StartsWith("Cairn", StringComparison.Ordinal)) return true;
        return false;
    }

    private static bool InScroll(Node? n)
    {
        for (; n != null; n = n.GetParent()) if (n is ScrollContainer) return true;
        return false;
    }

    private static async Task<string?> TooltipAsync(string name)
    {
        if (Find<Control>(name) is not { } c) return $"no control {name}";
        if (c.TooltipText.Length == 0) return $"{name} has no tooltip";
        bool forced = FocusKeeper.ForceFocus;
        FocusKeeper.ForceFocus = false;
        MegaCrit.Sts2.Core.Nodes.CommonUi.NControllerManager.Instance?.ForceMouseMode();
        try
        {
            var at = WindowPoint(c, c.Size * 0.5f);
            Mouse(new InputEventMouseMotion { Position = at - new Vector2(3, 0), GlobalPosition = at - new Vector2(3, 0) });
            await Frames(3);
            Mouse(new InputEventMouseMotion { Position = at, GlobalPosition = at, Relative = new Vector2(3, 0) });
            Label? tip = null;
            await WaitAsync(() => (tip = AllWithInternal(c).OfType<Label>().FirstOrDefault(l => l.Text == c.TooltipText && l.IsVisibleInTree() && l.GetWindow() != c.GetWindow())) != null, 4);
            if (tip == null) return $"{name}: no tooltip came up";
            await Frames(3);
            var window = tip.GetWindow();
            var font = tip.GetThemeFont("font");
            string missing = string.Concat(tip.Text.Where(ch => !char.IsControl(ch) && !font.HasChar(ch)).Distinct());
            Write($"  tooltip {name}: {window.Size.X}x{window.Size.Y} in {font.GetFontName()}: {tip.Text.Replace("\n", " / ")}");
            if (DisplayServer.GetName() != "headless" && window.GetTexture()?.GetImage() is { } image)
                PlaybackStorage.Files.Write($"checks/ui-picture-tooltip-{name}-{Texts.Language}.png", image.SavePngToBuffer());
            if (DisplayServer.ScreenGetSize().X is > 0 and var wide && window.Size.X > wide) return $"{name}: the tooltip is wider than the screen";
            return missing.Length == 0 ? null : $"{name}: the tooltip's font {font.GetFontName()} lacks {missing}";
        }
        finally
        {
            Mouse(new InputEventMouseMotion { Position = new Vector2(5, 400), GlobalPosition = new Vector2(5, 400) });
            FocusKeeper.ForceFocus = forced;
        }
    }

    private static IEnumerable<Node> AllWithInternal(Node n)
    {
        yield return n;
        foreach (var child in n.GetChildren(includeInternal: true)) foreach (var d in AllWithInternal(child)) yield return d;
    }
}
