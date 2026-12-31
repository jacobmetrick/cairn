# The door for Cairn's other mods (`SyncDoor`)

Cairn History shows the runs of all of a player's computers, but knows no server and has no network code: it asks Cairn Sync through one public class, `CairnSync.SyncDoor` (0.2.0).

- **Found by name,** when it is needed, so neither mod needs the other and the load order doesn't matter: the assembly `CairnSync`, the type `CairnSync.SyncDoor`, its `Version`. No such type: a Cairn Sync before 0.2.0. 0: this one doesn't run on this game.
- **Only types every mod has:** text, bytes, `Func` and `Action`. Lists are JSON; the code says what is in them.
- **Released mods call it.** Never change a name, a type or a meaning. Add, and raise `Version`. A reader must take an entry it doesn't know for nothing.
- **It never gives out** a token, the server's address or the user's name. A public link is the one address it returns, and only when the player asked for one.
- **What it says to the player** is in the player's language.

| Call | Thread | What for |
|---|---|---|
| `Runs(profile)` | any | All runs the server has of the profile's user. `null`: not connected |
| `RunFile(profile, run)` | any | The game's run file of a run that this computer's game doesn't have |
| `Look()` | any | Asks the server for what is new, and sends new stars and notes. Returns at once |
| `Agree(profile, taken)` | any | Cairn History took over these stars and notes |
| `Fetch(profile, run, done)` | game's | Copies a run's tapes, for those that aren't among the newest |
| `Link(profile, run, tape, done)`, `LinkOf(…)`, `EndLinks(…)` | game's | A public link to a tape: made or found, only found, withdrawn |
| `Listen(changed)`, `Unlisten(changed)` | game's | Told, twice a second at the most, when `Runs` says something new |

**Stars and notes.** Each mod writes only its own storage. Cairn History keeps them in `marks.json`, which Cairn Sync reads; Cairn Sync keeps what the server says, and what both sides last agreed on.
`RunMarks.Merge` (`../../src/Cairn.Mods/RunMarks.cs`), which both mods run, decides from these three: whichever side changed wins, and if both notes changed, both texts are kept. What is new here Cairn Sync sends;
what is new on the server Cairn History writes to its file and then says so with `Agree`. A missing `marks.json` is a new installation, not a player who took everything back.

**In the game's Run History** Cairn Sync lists a run of another computer as `cairnsync:<start>_<run>`, with the `run` of `Runs()` (`HistoryList`). Cairn History opens the page at a run by the end of that name. A run that is there already isn't added, so it knows the names `<start>.run` (the game) and `cairn:<start>_<seed>` (Cairn Playback).
