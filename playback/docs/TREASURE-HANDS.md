# The co-op treasure room's hands and the cursor in a replay

The user's windowed look of 2026-12-14 at UKZK8EKNGQ67 floor 6 (a Blitz chest, a rock-paper-scissors contest): the
players' hands draw over the screen and under the overlay (fine), but there was no mouse cursor, only the local
player's hand, so the overlay and the top bar were hard to reach; and with the mouse moved off the window while the
contest ran, the local hand was gone afterwards. This file says what the game does (v0.114.0 decompile; the three
types below are the same in v0.115.0), why a replay shows it so, the options, and which one was built.

## 1. What the game does

The chest's relic screen (`NTreasureRoomRelicCollection`) holds a `NHandImageCollection` with one `NHandImage` per
player, in co-op only (`Initialize` returns at once for one player).

- **The OS cursor is hidden for the whole screen.** `NHandImageCollection.UpdateHandVisibility` ends with
  `NCursorManager.SetCursorShown(localScreen != SharedRelicPicking)`, and `SetCursorShown(false)` sets
  `Input.MouseMode` to Hidden. The local screen is `SharedRelicPicking` from the collection's `AnimIn` to its `AnimOut`
  (`ScreenStateTracker.SetIsInSharedRelicPickingScreen`), unless a capstone screen, the map or an overlay screen is
  on top. Nothing else in the game calls `SetCursorShown`; `_ExitTree` shows the cursor again.
- **The local hand is the pointer.** `NHandImageCollection._Input` moves the local hand to every mouse motion
  (`SetPointingPosition(GetGlobalMousePosition())`), anywhere on the screen, the top bar included, and presses it on
  a left click. Clicks still reach the top bar and the holders: only the drawing of the cursor is hidden. So in the
  game itself a player moving to the top bar does it with the hand as cursor.
- **With a controller or the keyboard** (`IsUsingDirectionalNavigation`), focus on a relic holder points the local hand
  at it (`ProcessGuiFocus`); focus anywhere else (the top bar, any other control) sends the hand away off the screen's
  edge (`AnimateAway`), and the focused control's own highlight is all that shows where the player is.
- **Awards freeze the hands.** `BeforeRelicsAwarded` freezes every hand (`SetFrozenForRelicAwards`): mouse motion is
  ignored (`SetPointingPosition` does nothing unless the state is None) while the relics are grabbed and a contest's
  rounds are thrown. `AfterNewRelicPickingRoundStarted` (a Blitz chest's second round) unfreezes them but leaves each
  hand where it was frozen until the next mouse motion; `DefaultFocusedControl?.TryGrabFocus()` there moves a
  controller's focus to a holder.
- **A teammate's hand** follows that teammate's `PeerInputMessage`s (mouse position, mouse down, screen) through the
  `PeerInputSynchronizer`, and shows only while both players are on the relic screen.

## 2. Why a replay shows it so

- A replay runs the same screen, so the cursor is hidden and the local hand is the pointer, as in the game. But the
  hand is drawn in the room's layer, under Playback's overlay, so it disappears exactly where the user aims at the
  overlay's buttons; and during the awards and the contest it is frozen, so there is no pointer at all for those
  seconds.
- The hand gone afterwards: the local hand goes away whenever focus moves to a control that is not a holder while the
  game counts keys or a controller as the input (F8 gives the overlay the focus from the keyboard), and it comes back
  only with a mouse motion; mouse motion while frozen is dropped. A mouse that stayed off the window after the contest
  sends no motion, so the hand stayed away (or at its frozen place) until the mouse came back.
- Teammates' hands: Playback's lobby (`ReplayHostService`) has no peers and the tape has no `PeerInputMessage`s, so a
  teammate's screen stays None and its hand stays away, except where the game moves hands itself (a grab, a contest's
  throws).
- The local hand in a replay belongs to the recorded player, but it follows the viewer's mouse: what it points at says
  nothing about the run. The picks the replay makes show as the holders' vote icons (`RefreshVotes`).

## 3. Options

- **A. Show the cursor; the local hand is the recorded player's (recommended).** While a replay session drives the
  run (not after Take over), the cursor stays shown on this screen, and the local hand no longer follows the viewer's
  mouse or focus: it stays away like the teammates' hands and comes in only where the game moves it (a grab, a
  contest's throws). The viewer has the normal cursor everywhere, over the overlay and the top bar, and during the
  awards; the contest still draws every hand. Harmony patches on `NHandImageCollection` (`UpdateHandVisibility`
  and other postfixes, `_Input` and `ProcessGuiFocus` prefixes), generic, nothing recorded or replayed changes.
- **B. Show the cursor and keep the game's local hand.** The cursor is shown, and the hand still follows the mouse as
  the game does. Two pointers on the screen (the hand lags the cursor, `SmoothDamp`), and the hand still points with
  the viewer's mouse, not the run.
