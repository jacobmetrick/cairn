# tools/

Tools outside the mods (they may use anything; the Workshop rules bind only the mods).

- `check-touched.ps1`: the repository's T0 runner (root `CLAUDE.md`).
- `migration-measures/`: the one command behind `docs/MIGRATION-MEASURES.md` and the generated tables of
  `docs/SCENARIO-INVENTORY.md` (its `README.md`). Python through uv.
- `measure-compression/`: the compression study behind design section 7.2 (results kept beside it).

## T0

`tools\t0.ps1` (under a second warm): every `migration-measures` script parses (PowerShell and Python), and
`measures.ps1 -Check` finds both docs matching their data. A failing check after a data change means: run
`tools\migration-measures\measures.ps1` and commit the regenerated docs with it. A hand edit inside a
`<!-- generated: … -->` block is overwritten; edit the data or `tables.py` instead.
