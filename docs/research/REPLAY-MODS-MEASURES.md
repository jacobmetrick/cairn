# Tier 1 replay mods measured against Cairn (2026-12-13)

The seven record-and-watch mods of [`REPLAY-MODS-TEST-LIST.md`](REPLAY-MODS-TEST-LIST.md), read (source or decompiled)
and run on game **v0.114.0** in sts2-envs envs `rm-*`, one mod per env beside Cairn, plus two hand-played runs on
v0.111.0 for the three mods that only run there. Cairn is Recorder 1.13.1 and
Playback 0.25.0 (main at `3616b65`). Everything was headless on this PC; times move with the machine.

## Summary

- **Size.** For the same 48-floor run, Cairn's tape is **62.8 KB with all 75 room saves inside**. The others hold
  less and weigh 8–51 times more: Replay2 484 KB, STS2PGN 1,002 KB (gzipped), Spire Replay 战斗回放 1,270 KB,
  neon2nd's SpireReplay 3,187 KB. For reference, the game's own `.run` history file for this run is 89 KB and one
  resumable run save is 47–131 KB.
- **Seek.** Cairn lands on floors 19, 30 and 46 in **0.9–1.8 s from a cold start, every time, verified**. Replay2's
  anchor seek is as fast when it works (0.5–0.6 s once a replay is open, 4.1 s to open), but its replay of this run
  diverged and two of its four seeks never arrived. No other mod could seek on v0.114 (below). On two hand-played
  v0.111.0 runs (section "Hand-played runs on v0.111.0"), **尖塔replay seeks inside an open replay in 0.31–0.38 s**,
  as fast as Cairn's own seek inside a replay (a 0.20 s median load, 0.30 s to the target; the 0.9–1.0 s first
  compared here was Cairn's seek from the main menu: `JIANTA-REPLAY-TECHNIQUES.md`), though its first open takes 3.6 s and its Back one action (0.16 s) is
  slower than Cairn's in-fight Back (34 ms median). Spire Replay 战斗回放 enters a room in 1.2–1.5 s (4.4–4.8 s the
  first time) but its own checker verified none of its replays; RunReplays loads a floor's save in 0.6–4.2 s.
- **Builds.** Most of these mods only half-work on current builds: 尖塔replay switches itself off on anything but
  three exact builds (v0.107.1, v0.111.0, beta v0.113.0); Spire Replay 战斗回放 records on v0.114 but its replay code
  fails to compile there ("Bad IL format"); RunReplays binds to a game method whose signature changed in v0.113.1.
  Cairn builds per game version and was clean on every run here.
- **Gameplay side effects.** RunReplays **changes the game**: with it loaded, 806 of 821 checksums of the reference run
  differed (it unlocks everything on every run). neon2nd's SpireReplay rewrites its whole JSON file at every event:
  the replay of this run took 45–47 s with it recording, against 25 s without it.
- **Privacy.** Replay2's Share uploads the whole recording (every room save, the player's NetId, progress stats) to a
  public paste site when the user clicks Share; STS2PGN asks at each run's end whether to upload it to alphaspire.dev
  (or uploads with no prompt if its config or a stored `always` says so). The rest make no network calls except
  RunReplays' "stream fight" download.

