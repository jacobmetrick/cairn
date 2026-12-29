# Feature parity: the old Cairn mods (SPGN) against the new ones (`.cairn`)

Compared 2026-12-11: **old** = `cairn-old-spgn` at `6656db49` (its product code is unchanged since `c32aeabb`: Cairn
Recorder 0.5.10, Cairn Playback 0.9.119); **new** = `cairn` at `428565a` (Cairn Recorder 1.3.0, Cairn Playback 0.6.0); the mod rows updated for Cairn Recorder 1.4.0 and Cairn Playback 0.7.0, the Back rows for Cairn Playback 0.8.0, the UI rows (tape browser, overlay, controls, seek UI) for Cairn Playback 0.9.0.
Each row is based on the code and docs of both repositories. "(uncertain)" marks a row that was not confirmed in code.
Written by hand; rewrite the affected rows when a build step of design 11.3 lands.

## Summary

| Status | Recorder | Playback | Format and tools | Testing | All |
|---|---:|---:|---:|---:|---:|
| Yes | 23 | 25 | 6 | 4 | **58** |
| Partial | 3 | 7 | 4 | 3 | **17** |
| No | 1 | 2 | 1 | 0 | **4** |
| Replaced | 5 | 9 | 3 | 0 | **17** |
| Not planned | 3 | 3 | 1 | 0 | **7** |

- **Yes**: the new world has it.
- **Partial**: the new world has some of it. The row says what is missing.
- **No**: the new world doesn't have it yet. The row names the build step or gap that covers it.
- **Replaced**: the new world does the job a different way, usually through checkpoints.
- **Not planned**: decided against (design sections 0, 10 and 11.1, or the no-mod-names rule).

In one line: the recording side and the unattended replay check are at parity or better, and since Playback 0.9.0 a
person can replay from the game: the tape browser, the overlay (Step, Play/Pause, speed, Skip, Back) and a floor strip
to seek, with the player's own moves refused while it replays (0.11.0), and Take over with a branched tape (Playback
0.27.0, Recorder 1.15.0). Attention and offers are recorded and shown (Recorder 1.18.0, Playback 0.28.0), and decision
timing is recorded and played back (Recorder 1.19.0, Playback 0.29.0). A co-op tape replays as any seat, switched during the
replay too (Playback 0.30.0). Still missing: the old game builds.

Paths: old `recorder/src/CairnRecorder/...` and `playback/src/CairnPlayback/...`; new `recorder/src/CairnRecorder/...`
and `playback/src/CairnPlayback/...`. Gaps are the ranked list in [`NEW-WORLD-GAPS.md`](NEW-WORLD-GAPS.md); build steps
are design 11.3.

## Recorder

