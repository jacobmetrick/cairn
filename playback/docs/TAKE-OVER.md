# Take over (Playback 0.27.0, Recorder 1.15.0)

At any point of a replay (after a seek, a Back by copy or by load, a turn seek, in a fight or out of one) the player
can take the run and play on live. With its setting "Record a taken-over run" on (off by default), Cairn Recorder
records what follows as a **branched tape**: the replayed tape's
records up to the hand-off, copied byte for byte, then the player's own play, in a new file tied to the original by
header key 121 (format spec 5.11). FEATURE-PARITY rows "Take over (Playback)" and "Branched tape when a replay is taken
over"; undo/redo in a live run and room retry with rerolls build on this.

## 1. What the old world did, and what carries over

The old Cairn Playback (cairn-old-spgn `playback/src/CairnPlayback/ReplayController.cs`, "taking over";
`ReplayInputGuard.cs`; `PlaybackStatus.cs`) and Recorder (`recorder/src/SpgnWriter/TapeBranch.cs`, `PlaybackLink.cs`,
`RecordingSession.StartBranch`):

- **Take over is two steps.** The overlay's Take over pauses the replay and arms the hand-off; the button turns into
  *Resume replay*, which disarms it. The player's **first own move** (a card, a potion, End Turn, a map vote, a reward,
  an event option, …) ends the replay inside the input guard, *before the move runs*, and raises
  `PlaybackStatus.HandedOff`. So the Recorder is listening when the move happens and records it. Carried over as is.
- **The branch is a prefix copy.** The Recorder copies the replayed tape's records up to the last one the replay
  performed, byte for byte, marks the copy's preamble with E11 (key 21: source, CRC, indices, reason, time), and goes on
  recording into the same journal. Carried over: the new tape's header gets key 121 (E11's successor, already in the
  registry) and the records keep their numbers, so Session key 43, Boundary key 41 and every checkpoint reference stay
  true.
- **The run is not saved.** The replay loaded it with saving off, and a hand-off leaves it so; quitting finalizes the
  branch as abandoned. Carried over (section 5).
- **Single player only.** In co-op the replay plays the other seats from the tape. Carried over (section 6).

Where the new design differs:

| | Old (SPGN) | New (`.cairn`) |
|---|---|---|
| Where the copy ends | The last record the replay performed, then trailing `Discarded` records and a lone `shop_purchase` aux dropped by special cases | The lowest record number of the replay steps not yet performed (section 3): the script's reordering (a purchase moved before its effects) and any aux written before its input are covered by one rule |
| What the Recorder reads | The replayer's copy of the tape, by path | The tape's bytes, handed over in the event: the Recorder reads nothing outside its own storage (rule R5) |
| Profile after the hand-off | Released: the player's fights counted again | Kept guarded: a taken-over run never counts (no achievements, stats, unlocks, uploads, run history file), as a replay doesn't. A run that has been rewound and replayed is not a normal run (the FEATURE-PARITY note on rerolls) |
| Where the hand-off can be | Any pause | Any decision wait, a stuck step, or the tape's end; after a seek, a Back by copy or load, a turn seek alike |
| Run History | (none) | The branch is an entry of its own (section 7) |
| Headless check | `--cairn-check-takeover` handed off and stopped | `--cairn-check-takeover=RECORD` hands off and keeps replaying the rest *as the player*, so the Recorder records a whole branch that must itself replay clean (section 8) |

## 2. The hand-off, in Playback

- **Take over** is a button in the overlay's row (single player only; hidden in co-op). It can be pressed while the
  replay waits at a decision, at a stuck step or at the tape's end, with nothing under way. It stops Play, and its label
  becomes *Resume replay*. The overlay's line says: "Your next move ends the replay and the run is yours (not saved).
  Resume replay goes back to it." Step, Play, Back, a turn seek or a floor seek also disarm it, as they ask the replay
  for something.
- **The first own move** while it is armed: the input guard (`Ui/ReplayInputGuard`) calls `ReplaySession.HandOff`
  instead of refusing, then lets the move through. The guard's entry points are the old ones; the last guard (an
  action of the local player queued outside a step) hands off too. While armed, a move inside a replay step stays the
  replay's (no grace period: the replay is paused).
- **At the tape's end no button is needed (0.36.0, the user's ask).** Nothing of the replay is left there, so the first
  own move takes the run over by itself, through the same guard and `HandOff`: from then on it is a taken-over run
  (the overlay gone, Give Up alone in the pause menu, recorded if that setting is on). Until then the replay holds the
  run: Stop stays, and Back, a seek and Take over work. The overlay says "The tape ends here. Your next move ends the
  replay and the run is yours (not saved)", unless the run itself is over (won, lost). Looking around (the map, the deck,
  the pause menu) is no move. The game may still be busy with the tape's last move (a tape given up in the enemies' turn):
  a move before it has finished and the player can act is refused with "try again in a moment"
  (`ReplayController.EndSettled`). In co-op too (section 6).
