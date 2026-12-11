# format/: the `.cairn` spec

- `spec.md` the format, `registry.md` every number, `schema/cairn.cddl` the CBOR in CDDL, `vectors/` the conformance
  files (`vectors/README.md`).
- A format change is one branch that changes the spec, the registry, the schema, the vectors and `src/Cairn.Tape/`
  together (root `CLAUDE.md`, cross-folder changes). New numbers are taken in `registry.md` only.
- Vectors: edit `vectors/NAME.json`'s `build` steps, then `dotnet run --project src\Cairn.Tape.Check -c Release --
  vectors gen format\vectors`, and review the `expect` diff by hand. Never put user data (tapes, saves, Steam IDs) in
  a vector.

## T0

`powershell -ExecutionPolicy Bypass -File format\t0.ps1` (about 10 s): builds `src/Cairn.Tape.Check` and runs
`vectors check format\vectors`: every committed vector reads as its `expect` says, the `build` steps write the same
files again through `Cairn.Tape`'s writer, and closed vectors repack to the same records.
