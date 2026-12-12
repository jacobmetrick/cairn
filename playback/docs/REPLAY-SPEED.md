# Replay speed: the fast-forward behind Back, seeks and loads (Playback 0.15.0, 2026-12-12)

A Back that loads a checkpoint (design 11.4) and a seek during a replay land on the checkpoint, then replay the
recorded decisions to the target as fast as the game allows (the *fast-forward*). The worst Back is from a fight's
reward screen into the fight: it loads the room's entry and replays the whole fight, 1.1 s median and 4.4 s on the
floor-48 boss (MIGRATION-MEASURES "Back time", Playback 0.10.0). This page records what the old world did to make its
fast-forward fast, what the new Playback has of it, what was measured and built in 0.15.0, and what was left and why.

All numbers are headless and muted, game v0.114.0, on this PC with other sessions' games often running beside it, so
comparisons are paired: the same Backs, before and after, run interleaved in the same env.

## 1. What the old world did (cairn-old-spgn, read only)

| Speedup | Old version, source | Gain measured there | Risk, notes |
|---|---|---|---|
| Fast mode Instant, frame rate uncapped, **vsync off**, room fade-in Fast | 0.9.4–0.9.7, `FastSeek` | the base of every fast-forward | waits only; `Cmd.Wait` is a no-op in Instant |
| Game time x25 (x4 before) | 0.9.33, FAST-HEADLESS.md | −7% of a check | needs hand cards snapped and no card trails: at x10 a card's lerp overshot and its trail ran the game out of memory |
| The game's non-interactive mode (`NonInteractiveMode.AutoSlayerCheck` wrapped) | 0.9.33 | −4% wall, −18% CPU | the executor stops making post-action checksums: Playback subscribes them itself, once per action; an action in the wrong state throws instead of logging |
| No combat asset preload | 0.9.33 | −8% | assets load when first used |
| No combat replay writer | 0.9.33 | −3% (noise) | must not come back on inside a fight it did not record from the start (0.9.117) |
| No hit stop | 0.9.33 | in the −20% of all five | a hit stop used to leave the game at x1 for the rest of a replay |
| Card trails off, hand cards snapped, Punch Off's show off, background fps cap off | 0.9.4–0.9.33 | safety | none (drawing only) |
| A Back's fast-forward with the check's switches, not a watched replay's x4 | 0.9.117, UNDO-VIA-SIMULATOR §8.38 | fight replayed: 643 → 533 ms | not tried in a window |
| A Back's load skips the run, act and room asset preloads (`BackLoadNoPreloads`) | 0.9.117, §8.38 | `LoadRun` 551 → 275 ms; with the row above, Back median 1568 → 1082 ms (−25%) | the fast-forward a little slower where it builds new monsters |
| Not built: feed actions straight into the queue under `NetGameType.Replay` | §8.38, FAST-HEADLESS "Rejected" | at most part of the ~0.5 s fast-forward | see section 5 |
| Not built: keep the run alive across a Back, read the tape once per session | §8.38 | ≤ 0.1–0.2 s | the game cannot load a save into a live run |
| Not built: profile hints | PROFILE-CHECK.md | node and Godot work 63% of step time | card visual refreshes, on-the-spot asset loads, log lines |

## 2. What the new Playback had (0.11.0)

Everything built above was ported: `Replay/FastSwitches.cs` (non-interactive mode, no hit stop, no combat preload, no
combat replay writer, no card trails, hand cards snapped, Punch Off, the background fps cap, the room fade-in),
`CoverUps.cs` `SeekSpeed` (Instant, x25, uncapped frame rate), `Back/BackLoadNoPreloads.cs`, and `Seeking` capping
the replay's own sleeps. One thing was lost in the port: `SeekSpeed` did not turn vsync off, as the old `FastSeek` did.

## 3. Where a Back's time went (0.11.0, measured)

