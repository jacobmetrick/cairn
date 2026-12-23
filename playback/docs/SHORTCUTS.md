# Shortcut mode (Playback 0.54.0)

A replay controlled with single keys or a controller's sticks, with the overlay shown, hidden or never shown. Off by default.
Turned on in the mod's settings on the game's Mods screen ("Shortcut mode"), or with the "Shortcut mode" button in the overlay's
Details. With it off nothing changes. The user chose the points below (2026-12-22).

| Key | Controller | Does |
|---|---|---|
| Left | Right stick left | Back |
| Right | Right stick right | Step |
| Up | Right stick up | Next turn |
| Down | Right stick down | Previous turn |
| Space | Left stick pressed | Play or pause |

Each is a press of the overlay's own button (`ReplayOverlay.Press`), so it can do what the button can at that moment and no more: a turn
key outside a fight or before its first turn does nothing. F8 shows and hides the overlay as before.

## When the keys are the replay's

- **Keyboard: only while the mouse is the input.** In keyboard-only mode the arrows move the focus, in the overlay and in the game, as
  before. During a replay with the mode on, an arrow key no longer switches from the mouse to keyboard-only mode, except with a menu open; a
  nudge of the mouse switches back.
- **They win over the game's own use** in mouse mode: Space does not peek and the arrows do not scroll the map. The peek button can still be
  clicked.
- **Controller: always.** The game uses the right stick only in the Bestiary, and the left stick's press only to peek (not possible during
  a replay in this mode). The d-pad, the left stick and A are the game's and the overlay's as before. These are actions of the game's own, so
  Steam Input passes them on, unlike the right stick's press (`FOCUS.md` 2.2).
- **Not** with a menu open (pause menu, settings, deck, a popup), with a text field in use, with Ctrl, Alt, Shift or the Windows key held, with
  the game's window behind another, after Take over, or outside a replay. Then the game gets them.
- **A key held down counts once.** A key pressed while a step runs acts as the button does then: Back and the turn keys stop Play and are made at the
  next wait, Right stops Play. A key that can do nothing is still kept from the game.
- With Take over armed, a key goes on with the replay, as its button does.

`Ui/ReplayShortcuts.cs` takes the keys in a prefix on `NControllerManager._Input`, where the game tells mouse from keys, and marks them
handled. A few nodes get an input before it (the cursor, the hand, buttons in the top bar, the developer console); the test watches what the
game's input handlers got.

## Never show the overlay

A second setting, there while the mode is on. For streams: no panel, no tape icon in the top bar, no tape on the loading screens; the
shortcuts are the only controls. F8 does nothing. So that nobody is stuck:

- The **pause menu** has Show overlay, which brings the overlay back for this replay (Take over and Details with it), above Stop.
- **One line of text** (`Ui/ReplayLine.cs`) shows for 6 seconds, then fades: at the tape's end, when the replay is stuck, stops or no longer matches the tape,
  and when it refuses a move of the player's. At a tape's end with the game over screen up, that screen says it alone.
- The pause menu says why a replay stopped, for as long as it holds.

The option can only be changed on the Mods screen, so outside a run. `config.json`: `shortcut_mode`, `never_show_overlay`.

Undo in live runs (`../../docs/design/undo-redo.md`, not built) uses Ctrl+Z and Ctrl+Y: no clash, as shortcuts take no key with Ctrl and
act only in a replay.

## Tests

`--cairn-ui` actions: `shortcut:INPUT[+INPUT…]:taken|passed[:hold][:typing]` (a key, `ctrl-KEY`, or a controller action such as `r_stick_left`; `taken`: none of
the game's handlers got it, and neither input type nor focus changed; `passed`: the game got it and the replay did not move), `inputorder` and `pausepress:NAME`.
Panel scripts `shortcuts`, `never-shown`, `shortcut-edges`, `shortcut-chinese` in sts2-envs. By hand: `UI-MANUAL-TESTS.md` AB.
