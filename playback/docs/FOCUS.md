# The overlay's keyboard focus and the game's focus grabs (Playback 0.33.4)

With a controller or in keyboard mode (an arrow key pressed) F8 gives the overlay the focus, so a replay can be driven
with the keys. The game moves the focus to its own controls as its screens change. In a replay those moves are the
run's, not the viewer's, and each took the viewer out of the overlay. 0.32.2 fixed the treasure room alone
(`TREASURE-HANDS.md` section 5); 0.33.4 has one guard for all of them, `src/CairnPlayback/Ui/GameFocus.cs`.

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

While a replay session holds the run and the overlay holds the focus:

- a `TryGrabFocus` is left out (logged: "The game's focus grab for … left out");
- a focus that was dropped comes back on the next frame, to the overlay's control that had it (Play when that is gone).

The game's behaviour is untouched when the overlay does not hold the focus, with the mouse, at the tape's end, after Take
over, after Stop, and in the unattended check (no session).

The viewer's own way to the game stays. For 10 frames after one of their game keys (`NHotkeyManager.Dispatch`: the
potions, the deck) a grab goes through, and so does one inside the capstone screens (the pause menu) or the game's
popups; the overlay then no longer holds the focus, and F8 gives it back. The confirm key does not count: its release
after a press on the overlay's focused button reaches the game too, where the chest, the merchant and the ping button
are bound to it.

Two ways back to the game's screen were fixed with it:

- F8 hiding a focused overlay gives the focus to the game's screen. Meant since 0.12.0 but it never did: hiding the
  panel drops its focus at once, and the code asked after hiding, so nothing had the focus until the game's next grab.
- Take over by a game key with the focus still on the overlay gives it to the game's screen as the overlay goes.

Limit: a mod's screen that calls Godot's `GrabFocus` itself, not the game's helper, still takes the focus.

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
- Still the game's: `key:W` (potions), `key:Q` (deck) and `pause` from a focused overlay, F8 hiding it, Take over by a
  card and by End Turn. Step pressed by the confirm action (`press`) keeps the focus.

Not proven headless: the map key (Tab opens no map in that harness, on 0.33.3 either), a real controller, a window. The
manual cases: `UI-MANUAL-TESTS.md` S.
