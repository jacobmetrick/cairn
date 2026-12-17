# tape-fuzz

A coverage-guided fuzzer for what reads a stranger's tape outside the game: the one reader (`src/Cairn.Tape`) and Playback's
game-free core (`playback/src/CairnPlayback/Core`: Import's vetting, the save check, the floor strip, the script, Run History's
lists). See `playback/docs/SAFE-TO-OPEN.md` section 7.

```powershell
dotnet build tools\tape-fuzz\Driver -c Release
dotnet tools\tape-fuzz\Driver\bin\Release\net9.0\TapeFuzz.dll tapes\fuzz --seconds=600 --seeds=format\vectors
```

- `Target/` compiles that code as source into an assembly of its own. `Driver/` has [SharpFuzz](https://github.com/Metalnem/sharpfuzz)
  (from NuGet, MIT) rewrite a copy of it to count branches, and keeps each input that reaches new ones. Nothing here is in a mod.
- Six kinds of input: a whole file (its CRCs put right after a change, as an attacker would), a body's records, a header, a save's JSON, a
  tail's records, an index. Changes are bytes, pieces moved and doubled, other inputs spliced in, and CBOR and JSON words.
- **A finding** is any exception but the documented refusals (`TapeFormatException` from the reader, `InvalidDataException` from
  `TapeVet`), a run of over 10 s, over 1.5 GB allocated, or no end within 30 s. It is written to `findings\KIND-HASH-WHAT.bin`; run it
  again with `--run=FILE`. After a crash of the whole process the input is in `current.bin`. Put a fixed finding into `regress\`.
- `--seeds=DIR` (repeatable) takes `.cairn` files, unpacked into their parts. Real tapes are the user's data: seeds and the work
  folder stay in the git-ignored `tapes\`; never put an input made from one into `regress\`. `--seed=N` sets the random numbers:
  run several at once with different ones and work folders.

`t0.ps1` (part of `tools\t0.ps1`) runs `regress\` and 15 s from the format's vectors.
