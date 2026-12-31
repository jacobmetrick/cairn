# The door for Cairn's other mods (`TapeDoor`)

Cairn History shows which runs have a tape and plays them, but knows nothing of tapes itself: it asks Cairn Playback through one public class, `CairnPlayback.TapeDoor` (0.61.0).

- **Found by name,** when it is needed, so neither mod needs the other and the load order doesn't matter: the assembly `CairnPlayback`, the type `CairnPlayback.TapeDoor`, its `Version`. No such type: a Playback before 0.61.0. 0: this Playback doesn't run on this game.
- **Only types every mod has:** text, numbers, `Func`, `Action` and Godot's `Node`. Lists are JSON; the code says what is in them.
- **Released mods call it.** Never change a name, a type or a meaning. Add, and raise `Version`. A reader must take an entry it doesn't know for nothing.
- **On the game's thread,** except where it says otherwise.
- **What it says to the player** is in the player's language.

| Call | What for |
|---|---|
| `Runs()` | All runs with a tape, matched with the game's run files as in Run History. Lists the tapes again |
| `RunsLater(done)` | The same, with the tapes read in the background, so that the game doesn't stand still |
| `RunFile(run)` | What the game's run file of a run without one would say |
| `Seat(run, players, player)` | The tape for one of a run's players, whom to watch it as, and why it can't be played |
| `Show(run, players)` | A page shows the run: the game's names for its players come from the tape and the Recorder's note of them. `null` when it is closed |
| `Floors(tape)` | From where it can be played: points and turns, as in Run History's own chooser |
| `Play(tape, floor, point, turn, watch, back)` | Plays it. `back` is called when the replay has ended and the compendium is open again |
| `Import(page, done)`, `OpenLink(page, done)` | The two ways to bring in a tape, over the page that asks |
| `ShowFile(tape)` | Its file in the system's file manager, or its folder's path in the clipboard |

A tape's name in these calls is its location (`TapeFiles`): it holds no user name or account ID, and only this Playback reads it.

**The way back after a replay** that was started on Run History itself pushes that page directly and no longer presses the compendium's button, as another mod's page may be behind the button.

Tried with `--cairn-ui` through Cairn History (`../../history/CLAUDE.md`): `import:PATH` also works while a page of another mod waits for a tape.
