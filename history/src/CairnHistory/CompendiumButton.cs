using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;

namespace CairnHistory;

/// <summary>The way in: a button of the game's own kind beside Run History in the compendium.</summary>
[HarmonyPatch(typeof(NCompendiumSubmenu), nameof(NCompendiumSubmenu.OnSubmenuOpened))]
internal static class CompendiumButton
{
    public const string ButtonName = "CairnHistoryButton";

    private static void Postfix(NCompendiumSubmenu __instance)
    {
        try { Refresh(__instance); }
        catch (Exception ex) { ModEntry.LogError($"The compendium's button (the compendium is unaffected): {ex}"); }
    }

    private static void Refresh(NCompendiumSubmenu compendium)
    {
        var run = compendium.GetNodeOrNull<NCompendiumBottomButton>("%RunHistoryButton");
        if (run?.GetParent() is not { } row) return;
        var button = row.GetNodeOrNull<NCompendiumBottomButton>(ButtonName);
        if (button == null)
        {
            // Its scene, signals and look, without what the game connected to it.
            button = (NCompendiumBottomButton)run.Duplicate((int)(Node.DuplicateFlags.Groups | Node.DuplicateFlags.Scripts | Node.DuplicateFlags.UseInstantiation));
            button.Name = ButtonName;
            button.UniqueNameInOwner = false;
            row.AddChild(button);
            row.MoveChild(button, run.GetIndex() + 1);
            button.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => { if (compendium.GetParent() is NSubmenuStack stack) HistoryScreen.Safely("open", () => HistoryScreen.OpenOn(stack)); }));
            (button.FocusNeighborTop, button.FocusNeighborBottom) = (run.FocusNeighborTop, button.GetPath());
            (button.FocusNeighborLeft, button.FocusNeighborRight, run.FocusNeighborRight) = (run.GetPath(), button.GetPath(), button.GetPath());
        }
        // The game writes its own again with each new language.
        button.GetNode<MegaLabel>("Label").SetTextAutoSize(Texts.Get("mod.name"));
        button.Visible = NRunHistory.CanBeShown();
    }
}
