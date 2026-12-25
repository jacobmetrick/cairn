# A name in a tape

**Built 2026-12-24 in Cairn Recorder 1.29.0 and Cairn Playback 0.59.0.** The user asked whether a tape can show who played it, and chose the
simplest of three ways: a name the player types (the others: a random ID, a signed tape; section 7). The format is in `../../format/spec.md` 5.16.

## 1. What the player sees

- **Recorder, Mods screen:** a text box "Name in my tapes", empty. The line under it says what tapes will hold as it is typed. Never filled
  in from Steam or anywhere else. Empty: tapes are as they were before.
- **Playback, Run History:** a line between the run's quote and its floors: *Played by "Ann" (the name they typed).* A run that was taken over names both:
  *From floor 12 on, played by "Bob" (the name they typed).* In co-op: *Player 1 goes by "Ann" (the name they typed).*
- **Playback, in a replay:** the same as one line in the overlay, for the part being replayed.
- A tape without a name has no such line anywhere.

It is always worded as a claim: anyone can type any name, and nobody checks it.

## 2. The format

| Key | Holds |
|---|---|
| Header 147 | The name of the player whose machine recorded the tape (their seat is header key 142) |
| Key 121 (branch), key 8 | The name of the player who took the replay over, for what they played |
| Key 121, key 9 | Earlier hand-offs, when a branch is itself taken over |

- **Format version 0.1, no capability flag.** Flags exist so that an older reader can say it does not know something that matters to the replay. A name does not:
  a reader that skips the keys replays the tape correctly. A flag would only put a note in older Playbacks' logs. The spec (5.10) names this exception.
- **Released Playbacks open such tapes:** unknown header keys are skipped (spec 6.3). Section 8 has the test.

## 3. When the name is read

| Moment | What happens |
|---|---|
| A tape is started | The setting as it is then. The header is written once |
| Save and quit, then Continue | The tape goes on with the name it has, whatever the setting is by now |
| The setting changed during a run | From the next tape on |
| A replay taken over ("Record a taken-over run") | The new player's setting names their part; the original part keeps the original name, or none |
| Playback replays a tape and it is re-recorded (a test setting) | No name: the viewer did not play it |

So one tape never holds two names for one stretch of play, and a name cannot be put on a run after the fact or taken out of it. The box says so.

## 4. The name is a stranger's text

`Cairn.Tape.PlayerName.Clean` runs **on writing and again on reading**, so a file made by hand gets the same treatment:

- one line, at most 32 characters; line breaks, tabs and odd spaces are one space;
- no control characters, direction overrides, zero-width or invisible letters; at most three combining marks in a row;
- `[` and `]` become round, so it can never be the game's markup. It is also only put in plain labels and tooltips. Through the co-op name lookup
  it reaches the game's own labels, which escape names, as for Steam names.

**Steam IDs.** A name shaped like a Steam ID, in any written form or with signs between the digits, or a bare number of eight digits or more, is refused: the box says
why, and nothing is saved. The Recorder also looks for the player's own IDs and folder. The last check before each write (spec 5.14) is unchanged and covers the
header; as the name has been through the same search first, it can never be what stops a recording. The name and the reason are never logged together: the
log says only that there is one, or that one was refused.

## 5. Co-op

Each Recorder writes its own player's name alone. What a seat is called in a replay and on a tape-only page, first match wins:

1. the name this computer knows: the run's `.run` with Steam's name, then the Recorder's local cache (as before);
2. the name typed for that seat's **own** tape: the tape shown, or another seat's tape of the same run in Run History;
3. "Player N".

A known name wins because it comes from the viewer's own game. The typed one is not lost: the "goes by" line says it too. When two seats have the same typed name, or one
is typed like another seat's known name or like "Player 1", the seat's number stands beside it. Tapes from before player stand-ins offer no names by seat.

A co-op tape's part after a take-over has no seat name: the player who took over sits in the seat, so the line says it from the floor on, and the label stays the original player's.

## 6. Typing

The box is the game's own text field (`NMegaLineEdit`):

- **Controller:** the select button starts the typing and opens Steam's keyboard where there is one; the cancel button ends the typing, not the screen. The boxes
  of "Open from link…" are windows of their own and need `BoxInput`; this one sits on the game's screen and does not.
- **Chinese input:** the text is never changed while it is typed, as that breaks an input method's composing. It is cleaned when the typing ends (Enter, focus
  lost, the screen left).

## 7. Left for later

- **A random player ID:** a header key of its own. It would let viewers tell that two tapes are from one player without a name, and so also link a player's tapes to each other.
- **Signed tapes** (the user's thought, 2026-12-24: as git commits are signed). It fits as an opt-in on top of the name:
  - *What it proves:* the same key made these tapes, and the file has not changed since. *What it does not:* who the person is, that the name is theirs, or that the
    run was played fairly, as the key sits on the player's own computer.
  - *How:* a key pair in the Recorder's storage, made when the player turns it on; a signature over the contents and the name, written as the tape is closed; the public
    key beside it. .NET's own cryptography does it, so the Workshop rules allow it. A branch would carry the original's signature for the copied part only if that part is
    kept byte for byte, which the format's layout has to be checked for.
  - *Costs:* a key links all of a player's tapes; it can be lost, or must be moved to a second computer; a tape that was cut short by a crash has no signature.
  - *When:* once there is a place that shows other people's tapes and a viewer has a reason to ask "is this the same Ann?". Today tapes go from hand to hand.

Both are new keys beside 147. Nothing here has to change for them, and a reader must not treat 147 as an identity in the meantime.

## 8. Proof

2026-12-24, with Recorder 1.29.0 and Playback 0.59.0 on v0.111.1, v0.114.0 and v0.115.0, each the same:

- **New runs played by scripts in real games:** a co-op run with a name in each Recorder, a single-player run with a name and one without. Each tape holds its own player's name
  or none; all replay clean, the co-op ones as each player.
- **Take-overs:** a named tape by another name, a tape without a name by a named player, a named tape by a player without one. The branches name each part and replay clean.
- **On the screen** (`--cairn-ui`): the line in Run History and in the overlay for each of these tapes, the overlay's changing at the hand-off; the names on the co-op seats, with
  both tapes and with one; nothing for the run without a name and for an old tape; the same in Chinese.
- **The box:** typed in, ended with Enter and with the game's cancel, Chinese characters, markup, a made-up Steam ID (refused), another mod selected and back, both languages.
- **Released Playbacks** (0.53.6 and 0.58.0, on v0.115.0) open and replay the named tapes, a branch with two names among them.
- **Hostile names:** the format's vector `player-names-hostile`, the self-tests of `Cairn.Tape`, Playback and the Recorder, and the fuzz target.

Not tried: a real controller with Steam's keyboard, a real Chinese input method, a name changed between a save and quit and the Continue (the header is written once), a real friend's tape. Steps:
`../../playback/docs/UI-MANUAL-TESTS.md` AE. With the game in English, a name in a script the game's font lacks is drawn with a font borrowed from the system, which a Linux machine may not have.