| Feature (old) | New | Where (new) / what's missing |
|---|---|---|
| Meaning-level records: Action 1, Choice 2, Boundary 3 (8 types), Aux 5 (events, rests, treasure, shop, rewards, card selects, hook actions, Crystal Sphere, action resumed and cancelled), RewardClaim 8, ShopBuy 9, RestOption 10, PlayResolved 12 | Yes | `RecordingSession.Events.cs`, `Records.cs` (1.0.0). Record counts equal the old tapes' (MIGRATION-MEASURES) |
| Boundary state anchors (HP, max HP, gold, deck CRC, potions, relics), RNG counters, per-player anchors in co-op | Yes | `GameFacts.cs` (`StateAnchor`, `DeckChecksum`) |
| Preamble and run parameters: seed, version, build hash, model-ID hash, unlocks (per player too), daily (key 5), custom (7), modifiers (8), start time, acts | Yes | Folded into the one header (`GameFacts.cs`; design 4) |
| NetIdTable record (kind 11) | Replaced | Header key 110, Brotli-compressed with the header |
| State checksums (kind 7), optional full `NetFullCombatState` dumps (`dump_combat_states`) | Yes | Dumps are stored as bytes, not base64 (`RecordingSession.Events.cs`; design 5.5) |
| Teammates' net messages (kind 13), mods' messages included, held-before-run messages (key 8) | Yes | `Patches.cs` (`NetMessagePatch`, `HeldMessagesReleasedPatch`), `Mods/ModNetMessages.cs`; key 8 (`Mods/HeldBeforeRun.cs`, `LaunchPatch`) since 1.4.0: before, the row said Yes but nothing held a message `RunManager.Launch` released |
| Co-op: the host's tape holds the teammates' decisions with owners. The teammate needs no mod | Yes | Capability 12. Each seat records its own file (design 8) |
| Mod inventory, builds, Harmony patch summary (E13 A) | Yes | `Mods/ModBuilds.cs`, `Mods/ModInventory.cs` |
| Declared mod config (E13 C) and the BaseLib settings scan | Yes | `Mods/DeclaredConfig.cs`, `Mods/BaseLibSettingsScan.cs` |
| Built-in mod declarations (`ModDeclarations.json`, names specific mods) | Not planned | Product code never names a mod (root `CLAUDE.md`) |
| Mod state, kind 14 (occasions 1–3, exclusions, privacy and size caps); Boundary key 30 digest | Yes | `Mods/ModState*.cs`, `ModSaveWalker.cs`. Also stored per checkpoint (key 7) |
| Mod-screen picks, kind 16 (E13 E, `ModChoices`) | Yes | `Mods/ModChoices.cs`, `Mods/ModChoiceValues.cs` (1.4.0): a screen a mod pushes, outside a game choice, is watched through its task fields; no call site (key 4) |
| Console commands and results, kinds 15 and 17 (E14) | Yes | `ConsolePatches.cs` (1.2.0) |
| Fault records: handler exception, mod-state failure | Yes | `RecordingSession.cs`, `Records.MakeFault` |
| Fault when Harmony patches change during the run | No | `PatchDrift` is ported in `Mods/ModInventory.cs` but never called (`recorder/CLAUDE.md` "Not ported yet") |
| Decision timing (E12, keys 22–28: think time, pause, focus, lag, game speed; `FocusWatch`, `TapeClock`) | Yes | Recorder 1.19.0 (format spec 5.13, capability 9): `TapeClock.cs`, `TimingPatches.cs`; a held record (a fight end's checkpoint) is timed at its moment. A re-record keeps the original run's start time beside its own (header key 146). MIGRATION-MEASURES "Decision timing": about +4 KB on a played full run |
| Attention and offers (E17, keys 33 and 34: screens, hovers, emotes, pings, offered cards, relics and stock) | Yes | Recorder 1.18.0 (`Attention.cs`, `SideData.cs`, `SidePatches.cs`; format spec 5.12, registry 2.1 and 2.2, capability 10): the old E17 hooks, with a slot always written and model IDs as text. Each hook is left out when the game lacks its method. A few KB a run (`docs/MIGRATION-MEASURES.md` "Attention") |
| Daily, custom and ascension run parameters | Yes | `GameFacts.cs` |
| Save and quit keeps the run's recording; resume writes a Session record | Yes | Better: continue, rollback, gap or in-place Session (key 42) in a new segment of the same tape (`TapeCatalog.cs`, 1.3.0) |
| Rollbacks counted; records a reload undid counted as discarded | Yes | Superseded records stay in the file and are marked; the Session names the checkpoint it resumes from |
| Resume with no journal: new journal marked incomplete | Replaced | A mid-run tape (header 143) starts at a point-0 checkpoint and replays and seeks from there |
| Journal, then finalize to `.spgn` at the run's end; `_inprogress.spgn` snapshots; `failed/` folder; stale-journal sweep; same-key finalize | Replaced | One `.cairn` that is valid at every moment, plus its `.tail` sidecar. Repacked at q11 at the end (`TapeSink.cs`; `Cairn.Tape`) |
| Every record flushed to disk; a torn tail is dropped on read | Yes | `FileTapeStorage` fsyncs each append; tail recovery is in `Cairn.Tape` |
| Settings in `config.json`: `enabled`, `record_checksums`, `dump_combat_states`, `record_unsaved_runs`, `mod_state`, `mod_state_exclude`, `mod_state_changes`, `config_scan` | Yes | `RecorderConfig.cs`. New setting: `repack` |
| Settings `record_replays` (`_rerecord_` journals), `stale_journal_days`, `write_in_progress_tapes`, `config_version` migration | Replaced | `record_unsaved_runs` records the old Playback's replays; `record_replays` (1.7.0) the new Playback's. No journals or snapshots are left to configure |
| Settings `record_attention`, `record_offers`, `min_hover_ms`, `mod_choice_call_site` | Partial | `record_attention` (on by default, also a check box on the game's Mods screen) covers both keys, `min_hover_ms` as before (1.18.0); no separate `record_offers`. `mod_choice_call_site` (a debug option for kind 16 key 4) is not ported |
| Storage `%APPDATA%\SlayTheSpire2\cairn-recorder\`; first launch migrates the old `spgn-recorder` folder | Replaced | The game's mod storage folder, `mod_data/cairnrecorder-7a75b30c05ff7899/data/` (rule R5; 1.8.0, `src/Cairn.Mods`). The old world's files are not migrated (new format); the new Recorder's own before 1.8.0 (`mod_data/CairnRecorder/`) are moved at start |
| v0.115 `ModStorage` backend | Yes | Recorder 1.8.0 and Playback 0.14.0 (2026-12-12): `src/Cairn.Mods` (`IModFiles`), the game's `ModStorage` on v0.115 and later, plain files in the same folder on v0.114 (Mega Crit's rule 5 encourages the move and plans to require it). On v0.115 a recording through it replays clean and a replay records nothing. `recorder/CLAUDE.md` "Storage" |
| Nothing recorded while Cairn Playback replays (`PlaybackStatus.IsReplaying` by reflection) | Yes | Recorder 1.7.0 (`PlaybackLink.cs`): the new Playback's `PlaybackStatus.DrivesRun` by reflection; a run it drives is never recorded unless the test option `record_replays` is on (sts2-envs `rerecord`). The old Playback's replays (route-A re-records) follow `record_unsaved_runs`. A replay's hand-off at Take over is recorded as a branch (Recorder 1.15.0, the row below) |
| Branched tape when a replay is taken over (E11, `TapeBranch`) | Yes | Off by default (Recorder 1.17.0, the user's choice): "Record a taken-over run" on the Recorder's panel in the game's Mods screen (1.16.0), `record_take_over` in `config.json`. Recorder 1.15.0: on Playback's `HandedOff` (by reflection, the tape's bytes handed over) a new tape `<stem>_takeN.cairn` with the source's header plus key 121 and its records before the copy end byte for byte (`src/Cairn.Tape/TapeBranch.cs`, format spec 5.11), then the player's play; closed as abandoned when the run is left (it does not save); never resumed. `playback/docs/TAKE-OVER.md` |
| Spire Codex journal branch fault | Not planned | Codex and SPGN interop are out of scope (design 0) |
| Game builds v0.111, v0.113, v0.114 (`GameVersions.props`); unaudited-build flag | Partial | One build for v0.111, v0.114 and v0.115 since Recorder 1.27.0 (`docs/design/game-versions.md`); not v0.113, and a newer game switches the mod off instead of an unaudited flag |
| Warning in the log when Spirebird Stats is also loaded | Not planned | Not found in the new code (uncertain whether wanted). The new mods name no other mod |
| `[Cairn Recorder]` log lines | Yes | `ModEntry.Log` |
| `build.ps1` with `-GameTarget`, `-Install` | Partial | `build.ps1 -GamePath -OutDir`: the game copy names the build (manifest `min_game_version`, outputs kept apart per build). It never installs (on purpose); `t0.ps1` builds for every game build from v0.114 on |
| In-game settings UI, hotkeys, overlay | n/a | Neither recorder had any (not counted) |
| Raw input capture | n/a | The old recorder had none. Recorder 1.5.0 added RawInput records (kind 18, key 40); taken out again in 1.9.0 (design 6), under "New in the new world" |

## Playback

| Feature (old) | New | Where (new) / what's missing |
|---|---|---|
| Tape browser: "Replay tape…" on the main menu, list of tapes from every known folder, in-progress labels, Open folder | Yes | Playback 0.22.0: the browser is replaced by the game's compendium Run History, which lists the tapes beside the `.run` files (a run with both once), the tape charm on a taped run, a floor glyph's click opening its seeks, Import on that screen (`Ui/RunHistoryTapes.cs`, `playback/docs/RUN-HISTORY.md`). Before, Playback 0.9.0 (`Ui/TapeBrowser.cs`, `Core/TapeShelf.cs`): "Replay tape…" on the main menu; tapes from tape sources behind `ITapeSource` (imported tapes in Playback's own storage, the `tapes/` folder of every other mod's storage, generic, through `ModStorage` on v0.115, Playback's copies), each row from the header and stored index (seed, characters, ascension, co-op, result or in progress, last floor); a floor strip to pick where to start. Open folder replaced (rule R2): the folder's path is shown with Copy path, and Import copies a tape picked in an in-game file dialog (or a row from another source) into Playback's storage. Controller and keyboard only |
| A tape is copied before it is read; originals are never written | Yes | `CheckRun.cs`, `WorkDir.cs` (`TapeFiles`: working copies in Playback's scratch storage, `mod_data/cairnplayback-8a6aec4b9f503a61/scratch/tapes/`, emptied at each start) |
| "Watch as" any co-op seat (`CoopView`) | Yes | Playback 0.30.0 (`playback/docs/SEAT-CHOICE.md`): `CoopView` ported (`Replay/CoopView.cs`), since one seat's tape holds every player's decisions. From Run History (a player's icon with no tape of their own replays another seat's tape as that player; a seat's own tape is still preferred) and from the overlay's Watch as row; `--cairn-check-seat=N` headless. No format change. Before 0.30.0: replaced by "each seat's own tape is that seat's view" |
| "Fast-forward to floor" box | Replaced | Checkpoint seek (`Seek.cs`, `--cairn-check-seek`), from the overlay's floor strip (`Ui/FloorStrip.cs`: the run's rooms with the game's run-history icons, current floor marked; select one to load its room (since 0.12.0 also a fight's start inside an event or a fight's rewards, from a chooser under the strip), checkpoint, forwards or back) and from the browser's strip (where to start) |
| Damage and cut-short warnings (`RecordingDamage`) | Partial | `Cairn.Tape` reports problems and recovers torn tails, and `cairn-tool verify` shows them. There is no in-game warning or refusal UI (uncertain how a damaged tape shows in a check) |
| Replay driving: combat and map actions through `PacketReader` and `RequestEnqueue` | Yes | `Replay/TapeDecoding.cs` |
| Choices, events, rest sites, rewards, treasure, shop, Crystal Sphere, several card rewards on one screen, a mod's own card screen | Yes | `Replay/ReplayChoices.cs`, `UiDriver.cs`, `ScreenAnswer.cs`; what each choice belongs to is on the tape (Opened, Recorder 1.22.0) |
| Timing and ID fixes: `ActEntry`, `CombatEndOrder`, `TurnStartConsole`, `ChoiceIdSettle`, `CancelledActionIds` | Yes | The first three are ported. The ID inference is replaced by recorded counters plus `SkipSpentActionIds` |
| Tutorial popups suppressed | Yes | `CoverUps.cs` (`TutorialPopups`) |
| Profile and save protection: no run save, progress, achievements, seen marks or `latest.mcr` | Partial | `SavedRun.cs` never writes the run save, `PrefsGuard` restores settings, FTUE marks are covered. A replay from the browser (0.9.0, `Ui/ReplayProgress.cs`, ported): progress kept and put back, the progress file not written, no achievements or seen marks. Not ported: `ReplayCombatFile` (`latest.mcr` is written while a replay plays at the player's speed; off while it fast-forwards) |
| Run timer shows the recorded play time (`HandOffRunTime`) | Yes | Playback 0.29.0 (`Replay/RunTimer.cs`, `playback/docs/DECISION-TIMING.md`): during a replay of a timed tape the timer reads the recorded run's time at the last performed record, after seeks, Backs and turn seeks too, and Take over sets it there; superseded records count nothing (better than the old one). An untimed tape keeps the game's own clock |
| Player's own moves refused during a replay (`ReplayInputGuard`) | Yes | Ported in 0.11.0 (`Ui/ReplayInputGuard.cs`), the same entry points; refused moves say why in the overlay; allowed while stuck and at the tape's end. After Take over the player's first own move hands the run over and goes through (0.27.0) |
| Public API for other mods: `PlaybackStatus.IsReplaying`, `HandedOff` event | Yes | `PlaybackStatus.DrivesRun` (0.13.0) and `HandedOff` (0.27.0: tape name, bytes, tail, copy end, reason), both read by the Recorder by reflection |
| Overlay: status, current record, step k/N, first divergence, notices | Yes | Playback 0.9.0 (`Ui/ReplayOverlay.cs`): status, record and decision k/N under Details (hidden by default); a line for a load, a Back or a stuck step; the first divergence and the count only when there is one |
| Step, Play/Pause, Skip, Quit buttons; speed slider 0.25–16 decisions/s | Yes | Playback 0.9.0: CD-player glyph buttons (Back, Play/Pause, Step, Skip only when stuck, Details, Quit) with tooltips and accessible names (0.31.0: no Quit button, the replay is left from the game's pause menu, its Stop); the speed slider under Details. The replay waits at each decision (`ReplaySession`, `Replay/ReplayControllerUi.cs`); a stuck step waits for Skip instead of ending. Headless: `--cairn-ui=SCRIPT` |
| Take over / Resume replay; hand-off at an in-progress tape's resume point | Partial | Playback 0.27.0 (`playback/docs/TAKE-OVER.md`): the overlay's Take over (Resume replay until the player moves) at any decision, a stuck step or the tape's end, after a seek, a Back by copy or load, a turn seek; single player only (co-op: not yet). At the tape's end the player's first own move takes the run over without the button, in co-op too (0.36.0). The run does not save (a setting is designed and parked, the row below). Not built: the automatic hand-off at an in-progress tape's resume point |
| Back / step back: fight copies, room copies, event-over-fight, room load plus fast-forward with the screen covered (`StepBack`, `FightCopies`, `RoomScreens`, `ScreenCover`) | Yes | Playback 0.8.0 (`Back/`, design 11.4): the old copies ported, every load from the tape's checkpoints (no engine, no kept saves); a reward-screen target loads the fight-end checkpoint. The overlay's Back button (0.9.0) from any decision, a stuck step or the tape's end; pressed while playing it pauses and goes back. The check's `:auto` case (a Back during the check's autoplay) is not built. Co-op works, a teammate's choice by load (Playback 0.10.0: a teammate's decision no longer waits 8 s for the local room at Back's gate); on a tape with mod state every Back loads (VW1VLVVB5EQU clean through 70). MIGRATION-MEASURES "Back time" |
| Seek by fast-forward (`FastSeek`) | Replaced | Checkpoint seek: 0.9 s median cold, against 46 s (old cold) and 1.35 s (old warm) |
| Seek by simulator (`SimSeek`, native `cairn_sim`) | Not planned | No engine or native code (design 11.1). Checkpoints are faster |
| Seek from the game's kept saves (`GameSeekCache`, `--cairn-game-seek`); `.cairnstart.json` start points; `RunHistoryLookup` | Replaced | The saves are in the tape (checkpoints, point-0 checkpoint of a mid-run tape) |
| Divergence checks: boundary snapshots (`StateCheck`), per-action checksums (`ChecksumCheck`) | Yes | `Replay/StateCheck.cs`, `ChecksumCheck.cs`. Every player in co-op |
| `--cairn-check PATH[;…]` headless check; `checks/check-*.txt`; results `clean`, `N-divergences`, `stuck`, `refused` | Yes | `CheckRun.cs`. Adds `replay-*.tsv` and `seek-*.tsv`. Adds `back-*.tsv` and `back-incomplete` (0.8.0). Old results not produced: `taken-over` (a take-over check goes on to the end and reports as any replay), `attention-*` |
| `--cairn-check-simseek=`, `--cairn-check-gameseek=` | Replaced | `--cairn-check-seek=SPEC` (floors, `last`, `start`, `all`), with `--cairn-check-replay` to replay from each seek |
| `--cairn-check-handoff`, `-takeover=`, `-back=`, `-attention` | Partial | `--cairn-check-back=RECORD:COUNT` (0.8.0), plus `rooms:N` and `first:N`; not `:auto`. `--cairn-check-takeover=RECORD` (0.27.0): hands off at the first decision at or after RECORD, then replays the rest as the player while the Recorder records the branch. Not `-handoff` (the in-progress resume point) or attention |
| `fast-check.json` speed options | Partial | The same switches are always on during a check (`Replay/FastSwitches.cs`, `SeekSpeed`), but they can't be configured |
| Undo, Back and dump measurement flags (`--cairn-measure-*`), Back tuning flags, `CAIRN_BACK_LOAD` | Replaced | The Back measure is built into the check (`back-*.tsv`, every Back timed), as the seek measure is (`seek-*.tsv`); the engine's tuning flags have nothing to tune |
| `TimerProbe` (`CAIRN_CHECK_TIMER`), `StepTimings` per-step breakdown | Replaced | The UI check's `timer[:recorded|:N]` action reads the run timer against the tape (0.29.0); `StepTimings` is ported (`Replay/StepTimings.cs`) |
| Resumes: records a reload undid are skipped; `ResumeReload` | Yes | `Replay/ResumeReload.cs` (0.6.0). Gaps are new (below) |
| Co-op replay as host of an empty lobby; teammates' actions, choices and messages from the tape | Yes | `Replay/CoopReplay.cs` (0.4.0) |
| Per-player unlocks; overrides in `unlocks/SEED.json` | Replaced | Each player's unlocks are in the tape (header 120, Checkpoint key 20) and come with every checkpoint save (`CheckpointLoad.cs`), so co-op seats keep their own. The override file filled in unlocks the old tapes lacked; `.cairn` tapes carry them, so none is needed (2026-12-12) |
| Mod build check: match, warn, refuse, "Replay anyway" (`ModBuildCheck`) | Replaced | Playback 0.25.0 (`Core/ModBuildCheck.cs`, `Mods/ModBuildGate.cs`): the game major.minor and the gameplay mods by version must match, else the tape is refused before it starts and Run History says why on its page; a patch version or another build at the same version is a log note. No "Replay anyway" in the game (the user, 2026-12-13); the headless check has `--cairn-check-any-build`. Harmony patch summaries (key 31) are not compared |
| Mod state replay: saved props put back, key 30 digest checked | Yes | `Mods/ModStateReplay.cs` and the ported core (0.7.0). New: a change record (occasion 3) is applied at its checkpoint's save point, not when the step loop reaches it (`VW1VLVVB5EQU`); a tape with state of a mod not loaded is refused |
| Declared and BaseLib config applied in memory during a replay | Yes | `Mods/DeclaredConfigReplay.cs` (0.7.0): before the checkpoint loads; the player's values come back after |
| Mod-screen picks replayed (kind 16) | Yes | `Replay/ModChoiceReplay.cs` (0.7.0): `VW1VLVVB5EQU` and `BMK3VTXB1KD8` replay clean |
| Teammates' mod net messages handed to the mod's handlers | Yes | `ReplayController.TeammateModMessageAsync` |
| `docs/UNSUPPORTED-MODS.md` | No | No new list yet. The root `CLAUDE.md` names `playback/docs/UNSUPPORTED-MODS.md` as its place |
| Daily runs (mode mapping, `CharacterCardsInference`) | Yes | Daily parameters come with the checkpoint save; the act-entry hooks a Neow checkpoint skips (Cursed Run's curse) run after the load (0.6.1): the one daily tape (`25_11_2026_1P`) replays clean |
| Console command replay (kinds 15 and 17) | Yes | `Replay/ConsoleReplay.cs`, `TurnStartConsole.cs` (0.5.0) |
| Per-replay log `logs/TAPE_TIME.log` | Yes | The replay's log in `CheckRun.cs` and `ReplayController.cs` |
| Attention display (`AttentionShow`, `--cairn-show-attention`) | Partial | Playback 0.28.0: the overlay's Attention section (closed by default, absent on a tape without the keys) lists what the player looked at and was offered before the decision the replay waits at, with the game's names (`Core/AttentionLines.cs`). Not ported: opening the pile and deck views as the game's screens, `--cairn-show-attention`, the check's `attention-*` results |
| In-game history for the game-over screen (`ReplayHistory`) | No | Not found in the new code (uncertain) |
| Game-build guard (refuses a game of another major.minor) | Yes | `ModEntry.cs`, `GameBuild.cs` |
| Game builds v0.111, v0.113, v0.114 | Partial | One build for v0.111, v0.114 and v0.115 since Playback 0.50.0 (`docs/design/game-versions.md`); not v0.113. A tape still replays only on the game version that recorded it |
| Spirebird `.spgn` tapes; Spire Codex journals; Cairn-written `.spgn` | Not planned | A Spirebird import is a later goal (design 10). Codex and Cairn `.spgn` are not planned |
| Warnings when Spirebird Stats or Spire Codex is loaded | Not planned | The mods name no other mod |
| Storage `user://cairn-playback/` | Replaced | Playback 0.14.0: the game's mod storage folder, `mod_data/cairnplayback-8a6aec4b9f503a61/` (`data/`: imported tapes, `checks/`, `logs/`; `scratch/`: working copies), through `src/Cairn.Mods` (`ModStorage` on v0.115). `user://cairn-playback/` is left alone (the old world uses it) |

## Format and tools

| Feature (old) | New | Where (new) / what's missing |
|---|---|---|
| `.spgn` container: raw CBOR, CRC-32C, no compression | Replaced | `.cairn`: Brotli chunks per room, an index and a tail sidecar (`format/spec.md`). 60 KB against 146–161 KB per 48-floor run, with every save inside |
| SPGN core spec plus Cairn extensions E1–E20 | Replaced | One `format/spec.md` and `format/registry.md`, numbers kept by convention |
| Two reader copies (`src/Spgn`, `spgn-dump`) | Replaced | One reader and writer, `src/Cairn.Tape`, compiled in as source |
| `spgn-info` inspector | Yes | `tools/cairn-tool` `info` and `dump` (filters, `--json`, player IDs masked) |
| `spgn-dump` vector generator; `check-vectors.ps1` | Yes | `Cairn.Tape.Check vectors gen|check` (`format/t0.ps1`) |
| CDDL validator (`spgn-cddl`), `check-schemas.py`, `check-readers.py` | Partial | `format/schema/cairn.cddl` exists. No separate validator or second-reader check was found (one reader by design) |
| `spgn-diff`: tape diff with `--rules`, and `--pairs` for re-record round trips | Partial | No diff tool. `rerecord-route-a.ps1` compares step and record counts, and `Cairn.Tape.Check check` reads tapes clean |
| `tape-convert` (`.spgn` to JSONL for the simulator) | Partial | `cairn-tool dump --json` gives the records. No simulator row format (the engine is not in the new world) |
| `.spgn` export, Spirebird import, join of two tapes of one run | No | Design 9, 10 and 3.4 (after step 5). `cairn-tool` README: "not built yet" |
| `build.ps1` per mod, Workshop packaging | Yes | `recorder/build.ps1`, `playback/build.ps1` (the sts2-envs `Build-CairnMods.ps1` contract) |
| `check-touched.ps1`, T0 per folder, `.githooks/pre-push` | Yes | `tools/check-touched.ps1`, each folder's `t0.ps1` |
| `check-all-targets.ps1` (every game build) | Yes | Each mod's T0 checks its one build against every supported game version (`tools/binding-check`) |
| `build-cairn-sim`, `fetch-cairn-sim`, `engine-id` | Not planned | No engine (design 11.1) |
| Integrity counts in the header (sessions, rollbacks, faults, incomplete) | Yes | Index claims and integrity, written at close; a reader counts them on a tape in progress (`cairn-tool info`) |
| Replay script printer (`spgn-info --records`) | Yes | `Playback.Check script`, `save` and `records` |

## Testing

| Feature (old) | New | Where (new) / what's missing |
|---|---|---|
| Recorder unit tests (28 files, real tapes byte for byte, co-op) | Partial | `recorder/tests` has 16 game-free tests (records, sink crash and resume, rollback, gap, save hash) |
| Playback xUnit suite (about 50 classes: reader, vectors, co-op, mods, console, Back, seek) | Partial | `Playback.Check selftest` covers the index, checkpoints, tails, counters, the co-op script, Session echoes and a replay from a fight-end checkpoint (Back's loads). Back itself is tested in the game (the Back sweep); there are no mod tests |
| Spec vectors | Yes | `format/vectors`, checked by `format/t0.ps1` |
| Back, step-back and loader sweeps (`Invoke-Sweep.ps1`) with committed baselines | Yes | The Back sweep: `tools/migration-measures` `new-back-cases.tsv` (solo and co-op cases), `measures.ps1 -Measure newback`, its baseline `docs/measures/new-back.tsv`. No loader sweep: there is no engine loader |
| Regression over the scenario tapes (sts2-envs manifest, solomon CI) | Partial | `migration-measures` (`-Measure newreplay`, `newseek`) and `rerecord-route-a.ps1` over the 69 route-A tapes; sts2-envs `regression\cairn-manifest.json`. A CI lane for the new world is not confirmed (uncertain) |
| Tests read real tapes from the git-ignored `tapes/` | Yes | `tapes\playback\`, re-records in `tapes\` |
| Multi-build T0 (`check-all-targets.ps1`) | Partial | As under Format and tools |

## New in the new world (the old one did not have these)

| Feature | Where |
|---|---|
| Checkpoints: the game's full save at every room entry, fight end, event end, recording start and resume (kind 20) | Recorder 1.0.0+, `RecordingSession.Events.cs`; format spec |
| Seek to any room in 0.9 s median from a cold start (old: 46 s cold, 1.35 s from a kept save); every room of two tapes landed clean | `playback/Seek.cs`; MIGRATION-MEASURES "Seek to a room" |
| Recorded counters (Checkpoint key 5), ChoiceReserved (21), RewardSetBegun (22): no ID inference | Recorder; `format/registry.md` |
| Combat leftovers per checkpoint (key 6), a fight end's read once the fight's end settles (1.6.0); Boundary key 41 naming the room's checkpoint | Recorder 1.1.0, 1.6.0; `Playback.Check leftovers` compares each fight end's with the next checkpoint's |
| Tape size: a 48-floor run is 60–61 KB repacked, 37–41% of the old lean tape, with over 6 MB of saves inside | MIGRATION-MEASURES "Tape size" |
| One file valid at every moment: no finalizer; a crash loses at most the current record; tested by a crash at every byte and 3,000 damaged copies | `src/Cairn.Tape`, `Cairn.Tape.Check selftest` |
| Segments and Session records with key 42 (continue, rollback, gap, in place); superseded records kept for analysis | Recorder 1.3.0, Playback 0.6.0; format spec 5.6 |
| Back into any earlier room from the tape alone: a checkpoint load and a replay to the target, never the main menu, the engine or a save kept from an earlier session | Playback 0.8.0, `Back/StepBack.cs`; MIGRATION-MEASURES "Back time" |
| A replay crosses a gap by loading its point-0 checkpoint and goes on | `Replay/ReplayController.GapCheckpoint`, `CheckRun.cs` |
| Mid-run tapes (Recorder installed mid-run, tape lost) that replay and seek with no run history or engine | `TapeCatalog.cs` (header 143) |
| Seek check with a landing check (floor, deck, relics, max HP) and timed phases | `--cairn-check-seek`, `checks/seek-*.tsv` |
| Live and recorded combat state as JSON at the first differing checksum | `checks/state-RECORD-*.json` (`ReplayController`) |
| `cairn-tool verify` with exit codes; player-ID masking in every tool's output | `tools/cairn-tool` |
| Account-scoped storage per Workshop rule R5 | Recorder `RecorderConfig.cs` |
| Playback and Recorder build for v0.115; a v0.115 recording replays clean | `playback/build.ps1`, `recorder/build.ps1`; `recorder/CLAUDE.md` "Game checks" |
| Dual-run re-recording (old Playback drives, new Recorder records) and the migration measures | `tools/migration-measures`, `docs/MIGRATION-MEASURES.md` |
| Raw input layer: the local player's out-of-combat messages as RawInput (kind 18), fed from by Playback as an option | Built (Recorder 1.5.0, Playback 0.10.0 `--cairn-feed=raw`, clean on 17 seat tapes), then **taken out** on 2026-12-12 (Recorder 1.9.0, Playback 0.16.0; design 6, `docs/RAW-FEED.md`); kind 18, key 40 and capability 6 are free again (registry 7). Kept: the game's bytes in Action and Choice records (read back in test envs, `check_round_trip`), and the raw layer's one gain in the meaning layer: RewardClaim keys 10 and 11 (set ID, position) and a card claim before its pick, which Playback drives as an input |
| Planned: tape join (design 3.4) | Not built |

## Also wanted: the old world's parked list

The old world kept a parked backlog (its coordinator's memory and sts2-envs `STATUS.md`, "Parked"). The user decided
on 2026-12-11 which of those the new world still wants. They join the No and Partial rows above as work to cover; none
is started yet.

Checked again 2026-12-12: this file covers the whole of the old backlog (the `cairn-later-features` memory and
`STATUS.md` "Parked"). Every item is either below, a row above ("co-op signals" are the emotes and pings of
"Attention and offers"; ARAM: Mayhem's rune screen is a route-B case in `SCENARIO-INVENTORY.md`), or in "Not carried
over" at the end. There is no need to consult the old lists again.

| Wanted | Notes |
|---|---|
| Playback UI redo and a seek UI | Done in Playback 0.9.0: tape browser, overlay, floor strip. The user's first windowed look (2026-12-12) led to 0.12.0: a loading screen, F2 and a top-bar charm to hide the overlay, seeks to a fight's start or rewards, the strip and speed toggles. The Back test list is `playback/docs/BACK-MANUAL-TESTS.md` |
| Room-level rewind | Done: Back (Playback 0.8.0, design 11.4) crosses rooms by checkpoint loads; MIGRATION-MEASURES has its times. The overlay's Back button since 0.9.0 |
| Seek on Linux | The new seek loads a checkpoint, so it should carry over; not checked. macOS stays parked |
| A replay never creates a new recording | Confirmed 2026-12-12 (v0.115.0, lean env `cn-small-v115play`): the new Playback's replay is an unsaved run, so the Recorder with its defaults logs "This run does not save ... not recorded" and its folder keeps only `config.json`. Only `record_unsaved_runs` (test envs) records replays. Other mods (journals, outbox tapes) still write their own during a replay |
| Full combat-state dumps on request, without editing config | Per run, per env or from Playback; today an env's repro flag is edited by hand |
| A save setting after Take over | Designed, parked: `playback/docs/TAKE-OVER.md` section 5 (one run save slot that may hold the player's own run; a continued taken-over run would count as a normal run). Take over itself is built (0.27.0) |
| Shared replay mode | Players watch together, each a real co-op client on a seat; only the host has controls. Builds on co-op Playback |
| Take over in co-op | Hand the local seat to the player while teammates go on: needs live teammates (a lobby joined mid-run), not the tape's. Not yet (`playback/docs/TAKE-OVER.md` section 6) |
| Branches on a run's page | Run History lists a branched tape as its own entry; the source run's page could list its branches too. Later (`TAKE-OVER.md` section 7) |
| Undo and redo in a live run | Step back a decision or a floor while playing (not replaying), recorded on the tape as it happens; perhaps behind a setting. Redo is offered while the player has not done anything different since the undo. It works much like a run handed over after a seek: Take over is built (Playback 0.27.0). Logged for later (the user, 2026-12-13). **Designed, not built** (2026-12-22): [`docs/design/undo-redo.md`](design/undo-redo.md); it waits for the user's decisions there |
| Show the paths a reload undid (Playback) | A save and quit or a rollback marks what the reload undid as superseded, and a replay skips it (format spec 5.6), so a replay follows the path that went on. Wanted later: a toggle in Details to watch the undone paths too, rejoining the trunk at the reload. Parked 2026-12-12; 尖塔replay has it as "show all attempts" (docs/research/JIANTA-REPLAY-TECHNIQUES.md section 4: the kept route should be the one that reaches the run's end) |
| Attention display toggle | Built (Recorder 1.18.0, Playback 0.28.0): the overlay's Attention section; see the Recorder and Playback rows. Later, perhaps: the pile and deck views opened as the old Playback did, hovers drawn on the cards |
| Choose the seat to watch | **Built** (Playback 0.30.0, `playback/docs/SEAT-CHOICE.md`): any seat from Run History, from that seat's own tape or another seat's; and the stretch goal, the seat switched during a replay (the overlay's Watch as row, a load at the current decision: the game builds its screens around the local player, so not in place). See the Playback row "Watch as" |
| Decision timing, recorded and played back | **Built** (Recorder 1.19.0, Playback 0.29.0, format spec 5.13; `playback/docs/DECISION-TIMING.md`): the Recorder writes E12's keys 22–28; the run timer shows the recorded run's time during a replay and goes on from it after Take over; "As played" beside the speed slider paces decisions as they were played (pauses and time away skipped, a wait over 15 s shortened, each said under the row); a re-record keeps the original start time (header key 146, Run History matches on it) and, of a timed tape, the original `run_time` in its saves beside its own timing. Seen in a window by the user on 2026-12-14: UI-MANUAL-TESTS section K, all passed |
| Back with Workshop mods, and Back during autoplay | Done 2026-12-14 (Playback 0.34.4), headless. Workshop mods: a Back at every decision of 12 modded tapes, 1,079 Backs, all clean (Downfall 441, ActsFromThePast 316, Hextech Runes 206, two Watchers 77 and 18, AutoAnthony 21); where a tape keeps mod state a Back loads (about 1 s in a fight) instead of using a copy. During Play: Back, the turn buttons and floor seeks did nothing while a step ran; now a press stops Play and the replay waits at the previous decision. A windowed look is left: `playback/docs/UI-MANUAL-TESTS.md` T |
| Workshop readiness pass | **Prepared 2026-12-17** (`docs/WORKSHOP-READINESS.md`, Playback 0.46.0): `Back/CopyMeasure.cs` now uses `Environment.WorkingSet` (no `System.Diagnostics.Process`), versions are single-sourced from each mod's `.csproj` (`build.ps1` stamps `version` and `min_game_version`; `t0.ps1` asserts manifest parity), `src/t0.ps1`, `recorder/t0.ps1`, and `playback/t0.ps1` run an automated static scan for Workshop-disallowed APIs (R1–R5, zero hits), and `recorder/workshop/` + `playback/workshop/` hold `"visibility": "private"` `workshop.json` and `description.txt` templates compliant with Mega Crit's content policy. `dependencies: []` stays so Playback loads without Recorder (companion noted in description; Steam Required Items optional once Recorder has an ID). **Left before first private upload:** `< 1 MB` `image.png` thumbnails for both mods, verifying `NewModWorkspace` layout with `ModUploader.exe`, and running `ModUploader upload` (`"visibility": "private"`) + `status` to confirm review accepts `ModStorage.ShowFolder()` and `AssetLoadKeepAlive.cs`'s Harmony transpiler `OpCodes`. When in-game bug reports (`docs/design/reports-and-sharing.md` §3) ship in Playback, its description must state what is sent and when; Recorder stays offline |
| Import RunReplays logs and Retry the Spire snapshots | Converting them to `.cairn` would be a `cairn-tool` job. Parked, still wanted (2026-12-12) |
| Headless stalls | Only if they recur; the new lane already relaunches after a stall |
| Retry a room and reroll a fight | As Retry the Spire's pause-menu buttons do: retry the current room from its entry save, or reroll the fight's encounter (another of the same tier) or its draw order (the shuffle RNG moved on). For Cairn this is Take over from the room's checkpoint, with any edit recorded on the branched tape; a rerolled run should be marked so it can't count as a normal run (Retry the Spire doesn't mark it). Take over is built (Playback 0.27.0; a taken-over run never counts toward the profile). Parked (the user, 2026-12-13) |
| Retry a history run with no tape | Rebuild a floor's start from the game's `.run` file alone, as Retry the Spire does: same seed and map, the deck, relics and potions rebuilt from each floor's changes, the room queues stepped on, the target's rewards forced. Approximate: the RNG positions aren't in a `.run`, so fights and shuffles can differ. Close to the "Import RunReplays logs and Retry the Spire snapshots" row. Parked (the user, 2026-12-13) |
| An HTML report of a run (`cairn-tool`) | An offline page made from a tape: timeline, HP, gold and deck curves, like Spire Rewind's HTML export (`docs/research/REPLAY-MODS-SURVEY.md`). Parked (the user, 2026-12-13) |
| Export a tape from Run History | **Built 2026-12-17** (Playback 0.46.0; `docs/design/reports-and-sharing.md` 4.3): no Export. Tapes hold no Steam IDs, so the file can be passed on as it is; a "Show tape file" button beside "Import tape…" on a taped run's page opens the mod storage folder via `ModStorage.ShowFolder()` on v0.115+ (copies the folder path on v0.114), names the file, and notes `.tail` for in-progress runs |
| Online upload and sharing | **Designed with the user 2026-12-16, not built; after launch** (`docs/design/reports-and-sharing.md`): share codes, no public list, on the bug reports' server. The checks that must exist first are its section 6.8. Other mods that upload: `docs/research/REPLAY-MODS-MEASURES.md`, "Privacy" |
| Download shared runs from a plain file server | **Built 2026-12-24, Playback 0.55.0, not yet on the Workshop** ([`docs/design/tape-downloads.md`](design/tape-downloads.md)): "Open from link…" beside Import; the player pastes an https link to a tape on any host, and Playback downloads it, checks it as Import does and opens its page. No uploads, no server, no format change |
| Repopulate player names on upload/export | **Idea logged 2026-12-17, parked for upload/export phase** (`docs/design/reports-and-sharing.md` 4.4): when uploading a shared run or exporting a tape, consider repopulating player display names (from the local `.run` / `names.json` cache, still without Steam IDs, e.g. opt-in) into the tape file so viewers see the players' names instead of "Player N" |
| Bug reports from players | **After launch** (the user, 2026-12-17). Designed with the user 2026-12-16; a server was built and tested locally (hardened d8643fa), never deployed, and removed on 2026-12-28 (last in commit a498912, `old-server/`); the in-game Report a problem is not built. At launch, players report on the Cairn Discord server (https://discord.gg/7YFtcpJ8Bk, forum channel #bug-reports) with the tape that "Show tape file" finds (`docs/design/reports-and-sharing.md`, top). The design: sent from Playback or a web page, anonymous, stored on Cloudflare, replayed only in a sealed VM, AI sorting as a suggestion, deleted 90 days after closing |
| Safe to open a stranger's tape | **Before launch, with or without reports** (`docs/design/reports-and-sharing.md` 6.1, 6.2; `playback/docs/SAFE-TO-OPEN.md`). **Done** 2026-12-16 (Playback 0.43.0, Recorder 1.22.4): the running game decides which console commands a replay runs; limits in the reader; Import looks at the whole tape first; saves checked before the game loads them; plain text; the profile guarded; a fuzzer and a game test with hostile tapes. Left: a mod's own number in a save could still hang the game |
| No Steam IDs in tapes | **Built 2026-12-16, verified over Steam 2026-12-17** (Recorder 1.24.0, Playback 0.45.0; format spec 5.14, capability 14; `docs/design/reports-and-sharing.md` 5.2). Net IDs from 2^32 up are written as 1, 2, 3… in the order of the real IDs, everywhere (header, owners, map keys, saves and their packed map drawings, packed actions and messages at any bit offset, dumps, checksum labels, texts, paths); checksums are the game's own over the stand-ins (0.1–0.4 ms each); a mod's message that can't be swapped is left out (kind 13 key 9); a last check before each write stops the tape at any ID left. Proof: the two real Steam tapes re-recorded hold no ID in any decoded byte at any bit offset (`Cairn.Tape.Check ids`) and replay clean as each player (216 and 219 checksums equal); a three-player game with long joiner IDs out of seat order, saved and quit and continued on every seat, on v0.114 and v0.115, free of IDs and clean as each of the three players; the 2026-12-17 real Steam co-op run (`FG83NH7JTA66`, v0.115.0, PC host + Mac joiner with a shop and rejoin, `tapes/steam-coop-2026-12-17/`) passed `ids`, `scan-ids` (0 hits), `Continue` on rejoin, `Stand-ins:` (0 differing/unknown), 0 SteamID64s in Cairn logs/`data/names.json`, and real Steam names during in-progress and post-run replays of both seats (`data/names.json` before `.run`, `.run` after); the original Steam tapes, a modded run (Watcher), the converted three-player run, UKZK8EKNGQ67's seats and two single-player tapes replay as before. Follow-up: in-progress Run History page showing `"1"`/`"2"` on index 0 before `.run` (and offline Steam stand-in Run History crash) fixed in Playback 0.46.1 (`cn-rh-open-names` clean); non-friend `RequestUserInformation` remains untested |
| A co-op run over the internet | **Played 2026-12-16 and 2026-12-17** over Steam (v0.115.0: first PC joined Mac host with Recorder 1.22.4, 10 floors, two rejoins, `tapes/steam-coop-2026-12-16/`; second PC hosted Mac joiner with Recorder 1.24.0 / Playback 0.45.0, 4 rooms with a shop and rejoin, `tapes/steam-coop-2026-12-17/`). In the first run all 219 checksums matched and each tape replayed clean after one 10 s wait; three faults found there (joiner rejoin gap, `platform_type` `none`, and v0.115's `ExitingMerchantRoomMessage` 10 s wait) were fixed in Recorder 1.22.5 and Playback 0.43.3. In the second run both seats continued cleanly on rejoin (`Continue`), passed `ids` and `scan-ids` with 0 hits, and replayed both seats from Run History with real Steam names. Not covered: a third player over Steam, a name for someone who isn't a Steam friend, a run won |
| New tapes on the game's current version | **Done 2026-12-17 on v0.115.0** (sts2-envs 0a3e929): every script and tour plays to its end and every replay is clean; the tours reach 675 cards, 69 of 70 events, 316 of 316 relics after the driver fixes; custom runs with all 16 modifiers added (`custom-mods-1..3`). The 27 scripts that passed first were not re-run after the driver's card-picking change. Was: **Before launch** (the user, 2026-12-16): sts2-envs `tools\Drive-All.ps1 -Version` plays every script and tour on that version and replays what they made; nearly all tapes are of v0.114 |
| Tape storage management | Limits and pruning, as Hindsight (newest 2 runs) and RunItBack (5) do, each pruning when its run leaves history, and Run Resumer deleting archives whose run is gone (`docs/research/REPLAY-MODS-TIER2.md`). Cairn keeps every tape today. Parked (the user, 2026-12-13). Downloaded shared runs will count here too (`docs/design/reports-and-sharing.md`) |

## Ideas: possibly new mods

Two ideas from the user (2026-12-13), each perhaps its own mod or tool. Not the top priority, and neither is started.

| Idea | Notes |
|---|---|
| Search and filter past runs | Find runs and tapes by criteria: when the run started and ended, character, ascension, co-op or solo, result, and more. A natural home is the compendium's Run History, where Playback 0.22.0 already lists the tapes (`playback/docs/RUN-HISTORY.md`), so it could be a mod beside Playback or a part of it. The tape headers and `.run` files hold most of these fields. When this is built, look at Run History Plus's conveniences too (its own list, filters, sort and faster rendering of the Run History screen; `docs/research/REPLAY-MODS-TIER2.md`): parked with this idea (the user, 2026-12-13) |
| Launch other game and mod versions to replay a configuration | Start a chosen game version with chosen versions of the mods, for example to replay a tape under the configuration it was recorded with (the tape header records the game version and the mod inventory). A Workshop mod can't launch programs (rule R2), so this would be a tool outside the mods, like sts2-envs' envs and `builds` folder, perhaps with a small mod to hand it a tape |

## Open follow-ups (not features)

Checks and fixes found while building, kept here so they aren't lost (2026-12-12).

| Follow-up | Notes |
|---|---|
| Measurements that need a window | Drawing off under the Back cover (`REPLAY-SPEED.md` 7.3), the replay-speed gains, Alt-F4 and the close button with the Recorder's quit wait, floor-strip clicks. Need the user at the machine |
| Back times on a quiet machine | Re-measure Back after the card-pick, copy-budget and event-fight changes; deferred until the machine is quiet |
| Back from a fight's second decision to its first | Loaded a checkpoint instead of using a fight copy; keeping a copy of every decision (Playback 0.19.2) may have fixed it, unverified |
| A stall on `9LJM56441HVB` under load | Playback 0.20.0: 28 s after a seek, then a hang on Back, once in three runs on a busy machine. Not reproduced in 51 seek and Back cycles under heavier load (2026-12-12). Playback 0.21.1 logs slow and timed-out waits and a "Stall watch" line, and gives up a Back or seek target the replay passed (one possible cause); if it recurs, read those lines. Also seen 2026-12-14, another one: twice in about 20 headless launches on a machine near full load the first load from the main menu never finished. Fixed in Playback 0.35.1: the game's own main menu preload had deadlocked in Godot's threaded loader and the replay's load queued behind it; scenes and materials now load one at a time (`playback/docs/ASSET-LOADER-STALL.md`). Whether the `9LJM56441HVB` stall was the same is not known |
| Fight start in events with monsters on screen | Done in Recorder 1.11.0 and Playback 0.21.0 (Punch Off, The Lantern Key; The Architect has no fight). Left: a windowed look at seeking to Punch Off's fight, and a Lantern Key fight on a tape (none in route A) |
| Reference tapes | Done 2026-12-12: `tapes\rra20` (rra17 with the event-fight and Punch Off re-records) is the reference for `new-replay.tsv` and solomon CI, replayed from the start only (no seek columns) |
| Godot binding crash | The GC finalizing temporaries the engine still uses (Playback 0.19.1 works around it); consider reporting it to Mega Crit |
| Back waits 5 s at some co-op room exits | Open, minor (2026-12-18, Playback 0.50.5): the replay stays right (no checksum differs), only the Back is slow. `StepBack.SettledAsync` (`playback/src/CairnPlayback/Back/StepBack.cs`) waits up to 5 s for the game to be idle; by the code, the running action is itself waiting for the teammate's message that the next step delivers. 0.49.1 (e5a277e) passes over that wait with `AtLeavingMessageTheGameWaitsFor` (`ReplayControllerBack.cs`); two cases still run out. **1. Merchant exit, four players** (`coop-four`, host's tape): two waits, the first at the first of the three `ExitingMerchantRoomMessage`s after the party's move. The exception should cover this message; why it doesn't is not known. Start by logging `RoomLeaving.Waits`, the cursor's step and the running action there. **2. Rewards a teammate left open** (`coop-back`, host's tape, at `RewardSetSkippedMessage` after the console's `room Shop`): probably because `GameBuild.IsLeavingRoom` doesn't count that message; 0.50.5 fixed the forward replay's wait for it (`ReplayController.cs`), not this one. To reproduce, in sts2-envs: `tools\Drive-All.ps1 -Version v0.115.0 -Only 'coop-four,coop-back' -Back`, then look for `Wait at StepBack.cs` in the results. Done when both scripts' Back runs have no timed-out wait; don't just shorten the 5 s, which keeps copies from being taken mid-action |
| Loader steps where textures are queued (headless, OpenGL) | Left for now (the user, 2026-12-21); not urgent, as solomon plays crashed launches again. The idea: one loader step a frame where the renderer queues textures, to make Godot 4.5.1's `0x2f93958` crash rarer there; preloads would take longer in those games. Forward+, the default, shouldn't need it. To take it up: change `AssetLoadStepsPerFrame` (`playback/src/CairnPlayback/AssetLoadInTurn.cs`), then compare crash counts with and without it on solomon (groups `p1` and `p3`, seeks only: 3 in 36 launches on 0.53.6, so each side needs more launches than that). Moot once the game is on Godot 4.7. Why: `playback/docs/HEADLESS-CRASH.md`, last section |

Not carried over: co-op in the simulator (the new seek loads checkpoints, it does not simulate), the SPGN spec work
(CDDL and Kaitai checks, spec questions for Spirebird's author, Spirebird's reset-policy entry: `.cairn` has its own
spec, schema and vectors), and the Spire Codex and mentor items (other projects).

Not wanted (the user, 2026-12-13): a time-based scrub, such as Replay2's ±5 s timeline. Cairn seeks by decision and
room instead.
