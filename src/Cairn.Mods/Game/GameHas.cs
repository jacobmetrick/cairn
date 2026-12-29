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
            (nameof(ShopSync), new GameLine(0, 113)),
            (nameof(Blitz), new GameLine(0, 113)),
            (nameof(CustomRunFlag), new GameLine(0, 113)),
            (nameof(RunEndResult), new GameLine(0, 113)),
            (nameof(UpgradeRewards), new GameLine(0, 113)),
            (nameof(PingEvents), new GameLine(0, 113)),
            (nameof(RoomFlow), new GameLine(0, 113)),
            (nameof(MapVoteCall), new GameLine(0, 113)),
            (nameof(TopBarList), new GameLine(0, 113)),
            (nameof(Fool), new GameLine(0, 113)),
            (nameof(OstyPlacing), new GameLine(0, 113)),
            (nameof(FallenNotPointedAt), new GameLine(0, 113)),
            (nameof(HotkeyDispatch), new GameLine(0, 114)),
            (nameof(EncounterSeedReturned), new GameLine(0, 113)),
            (nameof(TreasureRounds), new GameLine(0, 114)),
            (nameof(ModStorage), new GameLine(0, 115)),
            (nameof(OpenLink), new GameLine(0, 115)),
            (nameof(DreadStreakInHistory), new GameLine(0, 115)),
            (nameof(ShopExitMessage), new GameLine(0, 115)),
        };

        /// <summary>The game keeps every player's shop in one place (<c>MerchantSynchronizer</c>), numbers its entries and tells the
        /// other players of a purchase; before, each shop room holds the stocks and a purchase stays on the buyer's machine,
        /// only what it gives and costs is sent.</summary>
        public static bool ShopSync => On(nameof(ShopSync), Line);

        /// <summary>The Blitz mode, with its own merchant.</summary>
        public static bool Blitz => On(nameof(Blitz), Line);

        /// <summary>A custom run is a flag beside the game mode; before, a mode of its own with the number Dread has since.</summary>
        public static bool CustomRunFlag => On(nameof(CustomRunFlag), Line);

        /// <summary><c>RunManager.OnEnded</c> returns what the progress update did, with the final save in it; before, the save.</summary>
        public static bool RunEndResult => On(nameof(RunEndResult), Line);

        /// <summary>Rewards that upgrade a card.</summary>
        public static bool UpgradeRewards => On(nameof(UpgradeRewards), Line);

        /// <summary>The game raises an event for a teammate's ping on the map; before, only for one at the turn's end.</summary>
        public static bool PingEvents => On(nameof(PingEvents), Line);

        /// <summary><c>RunManager</c> says when the rooms are changing, has one call that goes on from a room, and holds the
        /// card selectors.</summary>
        public static bool RoomFlow => On(nameof(RoomFlow), Line);

        /// <summary>The map screen votes through a call of its own; before, it queues the vote itself.</summary>
        public static bool MapVoteCall => On(nameof(MapVoteCall), Line);

        /// <summary>The top bar links its controls from one list.</summary>
        public static bool TopBarList => On(nameof(TopBarList), Line);

        /// <summary>The Fool, whose arrows have nodes over the hand and in the enemies they hit.</summary>
        public static bool Fool => On(nameof(Fool), Line);

        /// <summary>The call that sizes Osty by its health says by its name that it places it too.</summary>
        public static bool OstyPlacing => On(nameof(OstyPlacing), Line);

        /// <summary>A creature's node looks by itself whether the creature is dead, and then cannot be pointed at; before, it was told.</summary>
        public static bool FallenNotPointedAt => On(nameof(FallenNotPointedAt), Line);

        /// <summary>The game runs a hotkey's action through one method.</summary>
        public static bool HotkeyDispatch => On(nameof(HotkeyDispatch), Line);

        /// <summary>A chest can have more than one round of relic picks, and a pick says which it is for.</summary>
        public static bool TreasureRounds => On(nameof(TreasureRounds), Line);

        /// <summary>The console's <c>fight</c> can be told a seed, and the roll without one returns what it rolled.</summary>
        public static bool EncounterSeedReturned => On(nameof(EncounterSeedReturned), Line);

        /// <summary>The game gives each mod a storage of its own (<c>ModStorage</c>); before, plain files in the same folder.</summary>
        public static bool ModStorage => On(nameof(ModStorage), Line);

        /// <summary>The game opens an https page in the browser for a mod.</summary>
        public static bool OpenLink => On(nameof(OpenLink), Line);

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

        /// <summary>Whether a class may be used on the running game: nothing it or a class around it is marked with says otherwise.</summary>
        public static bool IsFor(Type type)
        {
            for (Type t = type; t != null; t = t.DeclaringType)
            {
                foreach (GameNeedsAttribute needs in t.GetCustomAttributes(typeof(GameNeedsAttribute), false))
                    if (!On(needs.Fact, Line)) return false;
                foreach (GameLacksAttribute lacks in t.GetCustomAttributes(typeof(GameLacksAttribute), false))
                    if (On(lacks.Fact, Line)) return false;
            }
            return true;
        }
    }

    /// <summary>
    /// This class names game types or members that only a game where the fact holds has. .NET fails a whole method that names
    /// something missing, even in a branch never taken, so nothing outside such a class may name them, and it is entered
    /// only behind the fact, through methods marked <c>NoInlining</c>. No <c>async</c>, <c>yield</c>, tuple or enumerator over
    /// a type that can be missing: the compiler's hidden type for it would keep the whole mod from loading.
    /// A Harmony patch class marked so is applied only on those games (<see cref="GamePatches"/>); it needs no <c>Prepare</c>.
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
