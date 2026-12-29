#nullable disable
using System;
using MegaCrit.Sts2.Core.Saves;

namespace Cairn.Mods
{
    /// <summary>The game's save profile that is open.</summary>
    public static class OpenProfile
    {
        /// <summary>Null (logged) when it can't be read. From the folder the game itself names for it, not from its "running modded" flag: a mod can
        /// have the game keep its saves in the other set.</summary>
        public static GameProfile Now(Action<string> log) => GameProfile.Read(() => UserDataPathProvider.GetProfileDir(SaveManager.Instance.CurrentProfileId), log);
    }
}
