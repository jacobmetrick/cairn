# Back: manual test list

A windowed check of Back from the overlay. It tests what the headless checks can't: whether each Back *feels* right. The
screen should show the decision you went back to, there should be no flicker or hitch, and Step should go forward again
the same way. The headless `--cairn-check-back` sweep and the `--cairn-ui` scripts check that the run stays clean; this
list checks what you see.
Since 0.43.2 the headless checks also compare each enemy's place, size, hue and intent after a Back in a fight with what they were
(`Back/EnemyNodes`): a difference is a `Back screen` divergence, and fails a `--cairn-ui` action.

Run it in a `-World cairn` env with Playback from main (`sts2env.ps1 solo ENV`), tapes imported through the browser.
For each case, note: **pass**, **fail** (what you saw), and the feel (instant, a hitch, a visible load).

## What to watch at every Back

- The screen matches the decision you went back to: hand, energy, HP, block, enemies' intents and HP, the potion
  belt, gold, the deck count.
- The status line says "Going back…". A Back that loads shows the still of the screen with a small turning reel
  (bottom right) and takes about a second.
- The floor strip's mark is on the floor you're now on.
- No divergence line appears afterwards, when you Step or Play forward from where you went back to.
- Step after Back performs the same decision again, and the game shows the same result as the first time.

## Cases

| # | Where | Do | Expect |
|---|---|---|---|
| 1 | A fight, after a card play | Back once | The card is back in hand, energy back, the enemy's HP back. Instant (a copy) |
| 2 | A fight | Back five times in a row, quickly | Each Back undoes one card. No hitch between them |
| 3 | A fight, first card after End Turn | Back | You're before End Turn, in the previous turn, with that turn's hand and intents |
| 4 | A fight, after a potion | Back | The potion is back in its slot, its effect gone |
| 5 | A fight, a card with a choice (True Grit, Armaments, Headbutt) | Back over the choice, then over the card | The choice screen comes back first, then the card in hand |
| 6 | The first card of a fight | Back | The previous room's map choice, **with the map open**, paused. Step chooses the room again |
| 7 | Rewards after a fight | Back over each claim (gold, potion, relic, card) | Each reward comes back, one Back each, in reverse order. Then one more Back goes into the fight's last card |
| 8 | A card reward | Back after picking a card; Back after skipping | The card pick screen is back with the same three cards |
| 9 | An event | Back over an option | The event's options are back, with the same text |
| 10 | An event with a fight (Battleworn Dummy: ER0ZY92QYFGU floor 38, 9LJM56441HVB floor 45) | Back from the fight's first card; Back from its rewards | Into the event's option that started the fight; from the rewards into the fight |
| 11 | A rest site | Back over Rest; over Smith (and its pick) | The options are back; HP or the card's upgrade undone |
| 12 | A shop | Back over a purchase; over a card removal | The item is back in the shop, gold back |
| 13 | A treasure room | Back over the relic pick | The chest open, the relic to pick again |
| 14 | Neow (or an act's ancient) | Back over the blessing | The blessing's options are back |
| 15 | The map | Back from the map choice | The previous room's last decision (for example the card reward) |
| 16 | The tape's first decision | Back | Nothing happens. The line says there's nothing to go back to |
| 17 | The tape's end | Back | The last decision, paused |
| 18 | While playing | Back, without Pause, also while a card or the enemies' turn is under way | Play stops; the decision before what you were watching, paused (0.34.4; more in `UI-MANUAL-TESTS.md` T) |
| 19 | After a seek | Seek to a floor, then Back | The previous room's last decision (a load) |
| 20 | After a seek to a fight's rewards | Back | Into the fight's last card |
| 21 | A co-op tape (0HMKWXD21573) | Back over a teammate's choice | Loads (about a second). Their choice is back |
| 22 | A tape with mod state (VW1VLVVB5EQU, BaseLib) | Back in a fight, in a room | Loads where mod state is live, a copy elsewhere |
| 23 | A fight with three or more enemies, after a card that killed one while the others live | Back over the card; Step; Back again | The enemy is back at its own place, not in the middle of the screen, with its HP, its size and colour, and its intent; no second, fading one beside it. The others have not moved. Step kills it again |
| 24 | The same, after one card that killed several, or several kills in a row | Back over the one card; Back over each kill | Each is back where it stood, with its intent |
| 25 | A fight whose enemies have fixed places, or that summons (The Kin, Phrog Parasite, Living Fog, Ovicopter, Fabricator) | Back over a summoned enemy's kill; Back over a kill that made new enemies appear; Back over the End Turn they were summoned in | The killed one is back at its place; enemies that were not there yet are gone, none left standing without HP bar |
| 26 | An enemy that dies but stays in the fight (Fogmog's illusion, a Decimillipede segment) | Back over the kill; after it came back to life, Back to when it was down | It stands again with its HP bar and intent and can be targeted; the other way it lies there |

Cases 23–26 passed in a window on 2026-12-17 (the user, Playback 0.46.1 from main 6af9c8c, env `cn-backkill-manual`,
v0.114.0, sts2-envs' scripted tape KILLSTAPE1 from `synthetic-tapes/drive/solo-kills.txt`): the slimes (floor 3), The Kin
(4), Phrog Parasite (5), Fogmog (7) and Decimillipede (11). The log's Backs were all clean (fight copies with equal
checksums, turn-forward replays), with no divergence, also when stepped from floor 3 to 11. The bug was first seen in the
real game on 2026-12-16 with Playback 0.43.0.

On KILLSTAPE1, a floor's turn or Fight seek is refused ("landed on a different run state: the run is on floor N-1"):
its fights were entered by console command, so the tape has no room-entry checkpoint for them. Start from the
previous floor's End, or from the charm, and Step in.

## Feel

Back inside a room should feel instant (a copy written back: 50 to 80 ms). Back into another room, or on a tape whose
mod state is live there, loads (0.5 to 1.5 s) behind the screen's still and the reel. If a Back inside a room has a
hitch, note the floor and the decision. `checks\back-*.tsv` in the env's `cairn-playback` folder has each Back's path
and time (case `overlay`).