**Worth borrowing** (beyond the survey's list): Replay2's and 尖塔replay's in-memory save sandbox during playback (a
mock `SaveManager` store, write guards on progress, history, stats and achievements); 尖塔replay's instant Back from
in-memory snapshots taken during playback; a per-input state fingerprint covering all RNG streams (neon2nd's
SpireReplay); test hooks that drive a mod without clicking (STS2PGN's `--sts2pgn-script` launch argument, RunReplays'
and Spire Rewind's file command channels, Spire Replay 战斗回放's `replay run N ROOM` console command); a storage-folder
override by environment variable (Replay2's `REPLAY2_RUNS`).

## How it was measured

- **One run for every mod:** `7X40QM2N7HKV` (Regent, 48 floors, v0.114.0), the route-A reference tape in
  `tapes\rra20`. Cairn Playback replayed it headless (`sts2env.ps1 check … --cairn-check-any-build`, since a survey mod
  in the env would otherwise fail Cairn's mod build check) while the survey mod recorded. A replay is an unsaved run
  that starts from the tape's floor-1 checkpoint, so mods that only record at game saves record little (table below).
- **Seeks:** Cairn's own `--cairn-check-seek=19,30,46`, three launches. For the others, a test-only harness mod
  (`C:\Users\jacob\Development\replay-mods\harness`, outside this repo) calls the mod's own load and seek methods by
  reflection and logs the time until the game stands on the target floor with the mod idle.
- **Code:** each mod read from its source or decompiled with ilspycmd into
  `C:\Users\jacob\Development\replay-mods\decompiled\` (not committed).

## Size of what each one saves (the same 48-floor run)

| What | Size | What's in it | Seek from it |
|---|---:|---|---|
| **Cairn `.cairn` tape** | **62.8 KB** | Every decision, 821 checksums, 75 full room saves (6.56 MB of saves before compression) | Any room, any decision |
| Game `.run` history file | 89.2 KB | The game's run history entry (`7X40QM2N7HKV.run`) | No replay |
| Game resumable run save | 47 KB at the start, 81 KB at floor 19, 101 KB at floor 30, 129 KB at floor 46, 131 KB at the end | One point in the run | Resume only |
| 塔2回放 Replay2 | 484 KB | One JSON: the game's native action packets as base64 plus a full run save per map room | Any time point (load the nearest room save, fast-forward) |
| STS2PGN | 1,002 KB (`.sts2pgn.gz`) + 1 KB meta | Text decisions plus state observations and deltas | None (always from floor 0) |
| Spire Replay 战斗回放 | 1,270 KB (`.srr`) | The game's packet format: events, full combat states for checksums, a run save per room | A room, a turn |
| SpireReplay (neon2nd) | 3,187 KB (24 files) | `run.json` 2,062 KB plus one JSON per fight 1,125 KB | None stored: re-plays a fresh same-seed run |
| RunReplays | 0 (no replay written) | Its log recorded decisions but no card plays, and the floor files were never written | — |
| Spire Rewind | 6.5 KB (`choices.json` only) | Checkpoints need a saved run, which a replay isn't | — |
| 尖塔replay | not measurable | Inert on v0.114 (build gate) | — |

## Recording a run another mod drives

| Mod | Recorded Cairn's replay? | Why |
|---|---|---|
| Replay2 | Yes | Starts at `RunManager.Launch` for any single-player run; room saves come from `ToSave`, not disk |
| neon2nd SpireReplay | Yes | Single-player check only |
| Spire Replay 战斗回放 | Yes | Hooks at synchronizer level; skips only multiplayer and its own replays |
| STS2PGN | Yes, with `record_partial_runs` on | A run started from a save counts as a resume |
| RunReplays | Partly | Records at `RunManager.ToSave`, but card plays only through the hand UI, and the per-floor save copy needs a written run save |
| Spire Rewind | Choices only | Checkpoints hook the game's save write |
| 尖塔replay | No | Inert on v0.114 |

Cairn's replay stayed clean beside every mod except RunReplays (806 of 821 checksums differ, its unlock-all patch).

## Seek and replay times

| Mod | Open a replay | Seek to floor 19 | 30 | 46 | Back to 19 | Notes |
|---|---:|---:|---:|---:|---:|---|
| **Cairn** (cold start to each floor; 3 launches) | — | 1.27–1.77 s | 0.89–1.02 s | 0.88–0.95 s | (Back: MIGRATION-MEASURES) | Landing checked (floor, deck, relics, max HP); all clean |
| Replay2 (seeks inside an open replay) | 4.1 s | 0.61 s | did not arrive in 180 s | did not arrive (stopped at floor 35) | 0.50 s | Its replay diverged from its own recording (native checksums differ from entry #633; 100 mismatches), so playback stalled after the seek; it also hit an error loading settings while sandboxing saves |
| Spire Replay 战斗回放 | — | fails | fails | fails | — | `RunPlayer.PlayFrom` throws "Bad IL format" on v0.114 |
| STS2PGN (whole run, launch argument) | — | — | — | — | — | Refused at record 2: a fresh seeded run doesn't offer the recorded Neow option (the recording started from Cairn's checkpoint with the tape's unlocks) |
| neon2nd SpireReplay | — | — | — | — | — | No seek: replays a hand-started same-seed run forward at normal speed, 250 ms per step |
| RunReplays, Spire Rewind, 尖塔replay | — | — | — | — | — | Nothing to replay on v0.114 from this run |

Cairn replays the whole 48-floor run (657 decisions) in 25 s headless once the machine is warm (48 s on the first,
cold launch). With neon2nd's SpireReplay recording it took 45–47 s (two warm launches); the single launches beside the
other mods (28–51 s) are within launch-to-launch noise.

## Hand-played runs on v0.111.0

The three mods that need v0.111.0, each recording a run the user played by hand (Standard, single player, one Save &
Quit and Continue each). Cairn doesn't build for v0.111, so these runs have no Cairn tape; per floor, Cairn's
reference run is 62.8 KB / 48 floors = **1.3 KB a floor**.

| Env | Run | Mods recording |
|---|---|---|
| `rm-play111-a` | Defect, `SYMXBW3YFNXA`, 15 floors, died to an elite on floor 15 | 尖塔replay 1.5.0 (it loaded its v1.4.0 code for this build), RunReplays 0.3.1 |
| `rm-play111-b` | Defect, `G8JBD4KT0KD1`, 19 floors (Act 1 and two floors of Act 2), died | Spire Replay 战斗回放 0.9.1 |

**Size.**

| What | Run 1 (15 floors) | Run 2 (19 floors) | Per floor |
|---|---:|---:|---:|
| Game `.run` history file | 31.9 KB | 33.8 KB | about 2 KB |
| Game run save (RunReplays' per-floor copies) | 50 KB at floor 1 to 79 KB at floor 15 | | — |
| 尖塔replay (`.spire-replay.json.gz`) | 226 KB | | 15 KB |
| RunReplays (16 floor folders: a cumulative command log plus a copy of the run save each) | 1,102 KB | | 69 KB |
| Spire Replay 战斗回放 (`.srr`) | | 469 KB | 25 KB |

**Seek and Back** (headless, the harness or RunReplays' bot channel; three launches for 尖塔replay and Spire Replay
战斗回放, one for RunReplays):

| Mod | First seek after start-up | Later seeks | Back one action | How it seeks |
|---|---:|---:|---:|---|
| 尖塔replay (whole-run replay) | 3.59–3.66 s (start the replay at floor 5) | 0.31–0.38 s (floors 10, 14, back to 5, inside the open replay) | 0.16 s | Room checkpoint, fast-forward; Back from in-memory snapshots |
| Spire Replay 战斗回放 (`JumpToNode`, from the main menu each time) | 4.37–4.79 s (floor 5) | 1.18–1.52 s (floors 10, 15) | — | The room's stored save |
| RunReplays (`LoadFloor`, from the main menu each time) | 4.2 s (floor 5) | 0.6–3.6 s (floors 10, 14, 5) | — | The floor's copied run save; no replay |
| Cairn (v0.114 reference run, from its seek check) | 1.27–1.77 s | 0.88–1.02 s | 34 ms median inside a fight (MIGRATION-MEASURES) | Room checkpoint in the tape |

Cairn's seek check and the harness time slightly different things (Cairn: from the request to the game paused at the
target, with a landing check; the harness: from the call to the first frame the mod reports ready on the target floor).

**Findings from these runs.**

- **RunReplays forgets its log at a Save & Quit.** Its command buffer lives in memory: the floors written after the
  Continue (from floor 4) start a new log, and two floor files (4 and 8) were empty when the run ended. Its replay from
  the start of this run can't cover the floors before the Continue.
- **RunReplays rewrites a floor's log when the floor is loaded.** Each `LoadFloor` (its own "Load" mode) wrote that
  floor's files again with an empty log; the four floors the test loaded (1, 5, 10, 14) lost their recorded commands,
  and a following `Replay SEED:floor_10` found 0 commands and sat at the first event. (The test's doing, but any player
  using Load would hit it.)
- **尖塔replay's kept route was cut short by the test, not by the player.** Its default "kept route" is the newest
  segment's branch, and the run's last four segments (reloads at floors 4, 9, 13 and 4, with no inputs) were written
  after the run ended, most likely by the RunReplays `LoadFloor` test in the same env. So the kept route showed only
  floors 0–4, and floors 5–14 appear only with "show all attempts" on; the seeks above use that switch. The run itself
  had two reloads in play (the floor-3 shop and the floor-7 elite). See
  [`JIANTA-REPLAY-TECHNIQUES.md`](JIANTA-REPLAY-TECHNIQUES.md).
- **Spire Replay 战斗回放's checker verified nothing.** In four of five room replays it compared no checkpoints ("this
  replay matched no checkpoint"); in the one room it played to the end it reported 27 checkpoints that the recording
  doesn't have ("the replay has drifted").
- **尖塔replay's in-replay seek is the one to study.** 0.3 s to another room inside an open replay. (Read since,
  in `JIANTA-REPLAY-TECHNIQUES.md`: it matches Cairn's own in-place load, 0.2 s; "three times" compared it with
  Cairn's seek from the main menu.) Worth reading how it reuses the loaded run between rooms (`NativeReplayPlayer.SeekFull`,
  `SwitchFullCore`, payload v1.4.0 in `replay-mods\decompiled\SpireReplay-sakuya\payload-Previous`).

## How each one works (from the code)

| Mod | Records | Seek | Back | Take over | Co-op | Divergence check | Network |
|---|---|---|---|---|---|---|---|
| **Cairn** | Decisions, checksums, room saves, mod state | Load a room save, replay to the decision | Yes, any room | Planned | Yes, every seat | Checksums and anchors, every player, stops and reports | None |
| Replay2 | Native action packets, UI decisions, room saves; keeps save-scum branches | Nearest room save, then fast-forward at 12× | ±5 s, timeline | No | No | Native checksums; resyncs at the next room | Share/Import on click (public paste sites) |
| 尖塔replay | Per-action state frames, native combat clips, room checkpoints; save-load attempt tree; Undo And Restart's undo (named adapter) | Room checkpoint, then fast-forward at 8× | One action, instant (in-memory snapshots) | No | Records each seat; teammate view overlay | No | None |
| Spire Replay 战斗回放 | Native events, full combat states, room saves, console commands | Room save; forward in place by fast mode | Rebuilds the room | No | No | Native checksums against stored states; counts, doesn't stop | None |
| SpireReplay (neon2nd) | Fight inputs with a state fingerprint, whole-run route | Fast-forward a fresh same-seed run | Save-and-quit | Yes: any manual input stops the replay | Fight replay, host-driven | Fingerprint per input; stops | None |
| STS2PGN | Decisions, offers, state observations and deltas | None | No | `handoff` | No | Checks each decision against what's offered; stops | Upload prompt at run end (alphaspire.dev) |
| RunReplays | Text commands per floor, a copy of the run save per floor | Load a floor's save, replay the rest | No | Load mode | No | Pre-state summary per command; logs | "Stream fight" download |
| Spire Rewind | Game save copies, native `.mcr`, choices | Load a checkpoint (room boundaries only) | Rewind to a checkpoint | It's your run | No | No (refuses mismatched checkpoints) | None |

## Not covered, and what it would take

- **The v0.114 hand-played run** (env `rm-play114`, not played yet): Cairn, Replay2, STS2PGN, neon2nd's SpireReplay
  and Spire Rewind record the same saved run. Then Spire Rewind's restore (its test command channel,
  `SPIRE_REWIND_TEST_MODE=1`), STS2PGN's whole replay (`--sts2pgn-script`), Replay2's seeks on a run Cairn didn't
  drive, and Cairn's tape of the same run.
- **RunReplays' replay** of a whole run (its "Replay to floor N"): this run's log was cut at the Save & Quit and then
  by the floor-load test; it needs a run with no Save & Quit, timed with `Replay SEED:floor_N` before any `LoadFloor`.
- Co-op was not compared (only 尖塔replay and neon2nd's SpireReplay claim it).
