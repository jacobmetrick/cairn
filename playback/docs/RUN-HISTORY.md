# Tapes in the game's Run History (design, 2026-12-12)

The user's ask: replace Playback's own tape browser with the compendium's **Run History** screen. With Playback
installed that screen also shows `.cairn` tapes, drawn exactly as a `.run` is, plus the tape charm somewhere on the
screen to say "there's a tape for this". A run with both a `.run` and a tape shows once. Each floor glyph of the map
history, when clicked, offers the seeks the browser offers now (Event / Fight / turn 1…N / End).

Status: built in Playback 0.22.0 (section 7), after the user's answers (section 6); tape-only pages exact in Playback 0.23.0
with Cairn Recorder 1.12.0 (section 7.1), the game's own entry and its migrations in 0.24.0 with 1.13.0 (section 7.2).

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

0.24.0: when the tape has the game's own entry (the RunEnd record, kind 23, key 11, Cairn Recorder 1.13.0, format spec
5.9: the `RunHistory` the game wrote as the `.run`), that is the page, read through the viewing game's `RunHistory`
migrations as the game reads a `.run` (`SaveMigrations`, section 7.2). Else it is built: from the run's final save when
the tape has one (0.23.0: the RunEnd of Cairn Recorder 1.12.0, the very `SerializableRun` the game handed to
`CreateRunHistoryEntry`, with the dread streak and platform it passed), else from the tape's last room or fight
checkpoint save, both through the game's `SerializableRun` migrations (a `SerializableRun`, decoded as `CheckpointLoad`
does), and the index's claims: the same field-by-field copy `CreateRunHistoryEntry` makes (players' deck, relics,
potions, slots; seed, start time, run time, ascension, game mode, custom, acts, modifiers, map point history), `Win` /
`WasAbandoned` from the index claim (key 1: 0 victory, 1 defeat, 2 abandoned; the RunEnd's key 1 when the close never
came), killed-by from the last map point's room when the run was not won (a defeat or an abandon, as the game; 0.22.0
took it for a defeat only), badges by `ScoreUtility.GetBadges` (none when abandoned or in progress), the dread streak
(v0.115) from the RunEnd, else -1 outside Dread or in a custom run and 0 in Dread (0.22.0 left the field at 0), build
from the tape's header, platform the RunEnd's, else the save's.

What a checkpoint lacks (a tape in progress, or one from a Recorder before 1.12.0): the save is taken at a room's entry
or a fight's end, not at the run's end, so the last floor's deck, relics, HP and gold are as of that save (a card taken
after the last fight's rewards is missing), and floors after it are added from the tape's records. A RunEnd's save is
used as it is, nothing added. Where a `.run` exists that is moot (section 4). The converter's game-free half runs in
`tools/Playback.Check` as `history <tape>` (section 7), for tests; it says which save it used.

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

Co-op re-records (0.24.2, the user, 2026-12-13: 0HMKWXD21573's two seats, each re-recorded twice, were four entries): a
re-record's key 9 is its replay's start, so seats re-recorded apart don't share one. Co-op runs of the same seed,
characters, ascension, player count and players (header key 120's net IDs, compared and never shown, when both tapes
have them) are one entry too, named by the `.run` if one of them has it. A seat with several tapes picks its fullest
(finished first, then the biggest, then the newest). Single-player runs of one seed are never joined: one player can
play a seed twice. The original start time beside the replay's (section 8) would make this exact.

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
3. **Places**: the charm left of the date and seed lines (top right of the page); the chooser by the glyph. 0.24.2,
   the user's windowed look: the charm left of the run's summary line (the victory or defeat quote under the top bar),
   12 px before its drawn text (centred in a wide box), and centred on its lines' height. 0.24.3, the user again:
   right under the character portraits (`%PlayerIconContainer`'s icons, a co-op run's together), centred, 4 px below.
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
- Not checked headless (in `UI-MANUAL-TESTS.md` section A): looks, the charm's place on a real screen (headless it sat
  at x 1422, y 16 of 1920 wide, left of the date's box but over its text: section 8), the chooser beside the game's own floor tooltip,
  a real controller (headless input does not switch the game to controller mode, so the glyph is focused by the
  check), a co-op run with both seats' tapes (no such pair on disk: the route-A co-op re-records each have their own
  start time), a tape in progress.

