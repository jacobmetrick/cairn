# Decision timing: recorded and played back (Recorder 1.19.0, Playback 0.29.0)

`docs/FEATURE-PARITY.md` "Wanted next" (the user, 2026-12-12 and 2026-12-13): the Recorder writes how long each decision
took, the in-game run timer shows the recorded run's time during a replay, a "recorded tempo" button beside the speed
slider paces decisions as they were played, and a re-record keeps the original run's start time and time beside the
replay's. The format is spec 5.13 (`format/spec.md`), registry 1.3 and 2.3.

## 1. What is recorded

The old world's E12 (cairn-old-spgn `spec/spec/extensions/cairn.md`, Cairn Recorder 0.3.0 there), ported unchanged in
meaning, as record keys 22–28 on every record, capability 9:

| Key | What |
|---|---|
| 23 | ms since the previous record (every record, even 0) |
| 24 | a segment's start, Unix ms (a new tape, a resume, a hand-off) |
| 22 | think time on the local player's decisions: active ms since the game was last ready for them |
| 25 / 26 | of the gap, ms paused (the pause menu) / ms with the window unfocused |
| 27 | input lag: the input to its record (a queued play, a teammate's action from its arrival) |
| 28 | game speed: fast mode and engine time scale, at a segment's start and when it changes |

So think time is told apart from pauses (25), time away (26) and loading and animations (the rest of 23, outside 22).

- `TapeClock.cs` (game-free, unit tested): the clock. New against the old world: a record's moment is taken when the
  session makes it and its keys are added as it is written, in tape order, because the new Recorder holds a fight end's
  checkpoint and the records after it until the fight settles (spec 5.4).
- `TimingPatches.cs`: the input and ready hooks (`ActionQueueSynchronizer.RequestEnqueue`,
  `ActionQueueSet.PauseActionForPlayerChoice`, `RunManager.IsPaused`, `NMapScreen.Open`), the window's focus
  (`FocusWatch`, the root window's `focus_entered`/`focus_exited`; headless has none). The overlay stack's open and close
  are in `Mods/ModChoices.cs`'s existing `OverlayPatches`.
- Generic: nothing names a mod; a mod's screen pick (kind 16) gets the local player's think time like any choice.

**The original run beside the replay's (header key 146).** A recording of a run Playback drives (a re-record:
`record_replays`) has the replay's own start time in run params key 9. Playback now publishes the replayed tape's
original start (its key 146 key 1, else its key 9) and name (`PlaybackStatus.ReplayedStartTime`, `ReplayedTape`), and
the Recorder writes them as header key 146. Run History matches a tape to its `.run` by key 146 key 1 when present
(`TapeShelf`), so two re-records made together are no longer one run (`RUN-HISTORY.md` section 8). The original run's
**time**: while a timed tape is replayed the game's run timer reads the recorded time (section 2), so the saves and the
RunEnd of a re-record of a timed tape carry the original run's `run_time`, and its keys 22–28 sum to the replay's time.
A re-record of an untimed tape still has the replay's `run_time`: there is no original time to give it.

**Route A (2026-12-14).** The route-A re-records (`tapes\rra20`, Cairn Recorder 1.7.0, made by the old Playback 0.9.115
replaying `.spgn` tapes in a `dual` env) have no timing keys, but the old Playback had the same timer patch
(cairn-old-spgn `HandOffRunTime.RunTimePatch`, 0.9.43): while it replayed a timed `.spgn` (old Cairn Recorder 0.3.0 on,
E12) the game's timer read the original player's time, so the new Recorder's saves took it. Every route-A re-record of
a timed original holds it already (last save against the original's E12 time: L865GRZWSP5A 2523 s of 2535, 380 1217
of 1236, N01X283TK851 661 of 691, VW1VLVVB5EQU 984 of 997, TP82NXS6L4Y2 722 of 731; the rest is played after the last
checkpoint), 33 tapes in all; the re-records of untimed originals (old Cairn Recorder 0.1.0 and spgn-recorder 0.1.0,
UKZK8EKNGQ67 among them, and the other producers) hold 0 in every save, since the old Playback froze the timer at
0:00:00 for them. So neither a timer change in the frozen old world nor a tool writing the `.spgn`'s timing into the
`.cairn` was needed: Run History already drew those pages with the original's time (from the last checkpoint's save,
section 7.1 of `RUN-HISTORY.md`), and Playback 0.33.0 makes the replay's timer follow the saves too (section 2).
`Playback.Check clock <tapes or folders>` says, per tape, where the timer's time comes from and what it reads at the end.

