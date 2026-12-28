# recorder/: Cairn Recorder (the `.cairn` world)

The new Cairn Recorder (design `../docs/design/next-format.md` 11.3 step 2): mod ID `CairnRecorder`, name "Cairn
Recorder", as the old one (design section 0). One build for game v0.111, v0.114 and v0.115
(`../src/CLAUDE.md`, "What differs between game versions"). It writes `.cairn` tapes (`../format/spec.md`) through
`../src/Cairn.Tape/`, compiled in as source; never copy the reader or writer here.

## Layout

- `src/CairnRecorder/`: `ModEntry` (Harmony, `RunStarted`), `RecorderConfig` (settings and storage), `Patches`
  (hooks), `RecordingSession` (+ `.Events`: game events to records), `Records` (record builders, game-free),
  `TapeSink` (the writer on a background thread), `TapeCatalog` (run key, resume planning, save hash), `GameFacts`
  (header facts), `Cbor` (the old `CMap`/`TMap` style to Cairn.Tape values), `Mods/` (ported mod inventory, mod state,
  declared config, BaseLib scan, mod net messages).
- `tests/CairnRecorder.Tests/`: unit tests of the game-free files (compiled in as source, no game assembly).
- `content/CairnRecorder/`: the package (manifest in git; `build.ps1` copies the DLL and license in).

## Where things go

- **Storage** (design 3.3, rule R5; 1.8.0): the folder the game's `ModStorage.For("CairnRecorder")` gives this mod,
  `user://{platform}/{userId}/mod_data/cairnrecorder-7a75b30c05ff7899/data/` (the id in lower case, then 8 bytes of
  its SHA-256: `ModStorageRules.FolderNameFor`), with `tapes/<seed>_<character>_<mode>_<start time>.cairn` plus its
  `.tail` sidecar (the stem at most 50 characters, `RunKey.Stem`: a long seed or character ID is shortened, never the
  mode and start time; before 1.13.1 the whole stem was cut at 50, which dropped the start time of a mod's long character
  ID such as `CHARACTER.HEXAGHOST-HEXAGHOST`, and a resume still finds such a tape by its old stem; the header decides
  which run a tape is, a taken name gets `_2`, `_3`), and `config.json`. Through `src/Cairn.Mods` (`ModFiles.For`, `IModFiles`): the game's `ModStorage`
  on v0.115 and later, plain files in the same folder, with its names, temp files and whole-file writes, on v0.111 and v0.114
  (`RecorderStorage` in `RecorderConfig.cs`; the backend is picked at run time, `GameHas.ModStorage`). The
  account folder's name is the Steam ID: never log or print the full path.
  - **Why:** Mega Crit's rules (megacrit.com/sts2-mod-rules, read 2026-12-12), rule 5 "No Global Filesystem Access":
    `ModStorage` is not enforced yet, but "we encourage everyone to migrate", and they "plan to later require that all
    new mods use the dedicated mod storage location" (the reason given: token-stealing malware). Mods that predate the
    rules get a pass on updates unless an update breaks a new rule. No file size limit is stated.
  - **The writer on `ModStorage`:** the tape is only ever appended to (the lead and header, then one body chunk per
    cut, then the index chunk and trailer in one append); nothing earlier is written over. A resume that drops a torn
    last chunk, and the repack, replace the whole file (`WriteBytes`: a temp file, then a move). The tail sidecar gets
    one `AppendBytes` per record (each record durable, as before) and is replaced, emptied, at each cut. `AppendBytes`
    opens the file, writes, fsyncs and closes on every call, which is what the plain-file sink did too, so a record
    costs the same (about 1.5 ms, on the writer thread). A crash mid-append leaves part of the chunk at the end, as
    before: the reader finds it by its CRC and drops it, and the records are in the tail.
  - **Migration:** Recorders before 1.8.0 kept the same files in `mod_data/CairnRecorder/` (the id as written). At
    start, before anything is recorded, `RecorderStorage.Migrate` copies each one into the new folder (`WriteBytes`),
    reads it back, compares, and only then deletes the original; a file of the same name already there with other
    bytes is left, and so is the original (logged); a `config.json` already there wins. A crash anywhere leaves the
    original or a verified copy. The log says what moved. This reads the mod's own old folder with plain file calls
    (`ModStorage` reaches only its `data/`); it can go once players have moved.
  - **Other mods' files** (1.9.1): the mod inventory's file hashes, a mod's manifest for its declared config and the
    files declared config names are the only reads outside this mod's storage, each through `Cairn.Mods.OutsideFiles`
    (the game has no supported call for them; `../src/CLAUDE.md` "Outside reads"). The manifest is `<id>.json` alone
    when the mod has one (before 1.9.1 every top-level JSON file was tried when it had no `spgn` block).
  - **Linux:** the old folder was `CairnRecorder` on a case-sensitive file system, where `ModStorage` would have used
    another folder; the new name is lower case with a hash, the same on every OS, so the case problem is gone.