### 7.1 Exact tape-only pages (Recorder 1.12.0, Playback 0.23.0, 2026-12-13)

- Format: the RunEnd record (kind 23; spec 5.9 says why a record and not a checkpoint point: the final save is no place
  to load and carry on from, so it stays out of the index and out of older readers' seeks). Recorder: `RunEndedPatch`
  writes `__result.run` (the `SerializableRun` `OnEnded` handed to `CreateRunHistoryEntry`) after the run-end Boundary,
  with the dread streak read in its prefix before the game updates the progress save (v0.115). Playback:
  `TapeHistory.Of` takes the last live RunEnd's save as it is (nothing added), else the last checkpoint as before;
  `TapeRunHistory` also takes the RunEnd's dread streak and platform, killed-by for an abandoned run as the game does,
  and the game's RunHistory schema version (the game stamps it as it writes the `.run`).
- Selftest (T0): a tape with a RunEnd is drawn from it (its save untouched, its end, dread streak -1 and platform), a
  RunEnd without the close's claims gives its own result, a tape without one keeps the last checkpoint.
- Headless proof, `--cairn-ui` (two new test actions, `autoslay:SEED` and `historyvs:TEXT`): the game's own AutoSlay
  (compiled into release builds, its command line switched off) plays a saved run from the main menu to its end, so
  the game writes its `.run` and the Recorder records the whole run; a second launch opens Run History and draws the
  run's tape as if it had no `.run`, writes both as the game's JSON (`checks/history-SEED-tape.json`, `-run.json`) and
  compares them field by field.
  - v0.115, env `cn-rh-end`, seed CAIRNRH1 (Defect, A1): a 48-floor victory, 2198 records, `Cairn.Tape.Check` clean, the
    RunEnd #2197. **0 fields differ** from the game's `1797162844.run` (deck, relics, potions, badges, run time, the
    whole map history, dread streak -1). Drawn from the last checkpoint (#2187) instead, as 0.22.0 did, 3 would: the
    last floor's HP, max HP and gold (the save after the final boss has that floor's stats still empty). The first try
    differed only in `schema_version` (0 against 12), now set.
  - v0.114, env `cn-rh-end114`, seed CAIRNRH2 (The Fool, A1): a 48-floor victory, the RunEnd #1580 (no dread streak on
    v0.114). **0 fields differ** from the game's `1797163391.run`; from the last checkpoint (#1570) 3 would, as on v0.115.

### 7.2 The game's own entry on the tape (Recorder 1.13.0, Playback 0.24.0, 2026-12-13)

The user's concern: a `.run` draws whatever the game version or mod set, and a page drawn from the final save did not
match that bar. The final save is a `SerializableRun` read by Playback with no migrations, and its badges are worked out
again by the viewing game's rules and content. A `.run` is a `RunHistory` read through the game's migrations, with its
badges stored. So the RunEnd now holds the `RunHistory` itself (key 11, format spec 5.9), exactly what the game writes
as the `.run`:

- Recorder: a postfix on `SaveManager.SaveRunHistory` keeps the entry the game writes for a run it keeps. For a run it
  doesn't keep (a replay), `RunHistoryCapture` calls the game's own `CreateRunHistoryEntry` on the final save with the
  write skipped (a prefix returns false while it builds) and the run's `History` put back, so nothing goes into the
  game's history folder (R5).
- Playback: `TapeHistory.Of` takes key 11 first; `TapeRunHistory` reads it through `SaveMigrations`, the viewing game's
  registered `RunHistory` migrations run from a `MigrationManager` of Playback's own. The game's `LoadSave` takes only a
  path in its save store and writes `.corrupt` and `.pre-repair` copies there on a bad file, so Playback can't use it
  (R5). A newer version's entry is read with the fields this game knows, as the game's own recovery of a future-version
  file does. 1.12.0's final save and the checkpoint fallback go through the same migrations for `SerializableRun`.
