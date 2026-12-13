# Replay mods to download and test against Cairn (2026-12-13)

A shopping list for the user, from [`REPLAY-MODS-SURVEY.md`](REPLAY-MODS-SURVEY.md): which mods to get, where, which
game build each wants, whether its source is public (read that instead of decompiling), and what to measure. Nothing
here has been downloaded yet.

## Ground rules

- **Not into the real game.** Workshop subscriptions load into the real game on every launch. Either subscribe, copy
  the item's folder out of `steamapps\workshop\content\2868840\<id>\` into a test env's `mods` folder and unsubscribe,
  or fetch it with SteamCMD (`workshop_download_item 2868840 <id>`, signed in with an account that owns the game).
  Test in sts2-envs envs (`sts2env.ps1 new …`) on the builds in `sts2-envs\builds` (v0.111.0, v0.113.1, v0.114.0,
  v0.115.0); several mods target older builds, so the column "Game" says which env each needs.
- **One mod per env**, plus its dependency (BaseLib from the env template). Many of these patch the same screens (Run
  History, the pause menu) and would collide.
- **Source over decompiling.** Where a repository exists, read it (the licence is noted). For the rest, ILSpy on the
  mod's DLL is for learning how it works only: nothing decompiled goes into Cairn's code, and none of it is committed
  (keep it in a git-ignored folder, like `tapes/`).
- Their recordings are the user's data like tapes: keep them in the git-ignored `tapes/` area, never commit them.

## Downloaded (2026-12-13)