- **Settings on the game's Mods screen** (1.16.0, `ModsScreenSettings.cs`): with this mod selected in main menu → Mods,
  a small panel under its name (Harmony postfixes on `NModInfoContainer.Fill` and `Clear`, as Run History Plus and Run
  Resumer do theirs) with a check box for `record_take_over` and (1.18.0) one for `record_attention`;
  each change is written to `config.json` at once (`RecorderConfig.Save`, keys it does not know kept). Not BaseLib's
  config screen: a class built on BaseLib's config class makes the whole DLL fail to load without BaseLib (the game
  reads every type of a mod's DLL, and of its `extra_dlls`), and the game has no optional dependency (2026-12-13).
  sts2-envs deletes this `config.json` at each launch of a lean `cairn` env, so a change there lasts one launch.
- **Config** (`config.json`): `enabled`, `record_take_over` (1.15.0; off by default from 1.17.0: when on, a run Playback hands over is recorded as a
  branched tape), `record_attention` and `min_hover_ms` (1.18.0, "Attention and offers" below), `record_checksums`, `dump_combat_states` (cap 8), `record_unsaved_runs`
  (off by default; replays are unsaved runs, so a dual-run env turns it on), `repack`, `mod_state`,
  `mod_state_exclude`, `mod_state_changes`, `config_scan`, `check_round_trip` (unset: follows `record_unsaved_runs`;
  `check_raw_inputs` before 1.9.0), `record_replays` (1.7.0, a test option, off: a run the new Cairn Playback drives,
  `PlaybackLink` reading its `PlaybackStatus.DrivesRun` by reflection, is never recorded, whatever `record_unsaved_runs`
  says; sts2-envs turns it on for a `rerecord` launch only. The old Playback has no `DrivesRun`, so route-A re-records
  follow `record_unsaved_runs`).

## What a session writes

- **New run:** header (registry 1; caps 1 2 3 4 5 7 11 13 14, plus 8 with dumps, 10 with `record_attention` and 12 in co-op), Boundary run start,
  point-0 Checkpoint (`RunManager.ToSave(null)` at `RunStarted`; skipped if the game cannot save there yet).
- **Every save the game makes** (`SaveManager.SaveRun` prefix, called whether or not the run saves, so replays get
  them too): point 1 at a map move (a body-chunk cut first), 2 at a fight's end, 3 when an event room ends. The save
  is `ToSave(preFinishedRoom)` as JSON, with counters (public `NextActionId`, `NextHookId`, `ChoiceIds`,
  `GetNextRewardIds()`), combat leftovers (key 6: each player's turn number, phase, energy and stars from the last
  fight, which the state checksum reads and the save lacks; absent before the first fight), mod state (key 7) and the
  save schema version. The room-entry Boundary's key 41 names it. A fight end's checkpoint (1.6.0) reads key 6 once
  the fight's end settles: the game saves inside its combat end, and a fight won as the enemies' turn ends switches
  sides after that save, counting the turn up (`CombatManager.EndEnemyTurn`: its `IsCombatEnding` guard is false once
  the combat is over; 29NTCMDF6R1Q #1265 had turn 2, the room's next checkpoint turn 3). So the checkpoint (save,
  counters and mod state taken at the save) and the records after it are held and written in their order at the
  side switch (`CombatManager.TurnEnded`), else before the next input record (action, choice, claim, purchase, rest
  option, message, console command, mod pick, Session), checkpoint or room boundary, or at the session's
  end (`RecordingSession.cs`, `_heldFightEnd`).
