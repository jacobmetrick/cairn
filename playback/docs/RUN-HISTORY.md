# Tapes in the game's Run History (design, 2026-12-12)

The user's ask: replace Playback's own tape browser with the compendium's **Run History** screen. With Playback
installed that screen also shows `.cairn` tapes, drawn exactly as a `.run` is, plus the tape charm somewhere on the
screen to say "there's a tape for this". A run with both a `.run` and a tape shows once. Each floor glyph of the map
history, when clicked, offers the seeks the browser offers now (Event / Fight / turn 1…N / End).

Status: built in Playback 0.22.0 (section 7), after the user's answers (section 6).

## 1. The game's screen (decompiled v0.114.0 and v0.115.0)

The screen's files are identical in both builds (`MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen`); only
`RunHistory` gains `dread_streak` in v0.115 (and `RunHistoryUtilities.CreateRunHistoryEntry` its `dreadStreak`
argument).

- `NCompendiumSubmenu`: the **Run History** button shows only when `NRunHistory.CanBeShown()`
  (`SaveManager.GetRunHistoryCount() > 0`); it pushes `NRunHistory` on the main menu's submenu stack.
- `NRunHistory` (an `NSubmenu`): `OnSubmenuOpened` fills a private `List<string> _runNames` from
  `SaveManager.GetAllRunHistoryNames()` (file names `<start_time>.run` in the profile's history folder), reversed
  (newest first), then `RefreshAndSelectRun(0)`. The arrows move `_index`; `RefreshAndSelectRun(i)` calls
  `SaveManager.LoadRunHistory(_runNames[i])` and, on success, `DisplayRun(RunHistory)`: player icons, HP, gold,
  potions, floor count, game mode, date and time, seed, build, badges, the death or victory quote, the map history,
  relics and deck. `OnSubmenuShown` throws when `CanBeShown()` is false.
- `RunHistory` (`ISaveSchema`, JSON): platform, game mode, custom, win, seed, `start_time`, `run_time`, ascension,
  build, abandoned, killed by encounter or event, players (`RunHistoryPlayer`: net ID, character, deck, relics,
  potions, badges, potion slots), acts, modifiers, `map_point_history` (per act, per floor). The game writes it once,
  at a run's end, from the final `SerializableRun` (`RunHistoryUtilities.CreateRunHistoryEntry(run, victory,
  abandoned, [dreadStreak,] platform)`: every field above comes straight from the run save, badges from
  `ScoreUtility.GetBadges`).
- `NMapPointHistory.LoadHistory(history)` builds one `NActHistoryEntry` per act, each holding
  `NMapPointHistoryEntry` glyphs (`FloorNum`: 1 + the floors of the acts before; the room icon from
  `ImageHelper.GetRoomIconPath`, the same icons Playback's floor strip uses). A glyph is an `NClickableControl`: focus
  and hover show the floor's tooltip; nothing listens to its `Released` signal today.

## 2. How Playback joins in

Harmony patches on public or stable members only, each wrapped so a throw logs and leaves the game's own behaviour
(rule: if anything doesn't apply, Run History is the game's own and nothing of Playback shows there).

1. **The list.** While `NRunHistory.OnSubmenuOpened` runs (a prefix sets a flag, a finalizer clears it), a postfix
   on `SaveManager.GetAllRunHistoryNames` adds one name per tape-only run, merged by start time into the game's
   oldest-first order (the screen reverses it). Other callers of that method get the game's list untouched. A tape's
   name is `cairn:<n>`, never a file name the game could write, so it never reaches the game's own loader.
2. **Loading an entry.** Prefix `SaveManager.LoadRunHistory(fileName)`: a `cairn:` name returns
   `new ReadSaveResult<RunHistory>(history)` built in memory from the tape (section 3). Every other name goes to the
   game.
3. **The button.** Postfix `NRunHistory.CanBeShown`: true also when there are tapes, so a player with tapes and no
   `.run` files gets the button (and `OnSubmenuShown` does not throw).
4. **The charm and the glyphs.** A prefix on `NRunHistory.DisplayRun` (private; found by name, skipped with a log
   line if missing) notes the shown run and its tape, a postfix shows or hides the charm (section 5); a postfix on
   `SelectPlayer` picks a co-op seat; a postfix on `NMapPointHistoryEntry._Ready` connects each glyph's `Released`
   to the chooser, which opens only while the glyph's run is the shown run with a tape. `OnSubmenuHidden` closes it.

Nothing is written into the game's history folder or saves (R5). The game never sees a `cairn:` name outside these
patches.

## 3. A tape's `RunHistory`, built in memory

From the tape's last room or fight checkpoint save (a `SerializableRun`, decoded as `CheckpointLoad` does) and the
index's claims: the same field-by-field copy `CreateRunHistoryEntry` makes (players' deck, relics, potions, slots;
seed, start time, run time, ascension, game mode, custom, acts, modifiers, map point history), `Win` / `WasAbandoned`
from the index claim (key 1: 0 victory, 1 defeat, 2 abandoned), killed-by from the last map point's room as the game
does, badges by `ScoreUtility.GetBadges` (none when abandoned), build from the tape's header, platform the local one.

What a checkpoint lacks: the save is taken at a room's entry or a fight's end, not at the run's end, so the last
floor's deck, relics, HP and gold are as of that save (a card taken after the last fight's rewards is missing). Where a
`.run` exists that is moot (section 4). The converter's game-free half runs in `tools/Playback.Check` as `history <tape>`
(section 7), for tests.

Cost: a tape's list entry needs its header only (`TapeReader.ReadSummary`, as the browser's rows); the conversion
decodes one checkpoint and happens when the entry is shown, cached by path and size. The list is built when the screen
opens, from the same sources as the browser (`PlaybackStorage.Sources()`: Playback's imports, the Recorder's `tapes/`
while it is loaded, read only).

## 4. One entry per run

A tape's run params key 9 (`start_time`, E16, Unix seconds) is the game's own `RunManager._startTime`, the very number
the `.run` file is named by. So: `<start_time>.run` exists → the run is listed once, as the game's `.run` (exactly what
the game recorded at the end), with the tape attached (charm, clickable glyphs). Else the tape is listed under a
`cairn:` name and drawn from the converter. The seed is checked too: a disagreement lists both.

A tape without key 9 (older than Recorder 0.4.6 in the old world; every new-world tape has it) is listed on its own,
under its recording's start (header key 8). A `.run` named by the start time is attached only when its seed is the
tape's (section 7).

Co-op: each seat's tape is the same run (same start time, same seed). One entry; its tape is the seat of the local
player when there is one, else a single-player tape, else the fullest (a finished tape before one in progress). The game's screen already shows each player's icon; clicking another
player's icon switches to that seat's tape.

## 5. The charm and the chooser

- **Charm**: Playback's tape (`TapeArt`, as on the top bar), drawn in the screen's info column beside the date, seed
  and build lines, with a tooltip ("Recorded by Cairn: click a floor to replay from there").
- **Chooser**: a click (or `ui_select` on a focused glyph) on a floor opens a small panel by the glyph, drawn as the
  game's tooltips (`UiKit.TipStyle`), with the same buttons as the browser's: Event or Fight (a room's start), Fight,
  turn 1…N, End, as `FloorStrip`'s chooser builds them (`RoomStrip`, `FightTurns`). A floor with one point seeks at
  once. A pick calls `ReplaySession.Start(tape, floor, point, turn)`, which shows the loading screen; the submenus close
  as the browser's Replay did. A floor the tape can't seek (before its first checkpoint) says "Floor N: not on this
  tape". The charm itself starts the tape from its first room.

## 6. The user's answers (2026-12-12)

1. **Show once**: the `.run` draws the page when there is one (the user didn't mind either way). Why a tape-only page
   can differ from the game's: a tape's checkpoints are the game's run saves at room entries and fight ends, not at the
   run's end, so the last floor's deck, relics, HP and gold are as of the last checkpoint (a card taken after the last
   fight, the final blow's HP, the run time) and badges are worked out from that save. A Recorder that wrote the run's
   final save (the one the game hands to `CreateRunHistoryEntry` at game over) as a checkpoint would make it exact:
   section 8.
2. **The old browser**: removed with its "Replay tape…" button; **Import tape…** is on the Run History screen; no Open
   folder (R2).
3. **Places**: the charm left of the date and seed lines (top right of the page); the chooser by the glyph.
4. **Edge tapes**: every tape is listed (in progress marked in the quote line); a co-op run is one entry, the player
   icon picks the seat.

## 7. Built (Playback 0.22.0) and checked

- Game-free: `Core/RunHistoryShelf.cs` (`RunHistoryShelf.Runs`, `Merge`, `Find`, `HistoryRun.SeatFor`;
  `TapeHistory.Of` and `Complete`), `Core/TapeShelf.cs` (`TapeRow.StartTime`, key 9; `LocalNetId`, key 142). Game side:
  `Ui/RunHistoryTapes.cs` (the patches, the charm, the chooser, Import; `TapeRunHistory`), `Ui/MainMenuHook.cs`
  (the main menu's hook, without the browser's button). `Ui/TapeBrowser.cs` is gone.
- A `.run` is attached only when its seed is the tape's too (read once through the game's loader): runs re-recorded
  together share a start time (the route-A re-records: 0QMW9DE588F4, 25_11_2026_1P and 29DK4U7SKR7L all start at
  1797079657). A tape without key 9 is a run of its own, named by its recording's start (no closer match is tried).
- T0 selftest: the converter on a synthetic tape (its end from the claims, the last floor added from the records, a
  complete history left alone), a co-op run's two seats as one run and the seat by net ID, a `.run` attached by start
  time and seed (another run of the same second listed on its own), the merge order, a tape without key 9.
- `Playback.Check history <folder> [history folder]` lists the runs as Run History would; `history <tape>` prints a
  tape-only run's floors and end. On `tapes\rra20`: 69 tapes, 68 runs.
- Headless (`--cairn-ui`), 2026-12-12, all clean:
  - v0.114, env `cn-rh-1` (Recorder from main 7f3b8707, seven route-A tapes in its storage, two `.run` files, one a
    fixture renamed to 0QMW9DE588F4's start time and seed): `open` (compendium → Run History), 0QMW shown once `with its
    .run`, floor 2's chooser (turns 1-2, End) → End lands on the reward screen, Step, Back; ER0ZY92QYFGU `start:38:Fight`
    (an event's fight: Event, turns 1-3, End) lands in combat; 25_11_2026_1P from the charm lands at the first decision;
    keyboard: the floor-2 glyph focused, `ui_select` opens the chooser with the focus on turn 1, `ui_right`, `ui_select`
    → turn 2 of 2; Import of 7X40QM2N7HKV from outside the storage shows its run at once and floor 3 seeks.
  - v0.115, env `cn-rh-115` (the three `v115-r17` tapes): `open`, three tape runs, 5GA605Z88E8V floor 2's turn 3,
    N01X283TK851 floor 2.
- Not checked headless (in `UI-MANUAL-TESTS.md` section A): looks, the charm's place on a real screen (headless it sits
  at x 1422, y 16 of 1920 wide, left of the right-aligned date block), the chooser beside the game's own floor tooltip,
  a real controller (headless input does not switch the game to controller mode, so the glyph is focused by the
  check), a co-op run with both seats' tapes (no such pair on disk: the route-A co-op re-records each have their own
  start time), a tape in progress.

## 8. Follow-ups

- **Exact tape-only pages**: a Recorder checkpoint (or record) with the run's final save at game over, so a tape with
  no `.run` draws exactly what the game would have. A format change (registry, spec, Recorder, Playback).
- The charm's place and the chooser's look after the user's windowed look.
- **Seats** (the user, 2026-12-13): once one tape can be watched as another seat ("Choose the seat to watch",
  `docs/FEATURE-PARITY.md`), a player's icon picks that seat on the shown tape, as it picks a seat's tape now. When the
  run has several tapes, one per seat, the icon still loads that seat's own tape, not the shown tape as another seat.
- **A tape from a differently modded game** (the user, 2026-12-13): it should not start. Today only a tape that keeps
  state of a mod this game has not loaded is refused, as the replay begins (`playback/CLAUDE.md` "Mods"). The mod
  build check (`ModBuildCheck`, Playback's next step) is to compare the whole mod list; Run History should then say so
  on the page (the charm and the chooser disabled, with the reason) rather than fail at the load. The same goes for a
  tape recorded on another game version (header key 2): it should be refused too, and today nothing checks it.
  Note that Playback reads tapes from before v0.114 now (a treasure pick's round, `playback/CLAUDE.md` "Back"), so
  the check takes those out of play unless they are re-recorded. The fail-safe
  patches of section 2 are another thing: they keep Run History the game's own on a game build they don't fit.
- **The run's time** (the user, 2026-12-13): a tape-only page shows the save's `run_time`, which for a re-record is the
  re-recording replay's time, not the original player's. Record both the original time and the replayed time; best
  done in the decision timing pass (`docs/FEATURE-PARITY.md` "Decision timing").
