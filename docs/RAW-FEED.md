# Raw feeding against meaning-level driving (2026-12-12)

Design section 6 asks, once Playback feeds from the raw input layer, whether recreating a run through the input stream
turned out simpler than the meaning-level driving; if not, the raw layer (RawInput, kind 18, capability 6) goes again.
Playback 0.10.0 feeds from it as an option, `--cairn-feed=raw` (`playback/CLAUDE.md`, "Raw feed"). This note is the
comparison; the recommendation is at the end, and the decision is the user's.

## What raw feeding is, on these tapes

- **Actions (form 0) and choices (form 1): the same in both modes.** The meaning-level replay already decodes each
  Action's and Choice's recorded bytes with the game's own `Deserialize` and enqueues the action or answers the choice.
  `PlayerChoiceSynchronizer.ReceiveReplayChoice`, the design table's way for choices, does not reach the local player:
  every local choice site (`CardSelectCmd`, `RelicSelectCmd`, `CardReward`, Mend) shows the game's own screen or asks the
  local card selector unless the net service is `NetGameType.Replay` (which disables the action queue's requests), and
  `WaitForRemoteChoice` throws in single player. So choices go through the selector and screens, as today.
- **Messages (form 2, RawInput): the only part that differs.** Of the nine types, six are inputs (reward taken, reward set
  skipped, shop purchase, event option, shared event vote, chest opened) and three are results of other inputs (rest site
  left, Crystal Sphere rewards, card removed). Each is decoded with the game's `Deserialize` and handed to the local
  method of the design's table.

## Coverage

17 seat tapes with raw inputs, 14 runs (route-A re-records with Recorder 1.5.0: 0QMW9DE588F4, D6GZXMY4FSE9,
ER0ZY92QYFGU, UKZK8EKNGQ67's eight seats from the capture session; 29DK4U7SKR7L, 2Q8ER2S6B9XM, 9LJM56441HVB ×3,
J342LPTVTCR2 re-recorded for this, `rerecord-route-a.ps1 -Only ... -Prefix cn-feed-rr -SkipReplay`, the old Playback
clean on all six). Game v0.114.0, headless, muted, envs `cn-feed-raw` and `cn-feed-meaning`.

| | Meaning-level | Raw feed |
|---|---|---|
| From the start | 17 of 17 clean (three runs) | 17 of 17 clean (two runs, after the fixes below) |
| From floors 19, 30, 46 | (route-A measure, clean) | 18 of 18 clean (the six 48-floor runs; the shorter tapes have no such floors) |
| Inputs fed from RawInputs | 0 | 833 (the plan's count over the 17); left to the meaning-level records: only The Architect's option, the last input of the six 48-floor wins |
| Decisions per replay | as recorded | a few more: a chest opened and a set skipped are inputs of their own (0QMW9DE588F4 880 against 845) |
| Run time | 405 s for the 17 | about the same (raw 330–445 s for runs of the same tapes; no difference beyond run-to-run noise) |

Where raw feeding cannot go: tapes without RawInputs (every tape before Recorder 1.5.0: the route-A tapes not
re-recorded, route C, Spirebird imports), another game version (the bytes are the build's own; design 6 already says a
replayer on another version uses the meaning layer), an input the game never sent (The Architect's option ends the run
before its message: the Aux drives it), and the inputs with no raw form at all (Crystal Sphere clicks, mod screens,
console commands without an action). So the meaning-level driving stays in every case; raw feeding can only sit beside it.

## Code size and complexity

- **Raw feed: about 420 lines** (`Core/RawFeedPlan.cs` 180, `Replay/RawFeed.cs` 260), added beside the meaning-level
  path, which stays whole.
- **What it would stand in for, if it could stand alone: about 550 lines** of the meaning-level driving out of combat:
  event options by key and index (`UiDriver.ChooseEventOptionAsync`, 48), rest options (23), reward claims and opening
  card rewards (100), `CardRewardPlan` (139: which of several card rewards a choice belongs to), the look-ahead that
  starts an input recorded after the choice it asks for (`StartInputThatAsksForChoiceAsync` and its helpers, 162), shop
  purchases by entry, slot and model (about 80).
- Raw feeding's targets are exact (a reward set ID and index, an entry ID, an option index), and the messages come
  before the choices they lead to, so on the raw-fed runs none of the look-ahead fired: "started early because choice"
  139 times on the 11 capture-session seats meaning-level, 0 raw-fed; "opened the card reward on screen" 4 → 0; "opened
  rest option" (a Smith closed without upgrading) 4 → 0.
- But the meaning-level records already carry most of those targets: an `event_option` Aux has the option index (key
  5), a ShopBuy the entry ID, a RewardClaim the reward set (key 2). The one thing raw adds is the reward set's ID with the
  reward's index, and the message's place before its choice.

## Robustness: what each needs

Raw feeding needed, beyond decoding:

1. **A pairing plan** (`RawFeedPlan`): which RawInputs replace which meaning-level records, room by room, by counts
   (cairn-tool raw's rules). A room whose counts differ falls back to the meaning-level records.
2. **Reordering**: an event option that starts a fight sends its message after the fight's room entry; the replay would
   wait for that room entry, which only the option itself brings. The message moves up to its Aux.
3. **Telling the game's own messages from the player's**: a reward set skipped is the player's on a rewards screen an
   option or purchase offered, but the game's when the room is left. Found by two stops: after an act boss's next-act
   vote (D6GZXMY4FSE9 #1990) and before a console `fight` (9LJM56441HVB #108). The rule is now "after the room's map
   move or next-act vote, or right before its exit".
4. **The screen's half of each input.** The local synchronizer methods do the game's part, not the screen's, so each
   delivery adds what the screen's handler does around the call: a reward goes through its button (else the screen keeps
   a button for a taken reward and never closes), a skip removes the screen, an event clears the layout's options, a rest
   option disables the options and runs `AfterSelectingOption`, and the chest is opened through its node (calling
   `DoLocalTreasureRoomRewards` alone leaves it closed, and the relic pick would open it and pay its gold again).
5. **Reflection into the game's private state** to find the live rewards set by ID (`RewardsSetSynchronizer._rewardStates`).
6. **Frame polling without `GetChildren()`**: the first rest and event waits polled the game's own `GetChildren()`-based
   helpers every frame, which leaves Godot arrays to the finalizer (the known cause of Playback's 0xC0000005 crashes in
   long runs); they walk the tree as the rest of Playback does now. Two raw-fed runs still crashed once each (after 3
   and 15 tapes, mid-fight, sts2env relaunched the rest), as meaning-level runs in other envs do (`cn-mm-replay`,
   `cn-mm-back`, `cn-small-rra-replay`): not counted against either mode.

The meaning-level driving needs, for the same inputs: the look-ahead and `CardRewardPlan` for choices recorded before
their inputs, matching by key, model or slot (with the recorded index to tell apart options sharing a key, 29DK4U7SKR7L's
potions), opening and cancelling a Smith or a shop removal for an empty choice, and the Blitz purchase reorder. Those are
already built and pass the 69 route-A tapes.

## Recommendation

**Remove the raw layer (RawInput kind 18, capability 6, the raw feed), and keep the meaning-level driving as the one
path.** Raw feeding works (17 of 17 clean) and is locally neater for card rewards, but it is not simpler overall: it can
never replace the meaning-level path (older tapes, other game versions, inputs it has no form for), so keeping it means
two paths for the same inputs; and it needed its own pairing, reordering, game-own-message rules and screen bookkeeping,
the same kind of workarounds the meaning-level path has. Its one real gain (the set ID and index of a reward, the
message before its choice) could, if wanted, be taken into the meaning layer instead (for example the reward's set ID
and index on RewardClaim, and driving a card reward from it rather than the look-ahead), with no second path.

Kept either way: Action and Choice records' bytes (forms 0 and 1), which both modes feed from. (The RawInput tapes already
recorded were to be kept too; the decision below re-recorded them instead, so kind 18 could be freed.)

## Decision (2026-12-12)

The user agreed: the raw layer is taken out (Cairn Recorder 1.8.0, Playback 0.14.0, cairn-tool without `raw`), and its
numbers (kind 18, key 40, capability 6, the raw forms) are freed for reuse, not reserved: registry section 7 says what
they were and when they were freed. To make that safe no released Recorder wrote RawInputs, and the test tapes that
carried them were re-recorded without them (all 69 route-A tapes in `tapes\rra17`, which covers the runs of the 17
seat tapes of this comparison, and the v0.115 test tapes in `tapes\v115-r17`). The `--cairn-feed=raw` code (`RawFeedPlan`,
`RawFeed`) is gone; this note keeps the comparison.

The one gain moved into the meaning layer (format spec 5.7): a RewardClaim carries the reward set's ID and the reward's
position when it was selected (keys 10 and 11), and the local player's card reward completed by a pick has its claim
written before that pick's Choice. Playback drives such a claim as an input: it clicks the reward at that set and
position and the pick answers the card screen, with no look-ahead. Older tapes keep the look-ahead and `CardRewardPlan`.