- **Event fight start** (1.10.0; format spec 5.4, point 4): a fight an event starts without leaving the event
  (`RunManager.EnterRoomWithoutExitingCurrentRoom`) has no game save at its start, so a seek to it loaded the event's
  room entry and replayed the event (ER0ZY92QYFGU floor 38's Battleworn Dummy: 3.5 s). `RoomEnteringPatch` (a prefix on
  the private `RunManager.EnterRoomInternal`) writes a checkpoint there, before the fight room's hooks and before its
  monsters are made: `ToSave(null)` with the fight as the save's `pre_finished_room`, not finished
  (`EventFightSave`: the fields of `CombatRoom.ToSerializable`, which throws for an unfinished event fight). A
  combat-layout event's fight (1.11.0; Punch Off, The Lantern Key: the game's fight room has `ShouldCreateCombat` false
  and is the combat state `EventCombatSynchronizer.InitializeForEvent` made as the event was entered, the monsters'
  HP rolled from the run's Niche stream there) gets one too: `EventLayoutBuiltPatch` notes the run's and players' RNG
  before and after `InitializeForEvent` (`RunRngSnapshot`, `LayoutRolls`), and the fight's save gets the streams that
  moved put back to before (`RngRewind.Plan`), so a load that enters the event again makes the same monsters and
  ends at the fight's RNG. Only if nothing drew from those streams since and no player's RNG moved; else none (logged).
  Before 1.11.0 these got none (their rolls were behind the save: a load made the monsters twice). Re-recorded
  TP82NXS6L4Y2 (floor 15 Punch Off, `tapes\rra21-mev`): point 4 at #505 with Niche 2 back; it needs Playback 0.21.0.
  Route A holds no Lantern Key fight (its three Lantern Key floors took the other option) and The Architect has no fight. Any other fight
  whose monsters were made before its room gets none. Same body chunk (no cut), the fight's room-enter Boundary names it (key 41), mod state
  read only (`ModStateOf`: no digest or change records, which follow the game's saves). A resume never matches it
  (`TapeCatalog.PlanResume`: a save and quit in that fight continues from the event's room entry). The fight's end
  already had its fight-end checkpoint (point 2, `SaveRun(combatRoom)` with `parent_event_id`).
- **Resume** (a save loaded: `RunState.FromSerializable` prefix): the loaded save's hash (JSON without `save_time`,
  `num_reloads`) against the in-progress tapes of the same run key, each checkpoint's save put through the game's own
  load round trip first (`SaveManager.FromJson` then `ToJson`: the game's load is lossy, so a save never equals the
  checkpoint it came from as written; found in a played save and quit, 2026-12-11), and without the map's drawings the run's clock and the history's event texts , keys sorted (1.21.1 to 1.22.2:
  each machine of a co-op run writes them its own way, so a joiner's resume was a gap), and without `platform_type` (1.22.5: the save a
  host sends says `none`, a Steam joiner's own `steam`; test games over ENet have `none` on both sides, so only a real Steam run showed it): continue, rollback or gap in that tape (a new
  segment, Session record, point-0 Checkpoint of the loaded save), else a new tape that starts mid-run (header 143).
  Closed or damaged tapes are never resumed.
