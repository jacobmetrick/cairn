# Why testing took long, and what changed (2026-12-18)

Measured on the development laptop (8 cores, 16 GB), mostly with other programs open, so read the times as about right,
not exact. The game harness is the private sts2-envs repository; its `docs/TEST-SPEED.md` has the details for that side.

## Where the time went

| Path | Time before | What it was spent on |
|---|---|---|
| Scripted runs for a new game version (36 scripts) | about 4.5 h | **Waiting for frames.** The game ran at 60 frames a second using about a fifth of one core, one script after another |
| Replays of the tapes those runs make | about 7 min | CPU: a replay already runs uncapped, about 3 to 10 s a tape |
| A Back at every decision | about 50 s for a 140-decision tape | CPU: 143 Backs, most of them loads |
| Every T0 (`check-touched.ps1 -All`) | 72 s warm, 101 s in a new worktree | Serial: `tools` 29 s (15 of them the fuzzer's fixed time), the other five folders 3 to 12 s each |
| The T0 again in the pre-push hook | the same again | Repetition: 299 of 458 pushes to main in nine days came right after a `check-touched.ps1` |
| A new test environment | 1 s | Hard links |
| A game's launch and exit | about 5 s a check | Little to gain |

Agent sessions spent about 96 hours in commands of over 30 s in those nine days (sessions overlap, so this is not wall
time). Many were loops that slept until a background run ended.

## What changed

| Change | Before | After |
|---|---|---|
| Single-player scripted runs as fast as the CPU allows (each frame still 1/60 s of game time), four games at once, replays shared out: 28 scripts | 3 h 46 min, replays not included | **12 min** with the replays, every replay clean |
| One long script alone (106 relics) | 840 s | 80 s |
| T0 of all folders, side by side | 72 s | **27 s** |
| T0 again on the same committed files (the pre-push hook) | 72 s | **1 s** |

The whole scripted pass should now take about 50 minutes (an estimate: the co-op scripts' 45 minutes, one at a time, with
the others beside them, then the replays). It was not run in full; three co-op and two solo scripts with their replays, on
the mods of eb61f4f, took 388 s, all clean.

**What the tests prove is the same.** The fast runs went through the same item lists as the 60-frames runs (about
1,250 items), with a different outcome for three: one card that happened to be playable this time, and the one event in
each set that the driver could not finish (a fight stuck at its start). That was `DENSE_VEGETATION` at 60 frames and
`PUNCH_OFF` fast: the same kind of failure, once each, not explained. In T0, every check still runs, and the fuzzer now has a minimum number of runs (3300,
with a fixed seed): side by side on a busy machine it had fallen from 3849 runs to 1430, and now it takes longer instead.
A remembered pass holds only for the same committed files with nothing uncommitted, the same SDK and the same game
builds, for a day; `-Force` checks again.

## Not changed, for the user to decide

1. **Co-op scripts at full speed** (45 minutes to about 14). The difference seen once in four fast runs is explained: not the
   speed but a Playback bug any player could meet (a card clicked behind one that asks for a choice; fixed in Playback
   0.49.2, `playback/CLAUDE.md`). Fast co-op runs show orders of actions that a slow connection or a slower machine also
   makes. The passes after it found more of them, fixed in 0.49.3 and 0.50.2 (a card queued behind Headbutt and its like).
   Open on 2026-12-18: a 10 s wait after a console command, without a difference (a second vote in a shared event that crosses with its
   outcome is fixed in 0.50.4, a joiner's run split into two tapes at a save and quit in Recorder 1.27.1). Co-op can go fast by default once a whole pass is clean.
2. **Scripted runs on the CI machine**, nightly. It is free about 90% of the day. Medium work: the driver has only been
   run on Windows.
3. **Only the tours a change can reach**: for a new game version, the tours of new and changed content first
   (`-Only`), the rest overnight. Less is proven by day, so it is a choice.
4. **Sessions: no waiting loops.** Start long runs in the background and stop; the app wakes the session when they end.

## Hardware

Nothing to buy. The limit was waiting, not the machine. Now:

- **CPU** is the limit: four games keep the 8 cores at about 90 to 95%. Four at once cost each game only about a quarter
  of its speed (the relic script: 80 s alone, 102 s beside three others).
- **Memory** is next: 0.8 to 1.1 GB a game, and 1 to 3 GB was free with the usual programs open. Closing them helps; this
  laptop's memory is part of the processor package and cannot be upgraded.
- **Graphics and disk** don't matter: test games draw nothing, and environments are hard links.

A desktop with more and faster cores and 32 GB might halve the 12 minutes, and would not touch the 45 minutes of co-op,
which run in real time. It only pays if several sessions test at once all day.

## Found on the way (there before these changes)

With a Back at every decision (Playback 0.47-era build f9ef8b33, v0.115), tapes recorded at 60 frames a second and fast
ones fail the same way:

- the third relic tour stops at step 8: the tape has a deck choice, "the game is not asking for one";
- the co-op rest-site tape (host) is clean but has two 5 s waits that time out (`StepBack.cs:584`).

Both are fixed in Playback 0.49.1 (`playback/CLAUDE.md`).
