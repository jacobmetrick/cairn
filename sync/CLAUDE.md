# sync/: Cairn Sync

The mod that keeps the Recorder's tapes on a Cairn Server and brings them to the player's other computers. Mod ID `CairnSync`, name "Cairn
Sync"; both are final. Design: `../docs/design/server-design/gemini-server-design-3.md` 5.1; plan and state:
`../docs/design/server-design/claude-server-plan-1.md` section 8. **Public on the Workshop** since 2026-12-30 (0.1.0).

- **One build for every supported game version,** built, checked and packaged as the Recorder (`../src/CLAUDE.md`, "What differs between game versions").
- **Storage:** `ModFiles.For("CairnSync")`, opened as the mod loads, never later: Playback reads this storage, and the first to open a mod's
  storage in a launch empties its `scratch/`.
- **It talks only to the server the player enters.** `HttpClient` is made in one file, `ServerConnection.cs`; the calls are in `../src/Cairn.Client/`.
- **The sign-in page must be at the address the player entered,** so that a server can't pass them on to another one's page. If it isn't, the panel names the address to enter.
- **Never logged:** tokens, the server's address, user names, full paths (they hold the account's number), an exception's own text when it comes from storage.
- **Never touches** the Recorder's files; it reads them through `ModFiles.SiblingStorage`.
- **Texts:** English and Chinese in `src/CairnSync/Texts/`, as in the other mods.

- **Connections** (`connections.json`): one per profile of the game, by its folder name (`modded/profile1`), with a token that only allows syncing. Not in
  `config.json`, which players show to others.
- **Sending** (`Syncer`): on a background thread, after a launch (20 s), a finished run and a new connection; never by polling. Every connected profile, not only the
  open one. A tape is new when its recording began after the connection, or was going on then; older ones are `earlier` and wait for the player's yes. A finished tape
  waits 30 s once for the Recorder to compress it again. Unfinished ones are never sent.
- **Whose tape** (`Owners`): the Recorder's `tape-profiles.json`, else the one profile with a `.run` of the same start and seed (kept in `matched.json`), else nobody's.
- **The game's `.run` files** (`GameHistory`): through the game's own store by a private field, as the game's call for mods gives only the open profile's, not the bytes.
- **`sent/<user>.json`** (`Ledger`): what was sent. Only a shortcut, as the server takes nothing twice.
- **Copies** (`Copies`): other computers' tapes in `s/<user>/`, with `synced.json` for Playback (`../src/Cairn.Mods/SyncedTapes.cs`), and their `.run` files, compressed, in `r/<user>/`: not beside the tapes, as the game's storage takes seconds to list
  a thousand files. `s/<user>.json` says what the server has. First it is brought up to date, then what is missing is fetched, so a launch that ends early loses nothing. One `Copies` for each user in a launch, from `Syncer.CopiesOf`.
  "Only the newest" copies the 100 newest tapes; `.run` files always come, and so do tapes of runs that have none. Names are short, as the game's
  storage takes 72 characters. A server's file name is never used unchecked.
- **The game's Run History** (`InRunHistory`, `HistoryList`): while the page opens, the runs of other computers are added to the names it asks the game for, by when they began, and a page of one of them is read from the copy here. Patched after Cairn
  Playback, so that a run it draws from a tape isn't there twice. Nothing is written into the game's folder.
- **Stars, notes, fetching and links** are for Cairn History, through `SyncDoor` (`docs/SYNC-DOOR.md`), found by name. Its file is only read here.
- **The right to make links** is asked for only when the player presses "Allow links": other mods can read the token.
- **The notices** (`Notice`, `Dismissals`; the user's rules, 2026-12-29): in the main menu while runs can't be sent without the player: no profile was ever connected, or the
  open one is signed out, its storage full or the mod too old. A server that is away is only on the panel, as that passes by itself. "Open Cairn Sync" settles nothing: the
  notice is there again until its cause is gone. "Not now" hides that one notice (per profile) for four days. Only the first-time one has "Don't show again", for good.
- **Game-free parts** have unit tests in `tests/CairnSync.Tests`; what needs the game is `Syncing`, `Browser` and the panel.
- **Test settings** in `config.json`, never written by the mod: `allow_http` (a server without HTTPS), `allow_untested_game_version`.

T0: `powershell -ExecutionPolicy Bypass -File sync\t0.ps1` (about 25 s).

**In a test copy of the game:** `sts2env.ps1 new NAME -World cairn -Sync -CairnRef server-spec -Version v0.115.0` in sts2-envs.
- **The panel:** Playback's UI script drives it: `check NAME -NoSim -PlaybackArgs "--cairn-ui=mods:CairnSync,typein:CairnServerAddress:ADDRESS,focus:CairnConnect,nav:ui_select,…"`
  (`profile:N` switches the game's profile; `-Windowed` with `picture` takes pictures). Tried so on v0.111.1, v0.114.0 and v0.115.0 against a stand-in server.
  Never give a headless test an https sign-in page: v0.115 opens it in the browser of whoever sits there.
- **Against the real server code:** a Debug build of `Cairn.Server` with `dev-token NAME` for each user, and `allow_http` in the mod's `config.json`. Done so on 2026-12-29: a
  co-op run of two users (each seat and `.run` under its own player, each told of the other), and a second computer that fetched and replayed it.