- **A joiner's start time** (1.27.1). Each machine stamps a new co-op run with its own clock
  (`RunManager.SetUpNewMultiplayer`, `DateTimeOffset.UtcNow` in whole seconds); a continued run has the stamp of the host's
  save (`SetUpSavedMultiplayer`). So at the first rejoin a joiner's tape carries another start time than the save whenever
  the two stamps fall in different seconds: with the clocks and the begin message D seconds apart, in about D of the runs
  (a third at 0.3 s), in all of them from 1 s on. Before 1.27.1 the tape split there: the first one never closed, a second
  one from mid-run (found 2026-12-18, `coop-four` fast). The host and single player are never affected: only they write
  saves, so theirs holds their own stamp. Now a joiner (`GameFacts.IsJoiner`) with no tape under the save's start time looks at
  its other tapes in progress of that seed, character and mode (`TapeCatalog.PlanOtherStart`): one that went on from a
  save with this start time before (its point-0 checkpoint says so) is this run's; else one that holds the loaded save as a
  checkpoint, with run timers within 10 s, and stamps within 10 s or at least 2 minutes of play (a wrong clock moves the
  stamp, not the timer). Two that fit, or none: a new tape, as before, so a first rejoin whose save the tape does not hold
  (played on without this player) still starts one. `start_time` is out of the save hash. The header keeps the
  joiner's stamp; the claims' key 5 (format spec 4) has the host's, which names the `.run` on every machine, and Playback
  0.50.1 matches Run History, player names and re-records (header key 146) by it. `names.json` gets the run under both stamps.
  Proof (2026-12-18, v0.115.0, a two-player drive whose joiner's stamp a test mod moved): 1 s off with two save and quits, and 7
  minutes off with one: one closed tape a player, `Cairn.Tape.Check` clean, all four replayed as each player clean.
- **Session in place** (1.3.0; format spec 5.6, Session key 42 = 3): while recording a replay (`record_unsaved_runs`),
  a fast-forward of the action IDs back to 0, or of the hook or choice IDs to below where they stand (`ActionIdLoweredPatch`
  and the next two in `Patches.cs`; Playback sets the action IDs one back for a card clicked behind Headbutt, no reset: before 1.27.2 that wrote a Session
  into the middle of the fight, and a take-over's branch or a re-record differed from there), is the replayer resetting the counters at the replayed tape's resume without a reload (the old
  Playback's `ResumeReload` in a dual run, the new Playback's own): one Session with key 42 = 3 before the next record.
  The game calls these fast-forwards only from its multiplayer test scene, and a replayer's load sets them upwards on
  fresh synchronizers, so nothing else writes one. Before 1.3.0 a dual run's `.cairn` had the counters restart there
  with no marker, and the new Playback diverged after every resume of a route-A tape.
- **A tape never outgrows what a reader takes** (1.22.4, format spec 6.4): the shared writer refuses the record that would pass a limit
  (a save over 4 MiB, 128 MiB of records, a file of 3 MiB), and the sink stops there as at a full disk: the log says which, the
  tape stays in progress and reads. The largest tape so far is a twelfth of the nearest limit.
- **A Cook's deck positions** (RestOption key 3) are each written once from 1.22.3: the choice that picks the cards and their removal
  from the deck both gave them, so Cook had them twice (`[11,7,11,7]`). Playback does not read the list.
- **Meaning-level records**, ported from cairn-old-spgn `recorder/src/CairnRecorder/RecordingSession.cs` (v0.113+
  branches): Action, Aux (hook actions, resumes, cancellations, events, rests, treasure, card selects, rewards, shop,
  Crystal Sphere), Choice, Boundary, Checksum (dumps as bytes), RewardClaim, ShopBuy, RestOption, PlayResolved,
  NetMessage (teammates', mods'; a mod's message the bus releases inside `RunManager.Launch`, before the session starts, is held and written after the start records with key 8: `Mods/HeldBeforeRun.cs`, 1.4.0), ModState (occasions 1-3), ModChoice (16, 1.4.0: `Mods/ModChoices.cs`; a screen pushed onto the overlay stack by a mod's code, outside `CardSelectCmd` and `PlayerChoiceSynchronizer`, is watched through its `TaskCompletionSource` fields, and a completed task's result is written with the RNG streams that moved while it was open, unless a Choice of the same player covers it), ConsoleCommand and ConsoleResult (15, 17: `ConsolePatches`, every command through `DevConsole.ProcessCommand(Player, string, string[])` before its effects, then the game's answer and a seedless `fight`'s encounter seed; a co-op `ConsoleCmdGameAction`'s ID as key 5). New: ChoiceReserved (21; a reserved choice no player made,
  written when its action resumes, or before the next checkpoint outside combat) and RewardSetBegun (22).
- **Reward claims** (1.9.0; format spec 5.7): a RewardClaim carries the reward set's ID and the reward's position in it
  when it was selected (keys 10 and 11), from one prefix on the game's private `SelectRewardForPlayer(state, reward)`,
  which every player's pick goes through (`RewardSelectedPatch`; without it the local picks come from
  `SelectLocalReward`, without the slot). A card, removal or upgrade reward's claim is written once its pick completes it; what says it was opened is its
  Opened record (below).
- **Direct end turns** (1.14.0; format spec 5.7, aux `end_turn`): `DirectEndTurnPatch`, a prefix on the game's
  `PlayerCmd.EndTurn`. The end-turn button goes through `EndPlayerTurnAction` (an Action record), and a card (Void
  Form) or a death calls the command from inside a running action; a call with no action running, for the local player,
  alive, in a fight, whose turn has not ended yet, is an input no Action holds, written as `end_turn` with the turn
  number and the call's `canBackOut`. The game's AutoSlay ends turns this way, and so did STS2PGN's script mode: every
  Cairn tape recorded while it drove 5VXK7DT52H1H (1.13.1) stalled at floor 2's first turn, waiting for an end of the
  turn the tape never held (`docs/research/REPLAY-MODS-TIER2.md`).
- **Round trip** (`check_round_trip`, `RoundTrip.cs`): an Action's and a Choice's bytes are read back with the game's
  `PacketReader` and must write the same bytes; a failing type gets one Fault.
- **Raw inputs** (1.5.0 to 1.8.0; taken out in 1.9.0, design 6, `docs/RAW-FEED.md`): the local player's out-of-combat
  messages were RawInput records (kind 18, key 40), captured by a transpiler on the synchronizers' `SendMessage<T>`
  calls. **Never patch `SendMessage<T>` itself** if anything like it comes back: the message classes share one compiled
  generic body and Harmony's replacement casts every call to the instantiation it was made from
  (`InvalidCastException`; the reward screens stopped opening). Kind 18 and key 40 are free (registry 7).
- **End:** `RunManager.OnEnded` postfix: run-end Boundary, then (format spec 5.9) a **RunEnd** record (kind 23) with the
  result and (1.13.0) the game's own history entry, the `RunHistory` it writes as the `.run` (key 11), so Playback draws
  a tape with no `.run` exactly as the game draws that `.run`, on other versions through the game's migrations. A
  postfix on `SaveManager.SaveRunHistory` keeps the entry the game writes. For a run the game doesn't keep (a replay),
  `RunHistoryCapture` (`Patches.cs`) calls the game's `CreateRunHistoryEntry` on `__result.run` (the final save) with the
  write skipped and `RunManager.History` put back, so nothing goes into the game's history (R5); on v0.115 with the
  dread streak read in the OnEnded prefix, before the game updates the progress save. 1.12.0 wrote the final save
  itself (keys 3, 4, 8, 9, 10). Then close with claims, repack at q11 (background thread). `RunManager.CleanUp` (save
  and quit) leaves the tape in progress.
- **The game's quit** (1.9.2, `GameExit.cs`): every exit (the menu's Quit, the window's close button and Alt-F4 through
  `NGame._Notification` and `NGame.Quit`, the game's error quits, another mod's `SceneTree.Quit` such as the Playback
  check) ends in `SceneTree.Quit`; Godot then takes the tree down on the main thread while .NET still runs. A plain
  `Node` under the root (no script of ours), added deferred so it leaves before the game's own nodes, hears
  `tree_exiting`: the open session is detached as at a save and quit (held records written, tape in progress), and
  `TapeSink.FinishAll` waits for every writer's backlog, close and repack while they make progress: it gives up, and
  logs what is left, after 5 s with no step done (a stuck disk) or 30 s in all (a repack cut short is harmless: the next
  launch repacks). **Why:** the writer is a background thread and
  nothing waited for it, so on a busy machine a quit right after a run lost the tape's last records or its close, with
  nothing logged (two v0.115 re-records, 2026-12-12). A crash or a killed process gets no quit: the tail sidecar and the
  torn-chunk check cover it (`QuitTests`). `build.ps1 -SlowWriter` makes a test build whose writer waits 25 ms a
  record (`CAIRN_SLOW_WRITER`, output in `bin\vMMMM-slow`) to check it in the game.

