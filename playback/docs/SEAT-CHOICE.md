# Choose the seat to watch (Playback 0.30.0)

A co-op run is replayed from any player's view, not only from the seat that recorded the tape: from Run History (a
player's icon) and, during the replay, from the overlay's **Watch as** row. FEATURE-PARITY "Choose the seat to watch"
(wanted next, 2026-12-12) and its stretch goal, switching the watched seat while the replay plays.

## 1. What a seat's tape holds about the other seats

A co-op `.cairn` is one seat's recording (design 8): the recording machine's view, header key 142 its seat. It holds
the whole run, every player included:

| What | The recording player's (R) | A teammate's (V) |
|---|---|---|
| Combat: actions, choices, resumes, hook actions | Action, Choice, Aux records | the same records, with V as owner |
| Event options and shared-event votes | `event_option` Aux | V's `OptionIndexChosenMessage` / `VotedForSharedEventOptionMessage` (kind 13) |
| Rest-site options | `rest_option` Aux and RestOption (kind 10) | `rest_option` Aux and RestOption, plus V's `OptionIndexChosenMessage` |
| Reward claims, purchases, Blitz purchases | RewardClaim, ShopBuy, `shop_purchase` Aux | the same records, plus V's `RewardSelectedMessage` / `MerchantEntryPurchasedMessage` |
| A treasure chest's opening | nothing (inferred: the relic pick follows) | V's `TreasureChestOpenedMessage` |
| A Crystal Sphere | each cell clicked (`crystal_sphere_click` Aux) | only V's `CrystalSphereRewardsMessage` (V's clicks never left V's machine) |
| State | every checkpoint is the whole multiplayer save; boundaries hold every player's state (key 12), RNG counters per player | the same |
| Attention, offers (format spec 5.12) | R's machine: R's screens and offers, every player's hovers, emotes and pings as R saw them | not recorded on V's machine |

