using Godot;
using MegaCrit.Sts2.Core.ControllerInput;

namespace CairnPlayback;

/// <summary>
/// <c>typein:NODE:TEXT[:cancel]</c> (0.59.0): a text box on a screen of the game (a mod's settings on the Mods screen), emptied and typed in as a
/// player does: the game's select on it, each character as a key, then Enter, or with <c>cancel</c> the game's cancel, which must end the typing and not
/// the screen. "+" is a space. The keys must not reach the screen behind it. Writes what the box then holds and the labels around it.
/// </summary>
internal static partial class UiCheck
{
    /// <summary>The same for a box of several lines, which the keys reach as soon as it has the focus. What it held stays.</summary>
    private static async Task<string?> WriteAsync(TextEdit paper, string text)
    {
        paper.GrabFocus();
        await Frames(2);
        foreach (var rune in text.EnumerateRunes())
        {
            foreach (bool down in new[] { true, false }) paper.GetViewport().PushInput(new InputEventKey { Unicode = down ? rune.Value : 0, Pressed = down });
            await Frames(1);
        }
        if (!paper.IsVisibleInTree()) return $"{paper.Name} is gone after the typing";
        Write($"  {paper.Name} holds \"{paper.Text}\"");
        return null;
    }

    private static async Task<string?> TypeInAsync(string arg)
    {
        // TEXT may hold colons (an address with a port), so only the first one and a last ":cancel" count.
        bool cancel = arg.EndsWith(":cancel", StringComparison.Ordinal);
        var a = (cancel ? arg[..^7] : arg).Split(':', 2);
        string text = (a.ElementAtOrDefault(1) ?? "").Replace('+', ' ');
        if (Find<TextEdit>(a[0]) is { } paper) return await WriteAsync(paper, text);
        if (Find<LineEdit>(a[0]) is not { } field) return $"no text box {a[0]}";
        field.GrabFocus();
        await Frames(2);
        if (field.GetViewport().GuiGetFocusOwner() != field) return $"{a[0]} did not take the focus";
        if (!field.IsEditing()) await PushAsync(MegaInput.select.ToString());
        await Frames(2);
        if (!field.IsEditing()) return $"the game's select did not start the typing in {a[0]}";
        field.SelectAll();
        await KeyAsync(Key.Backspace, 0);
        foreach (var rune in text.EnumerateRunes()) await KeyAsync(Key.None, rune.Value);
        if (!field.IsEditing() || !field.IsVisibleInTree()) return $"the typing in {a[0]} ended by itself";
        if (cancel) await PushAsync(MegaInput.cancel.ToString());
        else await KeyAsync(Key.Enter, 0);
        await Frames(3);
        if (!GodotObject.IsInstanceValid(field) || !field.IsVisibleInTree()) return $"{a[0]} is gone after the typing";
        if (field.IsEditing()) return $"{(cancel ? "cancel" : "Enter")} did not end the typing in {a[0]}";
        Write($"  {a[0]} holds \"{field.Text}\"; beside it: "
            + string.Join(" | ", field.GetParent().GetChildren().OfType<Label>().Where(l => l.IsVisibleInTree()).Select(l => l.Text)));
        return null;

        async Task KeyAsync(Key key, long unicode)
        {
            foreach (bool down in new[] { true, false })
                field.GetViewport().PushInput(new InputEventKey { Keycode = key, PhysicalKeycode = key, Unicode = down ? unicode : 0, Pressed = down });
            await Frames(1);
        }
    }

    /// <summary><c>labelled:NODE:TEXT</c> ("+" for a space): the label or text box of that name shows TEXT, or nothing when TEXT is empty.</summary>
    private static string? Labelled(string arg)
    {
        int cut = arg.IndexOf(':');
        string node = cut < 0 ? arg : arg[..cut], text = cut < 0 ? "" : arg[(cut + 1)..].Replace('+', ' ');
        string? shown = Find<Label>(node)?.Text ?? Find<LineEdit>(node)?.Text;
        if (shown == null) return text.Length == 0 ? null : $"no {node} on the screen";
        Write($"  {node}: \"{shown}\"");
        return text.Length == 0 ? shown.Length == 0 ? null : $"{node} shows \"{shown}\"" : shown.Contains(text, StringComparison.Ordinal) ? null : $"{node} shows \"{shown}\", not \"{text}\"";
    }
}
