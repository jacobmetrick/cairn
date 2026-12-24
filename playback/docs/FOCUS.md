# The overlay's keyboard focus and the game's focus grabs (Playback 0.33.4, 0.34.2, 0.34.6)

The rule (the user, 2026-12-14): **while the overlay is shown and the keys or a controller are in use, the overlay has
the focus, until F8 dismisses it.** The game moves the focus to its own controls as its screens change. In a replay
those moves are the run's, not the viewer's, and each took the viewer out of the overlay. 0.32.2 fixed the treasure room
alone (`TREASURE-HANDS.md` section 5); 0.33.4 has one guard for all of them, `src/CairnPlayback/Ui/GameFocus.cs`; 0.34.2
makes the focus come back by itself from the game's screens the viewer opens.

## 1. Where the game moves the focus

From the decompiled v0.114.0; the list of calls and `NodeUtil` are the same in v0.115.0. Every grab of a screen a replay
passes through goes through `NodeUtil.TryGrabFocus` (nothing unless the input is directional; a control not visible yet
is focused in a deferred call). Only the developer console calls `GrabFocus` itself.

| Where | When |
|---|---|
| `NControllerManager.OnScreenContextChanged` → `ActiveScreenContext.FocusOnDefaultControl` | Any change of the current screen: a room, the map, rewards, a card reward, a deck selection, an event, a chest, the merchant and his table |
| `NPlayerHand` (six places), `NSelectedHandCardContainer` | A card added while the hand's container has the focus, a card played or selected, the hand enabled at a turn's start |
| `NCombatRoom`, `NCreature`, `NOrbManager` | The focused creature dies or leaves, orbs change |
| `NEventRoom`, `NAncientEventLayout`, `NCombatEventLayout` | An event's options appear |
| `NRewardsScreen` (three places), `NRewardButton` | Rewards shown, one taken |
| `NCardRewardSelectionScreen`, `NChooseABundleSelectionScreen`, the deck select, upgrade, transform and enchant screens | The cards shown, a preview closed |
| `NRestSiteRoom` (two places), `MendRestSiteOption` | Options shown, an option done, a teammate to mend |
| `NMerchantInventory` | An item bought |
| `NMapScreen` (its points refreshed, its legend and drawing tools) | The map opened, travel allowed |
| `NTreasureRoom`, `NTreasureRoomRelicCollection` | The chest opened, a Blitz chest's next round |
| `NPotionContainer`, `NPotionHolder`, `NPotionPopup`, `NRelicInventory`, `NTopBar` | The player's own keys there |

Two things drop the focus without giving it to anything: `Viewport.GuiReleaseFocus` in the four deck selection screens'
previews and in `FocusOnDefaultControl` when a screen has no default control, and the overlay itself when it moves in
the tree (a Back's or a seek's cover).

## 2. The guard

While a replay session holds the run and the panel is shown, with directional input:

- a `TryGrabFocus` of the game's is left out (logged: "The game's focus grab for … left out");
- a focus that is anywhere else comes back on the next frame, to the overlay's control that had it last (Play when there
  is none, the nearest usable one when it is greyed or gone: section 2.1). That covers a focus that was dropped, the first arrow key of a replay, an arrow key after the mouse was used,
  and a screen (a mod's) that calls Godot's `GrabFocus` itself.

The viewer's own way to the game borrows the focus, and gives it back by itself (0.34.2; in 0.33.4 only F8 did):

| Borrower | Takes it | Gives it back |
|---|---|---|
| Deck and other piles, pause menu, settings (capstone screens), a popup, the feedback screen, an inspected card or relic, the console | Whenever one is open, however it was opened | When the last of them closes |
| The top bar: potions, relics, the players | By the game's key (W), then the arrows inside it | The key again, the potion popup closing (Escape, or its choice made), or the arrows leaving the bar for the screen below. While a potion's target is picked the game has it |
| The map | By the game's key (Tab), not when the replay opens it | When it closes |

A key is the viewer's for 10 frames (`NHotkeyManager.Dispatch`). The confirm key does not count: its release after a press
on the overlay's focused button reaches the game too, where the chest, the merchant and the ping button are bound to it.
The replay going on (Play) does not end a loan. F8 takes the focus back from the top bar or the map at once. A text field
being typed in is never left.

The focus is the game's to move when F8 has hidden the panel, with the mouse, while Take over is armed and after it, at
the tape's end, after Stop, and in the unattended check (no session). Armed or at the end, the overlay keeps the focus
it has until F8 hides it, which gives it to the game's screen.

Two ways back to the game's screen were fixed with it:

- F8 hiding a focused overlay gives the focus to the game's screen. Meant since 0.12.0 but it never did: hiding the
  panel drops its focus at once, and the code asked after hiding, so nothing had the focus until the game's next grab.
- Take over by a game key with the focus still on the overlay gives it to the game's screen as the overlay goes.

Where the game's screen has nothing to focus (a rest site with every option done) F8 leaves the focus nowhere, as the game
does; its Proceed key works.

### 2.1 Inside the overlay (0.34.6, `Ui/ReplayOverlay.cs`)

- **A control that greys out or goes away under the focus is left** (`LeaveUnusable`): for the nearest usable one to its
  left or right, counted in shown buttons (the left of two as near), else the nearest row's. A closed chooser's focus goes
  to its floor on the strip; the speed row's, as the details close, to the Details button. While a load, a Back or a seek is under way every
  button is greyed for it, so the focus stays on the pressed one, and moves only if it is still greyed after.
- **The arrows follow the screen** (`FocusRows`, `LinkFocus`): up and down go through the rows in the order they are drawn,
  left and right along a row, always to a usable control. Every control has all four: without a link Godot takes the
  nearest control on the screen, the game's too (at the fight's end its rewards screen, from which the guard took the focus
  back to the grey button at once: that is why no key left it). The links are made again whenever a button's state, the rows'
  order or the marked floor changes.