## Branched tapes (1.15.0, Take over)

Cairn Playback 0.27.0's Take over hands its replayed run to the player (`../playback/docs/TAKE-OVER.md`).
`PlaybackLink.ListenForHandOffs` subscribes to `PlaybackStatus.HandedOff` by reflection at each run start until found;
on a hand-off, with recording on and no session open (a `record_replays` re-record already records the run), the session
starts a new tape `<stem>_takeN.cairn` (`TapeCatalog.BranchName`): `Cairn.Tape.TapeBranch.Build` makes its header (the
source's, key 121 set; key 6 stays the source's recorder) and the source's records before the copy end, byte for byte
(format spec 5.11), written first by `TapeSink.CreateBranch`; then the session records as any (no Session record, no
run-start ModState; mod state changes counted from the live save). The tape's bytes come with the event: nothing is read
outside this mod's storage. A branch is never resumed (`PlanResume` skips header key 121), and a branched run left without
ending (it does not save) is closed as abandoned with no RunEnd (`CloseUnsavedBranch`). `RunHistoryWritePatch` runs
first among the prefixes (1.15.0): Playback's driven-run guard skips `SaveRunHistory` and had kept the RunEnd's entry from
being built for every re-record since Playback 0.25.1.

## What a player opens (1.22.0)

An **Opened** record (kind 19, format spec 5.7, capability 13) as a player opens a shop entry, a rest-site option, a card, removal or
upgrade reward, or a chest, before anything it asks or does, for every player of a co-op run. One place of the game's for each,
which every player's opening goes through: `MerchantEntry.OnTryPurchaseUnsynchronized` (`ShopPatches`; only a purchase that can go
ahead, and never the game's own, which passes `ignoreCost`), `RestSiteSynchronizer.BeforePlayerOptionChosen`,
`RewardsSetSynchronizer.SelectRewardForPlayer` (`RewardSelectedPatch`) and `OneOffSynchronizer.DoTreasureRoomRewards`
(`ChestOpeningPatch`). The click is this record's input (think time), not the purchase's or option's written later. A choice
closed without a pick needs nothing more: the opening, an empty choice, and no purchase or claim. It replaced 1.21.0's
`shop_cancelled` (one day, no player had it) and 1.9.0's local card claims before their picks. Why, and what it took out of
Playback: `../docs/design/opened-record.md`.

A tape in progress from before 1.22.0 is not continued (`TapeCatalog.PlanResume`): its header promises no openings, so the run goes on
in a new tape that starts mid-run.

## Player stand-ins (1.23.0, format spec 5.14, capability 14)

A tape holds no player's account ID (`../docs/design/reports-and-sharing.md` 5.2). `StandIns.cs` (game side) and
`src/Cairn.Tape/PlayerIds.cs` (`PlayerNumbers`, `PlayerIdMap`, `IdScan`, game-free):
- **The numbers:** each session works them out from the run's players (`PlayerNumbers.Assign`): an ID below 2^32 stays
  (single player's 1, a local test game's 1, 1000, 2000), IDs from 2^32 up get the numbers after the largest small one in
  their own numeric order (a Steam run: 1, 2, 3…), so every machine and every rejoin gets the same ones. The local
  player's platform ID (it names the account folder in paths) is an alias of the local player's number.
