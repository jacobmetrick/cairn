#nullable disable
using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Debug;

namespace Cairn.Mods
{
    public sealed partial class GameGate
    {
        /// <summary>The lines this build of the mod is for, oldest first; it is compiled against the newest.</summary>
        public static GameLine[] BuiltFor { get; } = Lines(typeof(GameGate).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "CairnGameLines")?.Value);

        /// <summary>The running game's version (<c>v0.115.0</c>), or null.</summary>
        public static string RunningVersion
        {
            get
            {
                try { return ReadVersion(); }
                catch (Exception) { return null; }
            }
        }

        /// <summary>
        /// Asks for a mod, before it patches anything, migrates files, or writes config. When checking the override on a
        /// mismatched v0.115+ game, reading <c>config.json</c> opens the mod's own <c>ModStorage</c> (which clears its
        /// <c>scratch/</c>).
        /// </summary>
        public static GameGate For(string modId) => Check(BuiltFor, RunningVersion, () => OverrideFor(modId));

        // A game this build does not know may lack what these two use, and .NET then fails the whole method as it is first
        // called. So each is a method of its own, called inside a try: the answer is then "unknown" or "no", never an
        // exception out of the mod's start.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ReadVersion() => ReleaseInfoManager.Instance?.ReleaseInfo?.Version;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ReadConfig(string modId) => ModFiles.ReadOwnTextIfPresent(modId, "config.json");

        private static bool OverrideFor(string modId)
        {
            try { return OverrideIn(ReadConfig(modId)); }
            catch (Exception) { return false; }
        }
    }
}