**Two clocks (2026-12-15, Playback 0.36.1).** A re-record of a timed tape holds both times the user asked for: the original
run's in its saves and RunEnd, the replay's in its keys. Until 0.36.0 the replay's timer took the keys and Run History the
saves. Reproduced with Recorder 1.19.0 on N01X283TK851 (the original: 691 s):

| Re-record made by | Saves end | Keys end | Header key 146 | Timer at the end, 0.35.5 | 0.36.1 | Run History |
|---|---|---|---|---|---|---|
| the old Playback 0.9.115, from the `.spgn` | 661 s | 16 s | no | 0:00:16 | 0:11:01 | 11:01 |
| Playback 0.35.5, from the `rra20` tape | 531 s | 8 s | yes | 0:00:08 | 0:08:51 | 8:51 |

"As played" was offered on both, with the replay's pace. What was chosen, and why:

- **Fixed at reading, not at recording.** The tape already holds the right time, and what it says is as the format has it
  (spec 5.13: a re-record's keys are the replay's pace). Leaving the keys out of a re-record would lose the replay's time,
  which the user wanted kept, and would not help tapes already made.
- **The saves say the time** (`Cairn.Tape.RecordedTime`): they hold what the game's timer showed, and Run History reads them.
  The keys run the time on between two saves where both clocks agree on that stretch (2 s, or a twentieth of it), and after
  the last one when the timing is the player's; elsewhere it runs on evenly by record. So the timer follows the saves on
  every tape, also after a gap and on a branch of an untimed tape, where the keys alone said too little.
- **"As played" needs the player's own timing.** Not with header key 146, nor where the two clocks disagree on more stretches
  than they agree on. The comparison is needed because the old Playback publishes nothing, so its re-records have no key
  146; it also covers a re-record of an untimed `.spgn`, whose saves all hold 0. On a run the user played (two segments,
  275 s) no stretch disagrees. A re-record whose clocks differ by under 2 s in all cannot be told apart, and need not be.
- Left as it is: in a re-record made by Playback a save's time is that of the last decision performed, so up to one decision
  early, and such a tape stops at the last decision (531 s above, where the source has 544 s at that save and goes on to 661 s).

## 2. The run timer during a replay

