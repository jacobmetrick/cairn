# Replay, recording, run-history and rewind mods for Slay the Spire 2: a survey (2026-12-13)

Web research only: mod pages, READMEs and streamers' public bot commands were read; nothing was downloaded or
installed. Popularity is a snapshot from 2026-12-13: Workshop **current / lifetime subscribers**, Nexus **downloads /
endorsements**, GitHub stars. Workshop dates without a year are 2026. Cairn here means Recorder 1.x and Playback 0.25.0
([`FEATURE-PARITY.md`](../FEATURE-PARITY.md), [design](../design/next-format.md)).

## Summary

**What the field looks like.** Three families, and they don't overlap much:

1. **Resume from a floor** (Hindsight and its forks RunItBack, Run Resumer, Retry, Rewind and Share): keep a save per
   room, and let the player click a floor in Run History to play on from there. No watching. **This is what all three
   streamers use** (below), and it is also the most-subscribed replay-ish family on the Workshop after the undo mods.
2. **Undo and rewind in a live run** (Rewind / 皮皮倒带, Quick Restart 2, Quick SL, Undo And Restart, QuickLink, UnDoFloor):
   by far the largest audiences (tens to hundreds of thousands of subscribers). Combat undo and room checkpoints.
3. **Record and watch** (RunReplays, Spire Replay 战斗回放, 尖塔replay, Replay2, SpireReplay, STS2PGN, Spire Rewind's HTML
   export): the closest to Cairn, all small (8–72 current subscribers each), mostly from the last four months, several
   Chinese-language. Only one (尖塔replay) replays co-op with a seat switcher.

**What we could borrow.**

- **Take over is the feature people actually use.** Every streamer's replay mod is a "play on from this floor in Run
  History" mod. Cairn already has the Run History entry, the floor glyph that opens seeks and checkpoints at every
  room; Take over (FEATURE-PARITY, "Wanted next") turns that into the same feature, with an exact replay up to the
  point (no seed or RNG drift, which Retry and Seedline both fight). That makes Take over the top priority this survey
  supports. Default "the resumed run isn't saved" (RunItBack, Hindsight) with a setting to save it matches our open
  "A save setting after Take over" item.
- **Sharing a run.** Run Resumer exports a run as a `.zip` and imports by drag-and-drop onto the window; Spire Replay
  exports an `.srr` with a byte-identical import that never overwrites; Replay2 and STS2Dojo share by link or clipboard
  code; Rewind and Share hides the data in an image. Cairn has Import but no Export from Run History. A one-file tape
  is already the ideal unit to share.
- **Undone paths as first-class viewing.** 尖塔replay plays the final kept route by default with toggles for "show
  every save-load attempt" and "show the undo process", and replays Undo And Restart's undo, redo and re-pick. Our
  parked "Show the paths a reload undid" is the same idea; HomuraLog draws the alternatives as a branch tree, a model
  for showing Back and Take over forks.
- **Viewer touches.** Spire Replay: a "best turn" jump, a one-line summary per room (damage taken, gold, what was
  upgraded), an "after each room: continue / autoplay / replay room / exit" prompt, and an honest "this fight may
  differ" divergence note. Replay2: boss portraits on the timeline. Spire Rewind: an offline HTML export of the whole
  run (timeline, HP, gold and deck curves) that a `cairn-tool` command could produce from a tape.
- **Live-run undo with fairness.** Rewind's Fair Mode locks rewind once new information is revealed and shows a NO UNDO
  badge and lifetime save-load counts. Worth copying for our planned undo in a live run: the tape can say honestly
  how many undos a run had. Combat Undo's co-op vote (every player accepts) and QuickLink's host rollback with
  auto-rejoin are the two co-op models.
- **Run History filters.** Run History Plus (350 subs, used by OnePunMan_) already does search and filter on the Run
  History screen (outcome, character, game type, player count, relic filter, sort by date, badges, run time). Our
  "Search and filter past runs" idea should look at it first, and perhaps not duplicate it: the tapes could appear
  through the same screen.
