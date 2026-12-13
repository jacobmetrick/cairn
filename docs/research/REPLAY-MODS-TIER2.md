# Tier 2 resume mods measured against Cairn (2026-12-13)

The resume-from-a-floor mods of [`REPLAY-MODS-TEST-LIST.md`](REPLAY-MODS-TEST-LIST.md) tier 2, the ones the streamers
use (survey: [`REPLAY-MODS-SURVEY.md`](REPLAY-MODS-SURVEY.md)), read (source or decompiled) and run on game
**v0.114.0** in sts2-envs envs `rm-t2-*`, one mod per env beside Cairn (Recorder 1.13.1, Playback 0.25.3, main at
`19cc11e`). None of them replays a run: each lets you start playing again from a floor of a past run. Tier 1 (record
and watch) is in [`REPLAY-MODS-MEASURES.md`](REPLAY-MODS-MEASURES.md).

## Summary

- **All work on v0.114 except the original Retry.** Hindsight 0.3.3 (NaveGreed's), RunItBack 1.1.0 (OnePunMan_'s), Run
  Resumer 1.2.1 (JapaneseExport's) and Run History Plus 1.3.1 load and work. Retry 0.1.2 (Nexus) crashes every new run
  on v0.114; its maintained fork **Retry the Spire 0.8.1** ([Workshop 3813193061](https://steamcommunity.com/sharedfiles/filedetails/?id=3813193061),
  MIT, built here from source) works.
- **Size.** For the same 17-floor run: Cairn's tape 34.0 KB; **Run Resumer 8.1 KB**, the smallest, but it holds only
  the state at each floor's start and needs the game's `.run` history file (30.4 KB) for the map; Retry the Spire
  197 KB; Hindsight and RunItBack 1,077 KB each (17 copies of the game's run save, 48.6–76.8 KB each).
- **Resume time.** Each loads a full saved state through the game's own `LoadRun`, so a resume from a floor costs the
  same as Cairn's seek from the main menu: **0.8–1.1 s** after the first (Cairn 0.87–1.02 s), plus the fades each mod
  plays (Hindsight, RunItBack and Run Resumer fade out and in for 0.8 s each, so 2.3–2.4 s as a player sees it). The
  first resume after start-up took 3.7–4.5 s, with the game's asset preloads.
- **What they can't do.** None of them records a run that the game doesn't save (Cairn's replays, for example), none
  covers co-op except Retry the Spire, and none replays the decisions between floors, so there's no seek inside a floor
  or replay of how you got there. Run Resumer and Retry the Spire are the careful ones: they block the leaderboard and
  keep a practice run out of your history and stats.

**Worth borrowing:** Run Resumer's archive (one Protobuf file per run, Brotli-compressed, with maps, grab bags and other
repeated state pooled and deduplicated across floors) for how small a per-floor state can get: 8.1 KB for 17 floors,
under 0.5 KB a floor. Retry the Spire's file-driven self-test (`user://retry_the_spire_test_target.json`, with a
comparison report of the restored state) as another example of a mod built to be driven without clicking.

## How it was measured

- **The run.** The hand-played run of `REPLAY-MODS-MEASURES.md` ("Hand-played run on v0.114.0": Fool, `5VXK7DT52H1H`,
  17 floors) played again in each env by STS2PGN's script mode (`--sts2pgn-script`), which plays it as a normal saved
  run, so each mod records it as it would a player's (all 247 decisions, same death, in each env).
- **Resume times.** The test-only harness mod (`C:\Users\jacob\Development\replay-mods\harness`, outside this repo)
  calls each mod's own load code by reflection from the main menu, to floors 5, 10, 16 and 5 again, two launches each,
  and times until the game stands in the floor's room. Hindsight and RunItBack: RunItBack's own snapshot loader, then
  the game's Continue path both mods use, without their confirm popup and fades (their saves are byte-identical and
  their load code the same, so one was timed). Run Resumer: its own `LoadFloor` and `LaunchReplayAsync`, fades and
  sandbox included. Retry the Spire: its own self-test entry, `AutoTestHarness.Run`.

## Size (the same 17-floor run)

| What | Size | What's in it |
|---|---:|---|
| **Cairn `.cairn` tape** | **34.0 KB** | Every decision, 324 checksums, a full save for every room: replay and seek anywhere |
| Game `.run` history file | 30.4 KB | The game's run history entry |
| Run Resumer | 8.1 KB (`run_resumer/<start>.rrpb`) | The state at each floor's start, Protobuf, deduplicated across floors, Brotli; the map comes from the `.run` |
| Retry the Spire | 197 KB (`saves/retry_the_spire_snapshots.save`, one file for all runs) | Player state, RNG and map per room; it also records each retry, so it grew to 535 KB after four |
| Hindsight | 1,077 KB (`saves/hindsight/<start>/floor_N.save`, 17 files) | A copy of the game's run save, one per floor (the floor's last save) |
| RunItBack | 1,077 KB (`saves/runitback/<start>/`) | The same bytes as Hindsight |
| Run History Plus | 0 | Not a recorder |

