# history/: Cairn History

The mod that shows all runs in one list, with filters and a run's details. Mod ID `CairnHistory`, name "Cairn History". Design, decisions and state: `../docs/design/cairn-history.md`.
**Not on the Workshop yet.** It works without the other Cairn mods, and has no network code.

- **One build for every supported game version,** built, checked and packaged as the Recorder (`../src/CLAUDE.md`, "What differs between game versions").
- **The way in** (`CompendiumButton`): a button of the game's own kind beside Run History in the compendium. The game's own Run History is not changed.
- **The screen** (`HistoryScreen`) is one of the game's submenus (a subclass of `NSubmenu` made in code, without a scene), so back, focus and screens on top work as everywhere. It overrides only what `NSubmenu`
  has: Godot calls nothing else on a class without generated code. One for each stack of screens (main menu, a run's compendium), and a new one after a change of language.
- **The runs** (`LocalRuns`): the game's `.run` files as they are (`../src/Cairn.Mods/GameRunFiles.Game.cs`), read by the reader the server uses (`../src/Cairn.Runs/`), four at a time in the background and once in a
  launch. 1,000 real ones take 1 to 2 s, so there is no index on disk.
- **The list** (`RunTable`): only the rows in view exist. It takes the focus as a whole. Which columns fit is `ListColumns`.
- **Filters** (`RunFilter`): any of the values chosen of one kind, and that for every kind. Only values that the runs have are offered. A custom game is the mode `custom`, as on the server.
- **Details** (`DetailsPanel`): the run read again through the game, shown with the game's own nodes (floors, badges, relics, cards), each part on its own, so that one the game can't show takes only itself away.
- **Never logged:** account IDs, seeds, file paths.
- **Texts:** English and Chinese in `src/CairnHistory/Texts/`, as in the other mods. Names of characters, fights, cards and modes are the game's.
- **Game-free parts** have unit tests in `tests/CairnHistory.Tests`: `LocalRuns`, `RunFilter`, `ListColumns`.

T0: `powershell -ExecutionPolicy Bypass -File history\t0.ps1` (about 25 s).

**In a test copy of the game:** `history\build.ps1 -GamePath … -OutDir DIR`, then the folder into the env's `game\mods`, beside Playback, whose UI script drives the screen:
`--cairn-ui=profile:1,open,menu,click:CairnHistoryButton,wait:3,click:CairnFilterButton,click:CairnFilterModecustom,click:CairnRow1,…` (`CairnRow1` is the first row while the list is at its top).
Run files of a Steam account can't be opened there, as Steam is off: set `platform_type` to `none` and the player's ID to 1 in the copies.
