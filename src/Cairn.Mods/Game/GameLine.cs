#nullable disable
using System;

namespace Cairn.Mods
{
    /// <summary>A game version's line: its major and minor number. A patch release belongs to its line (v0.115.1 is
    /// v0.115). A value, not an enum, so a line nobody listed still compares (docs/design/game-versions.md).</summary>
    public readonly record struct GameLine(int Major, int Minor) : IComparable<GameLine>
    {
        /// <summary>The line of a version as the game or a build names it: <c>v0.115.0</c>, <c>0.115</c>. Null when it is not one.</summary>
        public static GameLine? Parse(string version)
        {
            string[] parts = (version ?? "").Trim().TrimStart('v', 'V').Split('.');
            return parts.Length >= 2 && Number(parts[0], out int major) && Number(parts[1], out int minor)
                ? new GameLine(major, minor) : null;
        }

        private static bool Number(string s, out int n) =>
            int.TryParse(s, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out n);

        public int CompareTo(GameLine other) => Major != other.Major ? Major.CompareTo(other.Major) : Minor.CompareTo(other.Minor);

        public override string ToString() => $"v{Major}.{Minor}";
    }
}
