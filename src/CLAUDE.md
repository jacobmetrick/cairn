# src/: Cairn.Tape, the one `.cairn` reader and writer, and Cairn.Mods

- `Cairn.Mods/`: the mods' shared storage and game-build symbols (below).
- `Cairn.Tape/`: the reader (`TapeReader`), writer (`TapeWriter`, `TapeRepack`), index (`TapeIndex`, `IndexBuilder`),
  CBOR (`Cbor.cs`: value model, decoder, encoder, diagnostic notation), CRC-32C and the container (`TapeFormat.cs`,
  with the `ITapeStorage` the mods implement on the game's mod storage). The format is `../format/spec.md`.
- **Compiled in as source**, never copied: a mod or tool imports `src\Cairn.Tape\Cairn.Tape.Sources.props` in its
  `.csproj`. `Cairn.Tape.csproj` builds it as a library only to check it builds on its own (warnings are errors).
- **Workshop rules** (root `CLAUDE.md`): C# only, net9.0, nothing outside the game's own runtime
  (`System.IO.Compression`'s Brotli, `System.Security.Cryptography`'s SHA-256), no reflection, no code generation,
  no unsafe code. Every file starts with `#nullable disable` and has explicit `using`s, so it compiles under any mod's
  settings. No game types: the mods adapt to it.
- Synchronous and not thread-safe: the recorder calls the writer from one background thread. `FileTapeStorage`
  fsyncs each append, about 1.5 ms per record on this machine (a whole run's records: about 3 s, spread over the run).
- A format change is one branch with `../format/` (spec, registry, schema, vectors); see `../format/CLAUDE.md`.

## Cairn.Mods (what both mods share on top of Cairn.Tape)

`Cairn.Mods/Cairn.Mods.props`, imported by each mod's `.csproj` after `Cairn.Tape.Sources.props`:

- **Game-build symbols** from `Sts2GameTarget` (the major.minor `build.ps1` passes as `-p:Sts2GameTarget=`; default
  0.114), in the style of .NET's `NET8_0_OR_GREATER`: `STS2_0_114_OR_GREATER`, `STS2_0_115_OR_GREATER`, and the exact
  `STS2_0_115`. Add a line there for each new game build. Keep each `#if` inside one interface's backends, as
  `ModFiles.Game.cs` does, never scattered through a mod. Also the `Sts2GameTarget` assembly metadata.
- **`ModFiles.cs`** (game-free; the recorder's unit tests compile it): `IModFiles`, a mod's own storage with the game's
  `ModStorage` names (at most 72 characters, `/` between folders, no dot-led segment), `PlainModFiles` (plain files
  with `ModStorage`'s whole-file writes and temp names), `FolderTapeStorage` (a folder as the writer's `ITapeStorage`),
  `ModFileNames.FolderNameFor` (the game's folder name for a mod: lower case, then 8 bytes of SHA-256), and
  `LegacyMigration` (copy, read back, compare, then delete the original).
- **`ModFiles.Game.cs`** (Godot and the game): `ModFiles.For(modId)` and `ScratchFor`, the game's `ModStorage`
  (`GameModFiles`) with `STS2_0_115_OR_GREATER`, else `PlainModFiles` on the same folder
  (`mod_data/<folder>/data`, `.../scratch`); `Others(exceptModId)`, every other mod's storage, read only (generic).
  On v0.115 that is `ModStorage.For` of each mod in the game's mod list: the game makes that mod's storage object then
  (emptying its `scratch/` and temp files, as it does on the mod's own first call), so a mod no longer in the list is
  not seen.

## Cairn.Tape.Check

`dotnet run --project src\Cairn.Tape.Check -c Release -- <command>`:

- `selftest`: CBOR (RFC 8949 appendix A items, malformed input, depth), CRC-32C, write and read a run, a crash at
  every byte of a cut and of a tail append (nothing durable lost, every state resumes), truncation at every length
  (always a prefix, never an exception but a rejection before the header ends), 3,000 randomly damaged copies, resume,
  rollback and gap, repack, rejections.
- `vectors check|gen format\vectors`: `../format/vectors/README.md`.
- `size <old .spgn> <kept saves dir> <out dir>`: the tape-size measure of `../docs/MIGRATION-MEASURES.md`: an old lean
  tape's records plus the run's kept room-entry saves (`cairn-playback\seek-cache\<key>\*.cairnstart.json`) written
  through `TapeWriter` (q5, a cut per room), closed, then repacked (q11). Run it on **copies** in the git-ignored
  `tapes\` folder, never on the user's originals; it prints sizes only.
- `check <tape>...`: a recorded tape (and its `.tail` sidecar) reads clean: no reader problem at all, the header has
  the keys a recorder writes, every checkpoint's save is JSON, every room entry's key 41 names a checkpoint. Prints
  status, sizes and record counts per kind (never header text: seeds and net IDs are the user's data); exit code 1 if
  any tape is not clean. `recorder\` uses it on the tapes its test runs make.

## T0

`powershell -ExecutionPolicy Bypass -File src\t0.ps1` (about 20 s): builds `Cairn.Tape` (library, warnings as
errors) and `Cairn.Tape.Check` (as source), runs `selftest`, then `vectors check format\vectors`. A change to `src\`
runs every folder's T0 (`tools\check-touched.ps1`), since the reader is compiled into each.
