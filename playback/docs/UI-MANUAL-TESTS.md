# Playback UI: manual test list

What to try in a window, for the UI that Playback 0.9.0 to 0.12.0 added: the tape browser, the overlay, the floor
strip, the input guard, the loading screen, the overlay's toggles and seeking to a point inside a room. Back has its
own list (`BACK-MANUAL-TESTS.md`). The headless `--cairn-ui` scripts already check that each button works and the replay
stays clean. This list is for what only a person can judge: looks, feel, the mouse, a real controller and the keyboard.

Set-up: a `-World cairn` env with Playback from main, started with `sts2env.ps1 solo ENV`. For each case, note **pass**
or **fail** (what you saw; a screenshot helps).

## A. Tape browser (main menu)

| # | Do | Expect |
|---|---|---|
| A1 | Look at the main menu | "Replay tape…" is bottom left, in the menu's style |
| A2 | Open it | A list of tapes: date, seed, character, result, last floor, size and source. Same-named tapes show different sources (`imported`, `CairnRecorder`) |
| A3 | Select a tape | Its line and a floor strip of the run's rooms; the first room is marked |
| A4 | Pick a fight's floor on the strip | A chooser under the strip: 1 … N, End (End only if the tape took something after the fight); Fight in gold. Pick Rewards, then Fight: the chooser stays up and the gold moves; another floor replaces it |
| A5 | Pick a "?" room that became a fight or a shop | Its icon is the game's "?" variant, as in run history |
| A6 | Import tape… | The game's own file dialog, not Windows'. The tape appears as `imported` |
| A7 | Copy path | The path is on the clipboard (paste it somewhere) |
| A8 | Close | The browser closes and the menu works as before |
| A9 | Press "Replay tape…" again with the browser open | It closes, as Close does |
| A10 | TP82NXS6L4Y2 floor 15 (Punch Off, an event with a fight and rewards) | The chooser offers Event, its turns and End; each starts there |

## B. Loading screen

