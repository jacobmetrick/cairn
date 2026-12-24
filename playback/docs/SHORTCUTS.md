# Shortcuts in a replay (Playback 0.54.0, always on since 0.56.0)

A replay controlled with single keys or a controller's sticks, with the overlay shown, hidden or never shown. They are on
in every replay, and end with it: once a taken-over run is the player's (their first own move), every key is the game's again. 0.54.0
had them as a mode, off by default; the user made them always on after trying them (2026-12-24, 0.56.0). The other points are the user's of 2026-12-22.

| Key | Controller | Does |
|---|---|---|
| Left | Right stick left | Back |
| Right | Right stick right | Step |
| Up | Right stick up | Next turn |
| Down | Right stick down | Previous turn |
| Space | Left stick pressed | Play or pause |

Each is a press of the overlay's own button (`ReplayOverlay.Press`), so it can do what the button can at that moment and no more: a turn
key outside a fight or before its first turn does nothing. F8 shows and hides the overlay as before.

The buttons' tooltips, and the focused control's line in the overlay, end with the shortcuts in parentheses, those that work with the input in
use: key and stick with the mouse, the stick alone with a controller, none in keyboard-only mode (`ReplayShortcuts.Tip`).

## When the keys are the replay's

- **Keyboard: only while the mouse is the input.** In keyboard-only mode the arrows move the focus, in the overlay and in the game, as
  before. During a replay an arrow key no longer switches from the mouse to keyboard-only mode, except with a menu open; a
  nudge of the mouse switches back.
- **They win over the game's own use** in mouse mode: Space does not peek and the arrows do not scroll the map. The peek button can still be
  clicked.
- **Controller: always.** The game uses the right stick only in the Bestiary, and the left stick's press only to peek (not possible during
  a replay). The d-pad, the left stick and A are the game's and the overlay's as before. These are actions of the game's own, so
  Steam Input passes them on, unlike the right stick's press (`FOCUS.md` 2.2).
- **Not** with a menu open (pause menu, settings, deck, a popup), with a text field in use, with Ctrl, Alt, Shift or the Windows key held, with
  the game's window behind another, after Take over, or outside a replay. Then the game gets them.
- **A key held down counts once.** A key pressed while a step runs acts as the button does then: Back and the turn keys stop Play and are made at the
  next wait, Right stops Play. A key that can do nothing is still kept from the game.
- With Take over armed, a key goes on with the replay, as its button does.

`Ui/ReplayShortcuts.cs` takes the keys in a prefix on `NControllerManager._Input`, where the game tells mouse from keys, and marks them
handled. A few nodes get an input before it (the cursor, the hand, buttons in the top bar, the developer console); the test watches what the
game's input handlers got.

## Start with the overlay hidden

A setting on the Mods screen. For streams: a replay starts with no panel, no tape icon in the top bar and no tape on the loading screens; the
shortcuts control it. F8 (or a controller's right stick pressed in) shows the panel and the icon, and dismissing the panel, by F8 or the icon, takes both
away again (0.57.0, the user's ask; F8 did nothing before). So that nobody is stuck:

- The **pause menu** has Show overlay, which does as F8 does (Take over and Details with it), above Stop.
- **One line of text** (`Ui/ReplayLine.cs`) shows for 6 seconds, then fades: at the tape's end, when the replay is stuck, stops or no longer matches the tape,
  and when it refuses a move of the player's. At a tape's end with the game over screen up, that screen says it alone.
- The pause menu says why a replay stopped, for as long as it holds.

Called "Never show the overlay" until 0.57.1. The option can only be changed on the Mods screen, so outside a run. `config.json`: `never_show_overlay`.

Undo in live runs (`../../docs/design/undo-redo.md`, not built) uses Ctrl+Z and Ctrl+Y: no clash, as shortcuts take no key with Ctrl and
act only in a replay.

## Tests

`--cairn-ui` actions: `shortcut:INPUT[+INPUT…]:taken|passed[:hold][:typing]` (a key, `ctrl-KEY`, or a controller action such as `r_stick_left`; `taken`: none of
the game's handlers got it, and neither input type nor focus changed; `passed`: the game got it and the replay did not move), `inputorder` and `pausepress:NAME`.
Panel scripts `shortcuts`, `never-shown`, `shortcut-edges`, `shortcut-chinese` in sts2-envs. By hand: `UI-MANUAL-TESTS.md` AB.
