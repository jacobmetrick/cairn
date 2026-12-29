using System.Runtime.CompilerServices;
using Cairn.Mods;
using MegaCrit.Sts2.Core.Modding;

namespace CairnSync;

/// <summary>Opening a page. Mods may start no program themselves; from v0.115 on the game does it for them.</summary>
internal static class Browser
{
    /// <summary>False: this game can't, or it didn't work, so the player has to open the page.</summary>
    public static bool Open(string page) => GameHas.OpenLink && Links.Open(page);

    [GameNeeds(nameof(GameHas.OpenLink))]
    private static class Links
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool Open(string page) => ModHelper.OpenLink(page);
    }
}
