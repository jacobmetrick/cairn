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
| `new-back.tsv` | `case` (an old case name from `old-back.tsv`, for the same path), `n`, `median_ms`, `p90_ms`, `max_ms` | "New" per Back path (engine rows stay `n/a`) |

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

Whoever lands the new Playback's Back measurement writes its file (a parser beside the old ones, run
from `measures.ps1`) and reruns the command; a change that makes a measure worse says so in its commit message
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
