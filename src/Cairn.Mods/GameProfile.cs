#nullable disable
using System;

namespace Cairn.Mods
{
    /// <summary>
    /// One of the game's save profiles: its number, and whether it is of the set the game keeps apart for play with mods. It means
    /// something only on this computer and for this platform account. Game-free: the caller says what the game names its folder.
    /// </summary>
    public sealed class GameProfile : IEquatable<GameProfile>
    {
        /// <summary>The largest number taken (the game has three profiles), so an account's number never passes for one.</summary>
        public const int MaxNumber = 999;

        /// <summary>The number in the game's folder name, 1 to <see cref="MaxNumber"/>.</summary>
        public int Number { get; }
        /// <summary>Its folder is <c>modded/profile1</c>, not <c>profile1</c>.</summary>
        public bool Modded { get; }

        /// <summary>The game's name of its folder, which <see cref="FromFolder"/> takes: <c>modded/profile1</c>.</summary>
        public string Folder => (Modded ? "modded/" : "") + "profile" + Number;

        private GameProfile(int number, bool modded) { Number = number; Modded = modded; }

        /// <summary>The profile, or null when the number is none a profile can have.</summary>
        public static GameProfile Create(long number, bool modded) => number >= 1 && number <= MaxNumber ? new GameProfile((int)number, modded) : null;

        /// <summary>The profile whose folder in the game's account folder this is (<c>profile1</c>, <c>modded/profile1</c>), or null for
        /// any other text, so no other part of a path is ever taken along.</summary>
        public static GameProfile FromFolder(string folder)
        {
            const string moddedSet = "modded/", profile = "profile";
            if (folder == null) return null;
            bool modded = folder.StartsWith(moddedSet, StringComparison.Ordinal);
            string name = modded ? folder.Substring(moddedSet.Length) : folder;
            if (!name.StartsWith(profile, StringComparison.Ordinal)) return null;
            string digits = name.Substring(profile.Length);
            if (digits.Length == 0 || digits.Length > 3 || digits[0] == '0') return null;
            int number = 0;
            foreach (char c in digits)
            {
                if (c < '0' || c > '9') return null;
                number = number * 10 + (c - '0');
            }
            return Create(number, modded);
        }

        /// <summary>
        /// The profile of the folder <paramref name="folder"/> gives, or null when the call fails or the folder has another shape. Never
        /// throws; the log line holds neither the folder nor the error's text, which could hold a path.
        /// </summary>
        public static GameProfile Read(Func<string> folder, Action<string> log)
        {
            try
            {
                if (FromFolder(folder()) is GameProfile p) return p;
                log("The game's profile folder has a name Cairn does not know, so the profile is not noted.");
            }
            catch (Exception e) { log("Could not read the game's profile, so it is not noted: " + e.GetType().Name); }
            return null;
        }

        public bool Equals(GameProfile other) => other != null && other.Number == Number && other.Modded == Modded;
        public override bool Equals(object obj) => Equals(obj as GameProfile);
        public override int GetHashCode() => Modded ? -Number : Number;
        public override string ToString() => (Modded ? "modded profile " : "profile ") + Number;
    }
}