`Replay/RunTimer.cs` (ported from the old Playback's `HandOffRunTime`, 0.9.43 and 0.9.46): a postfix on the
`RunManager.RunTime` getter returns the recorded run's time up to the last performed record while Playback drives a
tape that says it (`Cairn.Tape.RecordedTime`, section 1 "Two clocks"; before 0.36.1, on a timed tape, the keys alone: key 23
less key 25 over the live records). The game's own timer stops for the pause menu, not for an unfocused window. Records a resume superseded count nothing (the game's timer went back to the
loaded save's time there; the old Playback counted them).

- **A function of the record**: it holds between records and while paused; a seek, a Back (by copy or by load) and a
  turn seek land on their record's time, and from a checkpoint the replay shows the checkpoint's time from its first
  frame (`StartRecord - 1`). Between a Back's or seek's load and its new replay it holds the last value.
- **In recorded tempo** it runs on in real time while the replay waits as the player did, at most to the next
  decision's recorded time, then shows that record's time once it is performed.
- **Take over** (`RunTimer.HandOff`, from `ReplayController.HandOff`): the game's timer fields are set to the recorded
  time up to the copy end, and the player's own time adds to it under the game's own rules. The branched tape's copied
  records keep their times and its live play is a new segment, so the branch's run time (spec 5.13 "Reading") goes on
  from the original's, as the timer does.
- **A tape without timing** (every tape before Recorder 1.19.0), Playback 0.33.0: the timer reads its checkpoints'
  saves (`RecordedTime`): each live checkpoint's `run_time` at its record, run on evenly by record number to the
  next checkpoint (the record's own time is not on the tape: an estimate between checkpoints, exact at each), holding
  after the last; a resume whose save went back in time is a step. Still a function of the record, so seeks, Backs and
  turn seeks land on their record's time, and Take over sets the game's timer from it. A route-A re-record of a timed
  `.spgn` and a hand-played tape of Recorder 1.18.0 or earlier then show the run's own time; recorded tempo stays
  dimmed (there are no gaps to pace by). Each seek's log line "Run timer: the recorded time comes from …" says which.
- **A tape whose saves all hold 0** (a route-A re-record of an untimed `.spgn`): the game's own clock, as before (the
  replay's wall time plus the loaded checkpoint's `run_time`). The old Playback froze it at 0:00:00; the user asked for
  today's behaviour.

## 3. Recorded tempo

A toggle button "As played" right of the speed slider, in the details (0.35.2) (`CairnTempo`; down from the slider with keys or a controller,
since the slider takes left and right). Pressed, Play paces each decision as long after the previous Go as the recorded
gap between the last performed record and the decision's record (`RunClock.Gap`), and starts playing if paused. Moving
the slider leaves it (the slider's speed again). Disabled, with a tooltip saying why, on a tape without timing and (0.36.1) on a
recording of a replay, whose timing is the replay's.

**What is left out, and why.**

- **Pauses (key 25) are skipped.** The pause menu covers the game: there is nothing to watch, and the game's own timer
  leaves it out too.
- **Time with the window unfocused (key 26) is skipped.** It is time away from the game (or in another window); the
  recording cannot say which, and watching a still screen for it shows nothing.
- **What is left is shortened to 15 s** (`ReplaySession.TempoCapMs`). A think may be long (a wiki in the same window,
  a break with the game focused): the hand-played tapes of the old world have a median think of 0.6–1.7 s and a longest
  of 13–78 s (MIGRATION-MEASURES "Decision timing"); a minute of a still screen reads as a hang. 15 s keeps every
  ordinary think whole and keeps a long one visibly long.
- A decision that waits at its options first (0.35.0, `Replay/OptionsStop.cs`) shows them for half its wait, 1.5 s at most,
  and its open choice for the rest: the tape does not say when the player opened it.
- Each wait says so on a line under the speed row (`CairnTempoNote`): "Next decision after 4.2 s, as played", with
  "the player took 1:12 here, shortened", "paused 0:40, skipped" or "away from the game 0:20, skipped" when that
  happened.
- The replay's own animations play inside the wait (the wait runs from the previous Go), so the tempo matches the
  recording when the game runs at the recorded fast mode; at another fast mode the waits are the same and the
  animations shorter or longer.

## 4. Size

MIGRATION-MEASURES "Decision timing": each tape written again through `Cairn.Tape` with and without keys 22–28
(`Cairn.Tape.Check timing`; old tapes through `size` with `CAIRN_DROP_TIMING=1`). About +4.2 KB on a full hand-played
run (L865GRZWSP5A, 42 minutes, 1,261 records: +4.7% of a saveless tape), +0.4 to +2.7 KB on the shorter ones; on the
headless re-records +0.2 to +4.5 KB (0.8–6.7%): a replay's gaps are many small numbers.

## 5. Checks

- Unit: `recorder/tests/CairnRecorder.Tests/TimingTests.cs` (the clock: gaps, segments, think time without pauses and
  focus, lag, held records in tape order, speed; the reader: segments, untimed records, superseded records, the gap,
  header key 146). Format vector `format/vectors/timing.json`.
- Headless (sts2-envs env `cn-timing`): a `rerecord` of three route-A tapes; the `--cairn-ui` actions `tempo` and
  `timer[:recorded|:N]` (UI-MANUAL-TESTS section K says what a person checks in a window). `Cairn.Tape.Check
  timing-stretch` makes a test copy of a re-record with its gaps stretched and pauses and time away added, so the timer
  and tempo can be watched on a replay-paced tape.