So **one seat's tape holds enough to watch any seat.** Run with V local, the replaying game (the host of an empty
lobby, `ReplayHostService`) gets everything it needs: V's own decisions are performed on the screens as a local
player's (V's claims, purchases and rest options from their records, V's event options, votes and chest from V's
messages, V's Crystal Sphere finished with the items V uncovered), and R's out-of-combat decisions are handed to the
game as the messages R's game sent a host: an event option or vote, a rest option by its index among R's options, a
reward claim as `RewardSelectedMessage` (by the claim's set and position when Recorder 1.9.0 wrote them), a purchase as
`MerchantEntryPurchasedMessage` with the entry's live ID, R's chest opened before R's first relic pick, R's Crystal Sphere
played cell by cell on the host's copy of it. Combat goes through the teammates' paths unchanged. The checks (every
player's state at each boundary, the state checksums of the whole combat) are the same whichever seat is local.

The old world did exactly this (cairn-old-spgn `CoopView.cs`, its Playback 0.8.0, `docs/COOP-PLAN.md` "Viewing another
player"; its tape list had "Watch as:"), and the new Playback 0.4.0 left it out ("each seat's own tape is that seat's
view"). It is ported here: `Replay/CoopView.cs`, `ReplayScript.ClassifyCoop(record, single, local, recording)`
(`LocalPlayerId`, `ViewsAnotherPlayer`, `IsRecordingPlayersAsTeammate`), and three new-world fixes (section 4).

**No format change.** The tapes already hold everything above, from the first co-op Recorder (1.0.0) on.

## 2. Which tape, which seat

- **The seat's own tape when it exists.** A seat's own tape is its view as recorded, with that machine's attention and
  offers. Run History already picked it (a player's icon picks that seat's fullest tape, `RunHistoryShelf.SeatFor`).
- **Another seat's tape when the player has none** (a teammate who played without the Recorder: "the teammate needs no
  mod", FEATURE-PARITY capability 12). Before 0.30.0 the icon of such a player silently showed and replayed the other
  seat's tape as that other seat. Now it replays that tape watched as the player picked: the charm's tooltip says
  "Player 2 has no tape of their own: this is player 1's tape, watched as player 2."
- **Attention** is the recording machine's in either case. Watched as another seat, the Attention section names every
  entry by its player ("Player 1: Hovered …", none is unprefixed) under a first line, "Recorded by player 1's game …":
  the offers listed are the recording player's, not the watched player's.
- **Mod config** (declared, ModState key 4) is applied only for the recording seat; watched as another seat the replay
  keeps the local game's (`DeclaredConfigReplay.OtherSeatLine`, as the old world). A mod's own net message from the
  recording player is not on the tape (the recorder's own mod sent it); watched as another seat it is not replayed.

The seat is a **player number** (1 for the first slot, the host's), never a net ID (Steam IDs on Steam runs):
`SeatChoice.Player`, read wherever the replay's script is built and the checkpoint loads (`CheckRun.MakeReplay`,
`Seek.RunAsync`, `ReplaySession.ScriptOf`), so every seek, Back, turn seek and gap of the session keeps it.
`ReplaySession.Start(…, watch)` sets it, the session's end clears it. The headless check takes
`--cairn-check-seat=N`: every co-op tape of the check is watched as player N (a tape's own seat replays as before).

## 3. Switching the watched seat during a replay (the stretch goal): built, as a load

What binds to the local player in the game: `LocalContext.NetId` is read when each room's nodes are made: the combat
room's hand and its player's creature panel, the top bar (HP, gold, potions, relics, deck button), the rewards and card
reward screens, the rest site's options, the shop's inventory, the map's own marker and vote, the event's buttons. The
net service's own ID (`ReplayHostService.NetId`) is fixed when the run is set up, and the game's synchronizers
(choices, rewards, rest sites, merchants) keep "the local player" from it. Changing the local player in place would mean
rebuilding every one of those nodes and synchronizer states over a live run: not something the game supports, and no
generic way to do it soundly.

A load does it soundly, and Playback already has every piece: the latest checkpoint before the decision the replay
waits at is the whole multiplayer save, so it loads with any seat local, and the replay to the decision is a Back's
(`StepBack.GoTo`, the screen covered by the small reel). So **Watch as** (`ReplaySession.WatchAs`): the replay stops at
its wait, the seat is chosen, the whole tape's script is rebuilt for the new seat (its decisions differ: R's claims
become messages, V's become screens), fight copies are dropped (they were the old seat's), and the checkpoint before the
first decision of the new seat's script at or after the current record loads, then the replay goes to it and waits
there, as the other player. The replay does not start over; Back, seeks and turn seeks go on from there as that seat. It
costs one load (about as long as a Back into the previous room). Run History's way back after the replay picks the
player watched last.

Not done in place, and why not: see the first paragraph. Nothing in the format would change with it.

## 4. New-world differences from the old port

- **Card claims before their picks (Recorder 1.9.0, format spec 5.7).** R's card claim comes right before R's pick
  now; the old world had it after. The claim opens the reward (`RewardSelectedMessage`), the pick follows as R's
  `PlayerChoiceMessage`, and the replay then waits (at most 5 s) for the reward to be taken before R's next input
  (`CoopView.AwaitCardTakenAsync`): with two card rewards in a row (a Blitz merchant's card-rewards entry, UKZK8EKNGQ67
  floor 4) the second opened over the first left it unpicked, R's deck differed at the room's exit. A claim after the
  pick (a teammate's, every claim before 1.9.0) keeps the old way (the pick is handed over first and held by the game).
- **The watched player's rest-site option.** V's Smith pick comes before V's `rest_option`, with V's own
  `OptionIndexChosenMessage` between them; the look-ahead that starts the option a choice belongs to now passes over
  messages (743C77T9VBXN floor 6 watched as player 2 stopped at the pick).
- **A direct end of the turn** (`end_turn` Aux, Recorder 1.14.0, tapes made under AutoSlay or a tool) has no message a
  host could be handed: watched as another seat, R's direct end of turn stops the replay and says so (no such co-op tape
  exists). The watched player's own is made as before.

## 5. Proof

TBD

## 6. Not done

- A seat that recorded nothing and a run where no seat recorded: nothing to watch.
- Shared replay mode (players watching together, each on a seat) stays a stretch goal of its own (FEATURE-PARITY).
- Take over stays single player (`TAKE-OVER.md` section 6).