| # | Do | Expect |
|---|---|---|
| B1 | Replay from the browser | A dark screen with a white tape (a rectangle, two reels turning together, as the charm), "Loading floor N…" and the tape's name; no overlay over it; no sped-up menu, no flicker of the map's X; it lifts at the first decision |
| B2 | Seek to another floor from the overlay | The same screen, lifting when the replay waits |
| B3 | Seek to a fight's rewards | The same, lifting on the reward screen |
| B4 | Back into an earlier room | The screen's still with a small tape with its two turning reels in the middle, about a second; no game sounds under it |
| B5 | Quit | "Leaving the replay…" on the loading screen, then the main menu |
| B6 | Several loads | The two reels start at different angles each time, turning together |
| B7 | Seek to a fight room (ER0ZY92QYFGU act 3) | The loading screen lifts as the fight is set up: its opening effects (the Dazeds shuffled in, Twisted Funnel's poison) play in view |

## C. Overlay

| # | Do | Expect |
|---|---|---|
| C1 | Look at the panel | Top right, under the game's top bar (not over the map, deck or settings buttons) ; drawn as the game's tooltips (their background and shadow); the strip's scroll bar and the slider inside its border |
| C2 | Hover each button | A tooltip with its name and what it does |
| C3 | Step a few decisions | Each decision played at the game's own speed, with its animations |
| C4 | Play | The speed slider appears above the strip; decisions at that speed; Pause stops at the next decision |
| C5 | Drag the slider while playing | Speed changes at once (0.25 to 16 a second) |
| C6 | Details (≡) | Seed, floor, decision k/N, record, status; the slider stays shown (under the strip when not playing) |
| C7 | The "Floors" header over the strip (▼) | The strip collapses, the triangle points up (▲); again, it opens |
| C8 | Scroll the strip with the wheel | It scrolls sideways; the current floor's bar is gold |
| C9 | Click a floor on the strip | Seeks there (with the chooser first for a fight or an event with a fight); with the chooser open, that floor is underlined; Back, Play or Step close it and the underline goes back |
| C10 | A divergence (if one happens) | One line in amber under the buttons; none otherwise |

## D. Hiding the overlay, keys and focus

| # | Do | Expect |
|---|---|---|
| D1 | Look at the top bar | A white tape charm left of the map button, in the style of the gear, deck and map, with a dark outline as theirs and a bluish-black body inside the white tape; its reels are a cassette's hubs (a ring with six teeth); on hover it grows and tilts as they do |
| D2 | Click the charm, and hold it | As the map and gear do: while held it turns a little further and darkens, its reels turn once; let go, it comes back; the panel hides on the press; again, it shows; no highlight stays on it |
| D3 | Press F8 (`overlay_key` in Playback's `config.json`) | With the mouse as input: the panel hides and shows. With keys or a pad: the first F8 focuses the panel (gold frame on Play), the second hides it |
| D4 | Press W, then the map key, with the panel shown | The game's potion bar and map take the keys; the panel doesn't take the focus back |
| D5 | Arrow keys after F8 | Move along the buttons; down goes to the strip, right and left move along it; Enter presses |
| D6 | Use the keyboard, then the mouse | The gold frame goes away and tooltips show again on hover |
| D7 | A controller | The game's top-bar navigation reaches the charm; once the panel has the focus, the stick moves through it and the strip |
| D8 | Look at the panel during play | Top right, just under the top bar (0.12.0 to 0.18.2 put it off the bottom of the screen) |
| D9 | Press Escape with the panel shown | The panel stays, under the pause menu's dimming and out of reach (no hover, no click); Resume brings it back over the game; the deck view and settings cover it the same way; the map doesn't |
| D10 | Seek to another floor from the strip | The whole loading screen shows, with no panel over it; the panel comes back with the run |
| D11 | Press an arrow key (keyboard-only mode) | A key chiclet under the charm, "F8", in the style of the map's "M" and the deck's; the mouse again hides them all |
| D12 | Escape, then Resume | The panel stays put while the top bar slides away and back |
| D13 | Click Play, Step, Floors and a floor of the strip, in a fight | Each acts on the click (0.18.5 and before: they lit on hover and did nothing) |
| D14 | Drag the speed slider (Details or Play) | It follows the mouse and lets go when the button is released |
| D15 | Hover the map's rooms and the top bar's buttons near the panel | The game's tooltips are drawn over the panel, every time, the panel's shadow too |
| D16 | Click and hold a panel button, move off it, let go | Nothing fires; click and let go on it: it fires as you let go |
| D17 | Escape during the replay | Stop, in the menu's blue, in place of Give Up and Save and Quit; Stop ends the replay; at a stuck step or the tape's end the game's own buttons are back |

## E. Seeking to a point in a room

Events with fights need a careful look: a seek into the event's fight and a Back out of it each cross the event's own
screens. Use ER0ZY92QYFGU floor 38 and 9LJM56441HVB floor 45 (both Battleworn Dummy). On these two re-recorded tapes
a Step into the fight from the overlay currently diverges (a separate session is finding why); judge the screens, not
the divergence line.

| # | Do | Expect |
|---|---|---|
| E1 | Floor of a fight → End | Lands on the reward screen, paused, in about a second |
| E2 | Then Back | Into the fight's last card |
| E3 | Event with a fight (Battleworn Dummy) → Fight | In the fight at its first decision |
| E4 | Then Back | The event's option that started the fight |
| E5 | Same floor → Event | The event's first option |
| E6 | From E5, Step into the fight, then Back twice | Back over the fight's first card, then into the event's option, each looking as when you got there forward |
| E7 | From E3, Play at speed 1 to the fight's end | The fight plays out, then the event goes on as recorded |
| E8 | The same on 9LJM56441HVB floor 45 | As E3 to E6 |
| E9 | ER0ZY92QYFGU floor 39's start, then Back | Into floor 38's last decision (the map vote after the event) in about a second, no divergence (0.20.0: a load of the event fight's end; 0.19.x loaded the fight's start and replayed the fight, about 7 s) |
| E10 | Event with a fight (Battleworn Dummy) → End | The event going on after the fight, at its next decision (here the map, open), in about a second, with no fight replayed; Play goes on through the event's exit clean |
| E11 | From E10, Back | Into the fight's last card (a load of the fight's start and the fight replayed) |

## F. Input guard

| # | Do | Expect |
|---|---|---|
| F1 | Paused in a fight, click a card | Nothing happens; a line under the strip says you can't play a card during a replay |
| F2 | Click End Turn, a potion, a map room, a reward | Each refused the same way |
| F3 | Step after a refusal | The replay goes on clean |
| F4 | At a stuck step (if one comes) | You can play; Skip goes past it |
| F5 | At the tape's end | You can play |

## G. Profile

| # | Do | Expect |
|---|---|---|
| G1 | Replay, then quit and look at the compendium or achievements | Nothing new marked seen or unlocked by the replay |
| G2 | Start a normal run after a replay | Everything as before the replay |

## H. Turn seeks (0.19.2)

The overlay's |◀◀ (previous turn) and ▶▶| (next turn) beside Back and Step, and a fight floor's chooser: Fight, the
turns 1 … N, End. Use a long boss: 0VSKKWZQY9D2 floor 48 (the final boss, 10 turns) or ER0ZY92QYFGU floor 48;
co-op: UKZK8EKNGQ67 floor 8 (11 turns). `docs/TURN-SEEKS.md` has the paths and their times measured headless.

| # | Do | Expect |
|---|---|---|
| H1 | Look at the panel's button row | \|◀◀ \|◀ ▶ ▶\| ▶▶\| in the same style; hover shows "Previous turn" and "Next turn"; the row still fits |
| H2 | At a fight's first decision | \|◀◀ is dimmed; ▶▶\| is on |
| H3 | ▶▶\| | The loading reel briefly (the replay plays on to the turn, fast), then paused at the next turn's first card; Details' decision is that turn's; no game sounds while it plays on |
| H4 | Step twice, then \|◀◀ | Back at this turn's start in a blink (a write-back): hand, energy, enemies' intents and powers as when you got there forward |
| H5 | \|◀◀ again | The turn before, as quickly |
| H6 | Select floor 48 on the strip | The chooser: "Floor 48:", 1 … 10, End (if the tape took any rewards): no "Fight" (turn 1 is the fight's start, 0.20.1); the current turn's number in gold |
| H7 | Pick turn 8, then turn 2 | Turn 8 after a short fast-forward, turn 2 at once; the chooser stays up and the gold follows |
| H8 | Seek to an earlier floor, then pick turn 6 of floor 48 there | The loading screen; lands on turn 6's first decision in a few seconds; then turns 1–6 are instant; no game sounds on the way |
| H9 | With the keyboard or a controller: F8 to the panel, down to the strip, select floor 48, then left and right | The focus moves Fight → 1 → 2 … → Rewards; confirm seeks to the focused turn; the row scrolls to keep the focus in view |
| H10 | Outside a fight (map, event, shop) | \|◀◀ and ▶▶\| are dimmed |
| H11 | At the last turn, ▶▶\| | The first decision after the fight: its rewards, or the event going on (0.20.3); then \|◀◀ goes back to the last turn |
| H12 | Co-op (UKZK8EKNGQ67 floor 8): H3–H7 | The same; teammates' cards and intents match on each turn |
| H13 | After any of these, Play to the fight's end | No divergence line |
| H14 | 0VSKKWZQY9D2 floor 48: turn 6 from the chooser, then turn 9 (0.20.3) | No blank white card in the hand (0.20.0 left two, a card transform's frozen shine); a card that transforms in the hand shines and fades as in play |
| H15 | UKZK8EKNGQ67 floor 8 from the browser's floor 8, then Step through turn 1 | No blank card (the 0.20.0 look had some from the start; not reproduced headless) |
| H16 | Browser: select floor 48, pick turn 5, Replay | The loading screen, then paused at turn 5's first decision; the chooser in the browser shows 1 … 10, the picked one in gold |
| H17 | ER0ZY92QYFGU floor 38 (an event with a fight) | The chooser: Event, 1 2 3, End; 1 lands at the fight's first decision; ▶▶\| at turn 3 goes to the event going on |