- **HandOff** (`ReplaySession.HandOff`, the game thread, synchronous):
  1. the copy end: the lowest record number among the replay steps from the current one on (section 3);
  2. the replay stops (unhooks, gives back the local card selector, ends the fast switches), Back's copies are dropped;
  3. `PlaybackStatus.Driving` turns false and `PlaybackStatus.TakenOver` true;
  4. `PlaybackStatus.HandedOff(tapeName, tapeBytes, tailBytes, copyEnd, reason)` is raised (the bytes of Playback's
     working copy, read from its own storage);
  5. the overlay and the top-bar charm go; the session stays, in a *taken over* state, until the main menu.
- **What stays:** `DrivenRunGuards` (no score upload, metrics, stats, run history write) and `ReplayProgress` (the
  profile kept and put back at the main menu) hold while `TakenOver` is true. The pause menu shows the game's own Give Up
  and no way to leave but it (0.31.0, the user's ask; 0.27.0 to 0.30.x had a *Quit* in place of Save and Quit): the
  confirmation, the run ends abandoned, the Recorder closes the branch with its RunEnd (index claims result 2), the
  game's game over screen, and its Main Menu back to the main menu, where the session ends. Save and Quit for a
  taken-over run is the parked save setting (section 5).
- **Mid-fight, after a fight copy, after a load.** The replay always waits at a decision with the game where the tape
  was at that decision: a fight copy written back puts the replay's own bookkeeping back too (`ReplayController.Mark`),
  and a load replays to the target. So a hand-off needs nothing special after either; the copy end is computed from the
  live replay's cursor, never from how it got there.
- **Not allowed:** while a load, a Back, a seek or a fast-forward is under way (the button is disabled), in co-op,
  and while a choice the replay answers is open (its card selector holds the game's request); there the line says to Step
  once. A selection the player could have closed (a Smith's, a shop removal's) is closed first, by a Back to where it was
  opened (0.40.0), so Take over works there and the room is the player's. While the game is still finishing the
  replay's last move (section 3), the move is refused with "try again in a moment" and Take over stays armed.

## 3. Where the copy ends

The replay script is the tape's live records with roles, in record order (0.40.0; before, a Blitz purchase moved before its
effects). The rule:

> **copy end** = the lowest record number among the script's steps at or after the cursor (the steps not yet
> performed), or the tape's record count when the replay is at the tape's end; then lowered to the first recorded
> checksum the replay has not matched yet.

Found in the game:

- **A checksum still to come.** The replay matches checksums as the game makes them and does not wait for them, so at
  the player's speed the replay can wait at the next decision while the last move's action is still finishing (its
  "finished action execution" checksum not made yet). Copied, that checksum came twice (the copy's and the live one the
  Recorder heard after the hand-off; 0QMW9DE588F4 #316/#317). So the copy ends before it, and the live one takes its
  number. If any other performed step lies past that point, the hand-off waits ("try again in a moment").
- **The source's own end (0.36.0).** A tape that ends in a Give Up ends with its RunEnd Boundary and RunEnd record. Past
  that end the player goes on with the run, so the copy stops before them (`ReplayScript.IsRunEnd`); copied, the branch had
  a run's end in its middle.
- **A gap past the source's end (0.36.0).** What the game did by itself between the tape's last record and the player's
  first move (an enemies' turn, the next hand dealt) is on no tape: the Recorder listens from the hand-off on. The replay
  of a branch closes that gap (`ReplayController.CloseBranchGapAsync`): before the first own move it waits until the game
  has finished, and what it raised meanwhile counts as seen; no checksum made before is compared with a record after it.
  A branch of a branch names only its latest copy in the header, so an inner gap is found by the recorded checksum IDs,
  which skip some across one move (`ReplayScript.BranchGaps`). Not covered: a room the game entered in the gap (a source
  that ends on a map vote) has no checkpoint on the branch, so a seek goes to the room after it.
- **Cards left behind (Recorder 1.27.3).** Cards clicked behind Headbutt while its choice was open have the lower action IDs, and
  Headbutt goes on with the one after theirs; their records come after Headbutt's. A hand-off between left them off the branch, so
  its replay gave Headbutt an ID too low: one checksum differed, Headbutt's own. The Recorder now notes each as
  `action_cancelled` in the branch's first live records (`BranchStart.LeftBehind`, format spec 5.11); Playback needs no
  change. `--cairn-check-takeover` right there proves nothing: it goes on playing those very cards. Use `--cairn-ui`'s `handoff:endturn`.

Records before it are copied, superseded ones too (they stay superseded: the Session that supersedes them is before the
copy end, since the replay never stops inside a superseded stretch). Every step before the cursor has been performed and
waited for (expected records are awaited before the next decision), so every copied live record describes something the
live game did. A record performed out of order and after the copy end (a purchase moved forward) would be lost; at a
decision wait none is, and the hand-off logs it if it ever happens.

## 4. The branched tape, in the Recorder

`PlaybackLink.Subscribe` adds a handler to `HandedOff` by reflection (no reference to Playback). On a hand-off, when
recording is enabled and no session is open (a `record_replays` re-record keeps its own session):

1. `Cairn.Tape.TapeBranch.Build` (game-free, in the one reader and writer) reads the source with its tail and returns
   the branch's header and the records to copy. Header: the source's, with key 121 set (a branch of a branch replaces
   its key 121; the source's chain stays in the source's own header). Key 6 stays the source's recorder: the copied
   checkpoints are its, and readers gate on it (Playback's `FightEndLeftoversSettled`); the branching recorder is key
   121's key 7.
2. A new tape in the Recorder's storage, `<run stem>_takeN.cairn` (N from 1), written with the header and the copied
   records through `TapeSink.CreateBranch` (one body chunk for the copy), then the session continues it as its own.
3. The session starts mid-room with its per-room state empty, which is what it is at a decision boundary: no pending
   reward, purchase or deck selection crosses a decision. The run-start mod state is not written again (the copy has
   it), and the change tracker starts from the live run's save.
4. No Session record: nothing was reloaded, and the ID counters are where the tape had them.
5. Its end: the run's end writes the run-end Boundary and RunEnd as usual and closes; a run torn down without ending
   (Quit, Save and Quit) is closed as abandoned (index claims result 2) with no RunEnd, since the game will never load
   it; a crash leaves it in progress. A resume never continues a branch (`TapeCatalog.PlanResume` skips header key 121):
   its checkpoints are the source's, and the save a Continue loads is the player's own run's.

Header key 121 (registry 1.2): 1 source file name, 2 source content hash (SHA-256 of the source's records, index key
5's definition, over all its records as handed over), 3 records copied (the copy end), 4 the source's record count at
the hand-off, 5 reason, 6 time (Unix s), 7 the branching recorder `[name, version]`. A reader finds the hand-off point
as key 3: records from it on are the player's.

Recording the branch is a setting (Cairn Recorder 1.16.0; off by default from 1.17.0, the user's choice): "Record a
taken-over run" on the Recorder's panel in the
game's Mods screen, `record_take_over` in its `config.json`. Off, the hand-off happens as usual and
nothing is recorded (the Recorder's log says why). The headless check needs it on to record a branch: run it as
`sts2env.ps1 check ENV -TakeOver RECORD` (sts2-envs ceed278), which passes `--cairn-check-takeover=RECORD` and turns
`record_take_over` on for that launch (a lean `cairn` env otherwise deletes the Recorder's `config.json` at each launch).

## 5. Saving: not now (the "save setting" row)

A taken-over run does not save in this build, as in the old world. A setting that saves it was weighed and stays parked,
because the game has one run save slot: saving would replace `current_run.save`, which may hold the player's own run in
progress (possibly the very run being replayed), and a run that is then continued from the main menu counts as a
normal run (progress, achievements, a daily score), though it was rewound and replayed. What it would take, when the
user wants it: a setting off by default; Take over refused to save while a run save exists (a line saying why);
`ShouldSave` on at the hand-off; the Recorder's resume then continuing the branch (key 121 tapes allowed only for a
save first written after the hand-off); and the run marked so it never counts (the game has no field for it: ask
Mega Crit, or keep the guards on through a resumed branch).

## 6. Co-op: not yet

In co-op the replay plays every other seat from the tape (a host of an empty lobby). Handing the local seat to the
player while the others stay recorded breaks at the first difference (a teammate's recorded choice no longer fits).
Taking over as the host with live teammates would need them to join a lobby mid-run, which the game supports only from
its own saves. So Take over is hidden in co-op, and the input guard's line says so.

At a co-op tape's end (0.36.0) no recorded choice is left to fit, so the first own move takes the run over there too. The
other players never act again: the run stands still at the first thing that waits for them (the end of a turn, a map
vote), and Give Up is the way out. It is never recorded as a branch: Playback does not announce that hand-off.

## 7. Run History

A branched tape is a run of its own: never attached to the source's `.run`, never joined with other tapes, listed
under `cairn:` + the hand-off time, seed and file, ordered by when it was taken over. Its page is drawn from its own
tape (its RunEnd, else its last checkpoint and the floors after it), so it shows how the taken-over run went. The
charm's tooltip says "Taken over at floor N from the tape of DATE"; the replay of a branch is an ordinary replay. The
source's entry is unchanged. (Listing a run's branches on its page: later.)

## 8. Tests

- T0: `Cairn.Tape.Check selftest` builds a branch from a written tape (records copied, numbers, superseded records,
  key 121, content hash) and the `branched` vector; recorder unit tests (the policy, `PlanResume` skipping a branch,
  the branch name); Playback selftest (the copy end with a reordered purchase).
- Game, headless: `--cairn-check-takeover=RECORD` (with `--cairn-check`): at the first decision at or after RECORD the
  check hands off exactly as the overlay does, then replays the rest of the tape as the player would play it (the
  Recorder recording), every check on. The branch must then read clean (`Cairn.Tape.Check check`), replay clean from
  its start, and seek and replay clean from floors after the hand-off. Cases: a hand-off mid-fight, after a Back by
  load (`--cairn-check-back` before it), at a shop.
- `--cairn-ui`: `takeover` (the button), `resume`, `handoff:card` or `handoff:endturn` as the first move; then
  `giveup` (0.31.0: the pause menu must offer Give Up only; its confirmation, the game over screen, the main menu).
- In a window: `UI-MANUAL-TESTS.md` sections I and M.

**Run 2026-12-13** (v0.114, envs `cn-tko`, `cn-tko-br`, `cn-tko-shop`, `cn-tko-ra`; Playback 0.27.0, Recorder 1.15.0),
all clean: `--cairn-check-takeover` on 0QMW9DE588F4 mid-fight (#315), after two Backs by load (`313:2`), at a map vote
(#303), and on ER0ZY92QYFGU in a shop between two purchases (#1389: the copy ends at #1388, the aux left out); each
branch reads clean (`Cairn.Tape.Check check`, a RunEnd at its end) and replays clean from its start and from floors 9,
10, 21 and 30. `--cairn-ui` from Run History: floor 9, Step, a refused card, Take over, Resume replay, Step, Take over,
End Turn → handed over, the overlay gone, Quit → the branch closed as abandoned and listed in Run History as its own
run; such a branch replays clean from its start and floor 9, also when the hand-off came right after a Step (the
checksum still to come, section 3). A route-A sample (six rra tapes from the start) is clean. Not run: v0.115 in the
game (T0 builds it), a window (section I of `UI-MANUAL-TESTS.md`).

**Run 2026-12-14** (v0.114, env `cn-pmgu`; Playback 0.31.0, Recorder 1.19.0 with `record_take_over` on), clean:
`--cairn-ui` from Run History on 0QMW9DE588F4: floor 9, Step, Take over, End Turn → handed over, `pause` (the menu:
Resume, Settings, Compendium, GiveUp), `giveup` → the confirmation, "Abandoning an in-progress run", the Recorder's
"Run ended (abandoned); closing …_take1.cairn", the game over screen, Main Menu, the session ended at the main menu.
Run History then lists `_take1` as its own run (9 floors). The branch reads clean (closed, claims result 2 floor 9, a
RunEnd) and replays clean from its start (96 of 96 decisions, 0 checksums differ).

**Run 2026-12-15** (Playback 0.36.0, Recorder 1.19.0; envs `cn-end-ui`, `cn-end-114`, `cn-end-115`), the tape's end. `--cairn-ui`,
clean: each `to:end`, `pause:stop` (Stop alone), `handoff:MOVE` with no Take over pressed, `pause:giveup` (Give Up alone),
`giveup`: 0QMW9DE588F4's `_take1` (given up in the enemies' turn: a card, End Turn; also Take over pressed, called off and
pressed again there), 188_CHARACTER_REGENT_1 `…244` (a rest site: the map), N01X283TK851 `…287` (after rewards: the map; Backs
from the end first), 366_CHARACTER_FOOL_1 (an event: its option), UKZK8EKNGQ67 as each player (a card, End Turn); Stop without
a move; a run won (0QMW9DE588F4) and one lost (CBT4L75XT6UB) keep their game over screen and the way back to Run History.
The branches recorded there, a branch of a branch among them, replay clean from the start, with Backs too. v0.115.0: 188 and
N01X the same, 5GA605Z88E8V's death. A script that gives up while the game is still changing rooms records an end the
replay runs past (N01X: one shuffle more); not handled.

**Run 2026-12-18** (v0.114.0; Playback 0.50.9, Recorder 1.27.3), cards left behind (section 3): QUICKTAPE1 taken over in the overlay right after
Headbutt with two cards queued (#184) and with one (#186), End Turn, Give Up; both branches replay clean (42 and 43 checksums). Recorder
1.27.2's branch from #184 differs at Headbutt's checksum alone. sts2-envs `tools\Replay-Controls.ps1` does the first on `solo-quick`'s tape.
