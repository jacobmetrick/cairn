# Contributing to Cairn

Thanks for your interest in Cairn Recorder and Cairn Playback. This page says how to report a problem, what a change
must respect, and how to build and check it.

## Reporting a problem

- Post it in **#bug-reports** on the [Cairn Discord server](https://discord.gg/7YFtcpJ8Bk), one post per problem, or
  open a GitHub issue.
- Say what you did, what you expected and what happened; the game version and the Recorder and Playback versions (the
  game's Mods screen); solo or co-op; and your other mods.
- Attach the run's tape: on its Run History page click **Show tape file** (for an unfinished run, also attach the
  `.cairn.tail` beside it). A tape holds every player's actions in that run (teammates' included), the mod list, map
  drawings, and dates and play times, but no Steam IDs or names. Ask your teammates before posting a co-op tape.
- For a crash, the game's log (`godot.log`) helps too. Look through it before posting: it can hold your user name in
  file paths.

## Changing the code

Pull requests are welcome. For anything larger than a fix, we recommend opening an issue or asking on Discord first,
so we can agree on the approach before you spend much time on it.

### Rules every change keeps

- **Steam Workshop rules** ([Mega Crit's mod rules](https://megacrit.com/sts2-mod-rules/)): the mods are C# only, with
  no native code or P/Invoke, no launching programs, no runtime code generation or `Assembly.Load`, no obfuscated code,
  and files only in the mod's own storage (`ModStorage`). Tools outside the mods (`tools/`, `server/`) may use anything.
- **No code for a specific mod.** Product code never names another mod or special-cases one. Other mods are handled
  only through general mechanisms (the mod list, declared settings, saved mod state, mods' own screens and network
  messages). A mod that can't be handled that way goes on the list of unsupported mods instead. If you're unsure
  whether a change counts, ask. We're happy to work with other mods' authors and contributors towards
  compatibility, for example by finding a general mechanism that covers their mod, or a change on their side.
- **One reader.** `src/Cairn.Tape/` is the only `.cairn` reader and writer; it is compiled into each mod and tool.
  Don't copy it.
- **Format changes** go together: `format/` (spec, registry, vectors), `src/Cairn.Tape/`, the Recorder and Playback,
  in one pull request. Anything new a tape holds gets a capability flag (`format/spec.md` 5.10): below 100 when older
  Playbacks must refuse the tape, from 100 up when they may ignore it.
- **Privacy.** Tapes never hold Steam IDs or names (`format/spec.md` 5.14). The Recorder makes no network calls; Playback only downloads a
  link the player pastes and asks for (`docs/design/tape-downloads.md`).
- **Your data stays yours.** Don't commit tapes, saves, `.run` files or logs; keep test copies in the git-ignored
  `tapes/` folder.

### Building and checking

- Each mod builds with its `build.ps1` against a copy of the game (`build.ps1 -GamePath <game folder>`); see the
  folder's `CLAUDE.md` for details. Never install test builds into the game's real `mods` folder; use a separate copy.
- Every top-level folder with code has fast checks in its `t0.ps1`. Before opening a pull request, run the ones your
  change touches:

  ```powershell
  powershell -ExecutionPolicy Bypass -File tools\check-touched.ps1
  ```

- Game tests (replaying real tapes headless and in a window) run in a separate, private test setup. Maintainers run
  them on your pull request; say in it what you tested by hand.
- If a change makes tape size, seek time, replay coverage or Back time worse, say so; `docs/MIGRATION-MEASURES.md`
  tracks them.

### Using AI

Much of Cairn was written with AI tools (see the README). AI-assisted contributions are welcome if you have read,
built and tested the change yourself; say in the pull request that AI helped.

## License

Cairn is under the [MIT License](LICENSE). By contributing you agree that your contribution is licensed under it too.

Cairn is a fan-made project, not made by or affiliated with Mega Crit.
