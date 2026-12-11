# Scenario inventory: what the old world can replay, and how each run gets to `.cairn`

Design section 12.2 asks for one list of scenarios before re-recording: each with its source tape, game build, mods,
mode and what it exercises. This is that list, made on 2026-12-11. The rows are in
[`scenario-inventory.tsv`](scenario-inventory.tsv) (one row per distinct tape); this page is the summary and the
decisions the rows lead to. The old world's measures on the same scenarios are in
[`MIGRATION-MEASURES.md`](MIGRATION-MEASURES.md).

## How it was made

1. Every tape the old world keeps was copied into this repository's git-ignored `tapes/` (nothing was read in place):
   `cairn-tapes\recorder` (57) and `cairn-tapes\spirebird` (70); sts2-envs `regression\tapes` (every set, the sweep
   inputs included), `played-tapes`, `smoke-tapes` and `synthetic-tapes`; cairn-old-spgn `playback\tapes` and
   `recorder\tapes` (the unit tests' tapes and Spire Codex journals). 501 files.
2. Files with the same bytes are one tape (SHA-256): **224 distinct tapes** (175 `.spgn`, 49 Spire Codex `.jsonl`).
   The `sources` column lists every place a tape is kept.
3. Each tape's header was read with the old world's `spgn-info` (cairn-old-spgn `c32aeabb`): seed, build, recorder,
   characters, players, mode, modifiers, mods, result, floor, record kinds. Mode numbers are named per build (v0.111:
   standard, daily, custom; v0.113 and later: standard, daily, dread, blitz). The `mods` column leaves out the
   recording and replay tools themselves (Cairn, SPGN, Spirebird, Spire Codex, BaseLib).
4. Each tape was joined with sts2-envs `regression\manifest.json` (its `covers` tags say what the tape exercises; tags
   that only say a sweep used it are left out) and with the result of the old world's last full regression,
   **solomon run [48712105161](https://github.com/jacobmetrick/sts2-envs/actions/runs/48712105161)** (cairn
   `1031f1b`, 2026-12-11, Linux, each tape on its own game build: 225 replays, one per seat). Tapes the manifest does
   not replay were checked once with the frozen old Playback (0.9.119, cairn-old-spgn `c32aeabb`) on Windows, game
   v0.114.0, headless and muted, in sts2-envs envs `mm-extra`, `mm-extra-hex` and `mm-extra-aa` (Workshop mods
   installed with sts2-envs `tools\Add-WorkshopMods.ps1`). So were the two manifest tapes that came out worse in the
   solomon run: the synthetic `9LJM…T213640Z` (it differs here too) and the Auto-Anthonyology tape `9CA8…` (clean here,
   after one stalled launch was rerun; the `note` column keeps solomon's Linux result). Where this check ran, its
   result is the one in `old_replay`.

The scripts that made the table (`inventory.py`, and the seek and Back parsers for the measures) are in
[`tools/migration-measures/`](../tools/migration-measures/); its `measures.ps1` regenerates this page's generated tables
(and, with `-Inventory`, the TSV itself from the tapes).

## Columns of `scenario-inventory.tsv`

| Column | What it is |
|---|---|
| `sha256` | First 16 hex of the file's SHA-256: the tape's identity here |
| `file`, `sources`, `copies` | The first copy's file name, every place a copy is kept, how many copies |
| `seed`, `build`, `recorder` | From the header (`recorder`: the producer and its version; `spire-codex vN` for journals) |
| `characters`, `players`, `mode`, `ascension`, `modifiers`, `mods` | The run's setup |
| `result`, `floor`, `records`, `sessions`, `crc`, `bytes`, `dumps`, `kinds` | The tape: its result, last floor, size, checksum records carrying the full combat state (0: a lean tape), record kinds |
| `tags` | Read from the tape: `co-op`, `mods`, `resume` (more than one session), `shop`, `rest`, `console`, `net-messages`, `mod-choice`, `branch` |
| `manifest_ids`, `covers`, `old_expect` | The regression manifest's entries for the tape, their coverage tags and expected results |
| `old_replay` | What the old Playback did with it: solomon 48712105161, or this inventory's own check (see above). One value per distinct result over the seats |
| `note` | Anything the header read or the checks left to say |
| `route` | How the run gets to `.cairn` (below) |

## Routes to `.cairn`

The design's plan (12.2): an env runs the old Playback on the old tape with the new Recorder beside it, so the game
re-records the run as `.cairn`; runs the old Playback cannot replay clean are played again by hand or scripted, and
listed. Each distinct tape falls in one route:

<!-- generated: ROUTES_TABLE -->
| Route | What | Tapes |
|---|---|---:|
| **A** | Dual-run re-record on v0.114.0 (old Playback clean) | 69 |
| **B** | v0.114.0, old Playback not clean: play again or script, and list | 10 |
| **C** | v0.111.0 / v0.113.1, old Playback clean on its own build: old-world coverage only for now; its loader cases re-played on v0.114.0 (decided below) | 89 |
| **D** | v0.111.0 / v0.113.1, old Playback not clean: list | 15 |
| **J** | Spire Codex journal of a run that also has a tape | 41 |
| | **All distinct tapes** | **224** |
<!-- /generated: ROUTES_TABLE -->

**A** is the bulk of the work and needs nothing new beyond the new Recorder recording during a replay. **B** and **D**
are the scenarios the old world could not replay either; they stay listed (the gate in 12.1 asks the new world to
match the old one, not to replay what neither can). **C** is the one decision this inventory raises (below). **J**
rows are not separate scenarios: each is a Spire Codex journal of a run that has a tape of its own (the old Playback's
journal-reading unit tests and the codex co-op checks use them). They are listed so nothing kept is left out; the
design's imports (section 10) cover Spirebird tapes only.

## What the scenarios exercise

Counted over the 183 scenarios (A, B, C, D; the 41 J journals left out), from the tapes themselves and the manifest's
tags:

<!-- generated: INV_COVERAGE_TABLE -->
| What | v0.114.0 | v0.113.1 | v0.111.0 |
|---|---:|---:|---:|
| Scenarios (distinct tapes) | 79 | 33 | 71 |
| Runs (distinct seeds) | 53 | 33 | 68 |
| Co-op (one tape per seat) | 29 | 0 | 0 |
| Gameplay mods (Workshop) | 16 | 0 | 10 |
| Mod pick screens (kind 16) | 3 | 0 | 0 |
| Mod-state digests | 3 | 0 | 0 |
| Co-op mod net messages | 2 | 0 | 0 |
| Act transitions | 27 | 27 | 59 |
| Vintage / Midas / Hoarder | 5 | 3 | 9 |
| Cancelled actions (E18) | 1 | 0 | 0 |
| Mid-run hand-off | 1 | 0 | 0 |
| Console commands | 12 | 0 | 0 |
| Resumes (more than one session) | 29 | 11 | 26 |
| Mode: standard | 65 | 21 | 8 |
| Mode: custom (v0.111 numbering) | 0 | 0 | 41 |
| Mode: daily | 1 | 5 | 22 |
| Mode: blitz | 4 | 7 | 0 |
| Mode: dread | 1 | 0 | 0 |
| Base-game modifiers | 29 | 21 | 63 |
| Victories | 18 | 20 | 52 |
| Take over / branch | 4 | 0 | 0 |
| Combat-loader cases (manifest `loader-*` tags) | 11 | 3 | 17 |
| First-run popups / fresh or locked profile | 3 | 1 | 0 |
| Attention / offers | 13 | 0 | 0 |
| Shops | 39 | 23 | 62 |

Characters on v0.114.0 (scenarios with that character in the party): SILENT 29, IRONCLAD 15, FOOL 15, NECROBINDER 11, DEFECT 9, REGENT 9, HERMIT-HERMIT 4, GUARDIAN-GUARDIAN 2, WATCHER 1, WATCHER-WATCHER 1.
<!-- /generated: INV_COVERAGE_TABLE -->

## The tapes the old world could not replay (B and D)

<!-- generated: NOT_CLEAN_TABLE -->
| Route | Tape | Build | Old result | Why (regression manifest) |
|---|---|---|---|---|
| B | `0HMKWXD21573_host_spirebird.spgn` | v0.114.0 | refused - | This co-op tape was not written by Cairn Recorder. Other recorders do not record teammates' rewards, purchases and event choices, so their co-op tapes… |
| B | `0HMKWXD21573_joiner_spirebird.spgn` | v0.114.0 | refused - | This co-op tape was not written by Cairn Recorder. Other recorders do not record teammates' rewards, purchases and event choices, so their co-op tapes… |
| B | `38CBQLMJ31XH_20261127T043013Z_victory.spgn` | v0.114.0 | refused - | This co-op tape does not say which player recorded it (no per-player states), so it cannot be replayed. |
| B | `9LJM56441HVB_20261209T213640Z_defeat.spgn` | v0.114.0 | 1-divergences 31/31 | Expected clean (manifest, accepted 2026-12-09 with Playback 0.9.107); now differs at record #50 (a state checksum after a player turn start) on Linux (solomon) and Windows (this check) alike. A scripted run: make it again by script |
| B | `BC4CTTQ7JP0D_20261204T033750Z_abandoned.spgn` | v0.114.0 | 1-divergences 2/22 | This inventory's check (with ARAM: Mayhem 0.10.3 loaded): the mod's rune selection screen waits for a choice the tape does not record. An early Cairn Recorder tape (`e13-live`, mod-state prototype) |
| B | `MTL5GLDY9GEF_20261125T233624Z_defeat.spgn` | v0.114.0 | refused - | This co-op tape does not say which player recorded it (no per-player states), so it cannot be replayed. |
| B | `ULVJWWA3VLAL_20261127T233450Z_victory.spgn` | v0.114.0 | 5-divergences 57/2266; 5-divergences 57/2289; 5-divergences 57/2305 | record #16 (step 10) state checksum: after Exiting event room EVENT.NEOW the game's state differs from the recording (checksum 3407070962, recorded 20… |
| B | `VNGF00HFLNW3_20261204T032656Z_abandoned.spgn` | v0.114.0 | 1-divergences 2/25 | This inventory's check (with ARAM: Mayhem 0.10.3 loaded): the mod's rune selection screen waits for a choice the tape does not record. An early Cairn Recorder tape (`e13-live`, mod-state prototype) |
| B | `spirebird.spgn` | v0.114.0 | refused - | This co-op tape was not written by Cairn Recorder. Other recorders do not record teammates' rewards, purchases and event choices, so their co-op tapes… |
| B | `spirebird.spgn` | v0.114.0 | refused - | This co-op tape was not written by Cairn Recorder. Other recorders do not record teammates' rewards, purchases and event choices, so their co-op tapes… |
| D | `0WNU9HPX4TJ8_20261031T040343Z_victory.spgn` | v0.111.0 | refused - | This game has no modifier MODIFIER.NEOW_STARTER_CHOICE. Modded modifiers need their mod loaded at the recorded version. |
| D | `1C95S17ZVDK7_20261031T203733Z_abandoned.spgn` | v0.111.0 | refused - | This game has no modifier MODIFIER.CARD_SWARM. Modded modifiers need their mod loaded at the recorded version. |
| D | `2MNC4JFKTHRY_20261031T151537Z_victory.spgn` | v0.111.0 | refused - | This game has no modifier MODIFIER.NEOW_STARTER_CHOICE. Modded modifiers need their mod loaded at the recorded version. |
| D | `3Y1JJ59BFHV1_20261008T025313Z_victory.spgn` | v0.111.0 | 16-divergences 0/614 | record #2 (step 0) RunStart floor 11: run RNG Shuffle counter 0, recorded 192 |
| D | `4G6M8BT3DCU2_20261031T110050Z_victory.spgn` | v0.111.0 | refused - | This game has no modifier MODIFIER.NEOW_STARTER_CHOICE. Modded modifiers need their mod loaded at the recorded version. |
| D | `5LP9WFZGF3RV_20261031T202926Z_victory.spgn` | v0.111.0 | refused - | This game has no modifier MODIFIER.RICH_LOOT. Modded modifiers need their mod loaded at the recorded version. |
| D | `A7FR1Q1XQLCB_20261031T212951Z_victory.spgn` | v0.111.0 | refused - | This game has no modifier MODIFIER.SPECIALIZED_PICK_ANY. Modded modifiers need their mod loaded at the recorded version. |
| D | `LFU6Q29E0MQR_20261021T023441Z_victory.spgn` | v0.111.0 | 27-divergences 1/572 | record #2 (step 0) RunStart floor 17: run RNG Shuffle counter 0, recorded 334 |
| D | `LND1ENVLW35P_20261028T032319Z_victory.spgn` | v0.111.0 | 1-divergences 1127/1127 | record #2043 (step 836) state checksum: after finished action execution PlayCardAction card: CARD.OVERCLOCK index: 0 targetid: the game's state differ… |
| D | `QCHJARFTP3K3_20261031T203548Z_abandoned.spgn` | v0.111.0 | refused - | This game has no modifier MODIFIER.RICH_LOOT. Modded modifiers need their mod loaded at the recorded version. |
| D | `REWZXLEPV5VT_20261031T204140Z_abandoned.spgn` | v0.111.0 | refused - | This game has no modifier MODIFIER.CARD_SWARM. Modded modifiers need their mod loaded at the recorded version. |
| D | `TM5BGJYGSK9W_20261009T014152Z_victory.spgn` | v0.111.0 | 33-divergences 1/48 | record #2 (step 0) RunStart floor 46: run RNG Shuffle counter 0, recorded 650 |
| D | `V9MRG305JUHA_20261101T024451Z_victory.spgn` | v0.111.0 | 1-divergences 784/784 | record #7 (step 2) state checksum: after Exiting event room EVENT.NEOW the game's state differs from the recording (checksum 2392050175, recorded 1761… |
| D | `ZS9AUA98C73V_20261031T050304Z_victory.spgn` | v0.111.0 | refused - | This game has no modifier MODIFIER.NEOW_STARTER_CHOICE. Modded modifiers need their mod loaded at the recorded version. |
| D | `1AXWQUHUDX2Z_20261118T040816Z_abandoned.spgn` | v0.113.1 | 3-divergences 20/22 | record #70 (step 20) RoomExit floor 2: 2 relics, recorded 3 |
<!-- /generated: NOT_CLEAN_TABLE -->

## Decided: the v0.111.0 and v0.113.1 scenarios (route C)

**The user, 2026-12-11: option 1 with 3 for the loader cases, for now.** The 89 stay old-world coverage only; the
combat-loader cases (The Hunt, Shuriken, Charge, Armaments, Phantom Blades) are re-played on v0.114.0. Supporting the
old builds in the new mods (option 2) is wanted later, not as a first priority (design section 13, "Later").

The choice as it was put:

89 scenarios (57 on v0.111.0, 32 on v0.113.1) replay clean in the old world, but only on their own game build. The
new world targets v0.114.0 first (decided 2026-12-10), so a dual-run re-record of them needs the new Recorder (and the
new Playback, to check the result) built for those builds too, as the old mods were. Three ways, cheapest first:

1. **Keep them as old-world coverage only.** The old lane's frozen baseline keeps replaying them; the new world's gate
   (12.1) counts only v0.114.0 and later scenarios. Most of what they exercise (characters, acts, custom and daily
   modifiers, resumes, the Vintage / Midas / Hoarder modifiers) is also in the v0.114.0 set, but not all: the
   combat-loader cases of `loader-v0111` (The Hunt, Shuriken, Charge, Armaments, Phantom Blades) are on v0.111.0 only,
   and so is nearly all of the Spirebird corpus (70 single-player tapes; its 4 v0.114.0 tapes are co-op ones the old
   Playback refuses).
2. **Re-record them on their own builds** once the new Recorder builds for v0.111 and v0.113 (the old mods did, with
   `GameVersions.props`). This keeps the gate over every scenario, at the cost of two more game targets for the new mods.
3. **Re-play the few that matter on v0.114.0** (the loader cases above) by hand or as scripted runs, and leave the rest
   as in 1.

This inventory does not choose; the recommendation is **1, with 3 for the loader cases**: the new world's Back inside
a fight comes from in-memory copies, not from the old combat loader (design 11.4), so those cases matter as game
situations to replay, not as loader tests.

## Notes

- Co-op runs have one tape per seat (`_host` / `_joiner`) and the old Playback replays each from every seat; a dual-run
  re-record of a co-op run needs both seats' games, as the co-op replay does.
- Tapes recorded with Workshop mods need those mods in the env at the recorded version (sts2-envs
  `mod-builds\workshop`): Downfall 0.1.28, ARAM: Mayhem (HextechRunes) 0.10.3 and its pack, Acts from the Past with Act
  Toggler 2, two Watcher mods (never both in one env), Auto-Anthonyology. ARAM: Mayhem posts run results unless its
  telemetry is switched off in the env (sts2-envs `mod-builds\workshop\README-workshop.txt`).
- The branched and take-over tapes (`L865…_abandoned`, `N01X…_abandoned`, `U06H…`, `188_…_abandoned`) are runs of
  their own: each is re-recorded as its own `.cairn`, and the branch link between them is a `.cairn` header matter for
  the format.
- Synthetic tapes (`synthetic-tapes`) come from scripted console runs (`run1-*.commands.txt`); they can be made again
  by script in the new world instead of re-recorded.
