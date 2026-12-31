# src/: Cairn.Tape, the one `.cairn` reader and writer, and Cairn.Mods

- `Cairn.Runs/`: what the game's `.run` file says (`RunSummary` the run as a whole, `RunEntry` the player's cards, relics and floors), compiled in as source by the server and Cairn History, so that both
  say the same. `RunEntry.Version` is the server's: raise it when the reader learns more. Its tests are in `../server/tests`.
- `Cairn.Mods/`: the mods' shared storage and game-build symbols (below).
- `Cairn.Client/`: sending files to a Cairn Server (`Uploader`, over `IServerApi`), compiled in as source by the sync mod and cairn-cli, never by the
  Recorder. Network code only in `JsonServerApi.cs`. The same rules as Cairn.Tape's; its tests are in `../server/tests`.
- `Cairn.Tape/`: the reader (`TapeReader`), writer (`TapeWriter`, `TapeRepack`), index (`TapeIndex`, `IndexBuilder`),
  CBOR (`Cbor.cs`: value model, decoder, encoder, diagnostic notation), player stand-ins (`PlayerIds.cs`: `PlayerNumbers`, `PlayerIdMap`, `IdScan`; format spec 5.14), the name a player typed (`PlayerName.cs`: made plain on writing and on reading, whose part of a branch is whose; format spec 5.16), decision timing (`TapeTiming.cs`: each record's
  time, `RunClock` the time the recording took, `ReplayedRun` header key 146; `RecordedTime.cs`: the run's time, from the saves'
  `run_time` and those keys, and whether the keys are the player's pace; format spec 5.13), capability flags (`TapeCapabilities.cs`: the flags this reader knows, and an unknown flag's kind from its number, format spec 5.10), CRC-32C and the container (`TapeFormat.cs`,
  with the `ITapeStorage` the mods implement on the game's mod storage). The format is `../format/spec.md`.
- **Compiled in as source**, never copied: a mod or tool imports `src\Cairn.Tape\Cairn.Tape.Sources.props` in its
  `.csproj`. `Cairn.Tape.csproj` builds it as a library only to check it builds on its own (warnings are errors).
- **Workshop rules** (root `CLAUDE.md`): C# only, net9.0, nothing outside the game's own runtime
  (`System.IO.Compression`'s Brotli, `System.Security.Cryptography`'s SHA-256, `System.Text.Json`), no reflection, no code generation,
  no unsafe code. Every file starts with `#nullable disable` and has explicit `using`s, so it compiles under any mod's
  settings. No game types: the mods adapt to it.
- **Limits** (`TapeLimits.cs`, format spec 6.4): the reader refuses a tape past one (`TapeLimitException`, a
  `TapeFormatException`) before it allocates for it, and the writer throws it instead of writing the record, so the Recorder's
  tapes always read. `Cairn.Tape.Check measure <tapes>` gives the largest seen; keep each at ten times that or more. A
  new place that reads a count or a length from a tape needs one too.
- Synchronous and not thread-safe: the recorder calls the writer from one background thread. `FileTapeStorage`
  fsyncs each append, about 1.5 ms per record on this machine (a whole run's records: about 3 s, spread over the run).
- A format change is one branch with `../format/` (spec, registry, schema, vectors); see `../format/CLAUDE.md`.

## Cairn.Mods (what both mods share on top of Cairn.Tape)

`Cairn.Mods/Cairn.Mods.props`, imported by each mod's `.csproj` after `Cairn.Tape.Sources.props`:

- **`CairnGameLines`:** the game versions (major.minor, oldest first) that one build of each mod runs on. The only place that
  lists them; `game-copies.ps1` (for `build.ps1` and the T0 checks) and the mods' `GameGate` read it. Both mods compile
  against the newest. There are no compile-time symbols per game any more (2026-12-18).
- **`ModFiles.cs`** (game-free; the recorder's unit tests compile it): `IModFiles`, a mod's own storage with the game's
  `ModStorage` names (at most 72 characters, `/` between folders, no dot-led segment), `PlainModFiles` (plain files
  with `ModStorage`'s whole-file writes and temp names), `FolderTapeStorage` (a folder as the writer's `ITapeStorage`),
  `ModFileNames.FolderNameFor` (the game's folder name for a mod: lower case, then 8 bytes of SHA-256), and
  `LegacyMigration` (copy, read back, compare, then delete the original), `ReadOnlyModFiles` (another mod's storage:
  every write throws).
- **`ModFiles.Game.cs`** (Godot and the game): `ModFiles.For(modId)` and `ScratchFor`, the game's `ModStorage`
  (`GameModFiles`) where the game has it (`GameHas.ModStorage`), else `PlainModFiles` on the same folder
  (`mod_data/<folder>/data`, `.../scratch`); `CanShowFolder` / `TryShowFolder(modId)` calls the game's
  `ModStorage.For(modId).ShowFolder()` on v0.115+ (returns `false` on v0.114 so Playback falls back to copying the
  folder path); `SiblingStorage(modId)`, another **Cairn** mod's storage, read only,
  only while that mod is loaded (Playback lists the Recorder's tapes). On v0.115 that is `ModStorage.For`, which hands
  back the object the Recorder made in its own initializer, so nothing is created or changed. Never use it for any other
  mod: the first `ModStorage.For` of a mod in a launch empties its `scratch/` and removes its temp files, and the game
  has no call that reads a mod's storage, or says whether it is made, without that (Playback 0.14.0 to 0.17.0 listed
  every mod's `tapes/` this way and emptied their `scratch/`; 0.18.0 lists only the Recorder's).
- **`OutsideFiles.cs`** (game-free; the recorder's unit tests compile it): `IOutsideFiles`, every read either mod makes
  of a file outside its own storage, behind one interface so they go together (`OutsideFiles.Current =
  new NoOutsideFiles()`) when Mega Crit enforce rule 5. See "Outside reads" below.
- **`PlayerNameCache.cs`** (game-free; compiled into both mods and `CairnRecorder.Tests`): local-only co-op player
  display-name cache (`data/names.json` in Recorder storage, outside `tapes/`, keyed by `seed|startTime` and stand-in
  number, never storing Steam IDs or raw account IDs; sanitized plain text, capped at 500 runs). Written by Recorder
  1.24.0, read by Playback 0.45.0 via `ModFiles.SiblingStorage`.
- **`TapeProfiles.cs`** and **`GameProfile.cs`** (game-free; the recorder's unit tests compile them): which of the game's save profiles each tape was played on,
  `data/tape-profiles.json` in Recorder storage, outside `tapes/` (`{"version":1,"tapes":{"<file>.cairn":{"profile":1,"modded":true}}}`; Recorder 1.30.0). Local only: a profile means
  nothing on another computer, so it is not in the tape. Another Cairn mod reads it with `TapeProfiles.LoadAll(ModFiles.SiblingStorage("CairnRecorder"))`; what is missing or odd is "not known".
  **Not built like `names.json`:** an entry can't be worked out again once the `.run` is gone, so there is no cap, a file that is not understood is put aside (`tape-profiles.unreadable-N.json`), and one
  that can't be read now or is from a newer version is left alone.
  **The game's `ModStorage` hides failures:** `List` gives an empty or partial list and `ReadBytes` null, without a word. So an entry is dropped only when the list holds the tape just
  started and `Exists` finds no such tape either; do the same in anything else that deletes by a list.

- **`SyncedTapes.cs`** (game-free) and **`OpenProfile.Game.cs`**: where Cairn Sync keeps other computers' tapes and which profile sees whose; Playback lists only the open
  profile's. `SiblingStorage("CairnSync")` is safe for the same reason as the Recorder's: that mod opens its storage as it loads.

- **`GameRunFiles.Game.cs`**: the game's `.run` files as they are, for each profile and on any thread. Used by Cairn Sync and Cairn History.
- **`SaveMigrations.Game.cs`**: a save or `.run` file of any game version, read as this game's own, with nothing written. Use it instead of the game's `LoadRunHistory`, which renames a file it can't read to `.corrupt`. Used by Cairn Playback and Cairn History.

- **`Game/GameGate.cs`** (game-free; the recorder's unit tests compile it) and **`GameGate.Game.cs`**: whether a mod runs
  on the game it finds itself in (2026-12-18, step 1 of `../docs/design/game-versions.md`). Each mod asks
  `GameGate.For(modId)` first thing in its initializer: only the lines it is for (`CairnGameLines`; a patch release
  belongs to its line) run, and an unknown version is refused. `min_game_version` keeps a mod off older games only.
  `allow_untested_game_version` in the mod's `config.json` overrides it for a test: off, on no settings screen, not in the
  file a mod writes, and read only when the mod would be refused. The rest of each initializer is a method of its own
  (`Start`, `NoInlining`), so a game that lacks what it uses is refused instead of failing the initializer.

### Texts (2026-12-19, `docs/research/LOCALIZATION.md`)

What a player reads is in `<mod>/src/<Mod>/Texts/eng.json` and `zhs.json` (the game's language codes), embedded in the DLL; code has only keys.
- **`Texts.cs`** (game-free): `Texts.Get(key, args)` is the text in the language shown, `Texts.Of(key, args)` a `UiText` that is shown in the player's language
  (`Shown`) and logged in English (`English`). A missing key, text or language gives English. **`Texts.Game.cs`**: the game's language, read each
  time (never subscribed to: the game turns itself to English for a moment for its statistics), and the game's font for it
  (`TextsInGame.Theme()` on the root of every panel of ours, tooltips included). `Game/ModsScreenPanel.cs`: the settings rows both mods share, among them "Keep this
  mod in English" (`keep_english` in `config.json`).
- **A new or changed text:** both languages in the same change, whole sentences with `{0}` places (never joined from pieces), the words of
  `*/workshop/description.schinese.txt` and the game's own, no spaces round numbers in Chinese; then `tools\texts-check.ps1 -Mod <mod> -Reviewed`. T0 fails without it.
- **Stays English:** logs, test output, file names, the technical lines in Details and divergences.
- **Another language:** one more `???.json` with the game's code, and a look at the widths.
- The Chinese is a machine translation that no native speaker has read; the settings say so.

### What differs between game versions

One DLL runs on all of them, so a difference is a question asked at run time (`docs/design/game-versions.md` 4.3):
- **`Game/GameHas.cs`** names each difference by what it is (`GameHas.ModStorage`), and its table alone says from which
  version on. No other code compares versions.
- **Calls that only some games have** stand in a class of their own marked `[GameNeeds(nameof(GameHas.X))]`, with
  `NoInlining` methods, entered only behind the fact. They are ordinary typed calls: the mods compile against the newest game.
  What only an older game has is looked up by name in a `[GameLacks(...)]` class (`RunHistoryEntry.cs` has one of each).
- **A patch class** marked so is applied only on those games (`GamePatches.Of`, which both mods patch from); no `Prepare`.
- **First look for one call that works on every version**: a private method or field by its name, or a condition on what is
  there. Only a real difference gets a fact.
- **Why a class of its own:** .NET compiles a whole method at once, so naming something missing breaks the method even in a
  branch never taken. And no `async`, `yield`, tuple or `foreach` over a type that may be missing: the compiler's hidden type
  for it keeps the whole mod from loading.
- **An enum value is a plain number in the DLL.** A renumbered one is read wrong without any error; the check reports it. The
  game mode is the one so far: ask `CustomRun`, never compare with `GameMode.Dread`.
- **Shared** differences go here in `Game/`, a mod's own in its `Game/` folder (`playback/src/CairnPlayback/Game/ShopExit.cs`).
- `tools/binding-check` holds all of this, on every game version, in each mod's T0.
- **A new game version:** get its copy into `sts2-envs\builds`, add it to `CairnGameLines`, build, and give each fault a fact.
  **Dropping one:** take it out of `CairnGameLines`; the check then names the facts that are left over.

## Outside reads (rule 5)

What each mod reads outside its own storage, and what it uses (2026-12-12, game v0.114 and v0.115; Recorder 1.9.1,
Playback 0.18.0). The supported calls are the game's `ModStorage` (a mod's own data, scratch and shipped folder),
`ModHelper` (progress, run history, log, game version, loaded mods, files in the game's and mods' packs) and
`ModManager` (the mod list: id, manifest fields the game knows, folder, assemblies, source, Workshop id, load state).

| Read | For | Now |
|---|---|---|
| The loaded mods, their ids, versions, `affects_gameplay`, source, Workshop id, assemblies, Harmony patches | mod inventory, mod state, declared config | `ModManager.GetLoadedMods()` and Harmony (supported; unchanged) |
| Each loaded mod's DLL, PCK and other DLLs loaded from its folder, hashed | mod inventory (header key 30) | `IOutsideFiles.HashModFile`: only those files, only inside the mod's folder. No supported call: `ModStorage.For(id).ReadModFolderBytes` reads a mod's folder but makes that mod's storage (above), and nothing hashes a loaded assembly or pack |
| A loaded mod's manifest JSON, for its `"spgn": {"config": [...]}` block | declared config (Recorder) | `IOutsideFiles.ReadManifest`: `<id>.json` only when it is there, else the first top-level `.json` that is that mod's manifest (256 KiB cap). The game keeps only the manifest fields it knows (`ModManifest`), so the block is not in `ModManager` |
| Files a mod's declared config names: `mod:<file>` in its folder, `user:<file>` in the game's user data folder (1 MiB cap, path kept inside the folder) | declared config (Recorder records, Playback compares) | `IOutsideFiles.ReadDeclaredText`. No supported call (as above for `mod:`; nothing reads the user data folder) |
| BaseLib's config registry, by reflection (the standing exception in the root `CLAUDE.md`) | declared and scanned config | unchanged: no file is read |
| Another mod's storage `tapes/` | Playback's tape browser | gone: only the Cairn Recorder's, through `ModFiles.SiblingStorage` (above) |
| A tape outside Playback's storage | Playback's Import | `IOutsideFiles.ReadPicked`: only a file the player picked in the game's in-game `FileDialog` (and its `.tail`), or named on the game's command line for a check (`--cairn-check`, the UI script's `import:`); any other path is refused |
| A tape by its OS path, a folder of tapes | `tools/Playback.Check` | moved out of the mod into the tool (`TapeFilesOnDisk.cs`) |
| Each mod's own old folder `mod_data/<ModId>/` | the move into the game's storage folder (`LegacyMigration`) | unchanged: the mod's own files, outside its `data/`, which `ModStorage` cannot reach; can go once players have moved |
| The user's home and AppData folder names | the privacy rule of mod state (a value holding a local path is left out) | unchanged: names only, nothing is read |

## Cairn.Tape.Check

`dotnet run --project src\Cairn.Tape.Check -c Release -- <command>`:

- `selftest`: CBOR (RFC 8949 appendix A items, malformed input, depth), CRC-32C, write and read a run, a crash at
  every byte of a cut and of a tail append (nothing durable lost, every state resumes), truncation at every length
  (always a prefix, never an exception but a rejection before the header ends), 3,000 randomly damaged copies, resume,
  rollback and gap, repack, rejections, capability flags (unknown ones sorted by kind; the reader still reads such tapes).
- `measure <tapes or folders>`: the largest of everything the reader limits, and the console commands used (names only).
- `vectors check|gen format\vectors`: `../format/vectors/README.md`.
- `size <old .spgn> <kept saves dir> <out dir>`: the tape-size measure of `../docs/MIGRATION-MEASURES.md`: an old lean
  tape's records plus the run's kept room-entry saves (`cairn-playback\seek-cache\<key>\*.cairnstart.json`) written
  through `TapeWriter` (q5, a cut per room), closed, then repacked (q11). Run it on **copies** in the git-ignored
  `tapes\` folder, never on the user's originals; it prints sizes only.
- `timing <tape>...`: what decision timing (keys 22–28, format spec 5.13) costs each tape (written again with and
  without the keys, a cut per room checkpoint, q11) and what it says (segments, run time, paused and away time, think
  times). `size` with `CAIRN_DROP_TIMING=1` leaves the keys out of an old `.spgn` for the same measure.
- `timing-stretch <in> <out> <factor>`: a test tape for Playback's timer and recorded tempo: a re-record's gaps times
  `factor`, with 30 s pauses and 20 s of time away added now and then, its saves' `run_time` to match and header key 146 left out (so it
  reads as a played tape). Test data only.
- `ids <tapes or folders> [--run FILE.run]... [--id N]... [--apply]`: no player account ID anywhere in a tape (format spec 5.14): the
  header and every decoded record searched for the IDs of the given `.run` files, those the tape names itself, and any Steam
  ID, as a number, as text, at every bit offset and inside gzip. Prints counts and the forms found, never an ID; exit code 1
  when one is found. `--apply` puts the records through `PlayerIdMap` first (a dry run of what the Recorder writes).
- `check <tape>...`: a recorded tape (and its `.tail` sidecar) reads clean: no reader problem at all, the header has
  the keys a recorder writes, every checkpoint's save is JSON, every room entry's key 41 names a checkpoint. Prints
  status, sizes and record counts per kind (never header text: seeds and net IDs are the user's data); exit code 1 if
  any tape is not clean. `recorder\` uses it on the tapes its test runs make.
- `scan-ids [--from <tape-or-run>]... <tape>...`: scans unpacked tapes (header, index, live and superseded records,
  text strings, UTF-8 saves, base64-gzip payloads inside saves, and bit-shifted 64-bit LE/BE binary payloads) for any
  SteamID64 or any target ID harvested via `--from`. Never prints raw IDs; exits 0 when every tape has zero hits, 1
  otherwise (the leak gate for Phase 1 of `docs/design/reports-and-sharing.md`).

## T0

`powershell -ExecutionPolicy Bypass -File src\t0.ps1` (about 20 s): scans `Cairn.Tape` and `Cairn.Mods` for Workshop-disallowed
APIs, builds `Cairn.Tape` (library, warnings as
errors) and `Cairn.Tape.Check` (as source), runs `selftest`, then `vectors check format\vectors`. A change to `src\`
runs every folder's T0 (`tools\check-touched.ps1`), since the reader is compiled into each.