- **Provenance.** SpireLog records the game DLL hash and mod list and marks a run `archive_complete=false` when replay
  anchors are missing; 尖塔replay and Spire Rewind refuse other builds. Cairn's mod build check (Playback 0.25.0) and
  integrity counts already cover this.

**What Cairn already does better.**

- **Exact, verified replay.** Every record-and-watch mod replays decisions and hopes; a few stop when state differs.
  Cairn checks boundary anchors and per-action checksums for every player and reports the first divergence, has a
  headless check over 69 route-A tapes and a regression lane.
- **Seek and Back from the tape alone.** Checkpoints in the tape give a 0.9 s median seek to any room and Back into any
  earlier room. Most watchers only fast-forward ("jumps run at full speed"); RunReplays keeps a `run.save` per floor
  beside its log, the nearest thing.
- **Co-op.** Cairn replays co-op tapes with every teammate's decisions, mod messages and per-player unlocks; only
  尖塔replay claims co-op whole-run replay. Every resume-from-floor mod is single-player only.
- **Mods.** Mod state, declared config, mod-screen picks and console commands are recorded and replayed; the others
  say "same mod versions required" at best.
- **One crash-safe file.** One `.cairn` valid at every moment (tested by a crash at every byte), about 60 KB for a
  48-floor run with every room's save inside. Run Resumer advertises "much smaller than the STS1 Run Resumer"; the
  snapshot-per-room mods keep loose saves and cap them (Hindsight keeps 2 runs by default, SpireReplay 10).
- **A tape is a complete record.** Resume-from-floor mods only have room snapshots, so you can't watch what happened
  inside a fight; Cairn can do both once Take over lands.

## The streamers: which replay mod they use

Source: each channel's public Nightbot `!mods` command (read 2026-12-13; Nightbot doesn't date its commands, so a list
may be a few weeks old). Their Twitch About pages list no mods.

