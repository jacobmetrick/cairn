# Turn seeks and the fight-copy budget (Playback 0.19.2)

The overlay can seek to the start of any turn of a fight: ticks in a fight floor's chooser (Fight, 1 … N, Rewards) and
the previous-turn and next-turn buttons (|◀◀, ▶▶|). This file has what fight copies were measured to cost, the copy
policy chosen from that, and how a turn seek goes.

## 1. What a fight copy costs (measured 2026-12-12)

A fight copy (`Back/FightCopies.cs`, `Memento`) is taken before each fight action the replay issues. It copies every
field of every object reachable from the run, the combat manager and the synchronizers. The values are references, so
it keeps old values alive, never the live objects twice.

**How it was measured.** `--cairn-measure-copies`, a test switch, with `--cairn-check` and `--cairn-check-back=9999999:1`
(Back on, so copies are taken, with no Back made). Around each copy it runs a full collection before and after
(`GC.GetTotalMemory(true)`). The difference is the heap that copy keeps alive. Each copy is one row in
`checks/copies-TIME.tsv`, with the capture's own time, the process working set, the deck, the cards in the fight, the
creatures, the round and the copy's own estimate (`Memento.EstimatedBytes`). While the switch is on no copy is trimmed.
Headless, v0.114, env `cn-ts-mem`, `rra17` tapes (route A).

| Fight | Players | Copies | Kept per copy, mean (max) | Heap, start → end of fight | Capture, mean (max) |
|---|---|---|---|---|---|
| 0QMW9DE588F4 floor 2, hallway, deck 10 | 1 | 8 | 0.27 MB (0.40) | +2 MB | 4 ms |
| 0QMW9DE588F4 floor 48, final boss, deck 30 | 1 | 47 | 1.20 MB (1.36) | +55 MB | 4 ms |
| 0VSKKWZQY9D2 floor 48, final boss, deck 41, 77 decisions, 10 turns | 1 | 76 | 1.41 MB (1.68), 1.57 MB (1.97) at the end of a whole-run replay | 101 → 209 MB | 9 ms (41) |
| ER0ZY92QYFGU floor 48, final boss, deck 34 | 1 | 53 | 1.08 MB (1.40) | 104 → 172 MB | 9 ms (20) |
| 4G3Q4R4AM4TA floor 7, elite, 80 decisions | 2 | 83 | 1.09 MB (1.43) | 86 → 188 MB | 9 ms (17) |
| UKZK8EKNGQ67 floor 8, co-op, 112 decisions, 11 turns: route A's longest | 2 | 117 | 1.14 MB (1.49) | 85 → 236 MB | 7 ms (21) |

- **Size grows with the run's object graph.** It is about 0.15–0.22 KB per object the copy walks: 1,550 objects
  (floor 2, deck 10) keep 0.21 MB, and 8,900 (floor 48, deck 41) keep 1.97 MB. The graph grows with the deck (each card
  is a model with its dynamic variables), the relics and powers, and **with the turn inside a fight**: the fight's own
  history grows. Across 0VSKKWZQY9D2's final boss the cost per copy went from 0.7 MB (turn 1) to 1.65 MB (turn 10), with
  the deck unchanged. Creatures matter little: two or three on most fights.
- **Co-op costs the same per copy.** A teammate's cards add objects, but these fights' decks were small.
- **The heap goes back down.** On a room entry the copies of the room before are dropped, and the heap returns to its
  baseline (110–130 MB in these replays). The working set rose by about the same as the heap (+110 to +180 MB over the
  longest fights) and stayed around 0.8–1.0 GB.
- **The estimate is close.** `Memento.EstimatedBytes` is 0.9× the heap a copy keeps (route A's largest fight: 120 MB
  estimated, 134 MB kept). The budget counts the estimate, which costs nothing to read.

## 2. How long fights are (route A, `Playback.Check fights tapes\rra17`)

69 tapes, 694 fights. A decision counts once (a card claim and its pick are one), and every seat's decisions count in
co-op:

| Decisions | Fights |
|---|---|
| 0–9 | 152 |
| 10–19 | 235 |
| 20–39 | 226 |
| 40–79 | 76 |
| 80–119 | 5 |
| 120+ | 0 |

