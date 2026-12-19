# tools/binding-check: does a built mod fit every game version it is for?

One build of each mod runs on several game versions (`../../src/Cairn.Mods/Cairn.Mods.props`, `CairnGameLines`), compiled
against the newest. The compiler therefore says nothing about the others; this check does, without starting the game
(`../../docs/design/game-versions.md` 4.5). Each mod's T0 runs it on every copy in `sts2-envs\builds` of those versions:
`powershell -ExecutionPolicy Bypass -File tools\binding-check\check.ps1 -Dll <mod>.dll`, about 1 s a game.

Per game and mod, in a process of its own (it runs some of the game's and the mod's code):
1. **load:** the game calls `GetTypes()` on the whole DLL; one type it cannot load and the mod never starts. Usual cause: an
   `async` method, `yield`, tuple or `foreach` over a type that game lacks, in code that need never run.
2. **compile:** .NET compiles every method. One that names something missing fails as a whole, also in a branch never taken.
3. **reference / access:** every method's code is read, generic ones too: a game member that is missing (where 2 could not
   compile it) or not public on that game (it compiles there and throws when called).
4. **name:** members looked up by a string: `typeof(T).GetField("x")`, `AccessTools.Method(typeof(T), "x")`,
   `FieldRefAccess<T, F>("x")`, `TypeByName("x")`.
5. **patch:** Harmony applies every patch class to the game's real methods, then every static `Install(Harmony)`: target
   names, overloads, parameter names, result types, transpilers. An error those log counts. Skipped classes are listed.
6. **fact:** a `GameHas` fact that is the same on every version the mod is for is left over; take it out.
7. **enum:** a number of a game enum the mod names that has another name on this game. Enum values are compiled into the mod as
   plain numbers, so nothing fails: `GameMode` 3 was Custom on v0.111 and is Dread since.

**A fault means:** put the call in a class marked `[GameNeeds(nameof(GameHas.X))]` (or `[GameLacks]`), entered only behind
the fact (`../../src/CLAUDE.md`, "What differs between game versions"). The mods apply a Harmony patch class marked so only on its
games (`GamePatches`), so it may name a missing type in its attribute. Faults in such a class are passed over on the games it
is not for. A name the code copes without on purpose, on any game, goes in `optional-names.txt` (optionally prefixed with
`ModName:` when only one mod needs it) with why; unused entries fail `check.ps1`.

**Not seen:** a member with the same shape that behaves differently, and a lookup on a type only known at run time
(`obj.GetType().GetMethod("x")`), and a scene node looked up by its path
(`GetNode("%Icon")`). Game tests cover those.

`t0.ps1` proves the check: a mod with twelve seeded faults (`selftest/mod`) against a stand-in game in two versions
(`selftest/game`), plus optional-name scoping and stale-entry detection. All must be reported on the older, nothing else,
and nothing on the newer. Add a seeded fault with any new kind of check. The self-test's idea and part 4's string patterns
follow Spire Mentor's RefCheck (MIT); no code of it is here.