| Streamer | `!mods` says | The replay mod it means | Confidence |
|---|---|---|---|
| NaveGreed | "Slay the Relics Exporter, BaseLib, Hindsight"; a `!hindsight` command links [Nexus 925](https://www.nexusmods.com/slaythespire2/mods/925) | **Hindsight Run Resumer** (lordlandmaster): replay an old run from a chosen floor, from Run History | **High**: the command names it and links it. [nightbot.tv/t/navegreed/commands](https://nightbot.tv/t/navegreed/commands) |
| OnePunMan_ | "BaseLib, Slay the Relics, RunItBack, Run History Plus" | **RunItBack**, a fork of Hindsight. Two Workshop items carry the name: the original (beta v0.109 only, [3771829763](https://steamcommunity.com/sharedfiles/filedetails/?id=3771829763)) and a maintained "v0.111 fix" ([3809827454](https://steamcommunity.com/sharedfiles/filedetails/?id=3809827454)); which one isn't stated. Plus **Run History Plus** (vmService) for filtering Run History | **High** that it's RunItBack; **low** on which upload (the fix is the one that works on current builds and has 6x the subscribers). [nightbot.tv/t/onepunman_/commands](https://nightbot.tv/t/onepunman_/commands) |
| JapaneseExport | "Slay the Relics, Intent Graph, Run Resumer. See !sts1mods for Spire 1" | **Run Resumer** by vmService on the Workshop ([3842331292](https://steamcommunity.com/sharedfiles/filedetails/?id=3842331292)), the STS2 mod of that name | **Medium-high**: the name is given, the list is for STS2 (STS1 mods are a separate command), the only STS2 "Run Resumer" found is vmService's, and vmService is in JapaneseExport's circle (on the channel's supporters list and its `!decklists`). Not stated outright. [nightbot.tv/t/japaneseexport/commands](https://nightbot.tv/t/japaneseexport/commands) |

So **none of the three uses a watch-a-replay mod**: all three use the Hindsight family of "resume from a floor in Run
History" (Hindsight → RunItBack → Run Resumer, which credits Alchyr's STS1 RunResumer). Slay the Relics is a Twitch
extension exporter (the deck and relics overlay), not a replay mod. Nothing found ties any of them to RunReplays,
Rewind or a record-and-watch mod. Also looked at, with nothing found: Twitch About pages, StreamElements, twitchmetrics
and twitchtracker stream titles, YouTube and Reddit searches, and every mod description below (no comments were read).

## A. Record and watch (closest to Cairn)

| Mod | Records | Plays back | Co-op | Format | Updated | Popularity | Note |
|---|---|---|---|---|---|---|---|
| **RunReplays** (boardengineer, "Pasha"). [GitHub](https://github.com/boardengineer/RunReplays), [Workshop 3759973128](https://steamcommunity.com/sharedfiles/filedetails/?id=3759973128), [Nexus 158](https://www.nexusmods.com/slaythespire2/mods/158) | A command-by-command log: card plays with targets, end turn, potions, selections, map, rewards, events, shop; written at each game save, per floor, beside that floor's `run.save` | From the main menu, to or from any floor, one floor only; overlay with step and animation speed; **play the rest of the run** (take over) | Not stated | Plain-text commands, one per line (`logs/{seed}/floor_{n}/actions.sts2replay`); needs BaseLib | 2026-10-23 (v0.3.1-beta, beta branch) | Workshop 72/205; Nexus 303/3; 12 stars, MIT | The one FEATURE-PARITY means by "RunReplays logs" (it is an STS2 mod, not STS1). Beta adds "Play a stream fight" from the author's Chat Slays the Spire stream site, a file bot bridge and a fight autopilot. The import we parked would read these logs |
| **Spire Replay 战斗回放** (Twilight Sparkle). [Workshop 3810215562](https://steamcommunity.com/sharedfiles/filedetails/?id=3810215562) | Whole run in the background, including console commands | In the engine. F8 browser, also from Run History; pause, jump to a turn or floor, one fight only; 1x/2x/4x and a base card delay; progress bar; prompt after each room; divergence warning | No (marked in the list) | One `.srr` per run; export and import | 2026-09-29 | 29/54 | Best viewer UX of the group |
| **尖塔replay / Spire Replay** (樱井咲夜). [Workshop 3828873686](https://steamcommunity.com/sharedfiles/filedetails/?id=3828873686) | Route, choices, actions, save-load attempts, Undo And Restart's undo/redo | From Run History. Pause, step, speed, back one action in a fight, drag-to-seek, jump to a room; kept route by default, toggles for all attempts and the undo process; isolated progress | **Yes, with a teammate view** (hand, HP, block, energy, relics, potions; kept across Back and seeks) | Local, linked to the history entry; same game build and gameplay mods required | 2026-11-13 (v1.5.0; v0.107.1, v0.111.0, beta v0.113.0) | 28/42 | The most complete competitor; closest to Cairn's seat choice and "paths a reload undid" |
| **SpireReplay** (neon2nd). [Workshop 3808292019](https://steamcommunity.com/sharedfiles/filedetails/?id=3808292019), [GitHub](https://github.com/Shallowlanding/SpireReplay) | Fight actions; whole runs (last 10) | After a save-load, replay a past attempt up to a chosen stop; whole run in a same-seed custom run; stops when state differs | Fight replay, host-driven, waits for everyone ready | `%AppData%\SlayTheSpire2\SpireReplay\recordings`, share codes | 2026-11-28 | 31/70 | |
| **塔2回放 Replay2** (AnyMoonS). [Workshop 3846125849](https://steamcommunity.com/sharedfiles/filedetails/?id=3846125849) | Cards, targets, potions, route, event, shop and rest choices; can start from an existing save | Main menu "Replays"; Space pauses; click the timeline to seek; boss portraits jump to fights; follows the kept route after a reload | Not stated | Local JSON in `replay2-runs`; share links | 2026-11-28 | 11/17 | "Inspired by League of Legends replays". STS1 sibling: Replay1 |
| **STS2PGN** (PreCog). [Workshop 3790144369](https://steamcommunity.com/sharedfiles/filedetails/?id=3790144369), [GitHub](https://github.com/AlphaSpire2/sts2pgn) | Decisions, events, state observations, hashes, compatibility data; flushed at once | Console `drive`, `step` (F8), **`handoff`** (play part, then hand over); no checkpoint restore | Single-player | `.sts2pgn` text, "inspired by chess PGN", gzipped when done | 2026-11-20 | 8/18; 0 stars | Almost Cairn's old SPGN idea, independently |
| **Spire Rewind – Checkpoints, Undo & Run Replay** (Ckoala). [Workshop 3836024192](https://steamcommunity.com/sharedfiles/filedetails/?id=3836024192), [GitHub](https://github.com/PingChunChung/spire-rewind) | A checkpoint at every game save, a choice log, fight decision points, the game's own `.mcr` combat replays | Rewind to a floor (after a recovery copy; refuses on a Steam Cloud mismatch); **exports the run as one offline HTML page** | Single-player | Files under `modded/profileN/rewind/`, HTML, a Python CLI | 2026-11-08 (v0.107.1 tested) | 10/42; MIT | Save-safety rules worth copying for Take over |
| **SpireLog** (Arima). [Workshop 3762521350](https://steamcommunity.com/sharedfiles/filedetails/?id=3762521350) | GUI actions, state, offered choices, RNG counters, hashes, native save checkpoints, DLL hash, mods | None ("for strict replay and research") | Single-player | `%APPDATA%\SlayTheSpire2\sts2_recorder\data`, `archive_complete` flag | 2026-07-18 | 8/26 | Records offers, like our planned E17 |
| **HomuraLog** (CircleCly). [Workshop 3804053653](https://steamcommunity.com/sharedfiles/filedetails/?id=3804053653) | The combat lines explored across save-loads | A branching timeline graph; "jump to this timeline" replays the path | Off in multiplayer | `HomuraLog/timelines-v1` | 2026-09-22 | 42/89 | Branch tree view |

Two mods say the game has its own combat replay: Rewind's turn undo "uses the game's own combat replay system" at 25x,
and Spire Rewind archives the game's `.mcr` files. Cairn Playback already stops `latest.mcr` being written while
fast-forwarding (FEATURE-PARITY).

## B. Resume from a floor (what the streamers use)

| Mod | What it does | Co-op | Updated | Popularity |
|---|---|---|---|---|
| **Hindsight Run Resumer** (lordlandmaster). [Nexus 925](https://www.nexusmods.com/slaythespire2/mods/925), [GitHub](https://github.com/Landmaster/Hindsight) | Click a floor in Run History, replay from there (nothing saved); keeps the last 2 runs' data by default; needs BaseLib. "Akin to Run Resumer from StS1" | Not stated | 2026-08-19 | Nexus 969/6 (726 unique); 5 stars |
| **RunItBack** (Cyrix). [Workshop 3771829763](https://steamcommunity.com/sharedfiles/filedetails/?id=3771829763) | Derived from Hindsight (Apache 2.0): a snapshot after each room, resume from Run History, migrates Hindsight snapshots, retention setting; resumed runs not saved by default | Single-player | 2026-07-26 (beta v0.109 only) | 107/345 |
| **RunItBack (v0.111 fix)**. [Workshop 3809827454](https://steamcommunity.com/sharedfiles/filedetails/?id=3809827454) | The same, fixed for v0.111 | Single-player | 2026-09-28 | 601/801 |
| **Run Resumer** (vmService). [Workshop 3842331292](https://steamcommunity.com/sharedfiles/filedetails/?id=3842331292) | Right-click a floor in Run History; export and import runs as `.zip` (drag onto the window); disk-use management; "much smaller than the STS1 Run Resumer" | Single-player | 2026-12-10 | 735/832 |
| **Retry** (sts2mods1). [Nexus 992](https://www.nexusmods.com/slaythespire2/mods/992) | "View Acts" from Run History; a node starts a same-seed custom run with that floor's deck, relics, HP, gold and potions; works on runs from before install, but combat RNG drifts. Pairs with Run Table ([Nexus 995](https://www.nexusmods.com/slaythespire2/mods/995)) and Timeline ([Nexus 993](https://www.nexusmods.com/slaythespire2/mods/993)) | Player switcher on co-op maps | 2026-05-23 | 485/3 |
| **Rewind and Share 历史记录回溯与分享**. [Workshop 3809760902](https://steamcommunity.com/sharedfiles/filedetails/?id=3809760902) | Re-enter a run from a history node, one in-progress save per history entry; export the full data as an image | Not stated | 2026-11-12 (beta v0.113+) | 117/? |
| **Seedline** (asHOH). [Workshop 3843171761](https://steamcommunity.com/sharedfiles/filedetails/?id=3843171761) | Reworks RNG so unrelated actions don't change later luck; compare runs floor by floor; replay a seed from Run History | Off in multiplayer | 2026-12-12 (v0.115.0) | 1,037/1,165 |
| **STS2Dojo** (carlineng). [Workshop 3758840693](https://steamcommunity.com/sharedfiles/filedetails/?id=3758840693) | Replay one fight from history; share seed-pinned fights as clipboard codes | Not stated | 2026-07-09 | 39/? |
| **RelayTheSpire Companion**. [Workshop 3778996005](https://steamcommunity.com/sharedfiles/filedetails/?id=3778996005) | Uploads runs to a website, live broadcast, replay a floor in-game | Host captures co-op | — | 59/87 |

## C. Undo and rewind in a live run

| Mod | What it does | Co-op | Updated | Popularity |
|---|---|---|---|---|
| **Quick Restart 2** (Erasels). [Workshop 3737322022](https://steamcommunity.com/sharedfiles/filedetails/?id=3737322022) | Reload the room from the last save | Single-player | 2026-08-15 | 335,299/478,461 |
| **Quick SL** (JMC). [Workshop 3747539544](https://steamcommunity.com/sharedfiles/filedetails/?id=3747539544) | One-key save-load | Yes | 2026-12-10 | 212,585/258,100 |
| **Rewind / 皮皮倒带** (PiPiFanDev). [Nexus 211](https://www.nexusmods.com/slaythespire2/mods/211), [Workshop 3747557762](https://steamcommunity.com/sharedfiles/filedetails/?id=3747557762) | F4 turn rewind, turn history, rewind from the death screen, F9 room checkpoints with a list, Fair Mode and a NO UNDO badge | Single-player; QuickLink online | 2026-11-18 (v0.10.3) | Nexus 20,168/235; Workshop 77,033/102,323 |
| **QuickLink** (same author). [Nexus 280](https://www.nexusmods.com/slaythespire2/mods/280), [Workshop 3747557834](https://steamcommunity.com/sharedfiles/filedetails/?id=3747557834) | Host rolls the party back; clients auto-rejoin | Yes | 2026-11-19 | Workshop 48,638/68,126 |
| **Undo And Restart** (yuudong123). [Workshop 3747517414](https://steamcommunity.com/sharedfiles/filedetails/?id=3747517414) | Undo/redo on the arrow keys, F5 restarts the floor, action-history tab | Not stated | 2026-12-12 | 10,171/13,551 |
| **UndoAndRedo** (Jiesi Luo). [Nexus 16](https://www.nexusmods.com/slaythespire2/mods/16) | Full combat snapshot before each action | Single-player | 2026-03-18 | 9,967/110 |
| **Undo the Spire 2** (kefangc). [Workshop 3747812949](https://steamcommunity.com/sharedfiles/filedetails/?id=3747812949) | Combat undo/redo | Not stated | 2026-08-08 | 474/1,628; 51 stars |
| **Combat Undo (Multiplayer Supported)**. [Workshop 3802124329](https://steamcommunity.com/sharedfiles/filedetails/?id=3802124329) | Action-history picker; in co-op everyone accepts | Yes | 2026-11-28 | 32/56 |
| **UnDoFloor** (SEISHIROU9). [Workshop 3806367581](https://steamcommunity.com/sharedfiles/filedetails/?id=3806367581) | Two restore points per floor; abandoned timelines kept and re-enterable | Single-player | 2026-12-03 | 195/367 |
| **Time Machine – Undo & Reroll** (gasrat). [Workshop 3816214795](https://steamcommunity.com/sharedfiles/filedetails/?id=3816214795) | Undo for Ancients, events, rewards, shops, rest sites, fights | Not stated | 2026-12-12 | 177/388 |

Smaller ones seen by title only: Save & Load ++, 时序回溯 Spire Rewind, 回合撤回与死亡撤回, SpireUndo, spireCtrlZ, Path
Rewind, Time Rewind, Card Undo, Reward And Map Undo, Rewind the Spire, Combat Undo (Nexus 716), Party Combat Reset
(Nexus 1159), Record And Redo For Multi SL (Nexus 518), CardOrderMemory (Nexus 1590).

## D. Saves, logs, history and spectating (no replay)

- Save archiving: **STS2Saves** ([Nexus 459](https://www.nexusmods.com/slaythespire2/mods/459), 707/5; single and
  co-op host saves), More Saves (Nexus 225), MultiplayerSaveSlots, BetterSaves.
- Run History: **Run History Plus** (vmService, [Workshop 3843926787](https://steamcommunity.com/sharedfiles/filedetails/?id=3843926787),
  350/399, 2026-12-10): filters by outcome, character, game type, player count and relics; sorting; a quick run picker.
  Also Detailed Run History, Run History Manager, Spire Archive, Run Table (Nexus 995), LookBack (Nexus 1302).
- Logs and stats: Adventure Log (Workshop 3748601333; Nexus 595 moved there), STS2CombatLogMod (Nexus 100), Who
  Carried? 2.0 (94,662 subs, co-op stats), BTS, AnalyticsTelemetry (NDJSON), SpireLink (live dashboard), AutoSLCut
  (marks save-loads in a timeline JSON to cut OBS footage).
- Live spectating in co-op: Co-op Spectate, Teammate Spectate. Bots with take-over: STS2 AI Agent (F7 takes over from
  the AI), HermesBridge (Nexus 636).

Checked and rejected (not about runs): Nexus 69, 293, 896, 579, 537, 29, 345, 264, 722, 178, 908, 349; Workshop
ReplayMaster, EffectiveReplay, HiddenGemReplayAll and R9 (about the in-game Replay keyword or a looping mode).

## E. Slay the Spire 1, briefly

- **RunResumer** (Alchyr, [GitHub](https://github.com/Alchyr/RunResumer)): resume a past run from a floor; the model for
  the whole STS2 resume family.
- **Undo the Spire** (filippobaroni): combat undo, about 28k Workshop subscribers.
- **Replay1 塔1回放**: STS1 sibling of Replay2. **CommunicationMod**: the external bot protocol.
- **"Retry the Spire"** as FEATURE-PARITY names it was not found as an STS1 mod. The nearest are STS2's Retry (Nexus
  992) and a GitHub fork, [retry-the-spire](https://github.com/666666lyc/retry-the-spire), of sts2mods' Retry that resumes from any
  visited map node, with multiplayer. FEATURE-PARITY's parked "Import RunReplays logs and Retry the Spire snapshots"
  therefore means two STS2 mods.

## Not verified

- Workshop and Nexus comments were not read. Nightbot commands carry no dates.
- Workshop searches covered the first one or two pages of "replay", "rewind", "undo", "run history", "record" and
  "spectate"; a Nexus API walk reached about 880 of 1,078 STS2 mods. A few small mods may be missing.
- Several descriptions are in Chinese only; the rows summarize the original text.
