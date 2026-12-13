# Migration measures

The four measures of design section 12.1 (tape size, seek to a room, replay coverage, Back time), old world against
new, in [`docs/MIGRATION-MEASURES.md`](../../docs/MIGRATION-MEASURES.md), with the scenario inventory of 12.2 in
[`docs/SCENARIO-INVENTORY.md`](../../docs/SCENARIO-INVENTORY.md). One command regenerates every generated table:

```powershell
powershell -ExecutionPolicy Bypass -File tools\migration-measures\measures.ps1
```

`-Check` changes nothing and exits 1 when a doc no longer matches its data (the `tools` T0 runs it). Python runs
through uv, as in sts2-envs.

## What is generated, from what

| Doc block (`<!-- generated: NAME -->`) | Made by `tables.py` from |
|---|---|
| MIGRATION-MEASURES `SIZE_TABLE` (old tapes over the whole inventory) | `docs/scenario-inventory.tsv` (`bytes`, `dumps`, `floor`) |
| MIGRATION-MEASURES `SEEK_TABLE` | `docs/measures/old-seek.tsv`; new column: `new-seek.tsv` |
| MIGRATION-MEASURES `COVERAGE_TABLE` | `docs/scenario-inventory.tsv` (`old_replay`, `kinds`); new column: `new-replay.tsv` |
| MIGRATION-MEASURES `BACK_TABLE`, `BACK_LOADS` | `docs/measures/old-back.tsv`, `old-back-loads.tsv`; new column: `new-back.tsv` |
| SCENARIO-INVENTORY `ROUTES_TABLE`, `INV_COVERAGE_TABLE`, `NOT_CLEAN_TABLE` | `docs/scenario-inventory.tsv` |

Everything outside the blocks is written by hand, including the per-scenario size table and the `Cairn.Tape` writer
table (one-off measurements with their own dates). In `NOT_CLEAN_TABLE` the "Why" cell of a tape already listed is
kept as written (several say more than the regression manifest); a new tape's cell comes from sts2-envs
`regression/manifest.json`.

## The new world's columns

Each new column reads `—` until its file exists in `docs/measures/` (tab-separated, a header line):

