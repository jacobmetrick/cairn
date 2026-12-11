# Cairn

Recording and replaying Slay the Spire 2 runs: two game mods and the `.cairn` tape format they share.

**Status (2026-12-10): design, nothing built yet.** The format and the plan are in
[`docs/design/next-format.md`](docs/design/next-format.md): one compressed, append-only file per run with the game's
own saves as seek points, counters recorded rather than inferred, and C# only so the mods can go on the Steam
Workshop.

This replaces the first Cairn Recorder and Playback, which used the SPGN format. They are frozen in
[jacobmetrick/cairn-old-spgn](https://github.com/jacobmetrick/cairn-old-spgn) and are used only to replay old tapes
and to re-record old test scenarios into `.cairn`.

| Folder | What |
|---|---|
| [`docs/`](docs/) | Design, the hand-over from the old world, and the migration measures (size, seek time, replay coverage and Back time against the old world) |
| [`tools/measure-compression/`](tools/measure-compression/) | The measurements behind the design |
| `format/`, `src/Cairn.Tape/`, `recorder/`, `playback/` | To come (design section 11) |

License: MIT ([LICENSE](LICENSE)). Slay the Spire 2 is a trademark of Mega Crit. No game code, assets or decompiled
source are in this repository; the mods are built against the user's own copy of the game.
