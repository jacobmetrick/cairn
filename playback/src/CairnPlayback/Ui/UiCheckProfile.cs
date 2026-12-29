using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Screens.ProfileScreen;
using MegaCrit.Sts2.Core.Saves;

namespace CairnPlayback;

/// <summary>Switching the game's profile, for what differs by profile (Cairn Sync's connections and synced tapes).</summary>
internal static partial class UiCheck
{
    /// <summary><c>profile:N</c>: the profile screen from the main menu, and what its button N does when it is let go.</summary>
    private static async Task<string?> SwitchProfileAsync(string arg)
    {
        if (!int.TryParse(arg, out int wanted)) return $"no profile {arg}";
        if (MainMenuHook.Menu is not { } before || !GodotObject.IsInstanceValid(before)) return "no main menu";
        var screen = before.SubmenuStack.PushSubmenuType<NProfileScreen>();
        await Frames(3);
        var id = AccessTools.Field(typeof(NProfileButton), "_profileId");
        var button = All(screen).OfType<NProfileButton>().FirstOrDefault(b => (int)id.GetValue(b)! == wanted);
        if (button == null) return $"no button for profile {arg}";
        AccessTools.Method(typeof(NProfileButton), "SwitchToThisProfile").Invoke(button, null);
        if (!await WaitAsync(() => MainMenuHook.Menu is { } now && now != before && GodotObject.IsInstanceValid(now) && now.IsInsideTree(), 30)) return "the main menu did not come back";
        await Frames(30);
        Write($"  profile {SaveManager.Instance.CurrentProfileId}");
        return SaveManager.Instance.CurrentProfileId == wanted ? null : $"profile {SaveManager.Instance.CurrentProfileId} is open, not {arg}";
    }
}
