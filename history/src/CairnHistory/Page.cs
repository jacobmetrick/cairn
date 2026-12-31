using Cairn.Mods;
using Godot;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;

namespace CairnHistory;

/// <summary>
/// One of the game's submenus made in code, so its back button, its controller focus and the screens on top work as everywhere. It may override only
/// what <see cref="NSubmenu"/> has: Godot calls nothing else on a class without generated code.
/// </summary>
internal abstract class Page : NSubmenu
{
    protected Page(string name)
    {
        Name = name;
        Theme = TextsInGame.Theme();
        SetAnchorsPreset(LayoutPreset.FullRect);
        var shade = new ColorRect { Color = new Color(0.02f, 0.03f, 0.05f, 0.72f), MouseFilter = MouseFilterEnum.Ignore };
        shade.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(shade);
        // Also when the game drops the page while it is open.
        TreeExiting += () => { if (Visible) HistoryScreen.Safely("the watermark", Watermark.Show); };
    }

    /// <summary>The game's back button. What is added after it stands over it.</summary>
    /// <param name="up">How far its foot is from the screen's, less than on the game's screens.</param>
    protected void AddBack(float up)
    {
        var back = Look.Named(PreloadManager.Cache.GetScene(SceneHelper.GetScenePath("ui/back_button")).Instantiate<NBackButton>(), "BackButton");
        float down = -up - back.OffsetBottom;
        (back.OffsetTop, back.OffsetBottom) = (back.OffsetTop + down, back.OffsetBottom + down);
        AddChild(back);
    }

    public override void _Ready() => ConnectSignals();

    protected override void OnSubmenuShown()
    {
        base.OnSubmenuShown();
        HistoryScreen.Safely("the watermark", Watermark.Hide);
    }

    protected override void OnSubmenuHidden()
    {
        base.OnSubmenuHidden();
        HistoryScreen.Safely("the watermark", Watermark.Show);
    }
}
