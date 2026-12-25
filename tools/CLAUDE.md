# tools/

Tools outside the mods (they may use anything; the Workshop rules bind only the mods).

- `check-touched.ps1`: the repository's T0 runner (root `CLAUDE.md`). The folders' checks run side by side, so a `t0.ps1` writes no
  output another one writes: `src/Cairn.Tape.Check`, which three of them use, is built once before them
  (`CAIRN_TAPE_CHECK_BUILT`). A pass is remembered for a day for the same committed files, SDK and game builds.
- `release.ps1`: the scripted steps of `docs/RELEASE-CHECKLIST.md`: checks a release and, with `-Upload` (the user's yes each
  time), uploads it, tags its commit `<mod>-v<version>`, saves the package as a GitHub release and sets the Chinese text.
- `stage-workshop.ps1`: builds both mods into checked workspaces for the Workshop uploader
  (`docs/WORKSHOP-READINESS.md` section 3). It never uploads.
- `workshop-text/`: compares the Chinese titles and descriptions on the Workshop items with the files here and, with
  `-Apply` (ask the user each time), sets them (its `README.md`).
- `announce/`: posts released versions to the Cairn Discord server, as the GitHub workflow `announce.yml` (its `README.md`).
- `texts-check.ps1`: the mods' texts in each language (`src/CLAUDE.md`, "Texts"): the same keys and places in every language, every
  key used, and no English that changed since its translation. Each mod's T0 runs it; `-Reviewed` records a translation as done.
- `cairn-tool/`: the CLI to inspect tapes (`info`, `dump`, `verify`; its `README.md`), on `src/Cairn.Tape` as source.
- `migration-measures/`: the one command behind `docs/MIGRATION-MEASURES.md` and the generated tables of
  `docs/SCENARIO-INVENTORY.md` (its `README.md`). Python through uv.
- `binding-check/`: whether a built mod fits every game version it is for, without starting the game (its `CLAUDE.md`).
- `tape-fuzz/`: the coverage-guided fuzzer of the tape reader and Playback's game-free core (its `README.md`).
- `measure-compression/`: the compression study behind design section 7.2 (results kept beside it).

## T0

`tools\t0.ps1` (about 20 s warm, the fuzzer beside the rest): every `migration-measures` script parses (PowerShell and Python),
`measures.ps1 -Check` finds both docs matching their data, `cairn-tool/t0.ps1` passes (its `README.md`,
"Tests"), `tape-fuzz/t0.ps1` finds nothing in 15 s and at least 3300 runs (SharpFuzz comes from NuGet the first time),
`binding-check/t0.ps1` reports its seeded faults, and `workshop-text.ps1 -CheckFiles` finds the Chinese Workshop texts in
step with the English ones and reviewed since they last changed (its `README.md`); a change to a mod's `workshop\` runs this T0 too.
`announce/test.mjs` (Node.js) tests the Discord message against a local stand-in. A failing docs check after a data change means: run
`tools\migration-measures\measures.ps1` and commit the regenerated docs with it. A hand edit inside a
`<!-- generated: … -->` block is overwritten; edit the data or `tables.py` instead.
