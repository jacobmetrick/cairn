#nullable disable
using System;
using System.Collections.Generic;

namespace Cairn.Mods
{
    /// <summary>
    /// What differs between the game versions one build of a mod runs on, each by what it is, not by a version number
    /// (docs/design/game-versions.md, principle 6). Code that needs to know asks a fact (<see cref="ModStorage"/>); only
    /// this table knows from which version on it holds. A fact's calls into the game stand in a class of their own marked
    /// <see cref="GameNeedsAttribute"/> or <see cref="GameLacksAttribute"/>, which tools/binding-check holds them to.
    /// </summary>
    public static partial class GameHas
    {
        private static readonly (string Fact, GameLine Since)[] Table =
        {
            (nameof(ModStorage), new GameLine(0, 115)),
            (nameof(DreadStreakInHistory), new GameLine(0, 115)),
            (nameof(ShopExitMessage), new GameLine(0, 115)),
        };

        /// <summary>The game gives each mod a storage of its own (<c>ModStorage</c>); before, plain files in the same folder.</summary>
        public static bool ModStorage => On(nameof(ModStorage), Line);

        /// <summary>A run's history entry holds the Dread streak, and the game's call that builds it takes one.</summary>
        public static bool DreadStreakInHistory => On(nameof(DreadStreakInHistory), Line);

        /// <summary>Players tell each other they leave a shop, and the game waits until all have.</summary>
        public static bool ShopExitMessage => On(nameof(ShopExitMessage), Line);

        /// <summary>The running game's line, read once. tools/binding-check, which has no running game, sets the field.</summary>
        private static GameLine Line
        {
            get
            {
                if (_line == null) ReadLine(ref _line);
                return _line ?? throw new InvalidOperationException("no game to ask");
            }
        }
        private static GameLine? _line;

        static partial void ReadLine(ref GameLine? line);

        public static IEnumerable<string> Facts
        {
            get { foreach (var (fact, _) in Table) yield return fact; }
        }

        /// <summary>Whether a fact holds on a game version's line.</summary>
        public static bool On(string fact, GameLine line)
        {
            foreach (var (name, since) in Table)
                if (name == fact) return line.CompareTo(since) >= 0;
            throw new ArgumentException($"no such fact: {fact}");
        }
    }

    /// <summary>
    /// This class names game types or members that only a game where the fact holds has. .NET fails a whole method that names
    /// something missing, even in a branch never taken, so nothing outside such a class may name them, and it is entered
    /// only behind the fact, through methods marked <c>NoInlining</c>. No <c>async</c>, <c>yield</c>, tuple or enumerator over
    /// a type that can be missing: the compiler's hidden type for it would keep the whole mod from loading.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class GameNeedsAttribute : Attribute
    {
        public string Fact { get; }
        public GameNeedsAttribute(string fact) { Fact = fact; }
    }

    /// <summary>This class is for games where the fact does not hold, and looks up by name what newer ones no longer have.</summary>
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class GameLacksAttribute : Attribute
    {
        public string Fact { get; }
        public GameLacksAttribute(string fact) { Fact = fact; }
    }
}