Step timings (new in 0.15.0, `Replay/StepTimings.cs`: wall time and frames per kind of step, logged at a replay's end
and at each Back's arrival by load as `Back: fast-forward Step timings`) and the load's phases (`Back: loaded
checkpoint … (teardown, open, script, decode, save, set-up, LoadRun, ready)`), on LHDBKP9JATAT `rooms:5` (246 Backs,
54 loads):

- **The load, about 350 ms:** teardown 12, tape open and index 41, replay script 11, action decode 9, `LoadRun` 202,
  room ready 82 (three quiet frames). The tape open, script and decode are Playback's own and the same at every load.
- **The fast-forward:** a fight replayed to its last decision took 40–80 frames at 15–25 ms each. Card plays took
  under a frame each; the waits for boundaries (a turn start: the enemies' turn) about 3 frames each. An idle frame at
  the target costs about 6.5 ms; a frame in the fast-forward 15–25 ms.
- **Game time is not the limit.** At x100 every fast-forward took exactly as many frames as at x25 (15, 39, 51, 70,
  71, 81 …) and no less time: the frames are the game's own awaits, each at least one frame at any speed.
- **The profile** (dotnet-trace, 90 s of the sweep): the game's node work dominates (`NodePool` signal disconnects
  when card nodes go back to their pool about 14% inclusive, `NCard.UpdateVisuals` 14%, hook iteration 17%, part of
  it BaseLib's card-modifier hook in the env). Playback's own: the Back copies (`Memento.Capture`, about 3%), log lines
  (about 1%).
- **The awaits:** most frames of a fight's fast-forward are the game awaiting a tween: each card moved between piles
  (`CardPileCmd.Add` → `GetTweenForCardsChangingPiles` → `TweenHelper.AwaitFinished`), draws, discards and plays.

## 4. What 0.15.0 changed

| Change | Where | Gain | Exactness |
|---|---|---|---|
| **Awaited tweens finished at once** during a replay's fast parts: before the game awaits a tween, it is run to its end with the game's own `TweenHelper.FastForwardToCompletion` (`Tween.CustomStep`, which the game itself uses on card, transition and Vantom tweens); `TweenWait` then completes at entry. Infinitely looping tweens are left alone. | `Replay/FastSwitches.cs` `AwaitedTweensAtOnce` | a fight's fast-forward: frames ÷8 (2330 → about 290 over 54 loads), wall time −22% (three paired rounds: 55.1 → 42.6 s, 61.4 → 48.0 s, 38.4 → 30.1 s) | the tween's steps and callbacks run in their order and end where they would have; only the frame in between goes. Every trial and sweep clean (below). |
| **Vsync off while seeking** (`SeekSpeed`), the player's mode back after, as the old `FastSeek` did | `CoverUps.cs` | none headless (no vsync there); in a window with the game's default (Adaptive) or On every fast-forward frame waited for the monitor's refresh, and now does not | display only |
| **The tape opened once per session**: a Back's load and a seek during a replay reuse the opened copy while its location and bytes (tape and `.tail`) are the same (the files are in the game's mod storage since 0.14.0, which has no write times; comparing the bytes takes well under a millisecond) | `Core/PlaybackTape.OpenCached`, through `TapeFiles.Open` (selftest) | about 40 ms of each load | a tape is read-only once open; a changed file is read again |
| Step timings and the load's phases in the log | `Replay/StepTimings.cs`, `Back/StepBack.cs`, `Seek.cs` | — | diagnostics only |

Measured before and after (origin/main 7b93554, Playback 0.11.0, against 0.11.0 with this work, before it was merged
with Playback 0.12.0-0.14.0: their `ModStateSpans` makes most of ER0ZY92QYFGU's loads below copies again), the Back sweep's cases
(`tools/migration-measures/new-back-cases.tsv`) on the Recorder 1.6.0 re-records (`tapes\rra16`), interleaved case by
case (envs `cn-spdb-back`, `cn-spda-back`), 1103 Backs a side, every case clean on both, co-op included. Other
sessions' checks shared the machine, so absolute times run high; the pair is the comparison.

| Back path | Before: median, p90, total | After: median, p90, total | Total |
|---|---|---|---:|
| From a fight's reward screen into the fight (122) | 1584 ms, 4.50 s, 272.8 s | 1320 ms, 3.19 s, 209.0 s | −23% |
| A load into a fight with no copy (73) | 2150 ms, 8.22 s, 280.4 s | 1817 ms, 6.92 s, 182.3 s | −35% |
| A load into the room, no fight to replay (533) | 408 ms, 856 ms | 413 ms, 734 ms | ≈ 0 |
| Copies (fight, reward screen, event, rest, shop) | unchanged | unchanged | ≈ 0 |

Whole check launches of the sweep (each a tape replayed to its end with its Backs): LHDBKP9JATAT `rooms:5` 179 → 137 s,
0VSKKWZQY9D2 282 → 222 s, ER0ZY92QYFGU 655 → 477 s, 29NTCMDF6R1Q 131 → 110 s, N5WQALPVD6BR `first:2` 115 → 107 s.

Seeks (cold, one launch each, 8 per side): unchanged (no fast-forward in a cold seek), 2.7–5.3 s before and 2.8–3.7 s
after on the busy machine. Route-A: all 73 tapes (69 runs, every co-op seat) replay clean from the start and from
every seek at floors 19, 30 and 46 (`measures.ps1 -Measure newreplay`, env `cn-spda-replay`; `new-replay.tsv`
unchanged); the 73 from the start took 1650 s.

One launch of the after sweep crashed (0xC0000005) while a Back loaded a fight-end checkpoint, right after the env's
Spirebird recorder resumed its journal, and its relaunch ran clean. The same crash at the same place is in `cn-mm-back`
on 2026-12-11 (Playback 0.10.0) and in a 0.11.0 run of this work, so it predates 0.15.0 (follow-up, section 6).

## 5. Tried or weighed, and left

- **Game time above x25.** No fewer frames (section 3), and slower per frame. Left at x25.
- **No Back copies during a Back's fast-forward** (they cost about 2.5 ms per fight action): the into-fight Backs
  gained within the noise, and every later Back inside that fight became a load (31 fight-copy Backs of 40 ms became
  loads of 1.8 s). Left.
- **Turning drawing off under the screen cover** (`RenderingServer.RenderLoopEnabled`). The cover is a still image,
  so nothing new needs drawing while it is up; in a window this would save each frame's draw. Headless has no drawing,
  so it cannot be measured here, and a mistake would freeze a player's screen: left for a windowed test (follow-up).
- **The game's per-frame node work** (pool signal disconnects, card visuals, rich-text effects, Spine): the game's own
  code; skipping any of it changes what the screen holds at the target or reaches game logic (`CombatStateChanged`
  also recalculates enchantment values). Left.
- **Shorter settles** (three quiet frames when a load is ready and at a Back's arrival): each guards a case seen
  (29NTCMDF6R1Q #1604, a fight that starts a frame after its room loads). About 50 ms each; left.
- **Non-combat room preloads during a whole-tape replay** (events, shops, rest sites, treasure: each ends in a full
  garbage collection). They do not run in a Back's fast-forward (the Back's load skips them, and the fast-forward stays
  in the room), so they only cost whole-tape checks. Not done here.

### The two bigger ideas the old world looked at (assessment for the user)

**Feeding actions straight into the action queue under `NetGameType.Replay`** (UndoAndRedo's way). What it could
remove is Playback's own input path and the waits between steps. Measured, those are small: a card play already
takes under a frame, the boundary waits are the enemies' turn running, and Playback's own code is about 1% of the
profile. The time is the game's own work per action (node work, hooks, visuals), which runs the same however the
action is queued. With tweens finished at once, a fight's fast-forward is about 9 frames, nearly all of it the game's
work. Cost: under `Replay` the game drops every input Playback makes through the screens (rewards, shop, events, map),
and card selections wait for a remote choice, so it would be a second feeding path for fights only, and checks would
no longer test the paths a person's replay runs. **Not worth trying:** at most tens of milliseconds, for a second
driver.

**Keeping the run alive across a Back** (no teardown and rebuild). It could save at most the load: about 350 ms
before 0.15.0 (teardown 12, `LoadRun` 202, ready 82, Playback's reread about 60, the reread now mostly gone), and
nothing of the fast-forward, which is most of a Back into a fight. The game has no path to load a save into a live
run, so it would mean writing a save's state into the live objects. That is option C's problem: in-memory copies are
tied to the exact objects they were copied from, and a load builds all-new ones (design 11.4, 492c120). A save-into-a-
live-run writer is a larger form of the same thing, with the room's nodes to rebuild as well. **Not worth trying:**
at most about 0.25 s, for the riskiest kind of code Playback has.

## 6. Follow-ups

- Drawing off under the screen cover, with a windowed test (section 5).
- The UI check (`--cairn-ui`, env `cn-spd-ui`, LHDBKP9JATAT: Step, Play, five Backs in and out of a fight, floor seeks
  both ways, Quit) is clean on 0.15.0.
- Vsync off and tweens at once measured in a window (a player's Back): headless shows the frames, not the draws.
- The access violation in a Back's load of a fight-end checkpoint (about once per Back sweep since 2026-12-11, always
  right after Spirebird's "Recording resumed run"): find whether it is the game, Godot or the env's mods. Headless
  launches crash with 0xC0000005 in other places too, the old world's sweeps included (stall notes in sts2-envs
  `backload`, `hunt-sweep`, `rooms-o111` from 2026-12-09, and `cn-mm-replay`, `cn-feed-raw`, `cn-ms-replay` since):
  in a character preload (the Godot preload race of FAST-HEADLESS "Stalls") or mid-fight. The merged 0.15.0 replay
  check had two (one each), and the env's relaunch replayed the rest clean.
