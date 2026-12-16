# One record for what a player opens

**Built 2026-12-16** (Cairn Recorder 1.22.0, Playback 0.40.0), as proposed below and agreed with the user the same day; section 6
says what came out differently. The format is in `../../format/spec.md` 5.7 and `../../format/registry.md` 3.12.

Today many inputs are written when they finish. If one asks for a choice, the choice comes first on the tape and the
record that says what asked for it comes after, or never when the choice is closed without a pick. Playback works the
opening out from what follows. This proposes one record, **Opened**, written as the player opens something, and taking
out the code that guesses.

## 1. Today: every input that can ask for a choice

| Input | On the tape today | Taken | Closed without a pick |
|---|---|---|---|
| Shop card removal | `shop_purchase` Aux, ShopBuy | after the choice | empty Choice, then `shop_cancelled` (Recorder 1.21.0) |
| Shop relic that asks on pickup (Gnarled Hammer, Punch Dagger, Dolly's Mirror, Kifuda) or offers rewards (Cauldron) | the same | after the choice or claims | cannot be closed |
| Blitz entry (upgrade, transform, removal, enchant, card rewards, potions) | `shop_purchase` Aux | after its choices and claims | empty Choice, then `shop_cancelled` |
| Rest option (Smith, Cook, Mend; Heal with a relic that offers rewards; a mod's) | `rest_option` Aux, RestOption (kind 10) | after the choice or claims | empty Choice, then RestOption with success false; no Aux |
| Card reward | RewardClaim | local player: right before the pick (Recorder 1.9.0); teammate: after it | an index Choice only; which reward is not said. Skipped claims come when the room is left |
| Card-removal and card-upgrade reward | RewardClaim | after the choice | an empty Choice only |
| Gold, potion, relic, special-card reward | RewardClaim | before anything it asks | asks nothing that can be closed |
| Event option | `event_option` Aux | before | before |
| Chest relic, potion, card played | Action | before | before |
| The chest itself, opened | nothing for the recording player (a teammate's is their message) | worked out from the relic pick | - |

Gold-like rewards, event options and Actions are right already. A teammate's openings are also on the tape as their messages (kind 13), which
come first. The recording player's are not.

The chest asks for no choice, but opening it pays its gold, so it changes the run and no record says when it happened.

The game has one place for each kind where every player's opening passes, before anything is asked, the same in v0.114.0 and
v0.115.0:

- `RestSiteSynchronizer.BeforePlayerOptionChosen` (an event the game raises);
- `MerchantEntry.OnTryPurchaseUnsynchronized` (patched already);
- `RewardsSetSynchronizer.SelectRewardForPlayer` (patched already);
- `OneOffSynchronizer.DoTreasureRoomRewards` (private; a chest).

## 2. The record

**Opened, kind 19** (never used; 18 held RawInput on old test tapes). Capability **13** promises it.

| Key | Type | Content |
|---|---|---|
| 1 | uint | Player net ID. |
| 2 | uint | What: 0 shop entry, 1 rest-site option, 2 reward, 3 treasure chest. |
| 3 | text | *opt* (absent for a chest) Which: the shop entry's kind as `shop_purchase` names it (`card_removal`, `relic`, ..., a Blitz entry's type name), the rest option's ID, or the reward's kind. |
| 4 | text | *opt* Model ID (a shop's card, relic or potion). |
| 5 | uint | *opt* Shop slot, or the reward's position in its set. |
| 6 | uint | *opt* Reward set ID (the one kind 22 gave). |
| 7 | uint | *opt* The player's next choice ID as it opens: the first choice with this ID or later belongs to it. |
| 8 | uint | *opt* A shop entry's price (added while building: the replay compares it before it buys). |
| 22-28 | | Decision timing: the click is this record's input, not the later purchase's. |

Rules:

- Written for **every player**, as the game starts it, before its effects.
- Every purchase that can go ahead (in stock, enough gold) and every rest option. Of rewards only card, removal and
  upgrade: the others' RewardClaim is already written as they are opened.
- Not written for what the game buys by itself (Lord's Parasol buys with `ignoreCost`). A ShopBuy with no Opened is the game's.
- The results stay as they are (ShopBuy, `shop_purchase`, `rest_option`, RestOption, RewardClaim) and become information:
  what came of it, checked but not driven. The local card claim goes back after its pick, like everyone's.
- **Closed** = opened, an empty choice, no result. No record of its own.

`shop_cancelled` goes: Opened plus the empty choice says the same, earlier and for every kind. Keeping it would mean two ways
to say one thing, with only shops having the second. It is a day old, no player has it, and two test tapes hold it.

Cost, measured by inserting the records into copies and repacking: **+0.12%** on the 91 route-A tapes (1,241 records; up
to about 160 bytes on a full run), +0.17% on the played and synthetic ones. Those copies had no chest records and, of keys 7 and
22-28, only the gap (23), so the real cost is a little more. A second measurement, by the session that started this one, on 12 other
copies with a record for every reward claim gave +0.29%, and +0.44% with chests and the records for leaving (below) added.

**Considered and left out:**

- *A rest site, shop or rewards screen left.* Nothing uses a shop left. A rest site left with options unused is not a guess: the
  game always skips them as the player leaves, so `SkipRecordingPlayersRestAsync` (about 10 lines) is right by construction. A
  rewards screen left is only needed today to learn which reward was skipped, which Opened now says.
- *A marker that a rest option is done.* RestOption (kind 10) is that marker already. `AwaitRestOptionsDoneAsync` waits for the
  replaying game to get there, which no record can replace.
- *The game's own messages beside every input*: the raw layer, taken out on 2026-12-12 (`next-format.md` section 6).

## 3. What each piece of Playback becomes

| Code | After |
|---|---|
| `ReplayScript.MovePurchasesBeforeTheirEffects`, `IsPurchaseEffect`, `IsMapMove` | Gone |
| `ReplayScript.MarkCardClaimsBeforeTheirPicks` | Gone; `PickClaims` becomes "the card reward this pick belongs to", from Opened |
| `ReplayScript.MarkLordsParasolPurchases` | Small: a ShopBuy with no Opened |
| `StartInputThatAsksForChoiceAsync`, `IsCancelledShopRemoval`, `StartSourceForClaimAsync`, `_preExecuted` | Gone |
| `OpenCardRewardBeforeWaitAsync`, `OpenPlannedCardRewardAsync`, `PlannedCardReward`, `CardRewardsLeftOpen`, `CardRewardPlan.cs` | Gone |
| `StepBack.EarlyChoice`, `StartedEarly`, `StartedEarlyPast` (Back and Take over) | Gone |
| `SelectionAhead.cs` | Mostly gone: the game really asks, so the wait shows its request. See the risk below |
| `OptionsStop.cs` | Gone: the wait at Opened is the options stop, the chest's too |
| `CoopView.RestOptionBeforeChoiceAsync`, `OpenRecordingPlayersRemovalAsync`, `OpenCardRewardForChoice`, `OpenRecordingPlayersChest` | Gone: the Opened is sent as that player's message |
| `CoopView` claims and `AwaitCardTakenAsync` | Shorter |
| Recorder `WatchShopAttempt`, `TakeCardClaim` before the pick | Gone |

By count about **650 to 700 lines** go (comments and their tests included) and about 200 come: one builder, one role, one
"perform Opened" for the screens and one for `CoopView`. The real number will be stated when it is built.

What it fixes: a co-op Smith, Cook or Mend closed and watched as another player; the card-removal reward, taken and closed;
which of several card rewards was opened and skipped is known, not guessed. The pick of a relic bought in a shop shows its
cards too.

**What stays, and why:**

- `AwaitRestOptionsDoneAsync` and `SkipRecordingPlayersRestAsync` (section 2).
- `StepBack.InsideOption` and script order in Back: they describe a choice inside an option, not a guess.
- One reorder, for watching a teammate: on UKZK8EKNGQ67 a teammate's pick reached the recording machine before the reward it
  answers was open there. Key 7 pairs them exactly, so it is a few lines, not a look-ahead.

**The risk: leaving an open choice.** At a Smith's pick today nothing has started, so Back to the options is instant and Take
over works there. With Opened the Smith is really open. Plan: close it with an empty answer, as the player's back arrow does,
then write back the room copy taken at Opened, which also puts the choice ID back. If a game test shows that this does not
restore the room exactly, `SelectionAhead` (about 110 lines) stays for Smith, Cook and the removal, and only its guessing goes.

## 4. Old tapes

Nothing a player has. What we have is of the old form: route A (91 tapes), 9 played and synthetic regression tapes, 3 of
v0.115, and the user's own runs. Three ways:

1. **Keep a reading path.** Then none of section 3 goes; the new way is added beside it. No.
2. **Re-record.** Playback 0.38.0 replays an old tape and the new Recorder records it, so the openings are real. Scripted for
   route A. But a re-record cannot keep a Save and Quit, a rollback or a gap, nor the player's own timing.
3. **Convert copies** with a tool outside the mods (`Cairn.Tape.Check`): it applies today's rules once and writes the Opened
   records in, renumbering the record references. It keeps resumes and timing. With several card rewards up and one skipped, it can
   only guess which, as Playback does today.

**Recommended:** re-record route A (that also proves the new Recorder) and convert the other 12 plus the user's own runs.
Originals are never changed. Then the old code goes in the same branch. Playback refuses a tape without capability 13, with a
message that says it is from an older Recorder. The Recorder starts a new tape rather than going on with an old one after an update.

## 5. Proof

Unit tests and a format vector (taken, closed, nested, two card rewards, a teammate's). In the game on v0.114.0: route A as
re-recorded, the manifest's played and synthetic tapes, Back at every decision on a sample, `--cairn-ui` `to:end:back` and
Take over at the options and at an open pick, each seat of the co-op tapes. New small tapes for the two gaps. Both mods built for
v0.115.0.

## 6. As built

- **The risk did not come true.** An open Smith, Cook, Mend, shop or Blitz selection is closed as the player's back arrow does and the room's
  copy written back, exactly, so `SelectionAhead` is gone whole. It costs a real Back, 0.1 to 0.2 s. Take over at an open pick
  goes back to the options first; called off, the replay stays there.
- **Size:** +0.37% on the 91 re-recorded tapes, +381 bytes (+0.55%) on a full run.
- **Lines:** Playback's sources 10,207 to 8,966 in the files touched (code without comments and blank lines 7,370 to 6,482), the
  Recorder's 2,709 to 2,737. More than proposed: each opening is an ordinary step, so Back's and the overlay's own cases for
  options, joined choices and landing on an open choice went too.
- **Kept:** one reorder for a watched teammate's early pick (`MoveOpenedBeforeEarlyChoices`), never in the recording seat's view.
- **Old tapes:** the manifest's and the v0.115 tapes converted (`Cairn.Tape.Check opened`, 12 tapes), route A re-recorded. The user's
  game folder held one tape, an imported test tape. Tapes without capability 13 are refused with a message.
- **Behaviour that differs:** the count has a few more decisions (a chest, a closed opening); a Back from after a rest option that
  offered rewards stops at each of them, as Step does; a relic bought in a shop shows its cards; a teammate's relic pick before your
  own chest opens shows your chest closed, as it was.
- **Found on the way:** the same two-player script shows a resume order that can go wrong after a Back with two cards waiting at once
  (`../../playback/CLAUDE.md` 0.40.0), not part of this.
