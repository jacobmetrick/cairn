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

## 2. Limits in the reader (0.43.0, Recorder 1.22.4)

Format spec 6.4 has the numbers and the largest of each seen over 564 tapes; `src/Cairn.Tape/TapeLimits.cs` is the code. Past one, a tape is
refused whole, before the memory or time is spent: a file of 1.7 KB that says it unpacks to 1 GB costs no more than the 128 MiB
allowed. A tape at every limit at once would take several hundred MB for as long as it is open; that is the price of ten times
room. The writer has the same limits, so the Recorder can't make a tape that is refused.

Also there: a tape's own index is used only when it matches the records (it named records that aren't there), and undoing
records at a resume costs no more than the records, however many resumes a tape claims.

On top of the format, Playback takes at most 2,000 rooms and 10,000 saves in a tape (largest seen: 55 and 83): the floor strip and
the seeks are worked out room by room.

**No tape we have is refused**: all 564 read as before.

## 3. Import and Run History (0.43.0)

"Open from link…" (0.55.0) downloads a file and then does the same as Import; what it adds about links and sites is in
`docs/design/tape-downloads.md` 4.

- Import asks for the file's size before it reads it, then looks at the whole tape in memory (`Core/TapeVet`): the reader and its limits,
  every save in it (section 4), and all that Run History will work out from it. Only then is it copied, and what is copied
  is the bytes that were looked at. A refusal says why on the line over Import. It takes under 0.2 s for the largest tape we have.
- A stored tape that can't be read, or whose page, floors or turns can't be made, is **set aside** (`Core/SetAside`,
  `data/aside.json`): it stays where it is, and Run History doesn't try it again until the file, Playback or the game changes. The
  log names it. Importing it again gives it another try.
- A tape that breaks one row of the list no longer breaks the list.

## 4. The save, before the game loads it (0.43.0)

The game trusts its saves. Read in its code (v0.115.0), and worse than section 6.1 of the design feared: it upgrades a card as many
times as the save says, adds potion slots one by one up to the number written, makes a map grid of any size, and unpacks the
map drawings (gzip in base64) without a limit. None of these can be timed out: they never give the frame back.

- `Core/SaveCheck` (no game needed, so Import runs it too): JSON the game can read, at most 500,000 values and 20,000 in a list, up to 16 players
  told apart, up to 100 acts, a seed that is a seed, times the calendar has, drawings of at most 16 MB, and a bound on each number the game
  loops over. The largest we have: 5,384 values, a list of 97, 5 potion slots, a map 7 by 17.
- `SaveModels`, just before the run is made: every character, act, card, relic, potion and modifier must be one this game has. The
  game would put a stand-in for an unknown card; the mod build check means a real tape has none.
- The game sets **any** property of a card or relic that a save's `props` name, not only the saved ones. Those that aren't
  `[SavedProperty]` are left out, and the log says so.
- The load has 120 s. When it fails or runs out, the game goes back to the main menu and Run History, which says why (before, the panel
  stayed up over a screen with no way out).

**What remains.** A save inside all bounds can still be odd: huge HP, a counter on a relic at two billion, a place off the map. Such a load
throws and ends at the menu, or the fight looks silly. A mod's own saved number that the mod loops over can't be known here without
naming the mod: it could hang the game until it is closed. Nothing is written to the profile either way.

## 5. Text (0.43.0)

`Core/TapeText`: control, line-break, direction and other invisible characters go, and lengths are cut, wherever a tape's text reaches
Playback's labels, tooltips or log. Those labels read no markup. The game's own labels on Run History's page do, so a page drawn
from a tape has the square brackets of its texts made round, and a run's seed must look like a seed.

## 6. Mods' messages and settings, and the profile (0.43.0)

- A tape's message, action or recorded setting of a mod reaches that mod only if the tape was recorded with it at the version loaded now
  (`Mods/MatchedMods`). What a mod's handler throws is noted, and the replay goes on. As in co-op with a stranger who has the same mod,
  the mod itself must cope with what it is sent.
- `DrivenRunGuards` now also covers deleting the saved run or a profile, unlocking a timeline slot, revoking an achievement, the reload
  count, and **`replays/latest.mcr`**: the player's last fight as the game keeps it for its own bug reports, which each replayed fight wrote
  over. The test found that one.
- The progress file is not written during the unattended check either.
- The game's SteamID, cloud and leaderboard calls were looked up: in a driven run only the score, metric and stats uploads can be
  reached, and those were guarded already.

## 7. Tests

| What | Where |
|---|---|
| Each limit, just inside and past it, with time and memory; a lying index; the writer stopping | `Cairn.Tape.Check selftest` |
| Eight hostile files any reader must handle | `format/vectors/hostile-*` |
| The command gate, text, saves, vetting, set aside, 26 kinds of record 25,000 times over | `Playback.Check selftest` |
| A coverage-guided fuzzer on the reader and Playback's core | `tools/tape-fuzz`; 15 s of it in `tools\t0.ps1` |
| In the game: the forbidden command on each way in, saves that must be refused or fail cleanly, markup, and the profile compared before and after | `playback\tools\Hostile-Check.ps1` |

The game test's forbidden command is always the harmless `log`; never put one there that could reach an account, and never run
it in an environment signed in to Steam.

**Run 2026-12-16** (Playback 0.43.0, Recorder 1.22.4; v0.114.0 unless said). `Hostile-Check.ps1` OK on v0.114.0 and v0.115.0 (there with a solo tape
only: we have no co-op tape of it): the command ran on no path, 8 bad saves refused in 0.02 s each, 5 more failed back to Run History with
the reason, the profile unchanged. Replayed clean as before: 25 tapes without gameplay mods (18 with console commands, co-op ones
among them; two, three-act and three-player co-op; resumes), five with Workshop mods, four of v0.115.0. Re-recorded by 1.22.4 and
read clean: three. The fuzzer: about 2 million inputs in 25 minutes on four processes found one fault (a resume record with an
impossible time threw where the panel shows it; fixed), then a million more from what those had reached, nothing. Not tried in the game: the 120 s limit itself (no save makes the load hang without passing it), and a mod whose handler
throws.