Hindsight keeps the newest 2 runs by default and RunItBack 5 (each prunes when a run is deleted); Run Resumer deletes
an archive whose run isn't in history any more; Retry the Spire keeps everything in its one file.

## Resume from a floor (from the main menu each time)

| Mod | First resume after start-up | Later resumes (floors 10, 16, back to 5) | Exact state? |
|---|---:|---:|---|
| **Cairn** (seek check, `REPLAY-MODS-MEASURES.md`) | 1.72–1.73 s | 0.87–1.02 s | Yes, verified (floor, deck, relics, max HP), and replays on from there |
| Hindsight, RunItBack (load and game Continue path, without their 1.6 s of fades) | 3.73–3.78 s | 0.81–0.86 s | Yes: the game's own save of that floor |
| Run Resumer (its own launch, fades included) | 4.36–4.52 s | 2.34–2.43 s | Yes, from its archive (its own check: none) |
| Retry the Spire (its own self-test entry) | 3.75–3.84 s | 0.88–1.06 s | Yes when it has its snapshot of that run (its comparison report: deck, relics, HP, gold, potions, map all matched); approximate for runs played without it |

All 8 resumes in each env (4 floors, 2 launches) arrived. Cairn's check starts its clock after the game's asset preloads, which these
first resumes include, so the first column isn't comparable; the later ones are.

## How each one works (from the code)

| Mod | Records when | Resume | Saved, counted? | Leaderboard | Co-op | Network |
|---|---|---|---|---|---|---|
| Hindsight | Every single-player `RunSaveManager.SaveRun` (not mid-room) | Click a floor in Run History, confirm; the game's load path | Off by default (`SaveHindsightedRuns`) | Not blocked: a resumed daily run keeps its daily time (code read only) | No | None |
| RunItBack | Same as Hindsight, plus an RNG completeness check; reads Hindsight's folders too | Same as Hindsight; finds the game's lobby method by reflection | Off by default (`SaveReplayedRuns`) | Not blocked (as Hindsight) | No | None; moves old Hindsight snapshots out of Steam Cloud |
| Run Resumer | Same hook, single player, only when the game saves | Right-click a floor in Run History; its own load with fades | Never: forces `shouldSave` off, blocks reload counting | Blocked (`DailyRunUtility.UploadScore`) | No | None; `.zip` export and drag-to-import (archive plus history) |
| Retry the Spire | Its own snapshots per room as you play | A history node or its act-map browser; also rerolls the fight or retries the current room mid-run | Flagged Custom; abandon offers "without saving" | Off them (Custom run) | Yes, host-driven | None |
| Run History Plus | — | — | — | — | — | None; writes its settings file only |

Run History Plus replaces most of the Run History screen's code (its own list, filters, sort, faster rendering): it
skips the game's own `NRunHistory.DisplayRun`, `OnSubmenuOpened`, `CanBeShown`, `RefreshAndSelectRun`, `SelectPlayer`
and others, and rebuilds the run list from the `.run` files itself. Cairn Playback hooks four of those to add its tape
buttons (prefixes and postfixes, which still run), and Run History Plus reuses `NMapPointHistoryEntry` nodes, so a
`_Ready` hook sees only new ones. Checked by hand in env `rm-t2-rhp` (2026-12-13): with Run History Plus loaded, Cairn's Run History buttons show fine.

## Findings

- **Retry 0.1.2 crashes on v0.114.** Its RNG snapshot patch calls `SerializableRunRngSet.Counters`, which the game no
  longer has, so every new run fails at its start. The fork Retry the Spire is the one to use; it must not be loaded
  with the original.
- **Hindsight's and RunItBack's saves are identical** (same 17 files, same bytes): RunItBack is Hindsight with a
  version fix, a reflection shim for the game's lobby method and an RNG check.
- **Cairn's recording of a run that STS2PGN drives doesn't replay.** In all five envs, including the one whose mod
  (Run History Plus) doesn't touch gameplay, the Cairn tape recorded during STS2PGN's script stalls at the first turn
  of floor 2 (6 of 195 decisions, no checksum differs). The hand-played tape of the same run replays clean, so this is
  about recording under STS2PGN's automation, not the tier 2 mods. **Cause, fixed in Cairn Recorder 1.14.0 and
  Playback 0.26.0:** STS2PGN ends each turn by calling the game's `PlayerCmd.EndTurn` directly, with no game action
  running, as the game's own AutoSlay does, instead of the end-turn button's `EndPlayerTurnAction`. That end takes no
  action ID and sends nothing, so Recorder 1.13.1 had nothing to record (34 turn ends missing: 195 decisions for the hand
  tape's 229), and the replay waited at the first turn for an end the tape didn't hold. 1.14.0 records such an end as
  an `end_turn` Aux (format spec 5.7) and Playback 0.26.0 makes the same call. The run re-recorded under STS2PGN with
  them (env `rm-endturn`) replays clean: 229 of 229 decisions, 324 checksums, none differ. Tapes recorded before 1.14.0
  under such a tool stay unreplayable.

## Not covered

- RunItBack on its own target build (v0.111.0) and Hindsight on older builds: both work on v0.114, so not tried.
- A daily run resumed with Hindsight or RunItBack posting a score: from reading the code only.