The 14 Workshop items were fetched with SteamCMD (signed in as the user; anonymous is refused for this game) into
`C:\steamcmd\steamapps\workshop\content\2868840\<id>\`, outside the game. The Nexus and GitHub items are not fetched.
Versions and builds from each mod's own manifest:

| Workshop ID | Mod | Manifest `id` | Version | `min_game_version` | Depends on | Size |
|---|---|---|---|---|---|---:|
| 3759973128 | RunReplays | RunReplays | v0.3.1 | 0.111.0 | BaseLib | 2,520 KB |
| 3828873686 | 尖塔replay | **SpireReplay** | 1.5.0 | 0.0.0 | — | 1,457 KB |
| 3810215562 | Spire Replay 战斗回放 | **SpireReplay** | 0.9.1 | 0.111.0 | — | 397 KB |
| 3846125849 | Replay2 | Replay2 | 0.1.2 | 0.111.1 | — | 181 KB |
| 3808292019 | SpireReplay (neon2nd) | **SpireReplay** | v0.12.4 | 0.113.0 | — | 1,991 KB |
| 3790144369 | STS2PGN | STS2_PGN | 0.21.5 | — | — | 550 KB |
| 3836024192 | Spire Rewind | SpireRewind | 0.1.0 | 0.107.1 | — | 281 KB |
| 3842331292 | Run Resumer | RunResumer | 1.2.1 | v0.113.1 | — (ships Google.Protobuf) | 740 KB |
| 3809827454 | RunItBack (v0.111 fix) | RunItBack | v1.1.0 | 0.111.0 | BaseLib | 104 KB |
| 3843926787 | Run History Plus | RunHistoryPlus | 1.3.1 | — | — | 205 KB |
| 3747557762 | Rewind 皮皮倒带 | Rewind | 0.26.21 | — | — | 881 KB |
| 3747517414 | Undo And Restart | UndoAndRestart | 0.115.0.3 | 0.111.0 | — | 587 KB |
| 3806367581 | UnDoFloor | StS2-UnDoFloor | 0.4.0 | 0.114.0 | — | 96 KB |
| 3747557834 | QuickLink | QuickLink | 0.10.2 | — | — | 753 KB |

**Three different mods share the manifest id `SpireReplay`** (and the DLL name `SpireReplay.dll`): 尖塔replay, Spire
Replay 战斗回放 and neon2nd's SpireReplay. The game keys mods (and their `mod_data` storage) by that id, so each must
be tested in its own env, and their recordings may land in the same storage folder name. The Workshop Rewind is
0.26.21, much newer than Nexus's 0.10.3.

The three Nexus mods (downloaded by the user) are unpacked, one empty folder each, in
`C:\Users\jacob\Development\replay-mods\nexus\`:

| Mod | Manifest `id` | Version | Depends on | Note |
|---|---|---|---|---|
| Hindsight (Nexus 925) | Hindsight | v0.3.3 | BaseLib 3.1.3+ | Ships its `.pdb` |
| Retry (Nexus 992) | Retry | 0.1.2 | — | Old `mod_manifest.json` layout: may not load on current builds |
| Run Table (Nexus 995) | RunTable | 0.1.0 | — | Same old layout |

## Source code

Public repositories, cloned (nothing built or run) into `C:\Users\jacob\Development\replay-mods\source\OWNER__REPO`.
Read these before decompiling; a repo can lag its Workshop upload, so check the version against the DLL.

| Mod | Repository | Last commit | Licence | Note |
|---|---|---|---|---|
| RunReplays | boardengineer/RunReplays | master 2026-07-07; `sts2/v0.111.0-public-beta` 2026-10-23 | MIT | The beta branch matches the Workshop v0.3.1 |
| SpireReplay (neon2nd) | Shallowlanding/SpireReplay | 2026-09-26 | none found | Behind Workshop v0.12.4 (2026-11-28) |
| STS2PGN | AlphaSpire2/sts2pgn | 2026-10-16 | MIT | Behind the Workshop (2026-11-20) |
| Spire Rewind | PingChunChung/spire-rewind | 2026-11-15 | MIT | |
| Hindsight (and so RunItBack's base) | Landmaster/Hindsight | 2026-08-19 | Apache 2.0 | |
| Undo And Restart | yuudong123/Sts2UndoAndRestart | 2026-12-12 | none found | Also a `release-0.111` branch |
| Retry | sts2mods/Retry | 2026-05-23 | MIT | |
| Run Table | sts2mods/RunTable | 2026-05-23 | MIT | |
| Retry fork with multiplayer | 666666lyc/retry-the-spire | 2026-12-11 | MIT | Not a GitHub fork; restarts the current room too |
| UndoAndRedo, QuickRestart | luojiesi/SLS2Mods | 2026-10-27 | none found | Optional reading |
| Seedline | asHOH/seedline | 2026-12-13 | MIT | Optional: stable RNG |
| RunResumer (STS1) | Alchyr/RunResumer | 2025-05-20 | none found | The family's original |

No source found, so decompile: 尖塔replay, Spire Replay 战斗回放, Replay2, Run Resumer, RunItBack (v0.111 fix), Run
History Plus, Rewind 皮皮倒带, UnDoFloor, QuickLink. "None found" means no licence file: reading is fine, copying is not
(and nothing is copied into Cairn either way).

## Tier 1: record and watch (the direct comparison)

| # | Mod | Get it | Game | Needs | Source | Why |
|---|---|---|---|---|---|---|
| 1 | **RunReplays** (boardengineer) | [Workshop 3759973128](https://steamcommunity.com/sharedfiles/filedetails/?id=3759973128) or a [GitHub release](https://github.com/boardengineer/RunReplays/releases) (v0.3.1-beta, beta branch; v0.1.0 for public builds) | Beta (v0.113 or later); test on v0.114 and v0.115 | BaseLib | [GitHub](https://github.com/boardengineer/RunReplays), MIT | Full-run log plus a save per floor; take over ("play the rest of the run"). The one our parked import names |
| 2 | **尖塔replay / Spire Replay** (樱井咲夜) | [Workshop 3828873686](https://steamcommunity.com/sharedfiles/filedetails/?id=3828873686) | v0.107.1, v0.111.0, beta v0.113.0 (off on other builds): v0.111.0 or v0.113.1 env | none | Not found: decompile | The most complete rival: drag-to-seek, back one action, co-op with a teammate view, save-load attempts and undo replayed |
| 3 | **Spire Replay 战斗回放** (Twilight Sparkle) | [Workshop 3810215562](https://steamcommunity.com/sharedfiles/filedetails/?id=3810215562) | Not stated (2026-09-29): try v0.113.1, then v0.111.0 | none stated | Not found: decompile | Best viewer UX; `.srr` export and import; jump to turn or floor at full speed |
| 4 | **塔2回放 Replay2** (AnyMoonS) | [Workshop 3846125849](https://steamcommunity.com/sharedfiles/filedetails/?id=3846125849) | Not stated (2026-11-28): try v0.115.0 | none stated | Not found: decompile | JSON format, timeline seek, starts recording from an existing save, share links |
| 5 | **SpireReplay** (neon2nd) | [Workshop 3808292019](https://steamcommunity.com/sharedfiles/filedetails/?id=3808292019) | Tested on public-beta: v0.113.1 or later | all players the same version | [GitHub](https://github.com/Shallowlanding/SpireReplay) | Host-driven co-op fight replay; stops on a state mismatch |
| 6 | **STS2PGN** (PreCog) | [Workshop 3790144369](https://steamcommunity.com/sharedfiles/filedetails/?id=3790144369) | Not stated (2026-11-20) | none stated | [GitHub](https://github.com/AlphaSpire2/sts2pgn), MIT | Our old SPGN idea from someone else: `step` and `handoff` modes, flushed per record |
| 7 | **Spire Rewind** (Ckoala) | [Workshop 3836024192](https://steamcommunity.com/sharedfiles/filedetails/?id=3836024192) | Tested only on v0.107.1; may load on newer: try v0.111.0 | none stated | [GitHub](https://github.com/PingChunChung/spire-rewind), MIT | Checkpoint per game save, offline HTML export, the game's own `.mcr` combat replays |

## Tier 2: what the streamers use (resume from a floor)

| # | Mod | Get it | Game | Needs | Source | Why |
|---|---|---|---|---|---|---|
| 8 | **Run Resumer** (vmService), JapaneseExport's | [Workshop 3842331292](https://steamcommunity.com/sharedfiles/filedetails/?id=3842331292) | Current (2026-12-10): v0.115.0 | not stated | Not found: decompile | `.zip` export and drag-to-import; claims small files; the newest of the family |
| 9 | **RunItBack (v0.111 fix)**, OnePunMan_'s | [Workshop 3809827454](https://steamcommunity.com/sharedfiles/filedetails/?id=3809827454) | v0.111: v0.111.0 env (try v0.115 too) | BaseLib 3.4.1+ | Derived from Hindsight (Apache 2.0); this upload's source not found | Snapshot after each room, resume from Run History |
| 10 | **Hindsight Run Resumer** (lordlandmaster), NaveGreed's | [Nexus 925](https://www.nexusmods.com/slaythespire2/mods/925) | Updated 2026-08-19: v0.111.0, try newer | BaseLib | [GitHub](https://github.com/Landmaster/Hindsight) | The original of the family |
| 11 | **Retry** (sts2mods1) with **Run Table** | [Nexus 992](https://www.nexusmods.com/slaythespire2/mods/992), [Nexus 995](https://www.nexusmods.com/slaythespire2/mods/995) | Updated 2026-05-23: old; try v0.111.0 | not stated | GitHub (the page links it; a fork is [retry-the-spire](https://github.com/666666lyc/retry-the-spire)) | Rebuilds a floor from Run History alone, even for runs before install; co-op maps |
| 12 | **Run History Plus** (vmService), OnePunMan_'s | [Workshop 3843926787](https://steamcommunity.com/sharedfiles/filedetails/?id=3843926787) | Current: v0.115.0 | not stated | Not found | Not a replay mod: for our "search and filter past runs" idea, and to check it lists Cairn's tapes alongside without clashing |

Retry 0.1.2 crashes every new run on v0.114; its maintained fork Retry the Spire 0.8.1 ([Workshop 3813193061](https://steamcommunity.com/sharedfiles/filedetails/?id=3813193061), MIT) works. Results: [`REPLAY-MODS-TIER2.md`](REPLAY-MODS-TIER2.md).

RunItBack's original upload ([3771829763](https://steamcommunity.com/sharedfiles/filedetails/?id=3771829763)) is beta
v0.109 only: skip it.

## Tier 3: rewind and undo (for Back and undo in a live run)

| # | Mod | Get it | Game | Source | Why |
|---|---|---|---|---|---|
| 13 | **Rewind / 皮皮倒带** (PiPiFanDev) | [Nexus 211](https://www.nexusmods.com/slaythespire2/mods/211) (v0.10.3) or [Workshop 3747557762](https://steamcommunity.com/sharedfiles/filedetails/?id=3747557762) | Current (2026-11-18) | Not found: decompile | Turn rewind through the game's combat replay at 25x; room checkpoints; Fair Mode. Compare its turn-rewind time with our Back |
| 14 | **Undo And Restart** (yuudong123) | [Workshop 3747517414](https://steamcommunity.com/sharedfiles/filedetails/?id=3747517414) | Beta and public (2026-12-12) | [GitHub](https://github.com/yuudong123/Sts2UndoAndRestart) | Undo/redo per action; also what #2 replays |
| 15 | **UnDoFloor** (SEISHIROU9) | [Workshop 3806367581](https://steamcommunity.com/sharedfiles/filedetails/?id=3806367581) | Current (2026-12-03) | Not found | Two restore points per floor, abandoned timelines kept |
| 16 | **QuickLink** (PiPiFanDev) | [Workshop 3747557834](https://steamcommunity.com/sharedfiles/filedetails/?id=3747557834) | Current | Not found | Co-op rollback with auto-rejoin (needs two clients) |

Optional, skim the source only (no need to run): UndoAndRedo ([Nexus 16](https://www.nexusmods.com/slaythespire2/mods/16),
[GitHub](https://github.com/luojiesi/SLS2Mods)) for a full combat snapshot per action, and Seedline
([GitHub](https://github.com/asHOH/seedline)) for how it makes RNG stable across a run.

## What to measure

Use the same machine as [`MIGRATION-MEASURES.md`](../MIGRATION-MEASURES.md), so Cairn's own numbers (60 KB per
48-floor tape, 0.9 s median seek, Back times) sit in the same table. One row per mod:

| Measure | How |
|---|---|
| Features | A checklist per mod: watch, step, speed, seek to a floor, seek inside a fight, back one step, take over, co-op, seat choice, export/import, survives a crash mid-run, refuses another game or mod build. Fill in by trying each |
| Saved size | Folder size of its data after a full run, and after a 10-floor run; files per run; growth per floor. Note whether it keeps every run or caps them (Hindsight 2, SpireReplay 10) |
| Time to a floor | From the replay list, stopwatch to "floor 30 is on screen and playable", cold (game just started) and warm (already in a replay). Three tries, median, like our seek table |
| Step back | Time from "back" to the previous decision or turn on screen, where the mod has it |
| Accuracy | Does the replay land on the recorded HP, gold, deck and relics at floor 30 and at the end? Note any drift (Retry admits RNG drift) |
| Fault | Kill the game mid-run (Task Manager) and see what the recording keeps |

**The same run for every mod.** The fairest test plays one run several times. Two ways:

1. Play one short run (Act 1, about 17 floors) by hand with each recorder. Simple, but each run differs.
2. Let Cairn Playback drive a reference tape (`tapes\rra20`) while one of these mods records. Same run every time.
   Caveat: Cairn's replay is an unsaved run and never writes the run save, so mods that record at each game save
   (RunReplays, Hindsight, RunItBack, Run Resumer, Spire Rewind) may record nothing. Try it on #2–#4 first; fall back to
   1 for the rest.

Results could go in `docs/research/REPLAY-MODS-MEASURES.md`; the raw numbers in `docs/measures/` as a new TSV.