- **Where:** every record and the header go through `PlayerIdMap.Apply` as `TapeSink.Append`/`Create` queue them: integer
  leaves and map keys, text (decimal IDs, a Steam account's number, the home, AppData and user data folders), byte strings
  (JSON as text, its gzip and base64 strings, the map drawings among them, unpacked, swapped and packed again; anything
  else by same-length swaps at every bit offset, as the game's `PacketWriter` writes a net ID). A save is replaced where it
  is made (`RecordingSession.Json`), so mod state's digests and a resume's hash are over the stand-ins.
- **Checksums** (kind 7): `StandIns.Checksum` serializes the state as the game does, swaps the IDs and hashes it with the
  game's XxHash32 (`System.IO.Hashing`, shipped with the game). With nothing to swap it must equal the game's value (counted,
  logged at the session's end if not). About 0.2 ms a checksum on this machine (2026-12-16, the Steam tapes' re-records:
  190 to 220 µs, a 16 ms frame has room for 70). The game's own value is never written.
- **A mod's message** in a run with account IDs must read back into its type and write the same bytes, before and after
  the swap, with no known ID left (`ModPayload`); else it is written with key 9 (why) and no payload. Generic: no mod named.
- **The last check** (`IdScan`, on the writer thread before each append): a record with any known ID, or any Steam ID, in
  any form is not written; a Fault (which form, never the ID) stands in its place and the sink stops, the tape in progress.
  A header with one throws before any file is made. Tested in `StandInTests`.
- **Resume:** the loaded save goes through the same map before `SaveHash`; a tape in progress without capability 14 is not
  continued (`PlanResume`). A branch (Take over) of a tape with stand-ins goes on with them; of an older tape, with its real
  IDs and no promise.
- **The log** (`ModEntry.Log`) goes through the same text replacement: no ID or home folder in the game's log from here (1.23.1: `StandIns.Scrub` lazily picks up the local account ID if Steam initializes after `ModEntry.Initialize()`).
- **Local name cache (1.24.0):** for co-op runs (never replays), `StandIns.SaveNames` writes sanitized display names keyed by stand-in number into `data/names.json` (`src/Cairn.Mods/PlayerNameCache.cs`, outside `tapes/`, never storing Steam IDs) at session start, close and detach so Playback can show real names before a run finishes (no `.run` yet) or if `.run` is missing.
- `Cairn.Tape.Check ids <tapes> [--run FILE.run] [--apply]` searches every decoded byte of a tape for IDs (`src/CLAUDE.md`).

## A resume before its action (1.21.2)

In co-op the host can be ahead: its resume of an action arrives while that action still waits to run on the joiner's machine. The
Aux `action_resumed` is then written right after the action's record, with its player (`_earlyResumes`); before, it came first
and named the local player. And an action that asks twice is known under the ID its first resume gave it.

## A shared event's chosen option (1.20.0)

When players vote on a shared event the host's game picks one of the votes with an RNG no save holds, then tells the
others. A joiner records that message as it arrives; the host receives none, so `SharedEventPickPatch` (a prefix on
`EventSynchronizer.ChooseOptionForSharedEvent`, hosts only) writes the host's own pick as the same record: kind 13,
`SharedEventOptionChosenMessage`, the host as sender, before its effects. It is the one kind 13 record that is the recording
player's own. Playback 0.37.0 reads it, so a replay started after an earlier vote takes the recorded option.

## Attention and offers (1.18.0, format spec 5.12)

`record_attention` (on by default, the user's choice of 2026-12-13; a check box "Record what you look at" on the Mods screen panel; `min_hover_ms`, 250 by
default) records what the players looked at (key 33: the local player's screens from capstones, inspect screens and
the map; every player's hovers through the game's `HoveredModelTracker` and rest-site hovers; a teammate's screen from
their cursor messages; emotes and pings) and what the game offered the recording player (key 34: card rewards,
choose-a-card and choose-a-relic screens, chests, reward screens, shops, event options), ported from cairn-old-spgn's
E17 (`SideData.cs`, `SidePatches.cs`; the game-free logs and codes in `Attention.cs`, unit-tested). Both ride on the next
record `Append` writes (`AttachSideData`), so they add no records. Each hook is a patch of its own found by name
(`Prepare`), left out when the game lacks the method, and catches its own exceptions; a failure turns attention off for
the session and the recording goes on. A new tape with it on promises capability 10. The setting is read at each
session's start. A headless replay records only offers (nobody hovers or opens screens). Size: a few KB a run
(`../docs/MIGRATION-MEASURES.md` "Attention").

## Decision timing (1.19.0, format spec 5.13)

Every record gets keys 22–28 (registry 2.3, capability 9 in a new tape's header), ported from the old world's E12
(`TapeClock`): the gap since the record before (23), the segment's Unix start (24: a new tape, a resume's Session, a
branch's first live record), think time on the local player's decisions (22), paused and unfocused ms of the gap (25,
26), input lag (27), game speed (28). `TapeClock.cs` (game-free, `TimingTests`) takes a record's moment when the session
makes it (`Emit`, the held fight-end checkpoint) and adds the keys as `Append` writes it, so held records keep their
gaps in tape order. `TimingPatches.cs`: `RequestEnqueue` (the input of an action the player asked for), the choice
offered, the pause flag, the map opened for a move, the window's focus (`FocusWatch`); overlay screens opening and
closing are in `Mods/ModChoices.cs`'s `OverlayPatches`. Header key 146 (registry 1.3): a run Cairn Playback drives
(`record_replays`) gets the replayed run's original start and tape name from `PlaybackStatus.ReplayedStartTime` and
`ReplayedTape` (Playback 0.29.0, by reflection in `PlaybackLink`). `playback/docs/DECISION-TIMING.md` has the whole
story; MIGRATION-MEASURES "Decision timing" the size (about +4 KB on a played full run).

## Which games it runs on, and patches all or none (1.25.0)

`ModEntry.Initialize` asks the shared gate (`../src/CLAUDE.md`, `GameGate`) before anything else: on another game line
than the build's, nothing is moved, patched or recorded, and one log line says why. Before 1.25.0 nothing kept it off a
newer game, where every patch may apply while the game behaves differently.

`PatchAllOrNone` applies the classes Harmony's `PatchAll` takes (the same 69 methods, 2026-12-18). One that throws takes
the others off again and recording stays off for the launch. **Never go on without a failed class, as Playback's
`PatchEach` does:** the tapes would lack what it records and nothing on them would say so. A patch a game version lacks
is marked with a fact (`GamePatches`, `../src/CLAUDE.md`) or says so in `Prepare()`.

**On v0.111** (1.27.0; `src/CairnRecorder/Game/`, `../src/Cairn.Mods/Game/`): the same records, but no teammates' map pings (the
game raises no event), no act entry for Act 1 of a run with Neow (it raises none), and a teammate's shop purchase only as their
messages. The console's `fight` keeps its seed there too (`EncounterSeedByClock`).

**In Chinese (1.28.0):** its settings panel and its description on the Mods screen, its only texts, follow the game's language (`../src/CLAUDE.md`, "Texts"); `keep_english` in
`config.json` and a check box there keep them in English. The check boxes answer a controller's confirm now too.

**Name in my tapes (1.29.0; format spec 5.16, `../docs/design/player-name.md`):** a text box on the Mods screen (`ModsScreenSettings.AddName`, the game's `NMegaLineEdit`), `player_name` in `config.json`, empty by default and never filled in by the mod. `NameInTapes` (game-free, tested) decides
what goes into a new tape's header (key 147) or, for a taken-over run, on the player's own part (key 121 key 8): the name made plain by `Cairn.Tape.PlayerName`, nothing while a replayer drives the run, nothing when it looks like an ID or the last check would stop on it (logged without the name). A resumed tape keeps the
name it has. The panel moves the mod's description down under itself (`MakeRoom`). In sts2-envs an env's `recorder-names.json` (`{ "host": "Ann" }`) sets it for each launch, as `config.json` is written anew there.

**The game profile of each tape (1.30.0; `../src/CLAUDE.md`, `TapeProfiles`):** `data/tape-profiles.json`, beside `tapes/` and never in a tape, says which of the game's save profiles a tape was
played on (number, and whether it is of the set for play with mods). `GameFacts.OpenProfile` reads it as recording starts from the folder the game itself names,
`UserDataPathProvider.GetProfileDir(SaveManager.Instance.CurrentProfileId)` (the same calls on v0.111, v0.114 and v0.115), and takes only `profileN` and `modded/profileN`. Not from
`IsRunningModded`: that is true whenever a mod is loaded, so always here, while a mod can keep the saves in the ordinary set. The entry is written on the tape's writer thread once the tape is there
(`TapeSink.Beside`), so the game waits for nothing but its quit, and a failure is logged and never stops the recording. A resumed tape keeps its entry or gets one, a taken-over run has the new
player's, a run a replayer drives has none.
Proof (2026-12-28, driven games in sts2-envs `cn-prof-111`, `-114`, `-115`, each profile as the game's own log named the folder): `modded/profile2` through save and quits, a crash and a gap on v0.111.1;
`profile1` on v0.114.0 (a test mod kept the saves there) and no entry for its re-record; on v0.115.0 a tape of `modded/profile3` taken over on `modded/profile1`.

## Not ported yet (later steps of design 11.3)

The run-end patch drift Fault. The old recorder's built-in mod declarations
(`ModDeclarations.json`) are not ported on purpose: product code never names a mod. Capability 4 is promised at the
header; a session that later cannot read counters leaves Checkpoint key 5 out (the header cannot be changed then).

## Build and T0

- `powershell -ExecutionPolicy Bypass -File recorder\t0.ps1` (about 15 s): runs the unit tests (records, the tape sink with
  crash, the quit's wait and resume, rollback, gap and closed-tape plans, the save hash, the CBOR bridge, `src/Cairn.Mods`
  storage: names, a run written through plain files with a torn append, the move of old files; the version gate), then builds
  the mod through `build.ps1` (warnings are errors) and checks it on every game version it is for (`../tools/binding-check`).
- `recorder\build.ps1 [-GamePath <game copy>] [-OutDir <dir>]` packages it (and writes `<dir>\CairnRecorder`, the
  contract of sts2-envs `tools\Build-CairnMods.ps1`), with the manifest's `min_game_version` set to the game copy's
  (from its folder name, `vX.Y.Z`) and each build's output apart (`bin\vMMMM`, `obj\vMMMM`). It never installs into
  the real game.

## Game checks (in sts2-envs, each in its own env, headless and muted)

The dual-run env of design 12.2 (sts2-envs `TESTING.md` section 8): the old Cairn Playback replays an old tape while
this Recorder records it. `sts2env.ps1` writes this Recorder's `config.json` (with `record_unsaved_runs`) itself in
`dual` envs.

1. `.\sts2env.ps1 new <env> -World dual -Version v0.114.0 -Lean -Spirebird none -ModsFrom <old CairnPlayback build>
   -CairnMods <folder with this CairnRecorder> -Tape <old tapes>` (without `-CairnMods`, `-CairnRef` builds a cairn
   commit through `tools\Build-CairnMods.ps1`; the old Playback used so far: 0.9.115 from
   `mod-builds\loader-l865-p0.9.115-v0.114.0`).
2. `.\sts2env.ps1 check <env> -NoSim`.
3. Copy the env's `host\AppData\Roaming\SlayTheSpire2\default\1\mod_data\cairnrecorder-7a75b30c05ff7899\data\tapes\*` (before 1.8.0: `mod_data\CairnRecorder\tapes\*`) into the
   git-ignored `tapes\` of this repository and run `dotnet run --project src\Cairn.Tape.Check -c Release -- check
   tapes\<dir>\*.cairn` (clean, sizes, record counts per kind, the q5 size before the repack).

Done on 2026-12-11 with four route-A tapes (`../docs/MIGRATION-MEASURES.md`, "Tapes recorded by the new Recorder").
Resume, rollback, gap and a new mid-run tape were played by hand on 2026-12-11 (sts2-envs env `cn-played-resume`,
`PLAYED-RUNS.md` row 27; a headless run cannot save and quit). To repeat them: a **rollback** is the run's older
`current_run.save` put back while the game is closed; a **new mid-run tape** is the run's tape moved out of
`mod_data\cairnrecorder-7a75b30c05ff7899\data\tapes` before a Continue; a **gap** is that tape put back after a stretch played without it.

**v0.115.0** (2026-12-12, Recorder 1.5.0 and Playback 0.8.1 built for it): there are no v0.115 recordings to
re-record yet, so a `cairn` env with `record_unsaved_runs` (`cn-small-v115rec`, `cn-small-v115rec2`) replayed small
v0.114 route-A tapes (5GA6, 188, N01X, 9G3V) on v0.115: the replays part from their tapes at Neow (the game changed),
but the Recorder records what v0.115 played, with no fault and every raw form read back (46 checked, 0 failed; Recorder 1.5.0). Those
three tapes (9, 14 and 18 decisions: Neow, a map move, fights, reward claims; one closed by a defeat, two in progress)
replay clean in a lean v0.115 env (`cn-small-v115play`), where the Recorder with its defaults records nothing: a
replay is an unsaved run ("This run does not save ... not recorded"), its folder holds only `config.json`.

**On `ModStorage`** (2026-12-12, Recorder 1.8.0 and Playback 0.14.0's storage): on v0.115 (`cn-ms-115rec`, a
`rerecord` of those three tapes) a tape seeded in the old `mod_data\CairnRecorder\tapes` moved at start ("2 moved, 1
already there"), the three replays were clean, and the Recorder recorded them through the game's `ModStorage` into
`data/tapes` (one a rollback resume of the moved tape, one closed and repacked); `Cairn.Tape.Check` read all three
clean. In a lean v0.115 env (`cn-ms-115play`) those recordings replay clean, the Recorder records nothing, and the
tape browser lists the Recorder's tapes through `ModStorage.For`. On v0.114 (plain files, same folders) route-A replays
69/69 clean and every Back case of the sweep is clean.
