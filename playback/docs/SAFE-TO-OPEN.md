# Opening a stranger's tape

Import lets a player open a tape from anyone, so Playback treats every tape as made by someone who wants to do harm.
This is phase 0 of [`docs/design/reports-and-sharing.md`](../../docs/design/reports-and-sharing.md) (6.1, 6.2, 6.4): what is
guarded, how, what it costs and how it is tested.

## 1. Console commands (0.42.0)

**The gap, seen in the game** (0.41.0, v0.114.0, 2026-12-16): a tape's harmless, not networked `log Generic VeryDebug` ran,
from a co-op action and from an action inside a teammate's recorded network message. The game's
`DevConsole.ProcessNetCommand` runs whatever line it is given.

**Now** (`Core/RunCommands.cs`, `Replay/ConsoleGate.cs`) a tape's command runs only when all of these hold. What the tape says
about the command (kind 15 key 6) is never asked.

1. Its name is on a fixed list: the game's 25 networked commands, the same in v0.114 and v0.115. Each was read: they change the run and
   make no profile, file or Steam call of their own.
2. The running game's console has it, the game itself declares it (its class is in the game's assembly), and its own
   `IsNetworked` is true.
3. The line is at most 300 characters.

Asked in three places: before a console record is run, before a co-op action is queued, and, behind both, in a Harmony prefix on
`ProcessNetCommand` while Playback holds the run. The last one catches every other way in, such as an action inside a
network message. Anything else is logged, counted as a divergence (the tape says it changed the run; a command the recording's game
refused too is only a note) and passed over, and the replay goes on.

**What it costs.** A loaded mod's networked command never runs, in a replay and, in a co-op run taken over, when the player types
it. Nothing in the game says what such a command touches, so running it for a stranger's tape can't be made safe without naming
mods. A tape whose player used one goes on without it and will most likely part from the recording there. None of our 564 tapes has
one. A new game build's new networked command does not run until it is read and added to the list.

**Test**: `Playback.Check hostile <tape> <dir>` makes copies of a tape with the command put in on each path (a console record, the
local player's action, a teammate's, one inside a message); replay them in a `cairn` env. Each must say `was not run` and the game's
log must hold no `DevConsole: log`.