| File | Columns | Fills |
|---|---|---|
| `new-seek.tsv` | `tape` (seed first), `floor` (19, 30, 46 or `last`), `seconds` | "New: checkpoint (cold)" per scenario and its median |
| `new-replay.tsv` | `sha256` (the inventory's, of the old tape the `.cairn` was re-recorded from), `result` (`clean …`, `taken-over …` or anything else); also `tape`, `checksums`, `from_19`, `from_30`, `from_46` (replays from seeks) | "New: replayed clean" per build |
| `new-back.tsv` | `path` (a row label of `tables.py` `BACK_PATHS`, or `all` / `loads`: how many Backs, how many loaded a checkpoint), `n`, `median_ms`, `p90_ms`, `max_ms` | "New" per Back path (engine rows stay `n/a`) and the new sentence under the table |

`new-seek.tsv` is made by `measures.ps1 -Measure newseek [-NewTapes DIR] [-NewMods DIR]`: it builds the new Playback
from this checkout (`playback\build.ps1` against sts2-envs `builds\v0.114.0`, unless `-NewMods` names a build), then
`run-new-seek.ps1` seeks every `.cairn` in `-NewTapes` (default `tapes\playback`, made as `playback/CLAUDE.md` says) to
floors 19, 30, 46 and the last room in a `-World cairn` env (`cn-mm-seek`), **one launch per seek** (each from a cold
start: the game launched, a 6 s settle at its main menu, then the seek), and `parse_new_seek.py` reads the check's `seek-*.tsv` files into
`docs/measures/new-seek.tsv`. A seek that is not clean is left out and fails the command.

`new-replay.tsv` is made by `measures.ps1 -Measure newreplay [-NewTapes DIR] [-NewMods DIR]`: the same build, then
`run-new-replay.ps1` in env `cn-mm-replay` (two launches: every tape replayed from its start, then each from seeks at
floors 19, 30 and 46), and `parse_new_replay.py` maps each tape to its inventory row by seed (route A) and fails the
command when a replay is not clean.

`new-replay.tsv` also has a `divergence` column (the first divergence from the start, or of the first seek not clean),
and when `-NewTapes` holds a `rerecord-map.tsv` the parser maps each `.cairn` by it instead of by seed (several
route-A tapes share a seed). `-KeepGoing` regenerates the tables even when a replay is not clean (the command still
exits 1). `-NoSeek` replays each tape from its start only (no `from_` columns; how the reference set for sts2-envs'
`solomon-cairn` is replayed, whose seeks must then be clean). With the map's `workshop` column, the tapes of each Workshop mod set replay in an env of their own
(`cn-mm-replay-w1..`, the kept mods installed by `run-new-replay.ps1 -Workshop`), the rest in `cn-mm-replay`; a tape
refused before any replay is read from the check file. A co-op run's other seats (the map's rows with `primary` 0, in
`-NewTapes\extra`) replay too, so a co-op run's `result` and seek cells are every seat's, the recorded seat first,
joined by `; ` (as the old check's column), and the tables count it clean only when every seat is. `-Prefix` names
the envs (`cn-PREFIX-replay...`) when another session uses `cn-mm-replay`.

### The route-A re-record, in one command

```powershell
powershell -ExecutionPolicy Bypass -File tools\migration-measures\rerecord-route-a.ps1 [-Parallel 3] [-Only SEEDS] [-SkipRecord] [-SkipReplay]
```

Rebuilds the new Recorder from this checkout (or `-RecorderMods`), then re-records every route-A tape of the inventory
by dual run: `route_a.py plan` finds each old tape in the main checkout's git-ignored `tapes\` (by name, checked by
sha256) and groups them into envs (`cn-rra-p1..`: tapes without mods over `-Parallel` envs; `cn-rra-m1..`: one per
Workshop mod set, the kept mods from sts2-envs `mod-builds\workshop`), and `rerecord-env.ps1` makes each env afresh
(`-World dual`, lean, the old Playback 0.9.115 from `mod-builds\loader-l865-p0.9.115-v0.114.0`) and runs one headless,
muted check launch per tape, noting the `.cairn` it adds (a tape whose sts2-envs regression manifest entry has `mod_configs`, such as D666EULNXUTP's Act Toggler 2 settings, gets those files in the profile's `mod_configs` folder for its launch only; `-OldMods` picks another old Playback build for every tape; without it, the seeds in the script's `$oldModsBySeed` get their own env with the build named there: D206P7HKQDH4 uses 0.9.120, sts2-envs `mod-builds\cn-last6-p0.9.120-v0.114.0`, which hands a mod's net messages through a game `NetMessageBus` so the new Recorder sees them, so a full re-record no longer needs a second pass for it). The tapes land in `tapes\playback\` (a co-op tape's other seats
in `tapes\playback\extra\`) with `rerecord-map.tsv` (source tape, `.cairn`, size, the old Playback's result). Then
`route_a.py rerecord` writes `docs/measures/new-rerecord.tsv` (sizes: `NEW_SIZE_TABLE`), `measures.ps1 -Measure newreplay
-KeepGoing` replays them all, and the tables regenerate, `docs/NEW-WORLD-GAPS.md` with them (`GAPS_TABLE`: causes
ranked by the tapes they stop first; `GAPS_TAPES`: each tape not clean, its first divergence and cause).
`old_resume_reloads.py` writes `docs/measures/old-resume-reloads.tsv` from the dual envs' old Playback logs: the old
tapes it reloaded at a resume ("ID counters reset for the resume"), where the `.cairn`'s counters restart with no
marker. The gap list counts those as having a resume (a Spire Codex journal's save and quit is not in the inventory's
session count). `-Only`
re-records some tapes and keeps the rest of the map. `-Prefix` names the dual envs (default `cn-rra`), `-ReplayPrefix`
the new Playback's replay envs (`cn-PREFIX-replay...`, default `mm`) and `-Out` the tapes' folder, so a session can
run its own re-record beside another's. With Cairn Recorder 1.3.0 the old Playback's reload at a resume is on the
tape (a Session in place, format spec 5.6), and the new Playback resets there. Rerun the whole command after a
Recorder or Playback change.

`new-back.tsv` is made by `measures.ps1 -Measure newback [-NewTapes DIR] [-NewMods DIR] [-KeepGoing]`: `run-new-back.ps1`
runs each row of `new-back-cases.tsv` as one headless check launch (the row's tape, the first `.cairn` of its seed in
`-NewTapes`, else `tapes\playback`, else `tapes\rra`, replayed from its start with `--cairn-check-back=SPEC`, then on to
its end; `playback/CLAUDE.md` "Back"), solo rows one after another in env `cn-PREFIX-back` and co-op rows in
`cn-PREFIX-back-coop` (checked, not timed: a co-op replay's teammate messages are slow), and every case must be clean.
`parse_new_back.py` reads every `back-*.tsv` of the solo env: one row per Back, timed from the request to the game idle
at the target, grouped into the table's paths (a load into the room before counts in its own row and in the old world's
"landing without a fight" or "into a fight" row). A change that makes a measure worse says so in its commit message
(`CLAUDE.md`, "Migration measures").

## Remaking the old baseline

The old column is a fixed baseline (2026-12-11); remaking it is rarely needed. It takes the old mods, the git-ignored
tapes and hours of headless runs in sts2-envs envs, one env per measurement:

1. Build the old mods from the frozen old repository without touching it: `git -C ..\cairn-old-spgn archive c32aeabb`
   into a scratch folder; there build the engine (`cargo`, `cairn-sim`, profile pyext, crt-static) and run
   `playback\build.ps1` and `recorder\build.ps1` against sts2-envs `builds\v0.114.0`; collect `CairnPlayback`,
   `CairnRecorder` and sts2-envs `mod-builds`' `SpireCodex` into one folder (`-OldMods`). `spgn-info` from the same copy,
   with one line printing the count of checksum records with dumps (`Dumps N`), is the `-SpgnInfo` for the inventory.
2. Copy the tapes into this repository's `tapes/` (git-ignored) as SCENARIO-INVENTORY.md "How it was made" lists.
3. `measures.ps1 -Measure seek,back,extra -OldMods DIR` runs `run-seek.ps1` (env `mm-seek`), `run-back.ps1`
   (`mm-back-step`, `mm-back-cases`, `mm-back-more`: the old sweeps) and `run-extra.ps1` (`mm-extra`, `mm-extra-hex`,
   `mm-extra-aa`, with kept Workshop mods), then parses them into `docs/measures` (`parse_seek.py`, `parse_back.py`).
   An env that exists is reused; remove it first (`sts2env.ps1 remove`) to measure afresh.
4. `measures.ps1 -Inventory -SpgnInfo EXE -SolomonReplays MD` rebuilds `docs/scenario-inventory.tsv` (`inventory.py`).
   `-SolomonReplays` is the replay table of the old lane's last full run,
   `gh run view 48712105161 --repo jacobmetrick/sts2-envs --log` (225 rows), saved as a file.

Then the command regenerates the tables as usual. Review the diff: the prose around the tables quotes some numbers.
