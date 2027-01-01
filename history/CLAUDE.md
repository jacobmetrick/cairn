# history/: Cairn History

The mod that shows all runs in one list, with filters and a run's details. Mod ID `CairnHistory`, name "Cairn History". Design, decisions and state: `../docs/design/cairn-history.md`.
**Public on the Workshop** (3867595097) since 2027-01-01 (0.1.0). It works without the other Cairn mods, and has no network code.

- **One build for every supported game version,** built, checked and packaged as the Recorder (`../src/CLAUDE.md`, "What differs between game versions").
- **The way in** (`CompendiumButton`): the compendium's own Run History button opens this screen instead. The game's page is still there, from a run's details, and opens as ever when there is no finished run or the screen fails.
- **Two pages** (`Page`): the list (`HistoryScreen`) and a run's details (`DetailsScreen`), each one of the game's submenus (a subclass of `NSubmenu` made in code, without a scene), so back, focus and screens on top work as everywhere. They override only what `NSubmenu`
  has: Godot calls nothing else on a class without generated code. One pair for each stack of screens (main menu, a run's compendium), and new ones after a change of language.
- **All runs** (`AllRuns`): the state behind the pages, static, read as the main menu appears (`ReadAtMainMenu`) and kept for the launch. A page shows what is known at once and follows `Changed`, which is raised only when something is another. Slow work goes through `Background`.
- **The runs** (`LocalRuns`): the game's `.run` files as they are (`../src/Cairn.Mods/GameRunFiles.Game.cs`), read by the reader the server uses (`../src/Cairn.Runs/`), four at a time in the background and once in a
  launch. 1,000 real ones take 1 to 2 s, before anybody opens the page, so there is no index on disk.
- **The list and the grid** (`RunTable`, `RunGrid`, both a `RunView`, which is a `TileView<T>`): only what is in view exists. Each takes the focus as a whole. Which columns fit is `ListColumns`. The grid fills the game's own face (`NRunHistoryPlayerIcon`)
  itself, as the game does it only from a whole run file, and draws the coloured line around the head (`Outline`), made once from each head's picture, so that characters of mods have one too. One line of it takes 4 to 6 ms, making them all 0.2 s, once.
- **The tape icon** (`Look.Tape`) is the author's own drawing, drawn in code from its measurements. Change it only after a new drawing of theirs. Playback has the full tape (`TapeArt`).
- **Filters** (`RunFilter`): any of the values chosen of one kind, and that for every kind. Only values that the runs have are offered. A custom game is the mode `custom`, as on the server.
- **The picker** (`PickerScreen`, `PickTiles`): cards, relics, potions, fights and badges to find runs by, from what the profile's own runs hold, with what became of them (`Picks.cs`). Real cards are the game's `NCard`, moved and never pressed.
- **Search** is `../src/Cairn.Runs/`, shared with the server: `RunWords` reads what is typed, `RunCondition` says what names mean, `RunQuestion` answers in memory from each run's `RunRecord`. The server's tests ask both the same table of questions (`SearchCases`).
  A pick is such a condition too. Change the meaning of a search there only.
- **Stars and notes** (`Marks`): `marks.json` in the mod's storage, by the run's start and seed. A file that can't be read is never written over. Cairn Sync reads the file and sends what is new; what is newer on the server this mod takes over itself (`SyncRuns.TakeMarks`), as each mod writes only its own storage.
- **Tapes** (`TapeRuns`, `PlaybackDoor`, `Taped.cs`): this mod reads none. It asks Cairn Playback through `TapeDoor` (`../playback/docs/TAPE-DOOR.md`), found by name. Runs that have only a tape get a run file from Playback, one a frame, once in a launch. Without
  a Playback that has the door, the Recorder's file names tell which runs have a tape, and the page says who plays it. Runs of another of the game's profiles are left out.
- **Runs of other computers** (`SyncRuns`, `Synced.cs`): from Cairn Sync through `SyncDoor` (`../sync/docs/SYNC-DOOR.md`), found by name, with the game's own run file. No network code here. A run's `Synced` is the server's name of it. The compendium's button, which the game hides until
  a run is finished in the profile, is shown for them. While Cairn Sync brings something in, the list follows (`LoadSync`).
- **What is asked and the sorting** are static: the same in the menu, in a run and after a replay. Another profile starts afresh.
- **What lies over a page** is a `Popup`: Escape and a press beside it close it and not the page, and it keeps the keys' and a controller's focus. Its ways need no wiring.
- **Details** (`DetailsScreen`): shown with the game's own nodes (seats, floors, badges, relics, potions, cards), each part on its own, so that one the game can't show takes only itself away. `Sheet` lays them out and draws them
  as small as it takes for all to be on the screen, for one picture of the whole run.
- **The watermark** (`Watermark`): the game's version label, hidden while a page is shown and put back after it.
- **Keyboard and controller:** set the ways between controls (`Look.Ways`) wherever something lies beside the list. Without them Godot goes to whatever is nearest. For parts that fold and wrap, as the filters, `Look.Steer` works them out in each frame (`Steps`).
- **A held direction** scrolls faster and faster (`Holding`). A controller's button and the game's own keys send no echo, so `TileView` looks at each frame whether it is still held.
- **Never call the game's `LoadRunHistory`:** it renames a file it can't read, such as one of a newer game version, to `.corrupt`. Use `SaveMigrations` (`../src/Cairn.Mods/`), which writes nothing.
- **Never keep the game's pictures** in a field or a dictionary: the game disposes of them when it goes between the menu and a run, and every later use throws. Ask the model each time (`GameNames`).
- **What a mod that is off had made** (characters, cards, modifiers) is named after its ID (`GameNames.Entry`), as the game calls all of them "Deprecated".
- **Never logged:** account IDs, seeds, file paths.
- **Texts:** English and Chinese in `src/CairnHistory/Texts/`, as in the other mods. Names of characters, fights, cards and modes are the game's.
- **Game-free parts** have unit tests in `tests/CairnHistory.Tests`: `Taped`, `Synced`, `Marks`, `Picks`, `LocalRuns` with `LocalRun`, `RunFilter`, `ListColumns`, `Steps` with `Holding`.

T0: `powershell -ExecutionPolicy Bypass -File history\t0.ps1` (about 25 s).

**In a test copy of the game:** `history\build.ps1 -GamePath … -OutDir DIR`, then the folder into the env's `game\mods`, beside Playback, whose UI script drives the screen:
`--cairn-ui=profile:1,open,wait:3,click:CairnFilterButton,click:CairnFilterModecustom,click:CairnRow1,…` (`click:CairnView` goes between list and grid, and the copy keeps what was on; `CairnFace1` is the grid's first; `CairnRow1` is the first row while the list is at its top; `CairnFloorIcon2` is floor 2 on a run's page; `open` reports a failure, as it waits for the game's own page). `typein:NODE:TEXT` types into the search words (`CairnSearchWords`) and the note (`CairnNoteText`). The filters' sections are closed at first: `click:CairnSectionCharacter` opens one. A controller's own buttons: `padmode`, then `pad:DpadDown` and held for 2 s `pad:DpadDown:2`. Test keys with `kbmode` and `key:Space` (the game's select in that mode, not Enter), `overlayfocus` (it fails but writes what has the focus), and one game window at a time: only the one in front takes keys. Also try it during a run and in the menu after one: `…,import:TAPE,replay,step,pause,pausepress:Compendium,click:RunHistoryButton,…,nav:ui_cancel,…,quit,menu,click:RunHistoryButton`.
Run files of a Steam account can't be opened there, as Steam is off: set `platform_type` to `none` and the player's ID to 1 in the copies.
