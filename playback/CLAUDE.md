# playback/: Cairn Playback for `.cairn` tapes

The new Playback (design `../docs/design/next-format.md` 11.1 and 11.3 step 3). Mod ID `CairnPlayback`, as the old one
(one env never holds both). **Built so far: open a tape, its index, seek to any room by loading its checkpoint save.**
Replaying the records after the seek (meaning-level records with checks) is the next step; then raw inputs, step back,
co-op, mods, console, the overlay and tape browser (design 11.3 steps 4–5). There is no menu entry yet: the unattended
check is the only way in.

- `src/CairnPlayback/Core/`: game-free (no Godot or game types): `PlaybackTape` (open a copy and its `.tail` sidecar
  through `src/Cairn.Tape`, the room checkpoints, `FindRoom(floor)`: the checkpoint the floor's room entry names
  (Boundary key 41), not the floor written in a map move's checkpoint, which the new Recorder writes as the floor being
  left; decode a Checkpoint: save, counters, schema),
  `SeekTargets`, `SaveFacts` (the facts a landed seek is checked against), `CheckLine` (the check file's layout).
- `src/CairnPlayback/*.cs`: the game side. `CheckpointLoad` loads a checkpoint as the game's Continue does, with
  `SavedRun` in place of `SetUpSavedSingleplayer` (no write to the player's run save) and the checkpoint's counters
  (registry 3.9 key 5); `Seek` times it and checks where it landed; `CheckRun` is `--cairn-check`; `CoverUps.cs` holds
  `SeekSpeed` (fast mode Instant, x25, uncapped while loading; the player's settings come back, `PrefsGuard`),
  `TutorialPopups` (FTUE popups count as seen while Playback drives the run) and `MenuSettle`. Ported from
  cairn-old-spgn `playback/src/CairnPlayback` at c32aeabb (`SavedRun`, `RunSetup.StartFromSave`, `FastSeek`,
  `TutorialPopups`, `BulkCheck`); read it there, never change it.
- `Cairn.Tape` is compiled in as source (`src\Cairn.Tape\Cairn.Tape.Sources.props`), never copied.
- Storage: `user://cairn-playback/` (copies of tapes in `tapes/`, results in `checks/`), as contract 2 of sts2-envs
  TESTING.md 8.1 expects. Moving to the account-scoped `mod_data\CairnPlayback\` (design 3.3, as the new Recorder does)
  needs `sts2env.ps1`'s check to read results there; not done yet.

Not handled yet, each refused or noted rather than guessed: co-op tapes (refused), Checkpoint key 6 (combat leftovers:
its inner layout is not in the registry yet; a save's own `cairn_player_combat` key is applied, as the old Playback
did), key 7 (mod state), fight-end checkpoints as seek targets (a seek lands on room entries, point 1, or a recording
start or resume, point 0).

## Build

`powershell -ExecutionPolicy Bypass -File playback\build.ps1 -GamePath <sts2-envs builds\v0.114.0> [-OutDir DIR]`
writes `DIR\CairnPlayback\` (dll, manifest with `min_game_version` set to the game copy's, LICENSE). It compiles
against the copy it is given and never installs anything; sts2-envs `tools\Build-CairnMods.ps1` calls exactly this.
The dll refuses to patch a game whose major.minor differs from the copy it was built against. Builds for v0.114 and
v0.115.

## Check and seek (headless, in a `-World cairn` env)

`--cairn-check <tape or folder[;…]>` with `--cairn-check-seek=SPEC` (floors, `last`, `all`; comma-separated; default
`all`, every room checkpoint): from the main menu, each `.cairn` is copied into `cairn-playback\tapes\`, seeked, checked
and left for the main menu, then the game quits. One line per seek in `checks\check-TIME.txt` (`clean`,
`N-divergences` when it landed on another floor, deck, relics or max HP than the checkpoint's save, `stuck` when the
room never became ready, `refused`), label `TAPE at floor N`; the seek measure in `checks\seek-TIME.tsv` (seconds and
phases: open, save, set-up, `LoadRun`, ready). With sts2-envs: `sts2env.ps1 check NAME -PlaybackArgs
'--cairn-check-seek=19'`. The seek's time runs from opening the tape to the room ready for its first decision; the first seek of a launch
starts after a 6 s settle at the main menu (`--cairn-check-settle=SECONDS`), so the game's own start-up loads are not
timed with it.

Test tapes: copies of the new Recorder's tapes (`recorder/CLAUDE.md`, "Game checks") in the git-ignored
`tapes\playback\` (the measure used its N5WQALPVD6BR and 7X40QM2N7HKV re-records). Tapes built by `src\Cairn.Tape.Check
size` from copies of an old tape and its kept room-entry saves (`src/CLAUDE.md`) seek the same. Never commit tapes or
saves.

The seek measure of `docs/MIGRATION-MEASURES.md`: `tools\migration-measures\measures.ps1 -Measure newseek` (one launch
per tape and floor, env `cn-mm-seek`), then the tables regenerate.

## T0

`powershell -ExecutionPolicy Bypass -File playback\t0.ps1` (about 10 s): builds `tools\Playback.Check` and runs its
`selftest` (synthetic tapes written through `Cairn.Tape`: index, floors, room vs fight-end checkpoints, a rollback's
superseded checkpoint, a tape in progress read with its tail, counters, refused encodings, save facts, check lines),
then `build.ps1` against every sts2-envs game build from v0.114 on (warnings are errors). `Playback.Check info
<tape>` lists a tape's room checkpoints as a seek sees them.
