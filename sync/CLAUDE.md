# sync/: Cairn Sync

The mod that keeps the Recorder's tapes on a Cairn Server and brings them to the player's other computers. Mod ID `CairnSync`, name "Cairn
Sync"; both are final. Design: `../docs/design/server-design/gemini-server-design-3.md` 5.1; plan and state:
`../docs/design/server-design/claude-server-plan-1.md` section 8. **Not released.**

- **One build for every supported game version,** built, checked and packaged as the Recorder (`../src/CLAUDE.md`, "What differs between game versions").
- **Storage:** `ModFiles.For("CairnSync")`, opened as the mod loads, never later: Playback reads this storage, and the first to open a mod's
  storage in a launch empties its `scratch/`.
- **It talks only to the server the player enters.** `HttpClient` is made in one file, `ServerConnection.cs`; the calls are in `../src/Cairn.Client/`.
- **Never logged:** tokens, the server's address, user names, full paths (they hold the account's number), an exception's own text when it comes from storage.
- **Never touches** the Recorder's files; it reads them through `ModFiles.SiblingStorage`.
- **Texts:** English and Chinese in `src/CairnSync/Texts/`, as in the other mods.

- **Connections** (`connections.json`): one per profile of the game, by its folder name (`modded/profile1`), with a token that only allows syncing. Not in
  `config.json`, which players show to others.
- **Game-free parts** (`Connections`, `Connector`) have unit tests in `tests/CairnSync.Tests`; what needs the game is `Syncing`, `Browser` and the panel.
- **Test settings** in `config.json`, never written by the mod: `allow_http` (a server without HTTPS), `allow_untested_game_version`.

T0: `powershell -ExecutionPolicy Bypass -File sync\t0.ps1` (about 25 s).

**In a test copy of the game:** `sts2env.ps1 new NAME -World cairn -Sync -CairnRef server-spec -Version v0.115.0` in sts2-envs.
- **The panel:** Playback's UI script drives it: `check NAME -NoSim -PlaybackArgs "--cairn-ui=mods:CairnSync,typein:CairnServerAddress:ADDRESS,focus:CairnConnect,nav:ui_select,…"`
  (`profile:N` switches the game's profile; `-Windowed` with `picture` takes pictures). Tried so on v0.111.1, v0.114.0 and v0.115.0 against a stand-in server.
  Never give a headless test an https sign-in page: v0.115 opens it in the browser of whoever sits there.