- Headless proof (`--cairn-ui`; new action `migratevs:PATH`, an outside `.run` read by `SaveMigrations` against the
  game's own load of its copy in the history folder):
  - Same version, from the entry: v0.114 (`cn-rhe-114`, CAIRNRH3, Necrobinder) and v0.115 (`cn-rhe-115`, CAIRNRH4):
    **0 fields differ** from each game's `.run`.
  - Across versions: the v0.114 tape and its v0.114 `.run` in the v0.115 env (`cn-rhe-115`, the tape among Playback's
    imports): **0 fields differ** between the tape's page and the game's load of that `.run`. Both are `RunHistory` v12
    (v0.115 added `dread_streak` without a version bump), so no migration ran there.
  - A real migration: a v0.111 `.run` at `RunHistory` v10 (from the old world's `simseek-history` env) in the v0.115
    env: `SaveMigrations` (v10 → v12) and the game's `LoadRunHistory` ("Successfully migrated RunHistory from v10 to
    v12") give **0 differences**.
  - A run the game doesn't keep: 5GA605Z88E8V's v0.115 test tape re-recorded (`cn-rhe-rr2`, `sts2env.ps1 rerecord`): the
    replay ran clean to its defeat, the RunEnd holds the entry the game built, the history folder stayed empty, and the
    tape-only page draws (2 floors, defeat).
  - AutoSlay tapes don't replay: AutoSlay gives its player defensive powers and a Strength ramp-up outside any input
    (CAIRNRH4's re-record diverged at floor 1, "after player turn start"). They're only for end-of-run checks like
    these.
- A content mod removed after its run (`UI-MANUAL-TESTS.md` A18–A22), played by the user on 2026-12-13 in env
  `cn-rh-mods` (v0.114, Downfall 0.1.28): a Hexaghost run (J3JFZA5W9MSR), a defeat on floor 5, with Downfall's
  character, cards (Sear, Float, Kindle, Poltergeist, Nightmare Vision) and a starter relic. **The tape-only page does
  exactly what the game's own `.run` does, with the mod and without it:**
  - Downfall installed, the `.run`: the Hexaghost portrait, "spat on The Hexaghost", 2 relics (1 Ancient, 1 Starter),
    13 cards named (1 Rare, 2 Uncommon, 10 Starter).
  - Downfall removed, the game's own `.run`: it still draws, with placeholders: a red "?" portrait, "Deprecated
    Character" in the quote, a "NOPE" relic, every Downfall card "Deprecated Card" (Volley, a base card, keeps its
    name), and the counts only of what it knows ("1 Ancient", "1 Uncommon"); HP, gold, floors, map, seed and time
    intact. This is the game's behaviour, and the bar.
  - Downfall removed, the `.run` moved out (the page from the tape alone; the log: "1 tape(s), 1 run(s), 0 with a .run
    file"): the same page, placeholder for placeholder.
  - Downfall back, still from the tape alone: the same page as with the `.run`.
  The tape-only page is the game's own entry, read by the game's own code, so it degrades as the game's `.run` does
  and no further. The screenshots also showed the tape charm drawn over the date ("Decen⚇3, 2026"): see section 8.
- Size: the RunEnd adds under 0.5% to a tape either way (`docs/MIGRATION-MEASURES.md`, registry 3.11).

## 7.3 Playback 0.24.2: the summary line, co-op re-records, back to the run

The user's windowed look (2026-12-13): the charm left of the summary line; 0HMKWXD21573 one entry (section 4); leaving
a replay comes back to its run in Run History, with its seat's player picked (`RunHistoryTapes.ReturnAfterReplay`, from
`MainMenuHook` when a replay ended at the main menu: the compendium, then its Run History button, as the player goes).
Import is needed only for a tape from elsewhere: the Recorder's own tapes are listed while it is loaded. Checked in
`cn-rh-2` (v0.114, the cn-rh-1 tapes and fixture `.run`): headless `--cairn-ui=open,expect:4+tape+run,
pick:1797080318,expect:4+seat,expect:summary+box,start:2,quit,expect:1797080318,pick:0QMW,expect:with+its+.run,replay,
quit,expect:0QMW` clean (after each Quit the same run and seat); windowed with `picture`, the charm left of the quote on
ER0ZY92QYFGU, 0HMKWXD21573 and 0QMW9DE588F4's pages.

## 7.4 Playback 0.30.1: back from a replay with the right player picked

The user's windowed look (2026-12-14, env `cn-timing-look`, after replaying the decision-timing test copy
TSTR0QMW9DE5): back in Run History the page had the Ironclad's map, HP and gold, the Ironclad's portrait, but the
Silent's deck, relics and quote; after it every arrow showed "Out of date run history" over that page. Not the test
tape: any replay started from a page other than the one Run History opens on hit it.

The cause: `ReturnAfterReplay` opens Run History (the game draws its first page, here 5GA605Z88E8V, the Silent), shows
the replayed run (`RefreshAndSelectRun`, whose `DisplayRun` queues the first page's player icons for deletion and adds
the new ones), then looks the player's icon up by net ID in the same frame. The page before's icon is still in the tree
until the frame ends, comes first, and in single player has the same ID (1), so it was picked: `SelectPlayer` drew its
player's deck, relics and quote (the game takes them from the icon) over the shown run's map and stats, and kept it as
`_selectedPlayerIcon`. Once freed, the next `DisplayRun`'s first line (`_selectedPlayerIcon.Deselect()`) threw
`ObjectDisposedException`, which `RefreshAndSelectRun` turns into "Out of date run history" with the page left as it was,
for good. Since 0.24.2 (the way back); `PickPlayer` (`seat:N`) had the same lookup.

The fix: `IconOf` takes only a live icon (not queued for deletion) whose player is one of the shown page's own; and
`DisplayRun`'s prefix lets go of a selected icon that is freed or dying, so the page can never stay stuck. Headless:
`--cairn-ui` `quit` now checks the page it comes back to (`PageProblem`: the selected icon live and of the shown run,
no out-of-date sign), `page` checks it anywhere, and `entry:prev|next` loads the next page as the arrows do and checks it.
In `cn-rhstale` (the three tapes of `cn-timing-look`) `open,pick:TSTR,replay,quit,page,entry:prev,page` is clean; the
same build with the fix reverted fails as the user saw (the icon freed, `entry:prev` threw "Cannot access a disposed
object", then the out-of-date sign). Manual cases A28–A29.

The page's 00:44 timer is the test copy's own: TSTR0QMW9DE5 is a stretched copy of a headless re-record of an untimed
tape, whose RunEnd entry has the replay's `run_time` (`DECISION-TIMING.md` section 1), not a bug of this page.

## 8. Follow-ups

- **Exact tape-only pages: done** (2026-12-13, sections 7.1 and 7.2): a RunEnd record (kind 23, format spec 5.9, chosen
  over a checkpoint point there) holding the game's own history entry at game over (the final save in Recorder 1.12.0),
  so a tape with no `.run` draws exactly what the game would have, on other versions through the game's migrations.
  Cairn Recorder 1.13.0 writes it, Playback 0.24.0 reads it. A re-record's entry is the replay's, so its `run_time` is
  still the replay's (the run's time, below).
- **The charm's place: done** (Playback 0.24.1, 2026-12-13). Seen on 2026-12-13 (A18–A22, windowed v0.114): the charm
  was drawn over the date line's text ("Decen⚇3, 2026"). The game's `DateLabel` (a right-aligned `MegaRichTextLabel`)
  is a 172 px box, but "December 13, 2026, 6:42 AM" is 308 px of text, drawn out past the box's left edge (x 1362 to
  1670 of 1920; the box starts at 1498), and the charm was placed by the box (x 1422). Now `Place` puts it 12 px left
  of the drawn text (`TextLeft`: the label's `GetContentWidth()`, and that of any line of the date block the charm's
  height reaches, so a longer seed line pushes it too), each frame, so a longer date or another language moves it with
  the text; the game's nodes are untouched. Headless `--cairn-ui=open` says "charm shown at (1286, 16), (64, 64), date
  box (1498, 32), (172, 32), its text from x 1362"; a windowed launch (`check cn-rh-mods -Windowed -PlaybackArgs
  '--cairn-ui=open,wait:3,picture'`, the new `picture` action) measured the same, and its picture shows the charm
  clear left of the date. Left: the chooser's look in a window.
- **Seats** (the user, 2026-12-13): once one tape can be watched as another seat ("Choose the seat to watch",
  `docs/FEATURE-PARITY.md`), a player's icon picks that seat on the shown tape, as it picks a seat's tape now. When the
  run has several tapes, one per seat, the icon still loads that seat's own tape, not the shown tape as another seat.
- **A tape from a differently modded game** (the user, 2026-12-13): it does not start (done in 0.25.0,
  `playback/CLAUDE.md` "Mod build check"). A tape from another game major.minor (header key 2) or with other gameplay
  mods (header key 3, key 130's `affects_gameplay`) is refused before it starts: the page's charm is dimmed with the
  reason in its tooltip and the status line, and a floor's chooser shows the reason with its buttons disabled. The
  user's choices: major.minor (a patch difference is a log note), every other version refused (no `.cairn` tape from
  before v0.114 exists; a v0.114 tape in v0.115 doesn't start), gameplay mods by version (another build at the same
  version is a log note), no "Replay anyway". Headless proof (`cn-mbc-115`, `cn-mbc-114`, 2026-12-13):
  `--cairn-ui=open,pick:9G3V,expect:Recorded+on+game+v0.114.0,refused,select:1,expect:(disabled),pick:188,replay,quit`
  on v0.115 and `open,pick:VW1V,expect:HextechRunes+0.10.3,refused,select:1,expect:(disabled),pick:9G3V,replay,quit`
  on v0.114 without those mods: both clean. The fail-safe
  patches of section 2 are another thing: they keep Run History the game's own on a game build they don't fit.
- **The run's time: done** (Recorder 1.19.0, Playback 0.29.0, `DECISION-TIMING.md`): a re-record's header key 146 keeps
  the original run's start time and Run History matches on it (`TapeShelf`); a re-record of a timed tape carries the
  original run's `run_time` in its saves and RunEnd (the run timer reads the recorded time during the replay), its own
  in its timing keys. The request was (the user, 2026-12-13): a tape-only page shows the save's `run_time`, which for a re-record is the
  re-recording replay's time, not the original player's. Record both the original time and the replayed time; best
  done in the decision timing pass (`docs/FEATURE-PARITY.md` "Decision timing"). The start time is the same case: a
  re-record's run params key 9 is the replay's start, shared by tapes re-recorded together, so two re-records of one
  seed made together are listed as one run (section 4 takes them as two seats). Keep the original start time beside the
  replay's and match on the original.
- **Route-A re-records' time (2026-12-14, Playback 0.33.0; `DECISION-TIMING.md` section 1 "Route A").** A tape-only page
  of a route-A re-record (Recorder 1.7.0, no RunEnd) takes its time from the last checkpoint's save. For the 33
  re-records of a timed `.spgn` (old Cairn Recorder 0.3.0 on) that save holds the original player's time, because the
  old Playback drove the game's timer from the `.spgn`'s timing while the new Recorder recorded: L865GRZWSP5A's page
  says 42:03 (2523 s; the original's timing sums to 2535 s, the rest played after the last checkpoint), 380's 20:17.
  From 0.33.0 the replay's run timer follows the same saves (headless `--cairn-ui` in env `cn-savetime`: `pagetext:42:03`,
  then `timer:recorded` after a seek, Play, Backs and floor seeks, clean). From 0.36.1 the timer follows
  the saves and the RunEnd on every tape, so it ends at the page's time on a re-record with timing too (`DECISION-TIMING.md`
  section 1 "Two clocks"). **A re-record of an untimed original stays at
  00:00**: the old Cairn Recorder 0.1.0 tapes (UKZK8EKNGQ67, 0HMKWXD21573, 743C77T9VBXN, GF3JAA623YPV and the rest),
  spgn-recorder 0.1.0 and the other producers (Spirebird) recorded no time, and the old Playback froze the timer at
  0:00:00 for them, so every save of the re-record holds 0 and there is no time to show. Its replay keeps the game's
  own clock.