- **F8 gives the focus back where it was** (`FocusKeeper.Grab`), by the same rule when that control cannot take it.

### 2.2 The panel hidden and shown with a controller (0.35.6)

During a replay (0.54.0, always since 0.56.0: `SHORTCUTS.md`) an arrow key pressed while the mouse is the input controls the replay and does not start keyboard-only mode.
With "Start with the overlay hidden", F8 and the stick's press show the panel and the charm, and dismissing the panel takes the charm away too (0.57.0).

**Through the top bar** (`Ui/CharmNavigation.cs`, `TapeCharm`). The game's top-panel button (X; W on the keyboard) focuses
the first potion slot, and the bar's controls are a ring: `NTopBar.UpdateNavigation` links each to the next of
`GetAllNavigableElements`, and the relics' way up takes the nearest of the same list. The charm is added to that list, last,
so it sits between the last icon and the portrait, and stays in when the game redoes the links (a relic, a potion slot). The
map, deck and gear are not in the ring; each has a button of its own. The charm is inside the bar, so the bar's loan (above)
covers it. It acts as the confirm is let go and takes that release: the focus goes elsewhere then, and the game has the
chest, the merchant and others on the confirm's release. Pressed with the focus on it, it leaves the focus to the game's
screen (hiding) or to the panel where it was (showing). Where the game's screen has nothing to focus, nothing has the focus,
as after F8; X still leads to the bar.

