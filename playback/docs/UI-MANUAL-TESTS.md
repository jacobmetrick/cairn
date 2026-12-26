# Playback UI: manual test list

What to try in a window, for the UI that Playback 0.9.0 to 0.12.0 added (and 0.22.0's Run History in place of the tape browser): the overlay, the floor
strip, the input guard, the loading screen, the overlay's toggles and seeking to a point inside a room. Back has its
own list (`BACK-MANUAL-TESTS.md`). The headless `--cairn-ui` scripts already check that each button works and the replay
stays clean. This list is for what only a person can judge: looks, feel, the mouse, a real controller and the keyboard.

Set-up: a `-World cairn` env with Playback from main, started with `sts2env.ps1 solo ENV`. For each case, note **pass**
or **fail** (what you saw; a screenshot helps).

## A. Run History (compendium; Playback 0.22.0, `RUN-HISTORY.md`)

The old tape browser and its "Replay tape…" button are gone (0.22.0): tapes are in the compendium's Run History. The
env `cn-rh-1` (v0.114) has seven route-A tapes in the Recorder's storage and two `.run` files (one a fixture renamed
to 0QMW9DE588F4's start time and seed, so that run shows once with its tape attached: its page is another run's).

| # | Do | Expect |
|---|---|---|
| A1 | Main menu: there is no "Replay tape…" button. Open the compendium | Its Run History button shows (also with no `.run` files at all, when there are tapes) |
| A2 | Open Run History | The newest entry first, as the game's own; the arrows walk through the game's runs and the tapes together, by date |
| A3 | A tape's entry (ER0ZY92QYFGU) | Drawn exactly as a `.run` is: character, HP, gold, potions, floor count, date, seed, build, map history, relics, deck, badges and the death quote. The tape charm sits right under the character portrait, centred (under both in co-op) |
| A4 | Hover the charm | A tooltip: recorded by Cairn, the tape's name; click to replay from the start, or click a floor |
| A5 | Click the charm | The loading screen, then the replay paused at the tape's first decision, overlay shown |
| A6 | A run with both a `.run` and a tape (0QMW9DE588F4's fixture) | One entry, not two; the charm shows on it |
| A7 | A `.run` with no tape (1796029376) | No charm; clicking a floor glyph does nothing but the game's own tooltip |
| A8 | On a tape's entry, click a fight's floor glyph (ER0ZY floor 2) | A small panel in the game's tooltip style by the glyph: "Floor 2:", 1 … N, End, × ; the game's own floor tooltip may show too: is that in the way? |
| A9 | Click a turn, or End | The loading screen, then the replay paused there (turn K's first decision, or the reward screen) |
| A10 | An event with a fight (ER0ZY floor 38, Battleworn Dummy) | Event, 1 … 3, End; Event starts in the event, 1 at the fight |
| A11 | A floor with one point (a shop, a rest site) | No panel: the replay starts there at once |
| A12 | Scroll the page or move the mouse away with a panel open | The panel stays by its glyph; × or another glyph closes or replaces it; the arrows to another run close it |
| A13 | Controller or arrow keys: move onto the floor glyphs, press confirm on a fight's floor | The panel opens with the focus on its first button; left and right move along it, confirm starts there, back closes the screen |
| A14 | Import tape… (bottom left of Run History) | The game's own file dialog, not Windows'. The imported tape's run is shown at once, with "Imported NAME." over the button |
| A15 | A tape still being recorded (a run in progress with the Recorder on, then Run History from the main menu) | Listed, its quote saying the tape goes on past here, the last recorded floor last on the map |
| A16 | Leave a replay (Esc, Stop) | Back in Run History on the run it came from (0.24.2), the same player picked in co-op |
| A17 | Co-op (a run recorded on both machines, both tapes here; or 0HMKWXD21573, its seats re-recorded twice each) | One entry; clicking the other player's icon makes the charm's tooltip name that seat's tape, and a floor's seeks play that seat's view |

**A tape this game can't replay (0.25.0, the mod build check, `RUN-HISTORY.md` section 8).** A tape from another game
major.minor, or recorded with other gameplay mods (one missing, one added, one at another version), doesn't start. The
env `cn-mbc-115` (v0.115) has 9G3VEMF03ZAB's v0.114 tape and 188's v0.115 tape in Playback's storage; `cn-mbc-114`
(v0.114, no Workshop mods) has VW1VLVVB5EQU (recorded with HextechRunes and its sponsor pack) and 9G3V. Launch with
`.\sts2env.ps1 solo cn-mbc-115` (or `cn-mbc-114`) in sts2-envs.

| # | Do | Expect |
|---|---|---|
| A23 | Run History, 9G3V's page (cn-mbc-115) | The charm dimmed (faint, the mouse pointer a "not allowed" sign over it); bottom left over Import: "This tape can't be replayed in this game. Recorded on game v0.114.0; this game is v0.115.0." Is it readable, and in the right place? |
| A24 | Hover the dimmed charm | The tooltip names the tape and says it can't be replayed here, with the same reason |
| A25 | Click the dimmed charm; click a floor glyph | Nothing starts. The floor's panel shows "Floor N: can't be replayed in this game." and the reason, its buttons greyed out, × still closes it |
| A26 | The arrows to 188's page | The charm bright again, the status line cleared; a click replays as in A5 |
| A27 | VW1V's page (cn-mbc-114) | As A23, the reason naming HextechRunes 0.10.3 and HextechRunesSponsorPack 0.10.3 as not loaded |

A23–A27's text and the refusal are checked headless (`RUN-HISTORY.md` section 8). A23–A27 passed in a window on 2026-12-13 (the user, Playback 0.25.0: A23–A26 in `cn-mbc-115`, A27 in `cn-mbc-114`).

**Back from a replay of an older run (0.30.1, `RUN-HISTORY.md` section 7.4).** Playback 0.24.2–0.30.0 came back from a
replay with the page before's player picked: the run's portrait, map, HP and gold with another run's deck, relics and
quote, and from then on every arrow showed "Out of date run history". The env `cn-rhstale` (v0.114, Playback 0.30.1)
has three single-player tapes in Playback's storage, newest first: 5GA605Z88E8V (Silent, 2 floors), 7X40QM2N7HKV
(Regent) and the decision-timing test copy TSTR0QMW9DE5 (Ironclad). Launch with `.\sts2env.ps1 solo cn-rhstale`.

| # | Do | Expect |
|---|---|---|
| A28 | Run History: arrows to TSTR0QMW9DE5's page (the oldest), click the charm, then leave the replay at once (Esc, Stop) | Back on TSTR0QMW9DE5's page, all the Ironclad's: the Ironclad's quote, 19 relics, 30 cards, HP 44/89, gold 1116. Not the Silent's deck (13 cards), relics (2) or quote |
| A29 | Then the arrows both ways, a few times | Each page draws whole; no "Out of date run history" anywhere |
| A30 | Run History: the arrows to a run with a very long act (OPENTAPE1) and back, a few times (0.40.6) | Every page keeps its left edge |
| A31 | That run's page (0.40.7) | Its floors in rows of 19, all on the screen; the last floor's glyph opens the chooser; with the keys, right from a row's end goes to the next row, up and down between the rows. Ordinary runs: one row an act, as before. Passed, the user, 2026-12-16 (with A30) |

A28–A29 passed in a window on 2026-12-14 (the user, Playback 0.30.1, `cn-rhstale`).

**A content mod uninstalled after its run (0.24.0, Cairn Recorder 1.13.0).** Does a run that used a mod's content
still draw once the mod is gone, the game's `.run` and the tape-only page alike? The tape-only page is the game's own
history entry recorded at the run's end (RunEnd key 11, format spec 5.9), so it should do exactly what the `.run` does,
whatever that is. The env `cn-rh-mods` (v0.114, Recorder 1.13.0 and Playback 0.24.0 from the RunEnd branch) has the
Downfall mod (0.1.28, its own characters, cards and relics) installed beside them. Its history folder is
`envs\cn-rh-mods\host\AppData\Roaming\SlayTheSpire2\default\1\modded\profile1\saves\history` (with mods loaded the game
uses the `modded` profile). Launch with `.\sts2env.ps1 solo cn-rh-mods` in sts2-envs.

| # | Do | Expect |
|---|---|---|
| A18 | Start a run as a Downfall character (or take a Downfall card or relic), play a fight or two, then end it: die, or Give Up from the pause menu. Quit | The history folder has one new `<start>.run`; the Recorder's `data\tapes` has its tape |
| A19 | Launch again, Compendium → Run History | One entry for the run (the `.run`, the charm shown). Note what the page shows: the character, the deck with the mod's cards, relics |
| A20 | Quit. Remove the mod: delete `envs\cn-rh-mods\game\mods\Downfall`. Launch, Run History | The game's own `.run` without the mod: does it draw, and how (missing cards, blank icons, an error, the entry skipped)? This is the game's behaviour, the bar for ours |
| A21 | Quit. Move the `.run` out of the history folder (into the env's `results\`). Launch, Run History | The run is listed from its tape alone (a `cairn:` entry). It should draw as A20 did, no better and no worse. If it fails, the game's log (`host\...\logs\godot.log`) has a `Run History: drawing cairn:… from its tape failed` line |
| A22 | Quit. Put Downfall back (copy `sts2-envs\mod-builds\2026-12-05-smoke-downfall\Downfall` into `game\mods`). Launch, Run History | The tape-only page draws as A19 did |

A18–A22 passed on 2026-12-13 (the user, a Hexaghost run): without the mod the game's `.run` draws with placeholders
("Deprecated Character", "Deprecated Card", a "NOPE" relic) and the tape-only page draws the same, placeholder for
placeholder; with the mod back it draws as with the `.run` (`RUN-HISTORY.md` section 7.2).

## B. Loading screen

| # | Do | Expect |
|---|---|---|
| B1 | Replay from Run History | A dark screen with a white tape (a rectangle, two reels turning together, as the charm), "Loading floor N…" and the tape's name; no overlay over it; no sped-up menu, no flicker of the map's X; it lifts at the first decision |
| B2 | Seek to another floor from the overlay | The same screen, lifting when the replay waits |
| B3 | Seek to a fight's rewards | The same, lifting on the reward screen |
| B4 | Back into an earlier room | The screen's still with a small tape with its two turning reels in the middle, about a second; no game sounds under it |
| B5 | Esc, Stop | "Leaving the replay…" on the loading screen, then Run History (or the main menu) |
| B6 | Several loads | The two reels start at different angles each time, turning together |
| B7 | Seek to a fight room (ER0ZY92QYFGU act 3) | The loading screen lifts as the fight is set up: its opening effects (the Dazeds shuffled in, Twisted Funnel's poison) play in view |

## C. Overlay

| # | Do | Expect |
|---|---|---|
| C1 | Look at the panel | Top right, under the game's top bar (not over the map, deck or settings buttons) ; drawn as the game's tooltips (their background and shadow); the strip's scroll bar and the slider inside its border |
| C2 | Hover each button | A tooltip with its name and what it does |
| C3 | Step a few decisions | Each decision played at the game's own speed, with its animations |
| C4 | Play | Nothing in the panel moves or comes up (0.35.2; before, the speed slider came up above the strip); decisions at the slider's speed (in the details); Pause stops at the next decision |
| C5 | Details open, drag the slider while playing | Speed changes at once (0.25 to 16 a second) |
| C6 | Details (≡) | The speed row (slider, As played) first, then seed, floor, decision k/N, record, status; playing or not, the row stays where it is (0.35.2: only here) |
| C7 | The "Floors" header over the strip (▼) | The strip collapses, the triangle points up (▲); again, it opens |
| C8 | Scroll the strip with the wheel | It scrolls sideways; the current floor's bar is gold |
| C9 | Click a floor on the strip | Seeks there (with the chooser first for a fight or an event with a fight); with the chooser open, that floor is underlined; Back, Play or Step close it and the underline goes back |
| C10 | A divergence (if one happens) | One line in amber under the buttons; none otherwise |

## D. Hiding the overlay, keys and focus

| # | Do | Expect |
|---|---|---|
| D1 | Look at the top bar | A white tape charm left of the map button, in the style of the gear, deck and map, with a dark outline as theirs and a bluish-black body inside the white tape; its reels are a cassette's hubs (a ring with six teeth); on hover it grows and tilts as they do |
| D2 | Click the charm, and hold it | As the map and gear do: while held it turns a little further and darkens, its reels turn once; let go, it comes back; the panel hides on the press; again, it shows; no highlight stays on it |
| D3 | Press F8 (`overlay_key` in Playback's `config.json`) | With the mouse as input: the panel hides and shows. With keys or a pad the shown panel has the focus already (gold frame, 0.34.2): F8 hides it and the game's screen gets the focus, the next shows it with the focus where it was, or on the nearest button that can be used (0.34.6; on Play before). A controller's right stick pressed in does the same (0.35.6; under Steam only if its layout puts F8 there, `FOCUS.md` section 2.2) |
| D4 | Press W, then W again; the map key, then again, with the panel shown | The game's potion bar and map take the keys; the panel takes the focus back as each closes (0.34.2; section S) |
| D5 | Arrow keys after F8 | Left and right move along the buttons, past greyed ones; up and down go from row to row as they are drawn (0.34.6): the buttons, Watch as (co-op), Floors, the strip; then Attention (a tape that has it); with Details open, playing or not, the speed slider and As played (a timed tape) come last (0.35.2). The focused control's tooltip is the panel's bottom line, above the details, and no row moves as the frame does (0.35.2; under the buttons before). Enter presses |
| D6 | Use the keyboard, then the mouse | The gold frame goes away and tooltips show again on hover |
| D7 | A controller | The panel has the focus; the stick moves through it and the strip. X, then left four times (three in a Blitz run) reaches the charm, which grows and tilts as on hover; A hides or shows the panel (0.35.6; S22) |
| D8 | Look at the panel during play | Top right, just under the top bar (0.12.0 to 0.18.2 put it off the bottom of the screen) |
| D9 | Press Escape with the panel shown | The panel stays, under the pause menu's dimming and out of reach (no hover, no click); Resume brings it back over the game; the deck view and settings cover it the same way; the map doesn't |
| D10 | Seek to another floor from the strip | The whole loading screen shows, with no panel over it; the panel comes back with the run |
| D11 | Press an arrow key (keyboard-only mode), single player | A small key chiclet, "F8", at the charm's lower left, as the map's "Tab" and the deck's "Q" sit on theirs (0.33.5: the size of 0.32.1 again; 0.34.6: its cap as tall as theirs, the same room above and below the text); the mouse again hides them all |
| D12 | Escape, then Resume | The panel stays put while the top bar slides away and back |
| D13 | Click Play, Step, Floors and a floor of the strip, in a fight | Each acts on the click (0.18.5 and before: they lit on hover and did nothing) |
| D14 | Drag the speed slider (Details) | It follows the mouse and lets go when the button is released |
| D15 | Hover the map's rooms and the top bar's buttons near the panel | The game's tooltips are drawn over the panel, every time, the panel's shadow too |
| D16 | Click and hold a panel button, move off it, let go | Nothing fires; click and let go on it: it fires as you let go |
| D17 | Escape during the replay | Stop, in the menu's blue, in place of Give Up and Save and Quit; Stop ends the replay; at a stuck step and at the tape's end too (0.31.0: before, the game's own buttons came back there) |
| D18 | A co-op replay (UKZK8EKNGQ67, either seat): press an arrow key (keyboard-only mode) | The top bar has no map button in co-op (the floors are there instead); the charm still shows "F8" at its lower left, the same size and place as in single player (D11), as the deck shows "Q" and the gear "Esc", and the mouse hides them all again. 0.32.1 and before: no chiclet at all in co-op (it followed the hidden map's). |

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
| H15 | UKZK8EKNGQ67 floor 8 from Run History's floor 8, then Step through turn 1 | No blank card (the 0.20.0 look had some from the start; not reproduced headless) |
| H16 | Run History: click floor 48, pick turn 5 | The chooser by the glyph shows 1 … 10; the loading screen, then paused at turn 5's first decision |
| H17 | ER0ZY92QYFGU floor 38 (an event with a fight) | The chooser: Event, 1 2 3, End; 1 lands at the fight's first decision; ▶▶\| at turn 3 goes to the event going on |

## I. Take over (0.27.0, `TAKE-OVER.md`)

The overlay's Take over (a line with a branch going up and right, between Skip and Details): the run is handed to you
and, with "Record a taken-over run" ticked on Cairn Recorder's panel in main menu → Mods (off by default, Recorder
1.17.0), Cairn Recorder records what you play as a new tape branched from the replayed one. Use 0QMW9DE588F4 (single
player) in Run History; co-op: UKZK8EKNGQ67. The Recorder must be loaded. After each case, the branched tape is in the
Recorder's storage as `<seed>_<character>_<mode>_<start>_take1.cairn` (`_take2` …).

| # | Do | Expect |
|---|---|---|
| I1 | Look at the panel's row while the replay is paused at a decision | Take over in the same style; its tooltip says your next move ends the replay, the run is not saved, and what you play is recorded with "Record a taken-over run" on |
| I2 | Play, then hover Take over while it plays | Dimmed while playing (it needs the replay stopped at a decision); its tooltip says why |
| I3 | Paused in a fight (floor 9), press Take over | The button turns into ▶ "Resume replay"; the line under the strip says your next move ends the replay and the run is yours (not saved); nothing else changes |
| I4 | Press Resume replay, then Step | Take over is called off; Step plays the next recorded move as before |
| I5 | Take over, then play a card of your own | The card plays; the overlay and the top bar's tape charm go; the fight is yours: draw, energy, intents as they were. No replay move happens after it |
| I6 | Play the fight on, take the rewards, pick a card, go on to the next room | Everything works as in a normal run; no Cairn line, no refused-move notice |
| I7 | Pause menu (Esc) after taking over | Resume, Settings, Compendium and Give Up only (0.31.0): no Save and Quit, no Quit, no Stop |
| I8 | Give Up, confirm, then the game over screen's Continue and Main Menu | Back at the main menu. Run History lists a new entry for the branch (by when you took over), its charm's tooltip "Taken over from a replay of … at floor 9, then played on"; the original run's entry is unchanged |
| I9 | Replay the branch from its charm, then seek to a floor after the hand-off | It replays clean to where you gave up; the floors you played are on the strip |
| I10 | Take over after a Back by load (Back from floor 10's first decision into floor 9), then an end turn of your own | As I5: the hand-off is at the decision the Back landed on |
| I11 | Take over after a turn seek (▶▶\| or a turn from the chooser), then a card | As I5 |
| I12 | Take over at the map (a map vote waiting), then pick another room than the tape did | You go to the room you picked; the branch records it |
| I13 | Take over in a shop, then buy something | The purchase goes through, gold goes down once; the branch replays it |
| I14 | Take over at the tape's end (the last decision done, "At the end of the tape") | Allowed; your next move hands over |
| I15 | Give Up after taking over | The game's own game-over screen; Run History's branch entry shows the abandoned run |
| I16 | Co-op (UKZK8EKNGQ67) | No Take over button; a refused move's line does not offer it |
| I17 | Take over, then press Back, Play, Step or a floor on the strip before moving | Take over is called off and the button reads Take over again; that command runs as usual |
| I18 | Profile: after a taken-over run, look at the compendium's stats and achievements | Unchanged by the taken-over run (as by a replay) |
| I19 | Main menu → Mods, select Cairn Recorder (Recorder 1.16.0) | Under its name, a panel "Cairn Recorder settings" with one check box, "Record a taken-over run" (unticked, clearly visible: a cream outline; ticked: gold with a tick, Recorder 1.17.1) and a line saying what it does; it does not cover the description; selecting another mod hides it. Seen in a window 2026-12-13 (Recorder 1.17.0): works; the unticked box was hard to see, now drawn |
| I20 | With the Recorder's settings as installed (Recorder 1.17.0: "Record a taken-over run" unticked), take over a replay and play a move; then tick it and do it again | The first time the run is yours as in I5 but Run History gets no new branch entry; after ticking it, the next Take over makes one |
| I21 | The Mods screen panel with a controller or the keyboard | 2026-12-13: the keyboard does not work on that page at all (the game's own focus too); left for now, the user's call |

## J. Attention (Playback 0.28.0, Recorder 1.18.0; format spec 5.12)

What the recording player looked at and was offered before each decision, in the overlay's **Attention** section (a
header like Floors, closed by default). A tape needs Recorder 1.18.0's "Record what you look at" (on by default) to have
it; a headless re-record has only the offers (nobody hovers). Set-up: play a few floors in a window with Recorder 1.18.0
(a fight, a card reward, a shop, an event; hover cards and relics, open the draw and discard piles and the deck,
inspect a card and a relic, open the map), quit to the menu, then replay that run from Run History.

| # | Do | Expect |
|---|---|---|
| J1 | Replay an older tape (any route-A tape) | No Attention header at all; the panel looks as before |
| J2 | Replay the tape you just played | An "Attention" header under the strip, closed (a triangle up) |
| J3 | Click it (or confirm on it with the keyboard or a controller) | It opens: lines for the decision the replay waits at: "Hovered Bash (0.8 s)", "Looked at the discard pile (1.2 s)", "Inspected …", "Looked at the map (…)", with the game's own names |
| J4 | Step through a card reward's pick | Before the pick: "Card reward: A, B, C" and the cards you hovered on that screen |
| J5 | At a shop's first purchase | "Shop: …" with each card, relic and potion and its price (sale and sold-out marked) |
| J6 | At an event's option | "Options: …" with the page's options (locked ones marked) |
| J7 | Play, Back and seek with it open | The lines follow the decision the replay waits at; Back shows the earlier decision's lines again |
| J8 | A decision with nothing recorded before it | "Nothing recorded before this decision." |
| J9 | Close it, quit, replay another tape with attention | Closed or open as you left it (for the rest of the launch) |
| J10 | Main menu → Mods → Cairn Recorder | A second check box, "Record what you look at", ticked by default; unticked, the next run's tape has no attention (J1 behaviour on its replay) |
| J11 | Co-op, both machines recording | Each tape's lines prefix the teammate's entries "Player N:" (their screens, hovers, emotes, pings) |
| J12 | Long lists | At most ten lines, then "… N more (in the replay log)"; does the panel get too tall? |

Seen in a window 2026-12-13 (env `cn-attn-look`, cairn a1bfa02, the test plan of J1-J10 and J12 on a played
unmodded run, 718EUPZ1BSG9 to floor 8, and the two seed tapes): all good, the user's look. The tape held 65 hovers (all of at least
250 ms), 36 screens (map, deck, draw and discard piles, inspected cards and relics, pause menu) and 9 offers (card rewards,
rewards, a shop, event options with relics). J11 (co-op) not tried.

## K. Decision timing: the run timer and recorded tempo (0.29.0, `DECISION-TIMING.md`)

Tapes: one recorded by Cairn Recorder 1.19.0 or later (timed: play a few floors in a `cairn` env with the new Recorder,
or import the stretched test copy `tapes\timing\stretched\TSTR0QMW9DE5_…cairn`, made by `Cairn.Tape.Check
timing-stretch`), and an older one (5GA605Z88E8V, untimed). The run timer is the top bar's clock; the overlay's panel
may cover it in a small window (hide the panel with F8 to read it).

| # | Do | Expect |
|---|---|---|
| K1 | Timed tape: replay from floor 3, paused at its first decision; read the top bar's timer | The recorded run's time at that point (not 0:00:0x, not the replay's load time); it does not move while paused |
| K2 | Step a few decisions | The timer jumps forward by the recorded time of each, never backwards |
| K3 | Back, then a turn seek (\|◀◀), then a floor on the strip | Each lands on its decision's recorded time (earlier after Back, later after a seek forward) |
| K4 | Details open (the speed row is there, 0.35.2), Play with the slider (2/s) | The timer moves on by the recorded times, faster than real time; the speed row shows "Speed 2/s" and the "As played" button not pressed |
| K5 | Press "As played" beside the slider (Details) | It stays pressed, Play starts if paused, the label reads "Speed: as played", and a line under the row says "Next decision after N s, as played"; decisions come at the recorded pace and the timer counts up in real time between them |
| K6 | At a decision the player thought long over, or one with a pause or time away (the stretched copy has a 30 s pause every 40 decisions) | The wait is at most 15 s; the line says "the player took …, shortened", "paused …, skipped" or "away from the game …, skipped" |
| K7 | Move the slider | "As played" is released, the label shows the slider's speed, Play goes on at that speed |
| K8 | With keys or a controller, Details open: down to the slider, down again | The "As played" button takes the focus; confirm toggles it; up goes back to the slider |
| K9 | Take over in a fight, play a card, read the timer for a few seconds | It reads the recorded time up to the hand-off and counts on from there (the replay log: "Run timer set to the recorded run's time up to the hand-off") |
| K10 | With "Record a taken-over run" on: take over, play a floor, quit, replay the branch from Run History to after the hand-off | The timer carries on from the original's time past the hand-off: no jump back to 0 |
| K11 | Untimed tape (5GA605Z88E8V) | "As played" is dimmed, its tooltip says the tape has no decision timing; the timer runs as before this version (the game's own clock) |
| K12 | A tape you played and saved and quit mid-run, then continued (two segments) | The timer at a decision after the resume matches what the game showed when you played it, give or take a second |
| K13 | Run History after re-recording a timed tape (`sts2env.ps1 rerecord`) | The re-record sits with the original run's `.run` (same start time, header key 146), not as a run of its own |
| K14 | A re-record of a timed tape (K13's), replayed from Run History to its end (0.36.1) | The timer shows the original run's time all along and ends at the page's time; "As played" is dimmed, its tooltip saying the tape was recorded from a replay |

K1–K13 passed in a window on 2026-12-14 (the user, Playback 0.30.1 and Recorder 1.19.0, `cn-timing-look`). K12 on a
Fool run the user played with a Save and Quit (4:32, two segments); K13 on its re-record, which Run History lists with
the original under the one `.run` (as a second copy of the seat: the charm shows the original, and that is fine). The
re-record's replay showed an older Playback check bug (a CombatEnd after a continue on a reward screen compared with
the resume's state; 0.28.0 the same), being fixed on its own. Giving up a taken-over run showed the game's debug death
quote (a run that does not save has no history entry for the game-over screen), also being fixed on its own.

## L. Choose the seat to watch (0.30.0, `SEAT-CHOICE.md`)

A co-op run replayed as any player, from Run History and from the overlay's **Watch as** row. Set-up: Run History with
a co-op run where only **one** seat's tape is there (import one tape of UKZK8EKNGQ67 or 0HMKWXD21573 from
`tapes\rra20`, or play a co-op run where only one machine records), and a run with both seats' tapes (both of
743C77T9VBXN).

| # | Do | Expect |
|---|---|---|
| L1 | Open the one-tape co-op run; hover the charm | "Recorded by Cairn (…)": the recording player's own icon is picked; no "watched as" line |
| L2 | Pick the other player's icon; hover the charm | The tooltip says "Player N has no tape of their own: this is player M's tape, watched as player N." |
| L3 | Click the charm | The replay starts as player N: their hand in fights, their HP and gold in the top bar, their rewards and card rewards on screen, their rest-site choice, their shop; the other player's cards are played as a teammate's (their creature acts, their intents show) |
| L4 | Step through a reward screen and a shop of each player | The watched player's choices happen on the screen; the other player's happen off screen (their deck and gold change in the top bar's player panel) |
| L5 | Overlay: under the buttons, "Watch as" and each player's character portrait (0.31.5; "Player N" before) | The watched player's portrait in full colour, can't be pressed; the other greyed as Run History's unpicked icon, pressable while the replay waits at a decision |
| L6 | At a decision in a fight, press the other player | A Back's still with its reel (0.31.5: the fast-forward is not seen), then the replay waits at the same decision as the other player: their hand, their top bar; it did not start over (the floor strip and decision count say where you are) |
| L7 | Then Back, Step, a turn seek, a floor seek | Each goes on as the player now watched; the seat stays chosen through every load |
| L8 | Switch at a reward screen, a shop, a rest site, an event, the map | Each lands on the same place as the other player (their rewards, their shop, their options), or at that player's next decision there |
| L9 | Attention open (a tape with attention) while watching the seat that did not record. Tape: 9DW7SEPGPVPS (three players, Recorder 1.19.0 or later). **Passed 2026-12-15** (section U, the fifth look) | A first line "Recorded by player M's game …", and every entry named "Player M:" or "Player N:"; watching the recording seat again, its own entries have no prefix as before |
| L10 | Leave the replay (Esc, Stop) | Run History shows the run again with the player last watched picked (after L6: the one switched to) |
| L11 | The two-tape run (743C77T9VBXN): pick each icon | Each picks its own tape (no "watched as" line); Watch as in the overlay still switches to the other seat from the same tape |
| L12 | A single-player tape | No "Watch as" row; the panel looks as before |
| L13 | Keyboard or controller only: from the buttons go down | The focus goes to the seat row, then down to Floors; up from the seat row goes back to Play |
| L14 | 0.31.5: a rest site where both players Smith (UKZK8EKNGQ67 floor 7), watched as each player in turn | The same player forges first either way (player 1 on that floor: they picked their card first); before, the watched player always did |
| L15 | 0.31.5: the one-tape run's page (UKZK8EKNGQ67, its `.tail` beside it), then pick the other player | HP and gold are the player's (not 0/0); the quote "This run's tape goes on past here …" stays after the pick |

The user's windowed look of 2026-12-14 (env `cn-seat-win`, Playback 0.31.4) found L5, L6, L14 and L15 (fixed in 0.31.5)
and these, each its own follow-up: a turn seek to floor 2's last turn left a hand card undrawn; a card reward's pick is
never seen (the card screen is answered at once); Backs through a Blitz merchant's transform and rare card ran together
and stopped going back; in a treasure room the hands cover the overlay and the top bar for a keyboard. The run time reads
00:00 on these re-records: their saves hold none (made by a replay before tapes carried time, format spec 5.13).
The hand card and the Blitz merchant's Backs are fixed in 0.32.1 (section Q; the hand card was floor 3's turn 6, not
floor 2's: the user's log has the seek to record #288).

L5, L6, L14 and L15 passed in a window 2026-12-15 (section U).

## M. Leaving a replay and a taken-over run (0.31.0)

**Passed in a window, 2026-12-14** (the user, env `cn-pmgu`, v0.114, Playback 0.31.0): M1 to M8. M9 to M11 (0.36.0) passed 2026-12-15 (section U, the fifth look).

The overlay has no Stop (■) button any more: a replay is left from the game's pause menu (Esc), its **Stop**. After
Take over the pause menu offers the game's **Give Up** only. Use 0QMW9DE588F4 from Run History; for M6–M8 tick
"Record a taken-over run" on Cairn Recorder's panel (main menu → Mods) first (M5 needs a branch: from an earlier M6–M8, or `cn-pmgu`'s `_take1`).

| # | Do | Expect |
|---|---|---|
| M1 | Look at the overlay's button row | Previous turn, Back, Play, Step, Next turn, (Skip when stuck), Take over, Details: no ■ at the end; the row ends with Details |
| M2 | F8, then the right arrow along the row | The focus goes Play → … → Take over → Details and stops at Details; down still goes to Floors |
| M3 | Esc while the replay waits at a decision | Resume, Settings, Compendium, **Stop** (in the menu's blue); no Give Up, no Save and Quit; up and down go round the four |
| M4 | Stop | "Leaving the replay…", then back on the run's page in Run History |
| M5 | The tape's end mid-run: in Run History pick a `_takeN` branch of 0QMW9DE588F4 (it ends in floor 9's fight, where Take over was), click floor 9, Play until the overlay's buttons dim (the tape's end), then Esc and Stop | The same four buttons with Stop (not the game's Give Up and Save and Quit); Stop leaves as in M4. The overlay says "The tape ends here. Your next move ends the replay and the run is yours (not saved)" (0.36.0). (A stuck step can't be made on purpose in a window; the headless check's `stuck` covers it) |
| M5b | The tape's end at the run's end: 0QMW9DE588F4 itself, floor 48, Play to its end (the victory screen). Try Esc | Headless, the pause menu opened there (by the top bar's pause button) shows Stop and Stop goes back to Run History. In a window: does Esc open it over the victory screen? If not, the game's own Continue → Main Menu leaves the replay (to the main menu, not Run History): note which |
| M6 | Take over in a fight (floor 9), play a card, then Esc | Resume, Settings, Compendium, **Give Up** only: no Save and Quit, no Quit, no Stop; up and down go round the four |
| M7 | Give Up, confirm | The game's own game over screen (abandoned); Continue, then Main Menu: back at the main menu, as after any given-up run |
| M8 | Compendium → Run History | A new entry for the branch (`_takeN`), an abandoned run ended at the floor you gave up on; the original run's entry unchanged; the branch replays from its charm to where you gave up |
| M9 | The tape's end taken over (0.36.0): as M5, but at the end play a card (or End Turn) without Take over, then Esc | The move is made and the overlay goes, as after Take over; the pause menu has Give Up only, no Stop. A move in the first moment, while the enemies' turn still runs, is refused with "try again in a moment". With "Record a taken-over run" on, Run History lists a new `_takeN`; Replay it: it plays through your moves |
| M10 | The same in co-op: UKZK8EKNGQ67 as either player, floor 9, Play to the end (floor 10's fight), Esc, Resume, play a card, Esc | Stop before the card, Give Up only after it. The other player does nothing more, so the turn does not end; Give Up leads to the game over screen and the main menu |
| M11 | UKZK8EKNGQ67 as player 2, then as player 1: start at floor 9, Step to the next floor (0.36.0) | The last Step (both votes are in) moves on at once, as any other room change (1.2 s headless; about 9 s before) |

## N. The game-over screen of a run Playback drove (0.31.1)

The game builds a run's history entry only for a run it saves, so a replay or a taken-over run used to reach the
game-over screen with a blank entry: the quote was the game's debug line ("The Ironclad is probably trying to debug
the game. If you see this message and you're not a Mega Crit programmer, please let us know!"), and the game's log said
"How did the game end??". Playback 0.31.1 has the game build the entry it would have built, without writing a `.run`
(`Ui/GameOverHistory.cs`). Use 5GA605Z88E8V (`tapes\rra20` on v0.114, `tapes\v115-r17` on v0.115: two floors, a death
to a Group of Slimes on floor 2) and 0QMW9DE588F4 (floor 9 for a take-over). Cairn Recorder loaded or not, the same.

| # | Do | Expect |
|---|---|---|
| N1 | Replay 5GA605Z88E8V from floor 2 and Play to the end | The game-over screen: a loss banner, then the quote "The Silent was felled by a Group of Slimes" (the slimes' name in gold), never the debug line |
| N2 | Replay 0QMW9DE588F4 from floor 9, Take over, play a card, then pause menu → Give Up → confirm | The game-over screen's quote is one of the game's "given up" lines for the character ("The Ironclad had simply given up." or another), not the debug line |
| N3 | Take over in a fight and let the character die (end turn until dead) | The quote names the fight that killed you |
| N4 | After N1–N3, look in Run History | No new entry from the game (only a branch's tape entry, with "Record a taken-over run" on); the game-over screen wrote no `.run` |
| N5 | After a real run of your own ended (a `.run` written), go to Run History and replay a tape to its death | The quote is the replayed run's, not your own run's (the game keeps the last entry until the next one) |
| N6 | On the game-over screen, Continue, then the summary, then its last button | After a replay (N1) it says **Run History** and goes back to the run there (0.31.3); after a taken-over run (N2, N3) it says Main Menu and goes to the main menu |
| N7 | Run History, the 5GA605Z88E8V run (a tape without a RunEnd, drawn from its last checkpoint) | HP 0/70 and the quote "The Silent was felled by a Group of Slimes" (0.31.3; before, 70/70 and no quote) |

Headless (`--cairn-ui`), 2026-12-14, envs `cn-gameover-114` (v0.114, both mods) and `cn-gameover-115` (v0.115,
Playback alone): `open,pick:5GA6,start:2,play:45,gameover:combat` (on v0.114 `replay` from floor 1) and
`open,pick:5GA6,start:2,takeover,handoff:endturn,giveup` (0.31.0's pause-menu Give Up, which checks the screen's quote too), all clean: "felled by a Group of Slimes" and
"had simply given up", no "How did the game end??" in the log, no `.run` in the history folder.

**Windowed, 2026-12-14** (env `cn-gameover-look`, v0.114, Playback 0.31.1, Recorder 1.19.0): N1–N5 passed. N6: after a
replay the last button said Main Menu and went back to Run History; the user asked for the button to say so, or for the
main menu. And 5GA605Z88E8V's page in Run History showed 70/70 and no quote. Both changed in 0.31.3 (N6, N7); headless
on v0.114 (both mods) and v0.115 (Playback alone), clean:
`open,pick:5GA6,pagetext:felled,pagetext:0/70,start:2,play:45,gameover:combat,endscreen:history,pagetext:felled` and
`open,pick:5GA6,start:2,takeover,handoff:endturn,giveup` (last button "Main Menu", no Run History after it). N6 and N7 not
yet seen in a window.

**Windowed, 2026-12-14** (`cn-gameover-look`, Playback 0.31.3): N6 and N7 passed (Run History after a replay, Main Menu
after a taken-over run; 5GA6 at 0/70 with its quote). The taken-over 0QMW9DE588F4 branch's page reads 00:18: that tape is
a re-record by a replay (Recorder 1.7.0) with no timing and run time 0 in every save, so the game's clock counted only
the seconds from the load at floor 9 to Give Up (decision timing needs a tape from Recorder 1.19.0 on).

## O. A co-op chest's hands and the cursor; the chest open at its picks (0.31.6, 0.32.2, 0.34.3, `TREASURE-HANDS.md`)

The game hides the mouse cursor on a co-op chest's relic screen and makes the local hand the pointer; in a replay the
cursor stays and the hands are the run's (the user's choice A, 2026-12-14). Use UKZK8EKNGQ67 (`tapes\rra20`, v0.114),
floor 6 (a Blitz chest: two rounds, a rock-paper-scissors contest in the first).

| # | Do | Expect |
|---|---|---|
| O1 | Replay UKZK8EKNGQ67 from floor 6, Step until the relics are up, move the mouse around | The normal mouse cursor shows all the time; no hand follows it; the overlay and the top bar are reached and clicked with it |
| O2 | Step through the picks and the contest (or Play), moving the mouse meanwhile, also off the window and back | The hands come in for the awards and the contest's throws, then go away again; the cursor shows throughout, during the contest too |
| O3 | In keyboard mode (an arrow key), from floor 6's start press F8, then Step with the keys (Enter on Step) through the chest's opening, the first round's picks, the awards and the contest, into the second round | The focus stays on the overlay's Step throughout: no relic takes it as the chest opens or as the second round's choice becomes active (0.32.2; in 0.31.6 the second round's relic took it); no hand appears or vanishes with the focus |
| O4 | Step on through the second round's picks and awards, until the relics are taken | When the relic screen closes every hand goes off the screen's edges; none stays over the room (0.32.2; in 0.31.6 both stayed where the awards had left them) |
| O5 | Back into the chest from the map, then Step to its end again | As O3 and O4: the overlay keeps the focus, the hands go at the end |
| O6 | Replay UKZK8EKNGQ67 from floor 6 as player 1, Step once, then Step through both rounds; the same as player 2 | The first Step opens the chest: four relics, nobody's pick on them, the replay waiting. The next Step makes the Ironclad's pick (Art of War), the next the teammate's, then the awards play and the second round's two relics wait with no pick on them (0.34.3; before, the chest first showed with Art of War picked) |
| O7 | 0QMW9DE588F4: Step from floor 9's map into floor 10; also floor 10 in the strip, and Back from floor 10's map | By Step and from the strip the chest is closed (0.35.0); a click on it is refused; Step opens it, Strawberry on offer; Step takes it. Back from the map: the chest open, Strawberry on offer; Back: closed again; Back: floor 9's map. A click on the relic while it waits is refused with the overlay's line, and no pick shows on it |

0.31.6 in a window, 2026-12-14 (the user, Playback 0.32.1, env `cn-seat-win`): the second round's relic took the focus
from the overlay (O3) and the hands stayed after the last relics (O4); both fixed in 0.32.2; O1–O7 passed in a window 2026-12-15 (section U).

Headless (`--cairn-ui`), env `cn-thands` (v0.114, both mods, the tape in the Recorder's storage). 0.31.6, 2026-12-14:
`open,pick:UKZK,start:6,step,hands,step,hands,step,hands,step,hands,step,hands`, clean: at each wait of both rounds the
cursor shown, the hands away while picking (`state 0`, not shown) and frozen in for the awards (`state 1`), and a mouse
motion leaves the local hand's target alone. 0.32.2, 2026-12-14:
`open,pick:UKZK,start:6,kbmode,key:F8,overlayfocus,step,overlayfocus,hands,step,overlayfocus,hands,step,overlayfocus,hands,step,overlayfocus,hands,step,overlayfocus,hands,handsgone`,
clean, divergences 0: the focus on the overlay's Play at every wait, the game's two grabs (the chest's opening, the
second round) logged as left out, and after the last award both hands off the screen. The same with the `AnimOut`
postfix disabled: `handsgone` fails, both hands frozen on the screen.

0.34.3, 2026-12-14, the same env (the tapes from `tapes\rra20`), O6 and O7 passed in a window 2026-12-15 (section U). `--cairn-ui`, `chest`
after every Step and Back: UKZK8EKNGQ67 and GF3JAA623YPV (a changed pick) and 743C77T9VBXN as each seat, seat switches at
the second round's picks, single player 0QMW9DE588F4 (floors 10 and 26), BHZSEBQ0SHYG and J342LPTVTCR2 (Blitz, two rounds
alone) and L865GRZWSP5A, entered from the map, by a seek and by Backs; `try:relicpick` refused with no vote shown, and
`takeover,handoff:relicpick` at the open chest: clean. Before (0.33.4), UKZK8EKNGQ67 as player 1 fails `chest:0` at the
first pick (closed) and shows the chest first with a pick made. `--cairn-check-back` at the chest decisions of the same
seven tapes (UKZK8EKNGQ67 as each seat, and `rooms:4`), 120 Backs: every tape clean to its end.
Those ran before the merge with 0.34.2; merged: UKZK8EKNGQ67 (each seat), 0QMW9DE588F4 and BHZSEBQ0SHYG by `--cairn-ui`, and
UKZK8EKNGQ67's 53 Backs again, clean.

## P. A card reward's pick shows its cards (0.32.0); deck selections (0.33.2); every card choice (0.34.0)

The user's look of 2026-12-14: in a replay the card reward screen was never seen, so the cards offered were not either.
A card claim recorded after its pick (every tape before Cairn Recorder 1.9.0; in co-op, the claims of a seat that did
not record the tape, so all of the watched player's when it is not the recording seat) left the pick's step to open
the reward and answer it at once. Now the replay opens the reward before it waits at the pick, as a map vote waits
with the map open: Step picks. A claim recorded before its pick (Recorder 1.9.0 on, watched as the recording seat)
already waited with the screen open, between the claim's Step and the pick's. Env `cn-cardpick` (v0.114; in the
Recorder's storage: 0QMW9DE588F4 from `tapes\rra` (before 1.9.0) and `rra20`, UKZK8EKNGQ67 player 1's tape,
BHZSEBQ0SHYG), `sts2env.ps1 solo cn-cardpick`.

| # | Do | Expect |
|---|---|---|
| P1 | 0QMW9DE588F4, the older tape (`…1797029772`): floor 2's Rewards, then Step once (the gold) | The card screen, "Choose a Card": Bloodletting, Taunt, Shrug It Off and Skip; the overlay paused there. Step: Bloodletting taken, then the map |
| P2 | At that card screen, click a card yourself, then Skip | Each refused, with the overlay's line; the screen stays |
| P3 | Back from the card screen | The rewards screen (the gold not yet taken); Step, Step: the card screen again |
| P4 | Step to the map, then Back | The card screen again, the map closed (before 0.32.0 a Back from the map to the rewards left the map open over them) |
| P5 | Floor 7's Rewards (the elite), Step twice (the gold, the Shovel) | The rewards screen, the card reward left on it (0.35.0; before, its cards opened with the Shovel's Step). Step: its card screen. Step: skipped, then the map. Back: the card screen; Back: the rewards screen; Back: the Shovel not yet taken |
| P6 | Floor 2's Rewards, Play at 1 a second | The card screen shows for its moment before the pick, as each decision does |
| P7 | At floor 7's card screen, Take over, then click a card | The run is yours with that card taken; the overlay gone |
| P8 | The newer tape (`…1797079657`), floor 2's Rewards, Step, Step | The card reward opens on the claim's Step and waits there (as before 0.32.0); Step picks |
| P9 | UKZK8EKNGQ67, player 2's icon, floor 2's Rewards | The replay starts on player 2's rewards screen (0.35.0); Step: the card screen (Dagger Spray, Cloak and Dagger, Poisoned Stab). Player 1's icon: Taunt's screen opens on the Step from the rewards screen too |
| P10 | BHZSEBQ0SHYG `…1797079857` floor 20 (the Blitz merchant), Step through its card purchases | Each purchase stops at its rewards screen, then each card screen opens on a Step of its own, the first one too (a reward opened and closed: Skip; its stop at the rewards is new in 0.35.0) |
| P11 | Seek to floor 8, and Back from floor 3's first decision | No card screen flashes on the way; the replay waits only where it lands |

Headless (`--cairn-ui`), 2026-12-14, `cn-cardpick` with Playback 0.32.0, all clean: the older 0QMW tape
`start:2:Rewards,step` (card screen at #48), `try:cardpick` refused, Back to #47 and Step again, Step to the map and Back
(card screen at #48, map closed), floor 7's skipped reward (#246) and Back to it from the map, `takeover,handoff:cardpick`;
`start:3,back` (to #50 by a load replayed across #48 without stopping), `play:6` over floor 2's rewards, `floor:8`;
UKZK8EKNGQ67 `seat:2,start:2:Rewards` (player 2's pick #140 waits on its card screen) and `seat:1` (claim #142 opens it,
pick #143 waits); BHZSEBQ0SHYG `start:20`, its five picks each on its card screen, Backs among them. With `-Windowed`,
`picture` at the older tape's #48 and at UKZK's player 2 #140 shows the three cards and Skip under the paused overlay.
P5 and P7–P10 passed in a window 2026-12-15 (section U); the others are for tapes from before Recorder 1.9.0, not tested (section U).


### P12–P16: deck selections and a skipped card reward (0.33.2)

The user's look at 0.32.1 (env `cn-seat-win`): a Blitz merchant's transform never showed its card screen, watched as
the player choosing it; and BHZSEBQ0SHYG's floor 20 showed the first card screen, then the same again, then the second.
Now a deck selection the game has asked for (a transform, an upgrade, an enchantment, a deck pick) waits with the
game's own screen up, read-only, and a skipped card reward opens the reward taken last. Same env `cn-cardpick`; its
storage also holds the user's BHZSEBQ0SHYG `…1797000466` (from `tapes\playback`).

| # | Do | Expect |
|---|---|---|
| P12 | UKZK8EKNGQ67, player 2's icon, floor 4 (the Blitz merchant); Step until player 2 buys the transform | The next Step's wait shows the game's transform screen over the deck (17 cards), the overlay paused; Step: the transform happens, the screen gone. The card upgrade purchase after it does the same with the upgrade screen |
| P13 | At that transform screen, click a card | Refused, with the overlay's line; the screen stays, nothing picked |
| P14 | Back from the transform screen, then Step | Back: the shop before the purchase, no screen left over; Step: the transform screen again. Back from the decision after the pick comes to the transform screen too, nothing transformed yet (0.34.1) |
| P15 | Player 1's icon, floor 4 | Player 1's own transform waits on its screen (15 cards); player 2's transform and upgrade later go by without a screen (theirs to choose) |
| P16 | BHZSEBQ0SHYG `…1797000466`, floor 20, Step through the first purchase | The rewards screen before each card screen (0.35.0). Three card screens: Wah Blast/Brighten Up/Epic Retrieval (Skip), Quick Shot/Wah Touch/Deep Stretch (Quick Shot taken), then the first again (Epic Retrieval taken); never the same screen twice in a row |

Headless (`--cairn-ui`), 2026-12-14, `cn-cardpick` with Playback 0.33.2 (tested as 0.32.2, commit af48b2a, and as 0.33.1 after a rebase), all clean except the
`takeover` the script asked for as player 2 (Take over is hidden when the watched seat is not the tape's): UKZK8EKNGQ67
`seat:2,start:4` then 14 Steps (`screen NDeckTransformSelectScreen` at #322, `NDeckUpgradeSelectScreen` at #327),
`try:deckpick` refused ("pick a card"), Back to #323 (by a load, the screen down), Step back to the transform screen,
Back again and Step, `play:8` through the shop; `seat:1,start:4`: #310 on its screen, player 2's #322 and #327 sent
without one; BHZSEBQ0SHYG `…1797000466` `start:20` and 9 Steps: reward 1 for the skip #686, reward 2 for #687, reward 1
for #689. With `-Windowed`, `picture` at #322 shows the game's "Choose a card to Transform." over player 2's deck under
the paused overlay. Headless `--cairn-check` (env `cn-cardpick-chk`): 0QMW9DE588F4 (both), BHZSEBQ0SHYG (both),
UKZK8EKNGQ67, 5 of 5 clean. `Playback.Check selftest`: the skip's plan. P12–P16 passed in a window 2026-12-15 (section U).

### P17–P30: choices in a fight, a Smith, a shop's card removal (0.34.0)

Now these wait with the game's own screen up too, read-only, and Step picks. Env `cn-fsel-ui` (v0.114, `sts2env.ps1 solo
cn-fsel-ui`; its Recorder storage holds the tapes of `tapes\rra20` named here). "0QMW" is 0QMW9DE588F4 `…1797079657`,
"753" 753HAH1CM4TA `…1797079824`, "7X40" 7X40QM2N7HKV `…1797079696`, "UKZK" UKZK8EKNGQ67 `…1797080262`.

| # | Do | Expect |
|---|---|---|
| P17 | 0QMW floor 2, Step four times (Armaments is the fourth) | The hand in its selection mode over the dimmed fight, "Confirm Card to Upgrade": Stomp and Impervious. Step: Stomp is upgraded in the hand, the fight back to normal |
| P18 | At P17's choice: click a card; press 1; click the eye at the left, twice | The card and the key refused with the overlay's line, nothing picked; the eye shows the fight and then the choice again |
| P19 | From P17's choice, Back; Step; Step; Back | Back: before Armaments is played, the hand normal. Step: the choice again. Step, Back: the choice again, Stomp not upgraded |
| P20 | At P17's choice, next turn, then previous turn | Turn 2's start, then turn 1's start; no selection left over the hand |
| P21 | 753 floor 6 (turn 3: Splash, decision 67), Step to it | "Choose a Card": Leading Strike, Murder, Repeat Shot and Skip. Click Skip: refused. Step: Murder goes into the hand |
| P22 | 753 floor 27 (turn 1: Cosmic Indifference, decision 510) | The discard pile's cards, "Choose a card to put on top of your Draw Pile.": BEGONE! and Make It So. Step: BEGONE! taken. Decision 517 (Secret Technique): ten cards of the draw pile, Hidden Cache taken |
| P23 | 0QMW floor 28 | The replay lands on a choice at the turn's start, before any card is played: the hand in its selection mode. Step: Unrelenting and Body Slam are chosen |
| P24 | 0QMW floor 6 (a rest site) | The options (Rest, Smith…), nothing chosen (0.35.0). Step: the Smith's screen over the deck (13 cards), "Choose a card to Upgrade.". Step: the Smith, Armaments upgraded |
| P25 | At P24's card screen: click a card; click the back arrow; tick View Upgrades | The first two refused, the screen stays; the cards show upgraded |
| P26 | After P24's last Step, Back; Back; Back | The Smith's screen again, nothing upgraded; the options; floor 5's map. Step: the options |
| P27 | 0QMW floor 24 | The options; Step: the Smith's screen; Step: it closes with nothing upgraded (the player changed their mind); Step: Dig |
| P28 | At P24's card screen, Take over (at the options before it, Take over leaves them to you as they are) | The screen goes and the rest site's options are free. Resume replay: the screen is back. Take over again and choose Smith: the game's own screen, yours to use; the overlay gone |
| P29 | 7X40 floor 46 (a shop), Step four times; Step | The shop, the removal not bought (0.35.0); then the removal's screen, "Choose a card to Remove.": 33 cards, the curses Clumsy and Debt first. Step: Debt removed for 30 gold. Back: the screen again, Debt in it, the gold back; Back: the shop |
| P30 | UKZK, player 2's icon, floor 2: Step to decision 12 (Survivor). Then player 1's icon, floor 2, decision 17 (Burning Pact). Then floor 7 as each | The Silent's hand, "Choose a card to Discard.": Step discards a Defend. As player 1 that choice goes by unseen and Burning Pact's shows. Floor 7: each sees their own Smith only |

Not shown: the pick of a relic bought in a shop (29NTCMDF6R1Q floor 37, decision 480, Gnarled Hammer): it waits over the
shop, as before.

Headless, 2026-12-14, v0.114.0, Playback 0.34.0 (rebased on 0.33.4):
- A whole tape stepped from the overlay, `open,pick:753HAH,replay,to:end`: 873 decisions, 112 picks waited at, 0 not
  shown, 0 divergences.
- A Back from a pick and Steps to it again, then past it, a Back into it, the same screen and no divergence each time
  (`to:RECORD:back`): 0QMW #24, #159, #1039, #1258, #1463; 753 #242, #759, #1693, #1703, #1724, #2034, #2091, #2097,
  #2122, #2130; 7X40 #994, #1011, #2013; 29NTCMDF6R1Q #1487 (and #1494, not shown); UKZK as player 1 #48, #367, #487 and
  as player 2 #29, #384, #489. With next and previous turn at 0QMW floor 2 and 753 floor 6, `try:deckpick` refused on
  each kind, and `start:6,takeover,screen:RestSiteRoom,resume,screen:NDeckUpgradeSelectScreen,takeover,handoff:rest`.
- Keyboard mode (`kbmode,key:F8,focuswatch`) at 753's #242: the focus stays on the overlay (0.33.4).
- With `-Windowed`, `picture` at 0QMW #24 and #159, 753 #242 and #1703, 7X40 #2013, UKZK as player 2 #29: the screens as
  above.
- The plain check, 8 tapes (0QMW, 753, 7X40, 0VSKKWZQY9D2, 29NTCMDF6R1Q, GF3JAA623YPV, 0HMKWXD21573, UKZK): 8 of 8 clean.
  Its Back sweep (envs `cn-fsel-b1` to `b4`; no views there, it has no overlay), `rooms:4` with RECORD:COUNT at and after
  the picks: 0QMW 217 Backs, 753 174, 7X40 205, UKZK 49, all clean.
- v0.115.0 (`cn-fsel-115`): every patch applied, 188 (`tapes\v115-r17`) clean; no v0.115 tape has such a pick.
P17–P30 passed in a window 2026-12-15 (section U).

### P31–P34: an event's picks; the options before a choice, with the other controls (0.35.0)

The user's walkthrough of 2026-12-15 (section U, U2–U4 and U9): a choice that opens over a screen with options waits at
that screen first, and Back stops at a pick inside an event. One decision, two waits: the details panel's decision number is the
same at both, and its status line says "Paused at the options: Step opens the choice" at the first.

| # | Do | Expect |
|---|---|---|
| P31 | 0QMW floor 38 (Self-Help Book), Step, Step; then Back, Back, Back | Step: the enchant screen over the deck. Step: enchanted, the map. Back: the enchant screen, the map closed, nothing enchanted yet; Back: the event's options; Back: floor 37's map |
| P32 | 0QMW floor 1 (Neow, Sealed Deck), Step, Step; then Back twice | The same: the cards to choose from, then the map; Back to the cards, then to Neow's options |
| P33 | 0QMW floor 6, Play at 1 a second; then floor 10 | The options show for a second, then the Smith's cards, then the pick; the chest closed, then open, then the relic taken |
| P34 | At the options of P24 (and at P5's rewards screen), click an option; then Take over and click it | Refused with the overlay's line; then the run is yours and the option is done |

Headless (`--cairn-ui`), 2026-12-15, Playback 0.35.0, envs `cn-opt-a` to `-d` (v0.114.0), the `rra20` tapes: the cases
above with O7, P5, P9, P10, P24, P26, P28, P29 and Q5, the screen and `options` checked at each stop; a click on the Smith, the
card reward and the chest at their options refused, and after Take over let through; the overlay keeps the focus through
the rest site's two stops in keyboard mode; whole tapes with a Back at every pick and options stop (`to:end:back`), numbers in
`../CLAUDE.md` 0.35.0. Not yet seen in a window; no v0.115 tape has an options stop.

## Q. Back and Step in a Blitz merchant; the hand after a turn seek (0.32.1)

The user's look of 2026-12-14 (section L's follow-ups). Set-up: the one-tape UKZK8EKNGQ67 run of section L (`tapes\rra20`
`…_1797080262.cairn` with its `.tail`), and BHZSEBQ0SHYG (`tapes\playback`, single player, Blitz merchants on floors
4, 12 and 20).

| # | Do | Expect |
|---|---|---|
| Q1 | UKZK as player 2, floor 4: Step until the Silent has transformed a card, added the rare card and bought the upgrade | Each Step does one thing: the purchase (its choice screen shows), then the pick, never two purchases at once, and no Step sits still for seconds |
| Q2 | Then Back again and again, past the merchant into floor 3's rewards | Each Back goes to the stop Step came from (0.34.1): the upgrade screen, before the upgrade, before the rare card, the transform screen, before the transform, then the Ironclad's purchases and picks one by one (no screen: theirs); Back never stops going back. As player 1: their three card screens and the transform screen, one Back each (Back passes the rewards screen between two card screens) |
| Q3 | Step forward again from there | One decision per Step, the same as Q1 |
| Q4 | Inside the merchant, Watch as player 1, then player 2, between purchases and with a card choice open | Each switch lands where it left (with the other player's choice screen up if it was); Back and Step go on one decision at a time |
| Q5 | BHZSEBQ0SHYG floor 20 (three card-reward purchases): Step through, then Back out of the room and Step in again | Each purchase opens its card screen and its pick is the next Step; Back from the way out goes to the last purchase's card screen, then before it, and so on; in the first purchase the three card screens come one per Back (Epic Retrieval's, Quick Shot's, the skipped one), the earlier picks made and the later ones not, then the rewards screen the skipped one opened from (0.35.0), then before the purchase (0.34.1) |
| Q6 | UKZK as player 2: the floor strip's floor 3, turn 6 (a turn seek from the run's start) | Every card of the Silent's hand drawn in its place (before: the second card, Survivor, missing) |

Headless (`--cairn-ui`, envs `cn-blitz-back`, `cn-blitz-sp`, v0.114.0, Playback 0.32.1 on main's 0.32.0), clean:
UKZK `seat:2,start:4`, 14 Steps, 16 Backs (to #303 on floor 3's rewards), 14 Steps, Backs, `watch:1`/`watch:2` at
#305, #311, #323, #326 with Steps and Backs between, `floor:3:Turn6,wait:3,cards` ("a hand card left at scale (0.25,
0.25) … put back (CARD.SURVIVOR)"); BHZSEBQ0SHYG `start:20`, 9 Steps, 11 Backs (into floor 19's fight), 9 Steps, then
`floor:12`, 9 Steps, 11 Backs. No "passed record" and no room copy's wait in the logs. Q1–Q6 passed in a window 2026-12-15 (section U).

The user's look at 0.32.1 (2026-12-14): Q1 and Q5 hung 15 s leaving the merchant and queued the Steps pressed meanwhile,
and Backs inside the merchant showed the table as after its last purchase; fixed in 0.33.3 (section R).

Q2, Q5 and P14 changed in 0.34.1 (Back stops at each pick inside a purchase; before, it went to before the purchase).
Headless and in window pictures as `playback/CLAUDE.md` 0.34.1 says; passed in a window 2026-12-15 (section U).

## R. The Blitz merchant's table, leaving it, and Steps pressed during a wait (0.33.3)

The user's look at 0.32.1, the room, Back and exit side (the card screens are section P). Set-up as section Q.

| # | Do | Expect |
|---|---|---|
| R1 | UKZK as player 2, floor 4: click the merchant to open his table, then Step through the purchases and out of the room | No Step waits long; the vote after the Ironclad's purchases (decision 136) and the Silent's (142) are as quick as the others; the table may stay open |
| R2 | During a slow Step (out of the shop into the next fight), press Step several times | One decision: the replay stops at the fight's first decision, not several decisions later |
| R3 | Step through the merchant, then Back one decision at a time to before the Silent's first purchase, opening the table after each Back | The table shows what was on offer then: an item undone is back in full colour, "You may choose N more items" counts up; the room's small table shows its tokens again |
| R4 | From the next fight, Back into the merchant (a load), then open the table | As when leaving it forward: the three bought items gone, the three left greyed, "You can't choose any more items". Before it is opened, the small table in the room is bare: the game hides every token there once the choices are used, going forward too |
| R5 | BHZSEBQ0SHYG floor 20: R1 to R4 there (three card-reward purchases) | The same; leaving the room is quick with the table open |
| R6 | Seek to floor 4 (UKZK) or floor 20 (BHZSEBQ0SHYG), and Back into the merchant from the next fight; watch the upper left as the cover comes off | The merchant's hand does not slide across the screen; it stays at its place |

Headless (`--cairn-ui`, envs `cn-blitz-back`, `cn-blitz-sp`, v0.114.0, Playback 0.33.3 on main's 0.33.2), clean: UKZK
`seat:2,start:4,rug`, 14 Steps, `steps:5`, 9 Backs with `rug` checks, `watch:1`/`watch:2` at #316, Steps, `steps:4`;
BHZSEBQ0SHYG `start:20,rug`, 7 Steps, `steps:5`, Backs to #668 with `rug` checks at #695 and #691, `steps:3`, Steps
back into the shop. Window pictures (`picture`) of R3 and R4 match the expectations. R1–R6 passed by the user in a
window.

The user's look at R4 on 0.33.3 (2026-12-14): the room's small table looks empty on the first Back in from the next
floor. It is the game's own look, not the load's: after the last choice the game marks the items left as no longer on
offer, and the room's table shows a token only for an item on offer (`NBlitzMerchantButton.UpdateTokens`). Window
pictures on 0.33.4 at UKZK #329 and BHZSEBQ0SHYG #700, reached by Steps and by the Back from the next fight, show the
same bare table, and the same greyed items once it is opened.

## S. The overlay keeps the keys' focus until F8 dismisses it (0.33.4, 0.34.2, `FOCUS.md`)

Tapes: 0QMW9DE588F4 (`…_1797079657`) and UKZK8EKNGQ67 (`…_1797080262`), both in `tapes\rra20`, each with its `.tail`
(v0.114). Set-up for each case: start the replay at the floor given and press an arrow key (keyboard-only mode: the game's
key hints show, and the gold frame is on Play at once, no F8 needed), right arrow to Step. "Step" below is Space (or
Enter) on that button, the mouse left alone. Expect throughout: the gold frame stays on Step, and no card, option,
reward or map room lights up.

| # | Do | Expect |
|---|---|---|
| S1 | 0QMW floor 2: Step through the whole fight, its turn starts included | The frame stays on Step at every card, at each new hand and at the enemies' turn |
| S2 | Go on: Step through the rewards, the card reward and the map into floor 3 | The same as each screen opens and closes |
| S3 | 0QMW floor 4 (Abyssal Baths) and floor 38 (Self Help Book, an enchant screen): Step to the map | The same as the options and the card screen appear |
| S4 | 0QMW floor 6 (rest site, Smith) and floor 10 (chest): Step to the map | The same |
| S5 | UKZK as player 2, floor 4 (Blitz merchant, a transform, card rewards): Step into floor 5's fight, then Back with the keys (left arrow to Back) into floor 4; then from floor 7, Backs into floor 6's chest | The frame stays on Step; after each Back, the ones that reload too, it is on Back again once the cover is off |
| S6 | UKZK floor 7 (rest site): Step to the boss's fight | The same as S4 |
| S7 | 0QMW floor 3: right arrow on to Play, or left to it, and let it Play through the fight and the rewards; then press it again | The frame stays on Play; the second press pauses |
| S8 | 0QMW floor 11, frame on Step: W, arrows; W again. Then W, Space on the potion, Escape | W: the first potion is highlighted, the arrows move along the bar; W again: the frame is back on Step. Space opens the potion's popup with the focus in it; Escape closes it and the frame is back on Step, without F8 |
| S9 | 0QMW floor 2, frame on Step: Tab, arrows, Tab; Q (the deck), arrows, Space on a card, Escape, Q | The map, the deck and the card shown large each take the arrows while open; the frame is back on Step when the map and the deck close (a mod that uses Tab itself can keep it from opening the map) |
| S10 | Frame on Step: Escape, arrows in the pause menu, Resume | The menu takes the arrows; after Resume the frame is back on Step, without F8 |
| S11 | 0QMW floor 2, frame on Step: press F8 (the panel hides), then arrows; F8 again | A card in the hand is highlighted at once and the arrows move along the hand (before 0.33.4 nothing was); F8 shows the panel with the frame |
| S12 | 0QMW floor 9: Take over with the keys, then E (End Turn) | The run is yours, the overlay goes, the arrows reach your hand when the next turn starts |
| S13 | UKZK floor 9: Step to the tape's end, then F8 | The frame stays on the overlay at the end; F8 hides the panel and the arrows reach the game's screen |
| S14 | S1, S2 and S8 with a controller, if at hand, and S22 and S23 | The same |
| S15 | Frame on Step: move the mouse, then press an arrow key | The frame goes with the mouse and is back on Step with the key |
| S16 | Frame on Step: seek to another floor from the strip, then switch the player with Watch as (UKZK) | The frame is on the overlay when each is done; after Watch as it is on the other player's button (the watched one is greyed, 0.34.6) |
| S17 | 0QMW floor 2, frame on Next turn (right arrow): Space until the fight is over and the button greys out; then right, left | The frame moves to Step by itself; right goes to Take over, left back to Step |
| S18 | Then left to Previous turn: Space until it greys out | The frame moves to Back by itself |
| S19 | Frame on Details: Space; down to Floors, the strip, the slider; then up to the buttons, Play, and down again while it plays | The speed slider is the first row of the details, under the strip and the tooltip line; left and right change the speed; down again: As played on a timed tape. The same way and places while playing (0.35.2). With the details closed, Down ends at the strip (or Attention) |
| S20 | Frame on Details, or a floor of the strip: F8, F8 | The frame is back where it was |
| S21 | UKZK floor 9: Step to the tape's end | Step greys out and the frame moves to Back; Space there goes back one decision |
| S22 | 0QMW floor 2 (no potion) and floor 11 (a potion), UKZK floor 5 (co-op); frame on Step. Controller: X, left along the bar to the tape charm, A; X, left to it again, A. Keyboard: W, the left arrow, Space | X leads to the first potion slot; left past gold, HP and the portrait to the charm (the row is a ring: right from the potions gets there too, past the floor icons). A as it is let go: the panel hides and the game's screen has the focus (no chest or shop opens by it); the second time it shows, the frame on Step. Right from the charm goes back to the portrait; X there leaves the bar, to the overlay when it is shown |
| S23 | Frame on Step, controller: press the right stick in; again. Then X, and the right stick | The panel hides and the game's screen has the focus; it shows with the frame on Step. From the potions the press takes the frame back to the panel, as F8 does. With the game started through Steam nothing may happen: see `FOCUS.md` section 2.2 |

In the game's window by script (`--cairn-ui` with `-Windowed`, envs `cn-focus-a`, `cn-focus-b`, v0.114.0, Playback 0.34.2),
2026-12-14, clean: S5, S8 to S10 with S13, S15 and S16; headless S1 to S12 (`FOCUS.md` section 3; Tab itself in
`cn-focus-c`). S1–S13, S15 and S16 passed in a window 2026-12-15 (section U), the map key aside; S14 needs a controller. S17–S21: new in 0.34.6, by script only so far (`FOCUS.md` section 3).

## T. Back and seeks pressed while the replay plays (0.34.4)

Back, the turn buttons and a floor on the strip work at any moment of Play, also while a step runs (a card in the air, the
enemies' turn, a room change). The press stops Play; the rest of the step runs fast under the screen's still, and the replay
waits at the decision before what you were watching. Further presses while it goes back are not kept; press again once it
waits. Tape: 0QMW9DE588F4 (`…_1797079657`); T6 the timed tape of section K.

| # | Do | Expect |
|---|---|---|
| T1 | Floor 2, Play at 1/s. Press Back while a card is being played | The button is on all through Play. A still, then the card is back in the hand, its effect undone; Play shows (not Pause), nothing moves on |
| T2 | The same, during the enemies' turn | No 2 to 5 s wait and no attack animations going on: a still, then the hand and energy as before End Turn |
| T3 | The same at 16/s, Back three times quickly | One Back or more, each one decision; the replay stays paused at the last |
| T4 | Play across a map choice. Press Back as the next room fades in | The room before, its map open, paused (a load, under a second or so) |
| T5 | During Play in a fight: previous turn, then Play, then next turn | The start of the turn under way; the start of the next turn; paused each time |
| T6 | "As played", Back during a long wait and during a step | As T1; the run timer goes back to the decision's time and stands still |
| T7 | After each of T1 to T6, Play | Goes on from there as the first time, no divergence line, the game at your own speed and its sounds back |
| T8 | During Play, a floor on the strip | The loading screen at once, then that floor, paused |

What to look at: whether the still and the jump feel right in T2, and whether any effect is left frozen on screen after it.

Headless: `--cairn-ui`'s `duringplay:COUNT[:SEED[:BUTTONS]]`, results in `../CLAUDE.md` 0.34.4. T1–T8 passed in a window 2026-12-15 (section U).

## U. The user's walkthrough of 2026-12-15 (Playback 0.34.5, Recorder 1.19.0, env `cn-seat-win`, v0.114.0)

**Passed:** D3, D4, D11, D18, L5, L6, L14, L15, O1–O7, P5, P7–P10, P12–P30, Q1–Q6, R1–R6, S1–S13, S15, S16, T1–T8, each with the
points below where one is named. The 0QMW9DE588F4 cases were partly done on its timed copy TSTR0QMW9DE5
(`…_1797079657`, the same decisions).

**Not done:** S14 (a controller: do S1, S2, S8 and S17–S20 with one at the next look; U1 and U5–U7 are fixed in 0.34.6); the map key in S9
(Tab did nothing, probably Spirebird's own Tab hotkey in this env: try without Spirebird); L9 (no co-op tape with
attention). P1–P4, P6 and P11 were dropped: they use a tape from before Recorder 1.9.0, which no user will have (the
user: don't spend time on such tapes). The run time from saves (0.33.0) was dropped for the same reason.

**Found.** U1, U5, U6 and U7 are fixed in 0.34.6, and U2, U3, U4 and U9, which changed how it was designed (the cases
passed as written), are done in 0.35.0; looked at by the user the same day, see the looks below (D3, D5, D11, S16–S21; O7, P5, P9, P10,
P24–P34, Q5).

| # | Where | What |
|---|---|---|
| U1 | Next turn, keys (0QMW floor 2, the fight's end) | The button greys out with the highlight on it, and no key moves the highlight off. It should move by itself to the nearest usable button. **Fixed in 0.34.6** (S17, S18, S21) |
| U2 | Rest site (0QMW floor 6, P24) | The replay opens on the Smith's cards. Wanted: a stop at the options (Rest, Smith) first, then the cards. **Done in 0.35.0** (P24, P26, P27); a shop's card removal the same (P29) |
| U3 | Single-player chest (0QMW floor 10, O7) | The chest is open on arrival. Wanted: one Step opens it, as in co-op. **Done in 0.35.0** (O7) |
| U4 | A skipped card reward (BHZSEBQ0SHYG `…1797079857` floor 20's first purchase; 0QMW floor 7) | Its cards open in the Step before it (the purchase, the Shovel), with no stop at the Rewards screen; a claimed one has that stop. A skip has no claim record, so Playback opens it before the wait (0.32.0). **Done in 0.35.0**: the Rewards screen first (P5, P10), also for a co-op seat that did not record the tape (P9) |
| U5 | The F8 label (D11) | Its upper and lower padding is smaller than that of the game's Tab, Q and Esc. **Fixed in 0.34.6**: the cap is as tall as theirs (D11, D18) |
| U6 | Speed slider, keys, while playing | Reachable (down three times from Play: Floors, the strip, the slider) but the user did not find it; the slider is drawn above the strip. **Fixed in 0.34.6**: the order is the one on screen, twice down from Play (D5, S19) |
| U7 | F8 off and on, keys | The highlight should come back to where it was, or as near as possible. **Fixed in 0.34.6** (D3, S20) |
| U8 | UKZK8EKNGQ67 as player 2, floor 3 turn 6 from floor 4 | Right on screen but slow: 6.2 s (a load of 1.2 s, then the fight replayed to turn 6) |
| U9 | Back at a card pick in an event | Decided: it stops at the pick, as in a shop (today the pick and the option go back together). **Done in 0.35.0** (P31, P32) |
| U10 | UKZK8EKNGQ67 as player 2, floor 9, the Step to the next floor | About 8 s: the wait for the game's own `NetMoveToMapCoordAction` (#829) timed out after 8.0 s, then the recorded one was sent. Cause not known. The same 8 s watched as player 1, so not the watched seat (0.35.1, the same day). **Fixed in 0.36.0** (M11). The game counts the maps it makes from a load on (1), the recording had made two by act 2, and the party moves only when every vote has the game's own count: the watched player's vote was changed to it, the other player's was not. So a map move after a load in act 2 waited, as either player; started at floor 8 it did not (the game then makes act 2's map itself) |
| U11 | The tape's end | Once the user does something of their own, it should count as a take-over: Give Up alone in the pause menu, no Stop. **Done in 0.36.0** (M5, M9, M10) |
| U12 | The loading screen of a replay | Sometimes a flash near its end. The user, with every other window minimised: the desktop shows through, so it is the game's window, see-through for a moment. It stays with `draw_under_cover` on; it seems gone in a test build whose `SeekSpeed` (`CoverUps.cs`) leaves the window's vsync alone (it turns it off for a load and back on at its end). **Fixed in 0.35.3**: the mode is left alone; loads take as long as before (`REPLAY-SPEED.md` section 8) |
| U13 | Watch as, keys, at the tape's end (UKZK8EKNGQ67) | Down skips the portraits: both are off there (`CanWatch`). At a decision Down reaches them. No change wanted (the user: it does not matter there) |
| U14 | The line under the buttons with the focused control's tooltip | Its height changes and moves the rows below. Wanted at the bottom of the panel, above the details when they are shown. **Done in 0.35.2** (D5) |
| U15 | The speed row | Wanted in the details only: Play no longer brings it up. **Done in 0.35.2** (C4, C6, K4, K5, K8, S19); it replaces U6's route |
| U16 | The tooltip line and shortened texts | Long texts (Watch as, As played) were cut off at the panel's edge, and shortened ones ended in a garbled "…". **Fixed in 0.35.3**: the line wraps, and over the open details it keeps three lines' height so that they don't move |
| U17 | Back from the stop at the Rewards screen of a Blitz purchase (BHZSEBQ0SHYG `…1797079857` floor 20, #686 to #691, 0.35.1) | Lands right but takes 3.5 s: `RewardScreen.cs:77` waits 3 s for the rewards screen an option offered to close (the log has the input guard refusing "leave the rewards" just before), then Back goes by a load. Found in the log of the user's second look. **Fixed in 0.35.5**: wait two seconds or more at that stop, then Back: the shop at once; the same from any Rewards screen of a purchase or an event |
| U18 | The tooltip line after F8 off and on, keys (0.35.2, 0.35.3) | The line is drawn over the panel's lower edge: the frame keeps the height it had without it. **Fixed in 0.35.4** |
| U19 | A controller, the tape charm (0.35.5, Xbox Series X) | The user can't move into the top bar to it, so a controller can't hide the panel or show it again. The game's own map, deck and gear buttons are not reached by moving either: each has a controller button (`Hotkeys`), and the top-panel button (X) leads to the potions alone. Free on the game's list: the right stick's press; not known whether Steam Input passes it on. The user chose both ways: the charm in the bar's row, and that press. **Done in 0.35.6** (D3, D7, S22, S23; `FOCUS.md` section 2.2) |
| U20 | The right stick's press (S23) | Wanted: a glyph that suggests it. The game has one in its controller atlas (`xbox_one/rs.png`, beside `ls.png`). **Decided 2026-12-15: none.** Through Steam the press does nothing (the sixth look), and the mod's players start the game there |
| U21 | 9DW7SEPGPVPS floor 8, watched as a player other than the recording one, the Step out of the rest site (0.37.1) | About 15 s in the log, not reported by the user: `FightCopies.cs:161` 5 s (no room copy at #377), then `CoopView.cs:256` 10 s, waiting for player 1's rest option to finish. That player left by the console's `event` command (#374). Seen only there |
| U22 | Run History after an import | Two Import buttons over each other, the "Imported ..." line through them. **Fixed in 0.37.2**; passed in a window 2026-12-16 (the user, `cn-seat-win`, two imports, not through Steam) |

**The second look, 2026-12-15** (the same env, Playback 0.35.1). Passed: O7, P5, P10, P24, P26, P29 and P31 (the stops of
0.35.0: U2, U3, U4, U9), and D11 and S17–S20 (U1, U5, U6, U7). U12 to U15 come from it. Still to do: S14 with a
controller, the map key, U14 and U15 (done in 0.35.2), and U10 to U12 once they are fixed.

**The third look, 2026-12-15** (the same env, Playback 0.35.3): U12, U14, U15 and U16 passed ("otherwise all was good"); U18
comes from it. Still to do: S14 with a controller (the user, that evening), the map key, U18, and U10, U11 and U17 once they
are fixed.

**The fourth look, 2026-12-15, evening** (the same env, Playback 0.35.5, with an Xbox Series X controller, the first time a
real one was used): S14 passed (S1, S2 and S8 with it), and with it the panel, the floor strip, Details and the slider, and
the deck and the pause menu giving the focus back. U17 and U18 passed. U19 comes from it. Still to do: the map key, U19
(done in 0.35.6: S22, S23), and U10 and U11 (done in 0.36.0: M5, M9 to M11).

**The fifth look, 2026-12-15, late evening** (the same env, Playback 0.37.1, Recorder 1.20.0, an Xbox controller): all passed.
S22 and S23 (U19; not through Steam), M5 and M9 to M11 (U10, U11; no timeout in the log at floor 9), K14, and K5 on a run the
user played (177V1Z0CN13T). With three players for the first time (9DW7SEPGPVPS, each player's tape): the Run History page,
Watch as, the chest of floor 6 with its contest, the rest site of floor 8, and L9. U20 and U21 come from it. Still to do: S23
in a game started through Steam, and the map key (S9) without Spirebird.

**The sixth look, 2026-12-15, in the real game started through Steam** (v0.115.0, Playback 0.37.1, Recorder 1.20.0, an Xbox
controller; BaseLib and SpireCodex from the Workshop; 5GA605Z88E8V by Import tape): the right stick's press (S23) does nothing
there; the top bar's way (S22) works; the map key (S9, Tab) works, so it was Spirebird that took it in `cn-seat-win`. U22
comes from it.

## V. A co-op Mend (0.39.0)

Tape: `MENDTAPE01`, the scripted run (sts2-envs `regression/tapes/cairn/synthetic/coop/`), either player's.

| # | Do | Expect |
|---|---|---|
| V1 | Step to floor 3's rest site, and on | It waits at the options; the next Step puts the grey arrow from Mend towards the fire; the next turns it green onto the teammate, the reticle around them, "Heal Player 2 for 30% of their Max HP", for a moment; then they are healed |
| V2 | Back from the arrow, Back again | To the options, then to the decision before |
| V3 | Floor 5: the Mend that was called off | The arrow comes up and goes away; the options can be chosen again, and the next Mend heals |
| V4 | Move the mouse over the other player and click while the arrow rests on the target | Nothing changes: the recorded player is healed |
| V5 | With the mouse, Step from the options to the teammate's own decision (#105), then to the target (#107) | The cursor shows at both with the arrow up, and works on the panel; moving it over a player lights nobody |
| V6 | The same with the arrow keys or a controller | The focus stays on the panel |

**The user's look, 2026-12-16** (env `cn-play-coop`, Playback 0.40.4): the Mend itself looked good. While the arrow was up there was
no cursor (V5), fixed in 0.40.5. V4 to V6 checked by `--cairn-ui`'s `target` and `overlayfocus` in a window; The user's second look (0.40.6): the cursor is all good (V5); V6 passed in the third look (0.40.9; with keys or controller, not said which). Floors 3 to 9 of this run are the console's rooms: the game writes no save there, so Run History's page shows nine
floors, the overlay's strip two, and a click on one of the others says "not on this tape".

## W. Openings (Playback 0.40.0, Recorder 1.22.0)

The stops and screens are those of P and U2 to U4, U9; only these can look different. Needs a tape of Recorder 1.22.0 on.
Tapes for them (sts2-envs env `cn-play-coop`, steps in its `PLAY-NEXT.md`): OPENTAPE1 (W1 to W4, W6), CHESTTAPE1 (W5), DREADRUN01 (W7).

| # | Do | Expect |
|---|---|---|
| W1 | Step to a Smith's or a shop removal's cards, then Back | The rest site or shop again, its options usable, under a Back's still (0.1 to 0.2 s): the cards are closed and the room put back, where before only a view was put away |
| W2 | The same, then Take over with the cards open | The cards close and the room is yours; Resume replay stays at the options, Step opens the cards again |
| W3 | A relic bought in a shop that asks for cards (Gnarled Hammer, Punch Dagger, Dolly's Mirror, Kifuda) | Its cards are on screen for the wait at the pick (before: over the shop) |
| W4 | Two card rewards up, one opened and skipped | The one the player skipped opens, not a guess |
| W5 | A chest in co-op, watched as each player | Your chest opens at its own Step, when the player opened it; a teammate who picked before that picks over your closed chest |
| W6 | As played, at a Smith or a card reward | The options for as long as the player looked at them, then the cards for as long |
| W7 | Run History on a tape from before Recorder 1.22.0 | The charm dimmed: "Recorded by an older Cairn Recorder, before 1.22.0, which this Cairn Playback can't replay." |

**The user's look, 2026-12-16** (env `cn-play-coop`, Playback 0.40.8; OPENTAPE1, CHESTTAPE1, DREADRUN01): W1 to W7 passed. Two
questions, neither a bug of ours: OPENTAPE1's floors 2 to 30 show HP 0/0 on Run History, because the game writes a floor's HP and gold
as the player moves on along the map and the console's `room` and `fight` skip that (the RunEnd's own entry holds the zeros); and
DREADRUN01 is refused because Recorder 1.21.0 wrote no Opened records.

## X. Buttons held down by the mouse (0.46.2)

In each skin (main menu, Mods, Cairn Playback: Overlay skin), with the mouse:

| # | Do | Expect |
|---|---|---|
| X1 | Hold the mouse down on Step, Back, Play, the turn buttons, Take over, Details | While held the key looks pushed in, as Play does while playing (VHS: sunk, its icon lit green; Slay the Spire 2: dimmed and smaller), with no focus box over it; let go over it, it fires and comes back up |
| X2 | Hold it down, slide off the key, let go | The key comes back up and does not fire |
| X3 | Hold it down on a greyed-out key (previous turn at a fight's first turn) | Nothing changes |
| X4 | Floors, Attention, a floor of the strip, As played, Watch as | The same held look |
| X5 | With the keys or a controller: focus a key, press confirm | The focus box as before; no held look (only the mouse holds a key) |

`--cairn-ui`'s `hold:NAME[:picture]` checks X1 to X3 through the game's input (headless too).

## Y. The round by hand of 2026-12-18 (Playback 0.50.8, Recorder 1.27.2) and its fixes (0.50.10)

Two runs played for it, by the user: a solo run on the public v0.111.1 (4D01K392AJNX, Regent, 20 floors; env `cn-hand-01111`) and a Steam co-op run
on v0.115.0 (ZA1D8XB8TS64, a Mac hosting, this PC joining; envs `cn-steam-1218` and `cn-steam-1218m`).

| What | Result |
|---|---|
| Open from Run History at a floor and turn; Step, Back, Play, Back during Play (A, C, T) | pass, but for the first fault below |
| Turn and floor jumps, Take over called off and done (E, H, I3 to I5) | pass |
| Every overlay button by the keyboard, F8, the map key (D, S) | pass |
| Attention: a fight, a card reward, a shop, an event (J2 to J6) | pass |
| Attention in co-op, both players' lines (J11); Watch as in a fight, a shop and rewards (L) | pass |
| A controller (D7, S14, S22, S23) | not tested: none at hand |

Faults found, all fixed in 0.50.10, seen again with `--cairn-ui` pictures from the game's window:

| # | Do | Expect |
|---|---|---|
| Y1 | 4D01K392AJNX floor 5 (Shrinker Beetle), turn 2, then Back or Previous turn | The Regent is back to full size (before: stayed small) |
| Y2 | ER0ZY92QYFGU floor 33 (The Insatiable) from Run History at turn 3 | The Silent stands before the boss (before: not on the screen) |
| Y3 | From Y2, Previous turn twice | The Silent moves back to where they stood at each turn |
| Y4 | Y2, the floor strip | Scrolled to floor 33, marked (before: floors 39 to 48) |
| Y5 | The Mac's ZA1D8XB8TS64 watched as player 2, the rewards of floor 16 | No 5 s waits where player 1 clicked a potion with a full belt |

Found by the checks of 0.50.10, the same on 0.50.9, both fixed in 0.50.12:

- **Fixed: a Back at every decision of a co-op rewards screen lost a teammate's gold.** The Mac's ZA1D8XB8TS64 as the recording player,
  `--cairn-check-back=every:1`: after floor 18's rewards the teammate had 196 gold, recorded 207, and the next fight's first checksum differed (#1397).
  Not the rewards screen's copies: the teammate's game was ahead, and their claim of 11 gold (message #1368) came before the fight-end save (#1372). A
  Back that loaded that save (#1383 to the teammate's pick #1381) left the message out. It is sent again after the load now.
- **Fixed: a seek to a fight whose first turn start had a console command typed in it** (188…8728 on v0.114.0, floors 14 and 15): the load's turn
  start was past before the replay held it (`TurnStartConsole`), so the command ran 10 s late and one checksum differed. It is held from before the load
  now. Only runs with console commands.

## Z. What a fight leaves on the screen (0.50.14)

| # | Do | Expect |
|---|---|---|
| Z1 | 4D01K392AJNX floor 17 (Vantom): turn 1, Next turn twice, Previous turn | On turn 2 the tail blade is raised again, as it was (before: hanging, as on turn 3) |
| Z2 | The same fight: play to turn 6, then turn 3 from the strip | No sword beside the Regent, no exhaust pile at the lower right (before: both stayed); played on, one sword from the end of turn 4 |
| Z3 | A Necrobinder fight: go back past a summon, past Osty's fall, and past its return | Osty's size, place, and lying or standing as at that moment |
| Z4 | A Fool fight: go back past an arrow shot into an enemy, and past its return | The arrow is in the enemy or not, and in the row over the hand or not, as at that moment |
| Z5 | ZA1D8XB8TS64 from the start, floor 16, turn 1, then Watch as the other player and back (0.50.15) | The energy counter reads 3/3 each time (before: 0/3 for player 1) |
| Z6 | The same fight as player 1, turn 3 from the strip | The button reads End Turn 3 (before: End Turn 2) |
| Z7 | The mouse over Take over | A tooltip of three lines (before: one line across the screen) |

## ZH. The Chinese interface (0.52.0, Recorder 1.28.0)

Seen in pictures from scripts, not by a person who reads Chinese. With the game in 中文:

- ZH1. The overlay in both looks, Details and Attention open; hover each button: every tooltip is in Chinese.
- ZH2. Main menu, Mods, each Cairn mod: its settings and description in Chinese, the line about the machine translation, and "Keep this mod in English": ticked, the panel turns English at once; Run History's
  buttons too as it is opened next. Ticked with a controller.
- ZH3. Language switched in the game's settings: Cairn follows without a restart.
- ZH4. A tape of another game version: the reason on Run History's page in Chinese. Import's file window in Chinese where it is ours.
- ZH5. On Linux or a Steam Deck: no empty boxes in place of characters.

## AA. What lasts of a fight's look (0.53.0)

Any run with these fights. Go back with Back or Previous turn; sounds on.

| # | Do | Expect |
|---|---|---|
| AA1 | Slumbering Beetle or Lagavulin Matriarch: back from awake to asleep | The Zzz rises again, the beetle snores; woken again, both end |
| AA2 | Thieving Hopper: back past the theft, then past its take-off | No card on it before the theft, one after; no hovering sound on the ground |
| AA3 | Test Subject: back across each new phase, and from see-through to solid | Its size, heads and colour as at that moment; it can be clicked where it stands |
| AA4 | Kaiser Crab: back past the rocket arm's charge and an arm's death; after attacking the other arm | Each arm as then (steam, resting, alive); your character faces as then |
| AA5 | A form (Demon, Echo, Reaper, Serpent, Void): back past playing it, and past playing another over it | The form's effect gone, or the one from before |
| AA6 | A boss whose music changes as the fight goes on: back past the change | The music of that moment, if the game's track allows it (by ear; the check sees only what the game is told) |
| AA7 | Drink a potion, Back; play cards that count on a relic, Back | The potion in its slot; the relic's number as then |

## AB. Shortcuts (0.54.0, always on since 0.56.0; `SHORTCUTS.md`)

In a window, with any single-player tape that has fights. First with mouse and keyboard, then with a controller.

| # | Do | Expect |
|---|---|---|
| AB1 | In a replay, rest the mouse on Back, Step, Play and the turn buttons | Each tooltip ends with its key and its stick in parentheses |
| AB2 | Start a replay in a fight, hand on the mouse: Right, Left, Up, Down, Space | A step, a step back, a turn on, a turn back, play, and pause with Space again |
| AB3 | The same with the overlay hidden by F8 | The same; the game shows no gold focus and no key hints |
| AB4 | Hold Right down; tap Left while Play runs | One step; Play stops and goes back once |
| AB5 | At a card choice in a fight: Space, then click the peek button | Space plays or pauses; the button peeks |
| AB6 | Pause menu open: arrows | They move in the menu, the replay stays. Then move the mouse: the arrows are the replay's again |
| AB7 | With the controller, move the focus along the buttons | The line at the panel's foot ends with the stick alone, no arrow key |
| AB8 | Take over, end the turn, then arrows and Space | The game's own use of them; nothing replays |
| AB9 | Main menu, Mods, Cairn Playback: tick "Start with the overlay hidden", start a replay | No panel and no tape icon, not on loading screens either; the keys work |
| AB10 | There, click a card | One line at the top says it is a replay, and fades |
| AB11 | There, F8, then F8 again; again, but dismiss it with a click on the tape icon; then pause menu, Show overlay | The overlay and the tape icon show; dismissed, both are gone. The next replay starts without them |
| AB12 | Controller: right stick each way, left stick pressed | Back, step, next and previous turn, play; the d-pad and A still work in the overlay |
| AB13 | Controller through Steam (the real game, once updated) | The same as AB12 |

## AC. Open from link (0.55.0, `docs/design/tape-downloads.md`)

In a window, on Run History. You need a link that leads straight to a `.cairn` file of this game version: for example a tape posted on Discord, "Copy link" on it.

| # | Do | Expect |
|---|---|---|
| AC1 | Mouse: Open from link…, Ctrl+V, Download | The box names the site; the run's page opens; the line at the bottom says it was downloaded; it replays |
| AC2 | Type in the field: letters, Space, Left and Right | They go into the field; nothing behind the box reacts |
| AC3 | Escape in the box, then again | The box closes; then Run History goes back |
| AC4 | Controller: Open from link…, Paste, Download; B in the box; then move the mouse in it. The same in Import | Each can be reached and pressed; B closes the box alone; the cursor comes back (0.57.0: nothing worked there; fixed in 0.57.1) |
| AC5 | A link to a web page, an expired link, the internet off | One plain line in the box; Download can be pressed again |
| AC6 | The same link twice | One tape, not two |
| AC7 | "Show tape file" on a downloaded run | It names, or opens, `shared/DATE` (0.58.0) |
| AC8 | "Show tape file" on a recorded run, then paste into the address bar of the window that opened (Mac: Go > Go to Folder) | The mod's folder opens; the pasted path leads to the folder with the tapes (0.59.1) |

**By hand, 2026-12-24** (the user, v0.115.0, Steam off, 0.55.1 to 0.57.1): two Discord links downloaded and opened, the one already there not added again (AC1, AC6). Controller: Step, Next and Previous turn on the
right stick (part of AB12); Open from link and Import after 0.57.1 (AC4). Not reported: Back on the stick, the left stick's press, AB9 to AB11, AC2, AC3, AC5. Not possible there: AB13.

**0.58.0 by hand, 2026-12-24** (the user, v0.115.0, Steam off): a third Discord link downloaded into `shared/2026-12-24` and "Show tape file" named it (AC7); the game's log
has no errors. From the same log: Run History opened during a run of their own started no replay (AD1; the texts were not reported on), the run's tape replayed after leaving it (AD3), and the
left stick's press played and paused (AB12). Not tried by hand: AD2, AB9 to AB11, AC2, AC3, AC5.

**0.58.0 in the real game, 2026-12-24** (the user, through Steam, by subscription): asked to try the controller with Steam Input (AB13) and a Discord link, the user answered "It works". No list of single controls was given.

## AD. No replay during a run (0.58.0)

| # | Do | Expect |
|---|---|---|
| AD1 | In a run of your own: pause menu, Compendium, Run History, a run with a tape; click the tape icon, then a floor | The icon is dimmed; its tooltip, the line at the bottom and the floor's box say you are in a run; nothing starts. Back in the run, all is as it was |
| AD2 | The same during a replay, and after Take over | The same |
| AD3 | Leave the run, open Run History from the main menu | The icon is bright again and the tape replays |

## AE. Names in tapes (Recorder 1.29.0, Playback 0.59.0; `../../docs/design/player-name.md`)

Use made-up names. The Recorder must be on.

| # | Do | Expect |
|---|---|---|
| AE1 | Main menu, Mods, Cairn Recorder | "Name in my tapes" is empty, and the line under it says tapes will hold no name |
| AE2 | Type `Ann`, press Enter; leave the Mods screen and come back | The line says "Your tapes will say: Ann"; the box still holds it |
| AE3 | Type `[b]Ann[/b]`, Enter; then a 17-digit number that starts with 7656 | Round brackets; then a warning that it looks like a Steam ID and is not used |
| AE4 | With a Chinese input method, type 安妮 letter by letter and pick it | The composing is not disturbed; the box holds 安妮 |
| AE5 | Controller: down to the box, A, type with Steam's keyboard, B | Typing starts; B ends the typing and stays on the Mods screen; B again leaves it |
| AE6 | Set `Ann`, play a few floors, die or give up; Run History | Under the run's quote: Played by "Ann" (the name they typed) |
| AE7 | Replay it with the overlay up | The same line in the overlay, without covering anything |
| AE8 | Start a run as `Ann`, save and quit, change the name to `Bob`, Continue, end the run | The page still says "Ann"; the next run says "Bob" |
| AE9 | Turn on "Record a taken-over run", set `Bob`, replay Ann's tape, take over, play on, give up; the new entry in Run History | "Ann", then "From floor N on, played by "Bob""; in its replay the line changes at that point |
| AE10 | Empty the box, play a run | No line on its page or in its replay, as before |
| AE11 | A co-op run of your own, each player with a name | Steam names on the seats as before; the line says what each recorded player goes by |
| AE12 | A friend's co-op tape (not your run) | Their seat has the name they typed; the others are "Player N" |
| AE13 | An old tape | No line |