Median 18, 90th percentile 42, 99th 70, **maximum 112** (UKZK8EKNGQ67 floor 8, co-op, all four seats' tapes). Four fights
were over 80, the old cap: all four are that one fight, seen from each seat. 4G3Q4R4AM4TA floor 7 has exactly 80. Turns: median 4,
maximum 11. One turn had up to 48 decisions.

## 3. The copy's time and replay speed

A copy takes 2–5 ms in most fights and 7–9 ms on average in the longest, up to about 40 ms. A fight's fast-forward costs
about 9 frames per action (`REPLAY-SPEED.md`), so a copy is a small share of it.
A whole-tape replay of 0VSKKWZQY9D2 from floor 2 (698 decisions, the new build), copies off then on, ran twice: 44.8 and 50.6 s (the
first pair shared the CPU with a UI check), then 42.3 and 41.3 s. No difference shows above the run-to-run noise of a few seconds.

## 4. The policy (0.19.2)

**A copy before every decision of the current fight, with no cap on their number, inside a memory budget of 256 MB**
(`FightCopies.BudgetBytes`, by the copies' estimate; about 285 MB of heap). If the copies go over it, the oldest copy that
is not a turn's first decision goes first, so every turn of a long fight can still be reached by a write-back. Then the
oldest fight copy goes, then an event's copies kept over its fight. `FightCopies.MaxCount` (1,000) is a backstop. The old
policy was a cap of 80 copies, the oldest dropped first: in route A's longest fight a Back or turn seek to the first 32
decisions had to load.

Why: route A's longest fight keeps 134 MB and its final bosses keep 55–105 MB, all under half the budget, so every route-A
fight stays whole. The heap is freed on leaving the room. Keeping a whole run was rejected in the old world (0.7–1.4 GB,
3–4× slower by garbage collection, cairn-old-spgn UNDO-VIA-SIMULATOR.md §8.2). One fight is about a tenth of that. Keeping
only one copy per turn would save memory that nobody is short of, and every Back inside a turn would then replay from the
turn's start.

## 5. A turn seek

The tape marks turns: a TurnStart Boundary at each side's turn start. A player's turn is one with a decision before the
next turn start (the enemies' turn has none), and its first decision is where a seek to it waits (`Core/FightTurns.cs`;
`Playback.Check fights TAPE` lists each fight's turns). The overlay asks `ReplaySession.SeekTurn`, `PreviousTurn` or
`NextTurn`. At the next decision the replay waits at, `StepBack.TurnAsync` goes to the turn:

- **Forward in the same room** (`turn-forward`): the replay plays on to the turn's first decision, fast and covered,
  taking copies on the way.
- **Back in the current fight** (`turn-fight-copy`, about 35 ms): the copy taken before that decision is written back.
  As for a Back, this happens only when the fight's turn loop waits at the same point as at the copy (`FightCopies.TurnStage`,
  0.18.4: co-op). Otherwise it goes from the latest copy before it, with the game replaying to it (`turn-fight-copy+game`).
- **Anything else** (`turn-load-…`): a load of the latest checkpoint before the turn (the room's entry, or an event fight's
  start, point 4), then the replay to it, taking copies on the way. Later jumps in that fight are then write-backs.

Each turn seek is logged ("Turn seek: at turn K of floor F's fight (record #R, from #S) after N ms by PATH (…); C copies,
M MB kept") and written to `back-*.tsv` as case `overlay-turn`.

## 6. Checked (2026-12-12, headless, env `cn-ts-ui`)

`--cairn-ui` scripts that seek by turn forward and back by every path, `expect:at+#RECORD` after each, then play on:

- **Solo, 0VSKKWZQY9D2 floor 48** (final boss, 10 turns): 13 turn seeks, each on the turn's first decision, 0
  divergences. `turn-fight-copy` 98–135 ms (the write-back itself 29–35 ms), `turn-forward` 0.4–4.0 s (1 to 7 turns
  ahead), `turn-load-later-room` 5.3 s (from floor 46 to turn 6), `turn-load-previous-room` 1.8 s (from the room after it
  to turn 4).
- **Co-op, UKZK8EKNGQ67 floor 8** (2 players, 11 turns, 112 decisions): 9 turn seeks, each on the turn's first decision,
  0 divergences. `turn-fight-copy` 52–81 ms, `turn-forward` 0.6–1.9 s, `turn-load-later-room` 7.4 s (from floor 7 to turn
  10, replaying 9 turns). UI check: clean.

## 7. The user's windowed look (0.20.3)

- **Blank white cards after a turn seek** (0VSKKWZQY9D2 floor 48, turn 6 → 9, two cards; the user saw a similar look in UKZK8EKNGQ67
  floor 8 from its start, not reproduced headless: no frozen shine there). The `--cairn-ui` action `cards` writes each hand card node's state to the game's log. All of them were as
  after plain Steps (model, visibility, modulate, scale) except two, each holding the game's card-transform shine
  (`NCardTransformShineVfx`) with its white overlay fully opaque, still there seconds later. The shine kills its tween
  when it leaves the tree, and its frame waits end the whole effect when it is outside the tree at a frame. During a
  fast-forward a hand card's node left and re-entered the tree during the shine, which froze it. A frozen shine can be
  from a transform long before, on a card node the hand has since given another card. Turn 1 → 9 straight did not show
  it; turn 6 then 9 did, every time. Fix (`Replay/LeftoverCardVfx`): when a fast-forward ends, and again 1.5 s later,
  a shine whose overlay shows but whose tween is not running is taken off as the game takes off an interrupted one
  (overlay cleared, the card's scale back to 1, the effect freed, the card not changed). After the fix, turn 6 → 9 logs
  two shines taken off, and every hand card node matches the hand.
  0.53.2: never a shine the game still waits for (`ShineWait`). The 1.5 s pass took a live one, a moment before its card's
  update, when the player pressed Step soon after a seek, and the rest of the transform and of the turn's start was lost.
- **"Fight" and "1" were the same place.** Turn 1 replaces them in the chooser: a combat room offers 1 … N and Rewards,
  an event Event, 1 … N and Rewards. From outside the fight, turn 1 seeks the fight's start (the room's start, with the
  opening effects seen, or an event's Fight point). Inside it, turn 1 is a turn seek (a write-back).
- **Turns from the tape browser** (Run History's glyph chooser from Playback 0.22.0). The browser's chooser offers the same ticks. A turn after the first starts the
  replay at the checkpoint before that turn's first decision and replays to it (`ReplaySession.Start(..., turn)`).
- **Next turn at the last turn** goes to the first decision after the fight: its rewards, the event going on after an
  event's fight, or the room's way out. Previous turn from there goes back to the fight's last turn.
- **When a turn seek in a fight loads.** A turn whose first decision is a choice inside an action (a card choice at the
  turn's start: ER0ZY92QYFGU floor 38, turns 2 and 3) has no copy (copies are taken before actions). Nothing can be
  written back while the replay waits at such a choice, because the action is waiting for it. Those seeks load the room
  (0.8–2 s) and land right. The log says why a Back or turn seek inside a fight loads ("no copy written back for record
  #N: …").
