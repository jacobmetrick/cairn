# tools/

Tools outside the mods (they may use anything; the Workshop rules bind only the mods).

- `check-touched.ps1`: the repository's T0 runner (root `CLAUDE.md`).
- `cairn-tool/`: the CLI to inspect tapes (`info`, `dump`, `verify`; its `README.md`), on `src/Cairn.Tape` as source.
- `migration-measures/`: the one command behind `docs/MIGRATION-MEASURES.md` and the generated tables of
  `docs/SCENARIO-INVENTORY.md` (its `README.md`). Python through uv.
- `binding-check/`: whether a built mod fits every game version it is for, without starting the game (its `CLAUDE.md`).
- `tape-fuzz/`: the coverage-guided fuzzer of the tape reader and Playback's game-free core (its `README.md`).
- `measure-compression/`: the compression study behind design section 7.2 (results kept beside it).

## T0

`tools\t0.ps1` (about 10 s warm): every `migration-measures` script parses (PowerShell and Python),
`measures.ps1 -Check` finds both docs matching their data, `cairn-tool/t0.ps1` passes (its `README.md`,
"Tests"), `tape-fuzz/t0.ps1` finds nothing in 15 s (SharpFuzz comes from NuGet the first time), and `binding-check/t0.ps1` reports its\nseeded faults. A failing docs check after a data change means: run
`tools\migration-measures\measures.ps1` and commit the regenerated docs with it. A hand edit inside a
`<!-- generated: … -->` block is overwritten; edit the data or `tables.py` instead.