**The right stick pressed in** does what F8 does (`ReplayOverlay.StickPressed`: the button's state each frame, any
controller, the game's window in front). No action of the game's `Controller` list is on it.

What is known about Steam (v0.114.0 and v0.115.0, from the game's code and its `controller_config`):

- Not started through Steam (the test envs), the game reads controllers through Godot, and so does Playback: the press works.
- Through Steam, the game asks Steam Input for the actions its `game_actions_2868840.vdf` declares and nothing else. No
  action is for the right stick's press, and none of its four layouts (Xbox, PS5, Switch Pro, Steam Deck) puts anything on
  it. A mod can't add an action: that file is the game's. So Steam passes nothing on for it as an action.
- **Through Steam the press does nothing** (the user, 2026-12-15, the real game v0.115.0 with an Xbox controller, Playback
  0.37.1): Godot does not see it beside Steam Input either. So no glyph suggests it (U20). X, left to the charm and A works
  there. With Steam Input off for the game it should work (not tried).
- A way round that should work there (not tried): in Steam's controller layout for the game, put the keyboard's F8 on the
  right stick's click. The first way needs none of this: X, the stick and A are the game's own actions.

The charm's key label shows in keyboard-only mode alone: with a controller the game's buttons show a glyph of theirs, but one
for the right stick would be wrong wherever Steam does not pass it on.

### 2.3 A button held down by the mouse (0.46.2)

While the mouse holds a skinned button down, its focus box is not drawn (`OverlaySkins.ApplyFocus`): the held look (darker,
smaller, a VHS key sunk) is the button's whole look then. A mouse press gives the button the focus too, and the focus box over
it read as the press, the same look as a key focused at rest. The box is back when the mouse lets go. Keys and a controller
never hold a button, so their focus look is as before.

## 3. Proof

`--cairn-ui` gains `focuswatch[:off]` (from there on an action fails when the focus goes to a control outside the overlay
during it, even for a moment, or is not on the overlay at its end) and `gamefocus` (the focus must be on a control of the
game's). Envs `cn-focus-a`, `cn-focus-b` (v0.114.0, headless), 2026-12-14:

- 0.33.3 with `focuswatch` added: 0QMW9DE588F4 from floor 1, 45 Steps: 44 failures (an event's options, the map, the
  hand at turn starts and after plays, rewards, a card reward). UKZK8EKNGQ67 from floor 4, 16 Steps and 2 Backs: 18
  (the transform screen, the merchant's room, card rewards, rewards, the hand, both Backs).
- 0.33.4, clean, divergences 0: the same two, then 0QMW floors 6 (rest site), 10 (chest), 36 and 38 (events, an enchant
  screen), a rewards seek, turn seeks, Play and Backs; UKZK floors 6 (Blitz chest), 7 (rest site) and 9 to its end;
  753HAH1CM4TA floors 4 and 21 and ER0ZY92QYFGU floors 21 and 36 (shops), ER0Z floor 38's event fight.
- Step pressed by the confirm action (`press`) keeps the focus; F8 hiding it, and Take over by a card and by End Turn,
  give it to the game.

0.34.2, 2026-12-14, with the game's window open (`-Windowed`): UKZK8EKNGQ67 as player 2 from floor 5 with `focuswatch`,
its first focus by an arrow key: three Backs (the first a load into floor 4), Steps into floor 5, a seek to floor 7,
three Backs into floor 6's chest by load, Steps into floor 7, `watch:1` and `watch:2`; then `mousemode`, an arrow key,
W, Q and the pause menu each borrowing and giving back, the tape's end and F8 there. (0.33.4 passed the same Steps,
Backs, seek and seat switches in a window too.) 0QMW floor 11: the potion popup and Escape, the map. The same headless,
and the 45 Steps, seeks, turn seeks, Play and Backs of 0.33.4's proof.

Tab opens no map in an env with the stats mod of sts2-envs' template, which takes Tab itself; without it (env
`cn-focus-c`) Tab opens the map and gives the focus back. A real controller was not tried. The manual cases:
`UI-MANUAL-TESTS.md` S.

0.34.6, 2026-12-15, envs `cn-ovk-a`, `cn-ovk-b` (v0.114.0), each script's control checked by `expect:focus+NAME`:

- 0.34.5, 0QMW9DE588F4 from floor 2: after Next turn to the fight's end the focus stayed on the greyed button through
  left and right (down did leave it); F8 twice from Details came back to Play; while playing, down went Floors,
  the strip, the slider.
- 0.34.6, the same and more, clean: Next turn to the fight's end (Step, then Take over to its right and back), Previous
  turn to the fight's start (Back), F8 twice from Details, a floor and Next turn, and over a stretch of Play; Floors,
  slider, strip down and up while playing, Floors, strip, slider with Details; Details closed from the slider; Skip;
  a floor's chooser, its End; Backs by copy and by load (the focus stays on Back); Take over armed and called off;
  UKZK8EKNGQ67's Watch as, and its end (Back). The fight's end, its start and F8 in the game's window too. The scripts of 0.34.2 above as they were
  (in a window the co-op one, as on 0.33.6, finds nothing to focus at floor 7's rest site with its options done, and has one
  Step more than the tape).

0.35.2, 2026-12-15, the same envs: the speed row is in the details only, so while playing the order is the same as when
not: the buttons, Watch as, Floors, the strip, Attention, then with the details open the slider and As played. The focused
control's line is the panel's last, above the details. `--cairn-ui`'s `rows:keep` and `rows:same` check that no row moves
as the focus does or Play starts and stops.

0.35.6, 2026-12-15, envs `cn-pad-a`, `cn-pad-b` (v0.114.0, not through Steam): `padmode` (controller input), X as the game's
own `controller_face_button_west`, `along:ui_left:CairnCharm` and `along:ui_right:CairnCharm`, the confirm there, and
`pad:RightStick`, each from the shown and the hidden panel: 0QMW9DE588F4 floors 2, 10 and 11, UKZK8EKNGQ67 floors 5 and 4 as
both players and after a Back, and floor 11 on with the keyboard (W): clean. UKZK also with the game's window open. The
scripts of 0.34.2 and 0.34.6 clean.
