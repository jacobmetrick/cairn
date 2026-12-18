#nullable disable
namespace Cairn.Mods
{
    public static partial class GameHas
    {
        // A version that can't be read (the mod then runs only by the test setting) counts as the newest line, the one the
        // build is compiled against.
        static partial void ReadLine(ref GameLine? line) =>
            line = GameLine.Parse(GameGate.RunningVersion) ?? (GameGate.BuiltFor.Length > 0 ? GameGate.BuiltFor[^1] : null);
    }
}
