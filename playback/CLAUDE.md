# playback/: Cairn Playback for `.cairn` tapes

The new Playback (design `../docs/design/next-format.md` 11.1 and 11.3 step 3). Mod ID `CairnPlayback`, as the old one
(one env never holds both). **Built so far (design 11.3 step 3): open a tape, its index, seek to any room by loading its
checkpoint save, and replay the meaning-level records after it with checks (state checksums, boundary state), co-op
seats included (0.4.0), console commands too (0.5.0), resumes too (0.6.0), mod state and mod-screen picks too
(0.7.0), and Back (0.8.0, design 11.4); Recorder 1.5.0's RawInput records (kind 18) are information, passed over like
the counter records where a Blitz purchase moves before its effects or a resume's echoes are found (0.8.1), and fed
from as an option, `--cairn-feed=raw` (0.9.0, below; whether to keep the raw layer is the user's call, design 6).**
Next: the mod build check, the overlay and tape
browser (design 11.3 steps 4–5). There is no menu entry yet: the unattended check is the only way in.

- `src/CairnPlayback/Core/`: game-free (no Godot or game types): `PlaybackTape` (open a copy and its `.tail` sidecar
  through `src/Cairn.Tape`, the room checkpoints, `FindRoom(floor)`: the checkpoint the floor's room entry names
  (Boundary key 41), not the floor written in a map move's checkpoint, which the new Recorder writes as the floor being
  left; decode a Checkpoint: save, counters, schema),
  `SeekTargets`, `SaveFacts` (the facts a landed seek is checked against), `CheckLine` (the check file's layout);
  for the replay: `Records` and `CborMap` (the meaning-level records, registry 3, as typed classes over Cairn.Tape's
  values), `ReplayScript` (each live record's role: input, choice, expected, check, info; `StartingAfter(record)` for a
  seek), `NetIdTable` (header key 110), `DeckCrc`, `CardRewardPlan`. Ported from cairn-old-spgn `playback/src/Spgn`.
- `src/CairnPlayback/Replay/`: the replay (design 11.1 "ported"), from cairn-old-spgn `playback/src/CairnPlayback`
  (c32aeabb): `ReplayController` (the old step loop, trimmed to the unattended check: no overlay, pause, take over,
  watching as another seat, attention), `ConsoleReplay` and `TurnStartConsole` (kinds 15
  and 17: a run-changing command without a co-op action is issued through `DevConsole.ProcessNetCommand` once the
  action executor is idle, with the recorded encounter seed; a refusal goes on when the tape's kind 17 says it was
  refused then too; a command typed during a fight's first turn start runs inside it; other commands are logged and
  skipped), `ChecksumCheck`, `StateCheck`, `UiDriver`, `ScreenAnswer`,
  `ReplayChoices`, `TapeDecoding` (actions, choices and teammates' messages), `CoopReplay` (co-op, below),
  `ActEntry`, `CombatEndOrder`, `FastSwitches` (the old check's speed switches:
  non-interactive mode, no hit stop, no combat replay files or preload), `GameCalls` (the old `GameBuild` calls, v0.114
  paths). At the first differing checksum it writes the live `NetFullCombatState` and, when the tape has a full dump
  there (a Recorder with `dump_combat_states`), the recorded one, as JSON in `checks/state-RECORD-*.json` (the
  packet form lists the relic grab bag in enum order, the live JSON in the dictionary's: not a difference).
- `src/CairnPlayback/*.cs`: the game side. `CheckpointLoad` loads a checkpoint as the game's Continue does, with
  `SavedRun` in place of `SetUpSavedSingleplayer` (no write to the player's run save) and the checkpoint's counters
  (registry 3.9 key 5); `Seek` times it and checks where it landed; `CheckRun` is `--cairn-check`; `CoverUps.cs` holds
  `SeekSpeed` (fast mode Instant, x25, uncapped while loading; the player's settings come back, `PrefsGuard`),
  `TutorialPopups` (FTUE popups count as seen while Playback drives the run) and `MenuSettle`. Ported from
  cairn-old-spgn `playback/src/CairnPlayback` at c32aeabb (`SavedRun`, `RunSetup.StartFromSave`, `FastSeek`,
  `TutorialPopups`, `BulkCheck`); read it there, never change it.
- `Cairn.Tape` is compiled in as source (`src\Cairn.Tape\Cairn.Tape.Sources.props`), never copied.
- Storage: `user://cairn-playback/` (copies of tapes in `tapes/`, results in `checks/`), as contract 2 of sts2-envs
  TESTING.md 8.1 expects. Moving to the account-scoped `mod_data\CairnPlayback\` (design 3.3, as the new Recorder does)
  needs `sts2env.ps1`'s check to read results there; not done yet.

**Co-op (0.4.0, design 8).** Each seat's `.cairn` replays that seat's view, ported from cairn-old-spgn's co-op replay
(`docs/COOP-PLAN.md` there, "replay as the host of an empty lobby"). The checkpoint is the full multiplayer save; it
loads as the host of a lobby whose other players are the tape (`ReplayHostService`, a `NetGameType.Host` service that
sends nothing; combat state sync off), the seat of header key 142 its local player. `ReplayScript.Build(records,
players, seat)` (`ClassifyCoop`): the seat's own records keep their single-player roles; a teammate's actions, choices,
resumes, hook actions and kind-13 messages are inputs handed to the game as the messages the seat received
(`RequestEnqueueActionMessage`, `PlayerChoiceMessage`, `RequestResumeActionAfterPlayerChoiceMessage`,
`RequestEnqueueHookActionMessage`, the decoded message itself, delivered to the handlers the game registered); their
claims, purchases and rest options are information; the map move and a shared event's outcome are the host's own.
Teammate choices use the recorded ID (the checkpoint's counters make it the live one up to a resume; the game holds a
choice that comes before its reservation), else the latest reserved one. Boundary checks compare every player's state,
labelled "player N" by slot (never a net ID: Steam IDs). Not ported: watching a tape as another seat (`CoopView`): each
seat's own tape is that seat's view. Results: `docs/NEW-WORLD-GAPS.md`.

**Resumes (0.6.0, format spec 5.6).** `Replay/ResumeReload.cs`, ported from cairn-old-spgn: at a continue or
rollback (Session key 42 = 0 or 1) and at a Session in place (42 = 3: a dual run's old Playback reset the counters
there, Cairn Recorder 1.3.0 on) the replay resets what the game's reload resets (next action, hook and choice IDs,
the reward sets, the players' combat state out of a fight), when the resume's fight is set up for a resume into a
fight, else before the record after it. The room entry a reload echoes (`StepRole.ResumeEcho`) is taken as the
boundary the replay itself raised (the room entry it performed before the resume, or the load of a seek's point-0
checkpoint) and not compared; before 0.6.0 it was passed over, so after a seek to a point-0 checkpoint every later
boundary was compared with the previous room's snapshot (the "run RNG drift past a resume" of KPFVKNM6DRN8). A gap
(42 = 2) ends the replay (`ReplayController.GapCheckpoint`); `CheckRun` loads the gap's point-0 checkpoint (seek
target `#RECORD`; a fight-end save loads pre-finished and counts as ready) and goes on, one check line for the whole
tape ("went on after N gap(s)"). The hand-played KPFVKNM6DRN8 (continues, a rollback, two gaps; sts2-envs
`regression\cairn-manifest.json`) replays clean from the start and from floors 8, 13, 16 and 20. A seek compares the
run with the save as set up, before its room is entered (a room's entry hooks, such as Lord's Parasol buying a
shop's stock, are noted, not a wrong landing).

**Mods (0.7.0).** Ported from cairn-old-spgn, generic (no mod named): `Mods/ModStateReplay.cs`, `ModStateCore.cs`,
`ModSaveWalker.cs`, `DeclaredConfigReplay.cs` and `Replay/ModChoiceReplay.cs`. Before the checkpoint loads, a tape that
keeps state of a mod this game has not loaded is refused, and the first recorded mod config (ModState key 4, declared
or BaseLib-scanned) is set in memory (the player's values come back after). Each ModState record (kind 14) puts the
recorded saved properties back on the live models; a change record (occasion 3) is applied at the replay's save point
of the checkpoint it was written with (the game's saves come in the tape's checkpoint order, matched by floor), not
when the step loop reaches it: the Recorder writes it with the save it saw the change at, and a dual run's replayer
can put mod state back between two saves (VW1VLVVB5EQU floor 2's room loaded with the mod's earlier state before).
Each room entry's mod-state digest (Boundary key 30) is compared with the replay's save there; a difference names the
first differing saved property and both values. A mod-screen pick (kind 16) waits for a screen of the recorded type
on the overlay stack, puts back the RNG streams that moved while it was open and completes its task with the recorded
result (a pick whose screen a later input opens is held until then; one the mod opens on the way to the map leaves the
room for it). VW1VLVVB5EQU (3 picks) and BMK3VTXB1KD8 replay clean.

**Back (0.8.0, design 11.4).** `src/CairnPlayback/Back/`: Back goes to the previous decision (`StepBack.PreviousDecision`,
ported: a choice inside an event's or rest site's option is one decision with it, an input started early for its choice
is that choice). Within the current room it writes back an in-memory copy, ported from cairn-old-spgn (c32aeabb,
BACK-ROOM-LOADS.md steps 1–4): `FightCopies` (a `Memento` of the run before each fight action, and outside a fight
before each decision on a won fight's reward screen, in a rest site, shop or event), with `ReplayController.Mark` (the
replay's own bookkeeping at the copy: actions and boundaries seen, checksums matched, inputs started early, resumes still
to reset) written back with it, then the screen made to follow (`CombatScreen`, `RoomScreens`, `RewardScreen`); an
event's copy over the event's fight; inside a fight with no copy of the target (a choice), the latest fight copy before it
(not the earliest, as the old Playback: ER0ZY92QYFGU #1795) and the game replays to it. Everything else is a load (`StepBack.ReloadAsync`): the latest live checkpoint before the
target (point 0, 1 or 2: a target on a won fight's reward screen loads the fight-end save, point 2, which lands there;
`ReplayScript.StartingAfter` then leaves out the fight's CombatEnd, recorded after that save), the run torn down in place
(no main menu) and loaded as a seek loads it, with the game's asset preloads skipped (`BackLoadNoPreloads`, ported:
about half the `LoadRun`), then a new replay to the target, with the screen covered. That covers every Back into an earlier
room and the mid-room cases a copy cannot take (into a fight from its reward screen, at a choice paused inside an
action, a mini-game's screen, a treasure room). A fight-end checkpoint's key 6 can predate the game's last change (a
fight won in the enemies' turn counts the turn up after the save: 29NTCMDF6R1Q #1265), so its load takes the leftovers
of the room's next checkpoint (`Seek.LeftoversAfterFightEnd`). Co-op: a Back to a teammate's choice loads (writing a
copy back and delivering their choice again completed a game task twice, 0HMKWXD21573 #157). Mods: on a tape that keeps mod state
(kind 14) every Back loads (a copy holds the game's models, not a mod's own state; the checkpoint's save and the
mod-state replay put it back); the mod-state replay's progress and a held mod-screen pick go back with a copy too
(`ModStateReplay.SaveForBack`), and a fight-end load drops the room entry it raised from the digests' count.
VW1VLVVB5EQU (HextechRunes, mod-screen picks) replays clean through 70 Backs (`rooms:4`, by hand: the sweep has no
Workshop mods yet). Copies are made only
while Back is possible (`StepBack.Enabled`). The replay loop calls in at four places (`Back/ReplayControllerBack.cs`).

`--cairn-check-back=SPEC` (with `--cairn-check`, a replay from the start): `RECORD:COUNT` (at the first decision at or
after RECORD, COUNT Backs in a row, then the replay plays on to the end with every check on), `rooms:COUNT` (at every
room's way out), `first:COUNT` (at every room's first decision: into the room before); comma-separated. Each Back is
timed from its request to the game idle at the target: `checks\back-TIME.tsv` (tape, case, from, target, path, ms,
detail), and the check line adds "N Back(s): path n (median)"; `back-incomplete` when a Back never reached its target.
Paths: `fight-copy`, `room-copy-rewards|event|rest|shop`, `event-over-fight`, `fight-copy+game`,
`load-previous-room`, `load-rewards-into-fight`, `load-in-fight`, `load-in-room`. The sweep:
`tools\migration-measures\measures.ps1 -Measure newback` (`new-back-cases.tsv`, env `cn-mm-back`, co-op in
`cn-mm-back-coop`) writes `docs/measures/new-back.tsv`, MIGRATION-MEASURES "Back time". By hand:
`sts2env.ps1 check NAME -PlaybackArgs '--cairn-check-back=191:5'`.

Co-op Back (0.9.0): at a teammate's decision the gate takes a room copy only if the room is idle now and never waits
for the local room (their option is under way until their next messages, the very next steps): it waited 3 s + 5 s per
teammate message (0HMKWXD21573's `rooms:4` case 82 s, now 17 s, still clean); a Back there loads.

**Raw feed (0.9.0, design 6, `--cairn-feed=raw`).** An option beside the meaning-level driving, for the comparison
design 6 asks for. `Core/RawFeedPlan.cs` (game-free; `Playback.Check script-raw TAPE` prints it): room by room, the
local player's RawInputs (kind 18) become the inputs where they pair with the meaning-level records (cairn-tool raw's
rules: reward messages against taken claims, purchases against ShopBuys and Blitz Auxes, rest messages against kind-10
RestOptions, each event Aux with its message, moved up to the Aux), and those records become information; a room
whose counts differ keeps the meaning-level driving (noted in the log). A reward set skipped after the room's map move
or next-act vote, or right before its exit (a console `fight`), is the game's own; chest opened is an input; rest site
left, Crystal Sphere rewards and card removed are results. `Replay/RawFeed.cs` decodes each with the game's
`Deserialize` and calls the local entry point with what the screen's handler adds around it (rewards through the
decoded reward's button, else `SelectLocalReward`; skip: `SkipLocalRewardsSet` and the screen removed;
`PurchaseLocalEntry` by entry ID; event `ChooseLocalOption` and the layout cleared; rest `ChooseLocalOption` with
`DisableOptions`/`AfterSelectingOption`; the chest through its node). Actions and choices are fed from their recorded
bytes in both modes (`ReceiveReplayChoice` does not reach the local player: the game shows its own screen unless the
net service is `Replay`, and `WaitForRemoteChoice` throws in single player). Back is not tried with it. Results and
the comparison: design 6, `docs/RAW-FEED.md`.

Not handled yet, each refused or noted rather than guessed: the mod build check (`ModBuildCheck`), in-progress tails (replayed to their last record), key 7 (mod state per checkpoint: a seek loads the save, which holds it), fight-end checkpoints as seek targets (a seek lands on room entries, point 1, or a recording
start or resume, point 0; only Back loads a fight end, point 2), ancient event ends (point 3) as a Back's load.

## Build

`powershell -ExecutionPolicy Bypass -File playback\build.ps1 -GamePath <sts2-envs builds\v0.114.0> [-OutDir DIR]`
writes `DIR\CairnPlayback\` (dll, manifest with `min_game_version` set to the game copy's, LICENSE). It compiles
against the copy it is given and never installs anything; sts2-envs `tools\Build-CairnMods.ps1` calls exactly this.
The dll refuses to patch a game whose major.minor differs from the copy it was built against. Builds for v0.114 and
v0.115.

## Check, replay and seek (headless, in a `-World cairn` env)

`--cairn-check <tape or folder[;…]>`: from the main menu, each `.cairn` is copied into `cairn-playback\tapes\` and
handled, back to the main menu between runs, then the game quits.

- Alone: each tape is **replayed from the start** (its first room's checkpoint) to its end, every check on, as the old
  Playback's check did. One line per tape in `checks\check-TIME.txt`: `clean`, `N-divergences` (the first in the detail),
  `stuck` (a step it could not perform), with steps done/total (the whole tape's decisions) and label `TAPE at floor
  1`; the details also say how many decisions and recorded checksums were replayed. `checks\replay-TIME.tsv` has the
  same per run (parsed by `tools\migration-measures\parse_new_replay.py`); each replay's log is `logs\TAPE_TIME.log`.
- With `--cairn-check-seek=SPEC` (floors, `last`, `start`, `all`; comma-separated): **seeked** to each target and
  checked where it landed; with `--cairn-check-replay` also replayed from there to the end (one line per seek, as
  above, label `TAPE at floor N`). A seek alone writes `clean`, `N-divergences` when it landed on another floor, deck,
  relics or max HP than the checkpoint's save, `stuck` when the room never became ready, `refused`.

The replay runs with fast mode Instant, x25, uncapped frames and `FastSwitches` from before the load to the tape's end.
Counters: the checkpoint's key 5, and before an input action whose recorded game action ID (Action key 6) is ahead
of the game's next one with nothing queued, the counter moves on to it (`SkipSpentActionIds`, at most 8: IDs the recording's
game spent on actions the tape has no record of) (choice IDs only once one was reserved: a run that has reserved none keeps an empty
list, which is in the state checksum). Combat leftovers: the checkpoint's key 6 (Cairn Recorder 1.1.0 on: the
last fight's turn, phase, energy and stars, put back before the room loads), else the save's own `cairn_player_combat`
key, else `CombatLeftovers` settles them by a search at the first differing checksum out of a fight (older tapes).
The replay's log says which. Act entry (0.6.1): the first room of a run that starts with Neow is saved inside
`EnterAct`, before `Hook.AfterActEntered`, which a load never runs; when the tape's act entry comes after the
checkpoint and before the first decision (`ReplayScript.LoadSkipsActEntry`), the replay runs that hook before its first
step (daily 25_11_2026_1P: Cursed Run's curse). Boundary timing: a boundary snapshot may carry several alternatives
(`StateSnapshot.Alternatives`), and it passes when it or any of them matches; a loaded combat room's entry has both the
state at combat set-up and the state when the combat began (2Q8ER2S6B9XM floor 46: Ocarina's turn-1 card had drawn
CombatCardGeneration before the room-entered event). The seek measure is in `checks\seek-TIME.tsv` (seconds and
phases: open, save, set-up, `LoadRun`, ready). With sts2-envs: `sts2env.ps1 check NAME -PlaybackArgs
'--cairn-check-seek=19'`. The seek's time runs from opening the tape to the room ready for its first decision; the first seek of a launch
starts after a 6 s settle at the main menu (`--cairn-check-settle=SECONDS`), so the game's own start-up loads are not
timed with it.

Test tapes: copies of the new Recorder's tapes (`recorder/CLAUDE.md`, "Game checks") in the git-ignored
`tapes\playback\` (the measure used its N5WQALPVD6BR and 7X40QM2N7HKV re-records). Tapes built by `src\Cairn.Tape.Check
size` from copies of an old tape and its kept room-entry saves (`src/CLAUDE.md`) seek the same. Never commit tapes or
saves.

The seek measure of `docs/MIGRATION-MEASURES.md`: `tools\migration-measures\measures.ps1 -Measure newseek` (one launch
per tape and floor, env `cn-mm-seek`), then the tables regenerate. Replay coverage: `-Measure newreplay` (env
`cn-mm-replay`: one launch replaying every tape from the start, one replaying each from floors 19, 30 and 46) writes
`docs/measures/new-replay.tsv`.

`Playback.Check script <tape> [record]` prints the replay script (each step's role), `save <tape> <record>` a
checkpoint's save JSON, `records <tape> FROM TO` the records in CBOR diagnostic notation (saves and dumps by size;
headers and payloads can hold net IDs: write it to a file in `tapes\`, never into a commit).

## T0

`powershell -ExecutionPolicy Bypass -File playback\t0.ps1` (about 10 s): builds `tools\Playback.Check` and runs its
`selftest` (synthetic tapes written through `Cairn.Tape`: index, floors, room vs fight-end checkpoints, a rollback's
superseded checkpoint, a tape in progress read with its tail, counters, refused encodings, save facts, check lines,
a co-op seat's script, Sessions' echoes, a replay from a fight-end checkpoint, a raw-fed script),
then `build.ps1` against every sts2-envs game build from v0.114 on (warnings are errors). `Playback.Check info
<tape>` lists a tape's room checkpoints as a seek sees them.