- **C. A, and every hand points at its player's pick.** As A, and when a replayed pick arrives (`VotesChanged`) each
  player's hand comes in and points at the holder that player picked, as the game does for a controller's focus. Shows
  who picked what with the hands as well as the vote icons; more code, and the recording never showed teammates' hands
  like that (they showed only where the teammate's mouse was).
- **D. Keep the game's behaviour, draw the hand above the overlay and let it move while frozen.** The pointer stays
  the hand; it would need the hand reparented above Playback's layers and the frozen state changed, which touches the
  contest's animation. Not recommended.

## 4. Built: A (Playback 0.31.6)

The user chose A on 2026-12-14. `src/CairnPlayback/Ui/TreasureHands.cs`, Harmony patches on `NHandImageCollection`,
active while a replay session holds the run (`ReplaySession.Current`, not ended, not taken over; the unattended check
has no session and keeps the game's behaviour):

- `_Input` and `ProcessGuiFocus` are skipped: no hand follows the viewer's mouse or focus.
- `UpdateHandVisibility` (postfix): the cursor is shown again (`NCursorManager.SetCursorShown(true)`), and every hand
  whose state is None (not frozen for the awards, not grabbing) is sent away (`AnimateAway`). It runs after each input
  state change, so it also undoes `OnInputStateChanged`'s pointing of the local hand at the synced mouse position.
- `AnimateHandsIn` and `AfterNewRelicPickingRoundStarted` (postfixes): the same sending away, as the screen opens and as
  a Blitz chest's second round starts (the game leaves the hands at their frozen places there).
- The awards are the game's: `BeforeRelicsAwarded` freezes every hand at its place round the middle, so all hands come
  in for the grabs and the contest's throws, and go away again with the next round or the screen's end.

Take over is single player only, so in co-op the "not taken over" condition never applies yet; were it to, the game's
own behaviour comes back from the next input state change.

Headless proof and the manual cases: `UI-MANUAL-TESTS.md` O. The user's look at it and its two fixes (0.32.2): section 5.

## 5. The user's windowed look at 0.31.6 (Playback 0.32.2)

The user's look of 2026-12-14 (UKZK8EKNGQ67 floor 6, then Playback 0.32.1) found two things, both fixed in 0.32.2:

- **A pick's relic took the focus from the overlay** in keyboard mode. With a controller or the keyboard the game puts
  the focus on the local player's relic holder as the chest opens (`NTreasureRoom.OpenChest`) and as each later round
  starts (`NTreasureRoomRelicCollection.AnimateRelicAwards`, after `AfterNewRelicPickingRoundStarted`), both through
  `NodeUtil.TryGrabFocus`. In a replay those come with the run's steps, so the viewer's place in the overlay was lost
  at each. `Ui/TreasureFocus.cs`: while a replay session holds the run and the overlay has the focus, a
  `TryGrabFocus` for a control inside the treasure room is not made (logged "The chest's focus grab for … left out").
  Elsewhere (other rooms, the pause menu, the overlay without the focus) the game's grabs are untouched. Other rooms
  grab the focus the same way (the combat hand, events); 0.33.4 covers them all with one guard, `Ui/GameFocus.cs`, which
  replaces `TreasureFocus` (`FOCUS.md`).
- **The hands stayed on the screen after the last relics were taken.** The awards freeze every hand at its place round
  the middle; after the last round the game sends away only the hands it holds shown (`UpdateHandVisibility`, as the
  local screen leaves the relic screen), and in a replay none is shown (section 4 sent them away while picking), so
  they stayed frozen there over the room. A postfix on `NTreasureRoomRelicCollection.AnimOut` (the relic screen
  closing) sends every hand away, frozen or not.

Headless proof (`UI-MANUAL-TESTS.md` O): the focus stays on the overlay through the chest's opening and the second
round (both grabs logged as left out), and every hand is off the screen after the last award. With the `AnimOut`
postfix disabled, `handsgone` fails ("2 hand(s) still on the screen", both frozen at their award places), as the user
saw.

## 6. The chest opens before its first pick (Playback 0.34.3)

The user's look at 0.33.3 (UKZK8EKNGQ67 floor 6): nothing happened at the first Step, and when the chest first showed, the
Ironclad had already picked Art of War. The tape has no record of the recording player opening their own chest, so the
replay opened it inside that player's first pick; a teammate's pick did not open it at all, and their
`TreasureChestOpenedMessage` (#470) is a decision that shows nothing on the watched player's screen. In the second round
the replay waited while the first round's awards still ran, with the relics not set out yet.

Now the replay, before it waits at any relic pick (the watched player's or a teammate's), opens the watched player's
chest and lets the last round's awards finish (`ReplayController.OfferTreasureBeforeWaitAsync`). The wait shows the
relics on offer and only the picks made before; Step makes the pick. It is the idea of a map vote that waits with the map
open and a card pick with its cards up. In UKZK8EKNGQ67 the Step at #470 opens the chest as either seat: the watched
player's own message as player 2, the wait at the next pick as player 1. Step after a round's last pick now takes as long
as the awards (about 6 s with a contest) before the replay waits again; before, the next Step took that time.

0.35.0 (the user's walkthrough of 2026-12-15): where the pick is the room's first decision (single player; nobody's
opened chest comes before it), the replay waits with the chest closed first, and a Step opens it
(`Replay/OptionsStop.cs`). In co-op the Step at the teammate's opened chest still does.

On the way to a Back's or a seek's target, and in the unattended check, the pick's own step opens the chest as before. A
treasure room has no room copy, so every Back into or inside it is a load, and the chest's state needs nothing put back.

The player's own click on a relic is now always refused: within 1.5 s of a step it passed for the replay's own move, and
its vote showed although the pick was never queued (`ReplayInputGuard.BeforeRelicPick`; only a skip goes that way in a
replay).
