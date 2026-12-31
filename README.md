# Cairn

Recording and replaying Slay the Spire 2 runs: two C# game mods (**Cairn Recorder** and **Cairn Playback**) and the `.cairn` tape format they share.

Each run is recorded into one compressed, append-only `.cairn` file with the game's own saves as seek points, recorded action/choice counters, decision timing, attention/offers, and stand-in player IDs (no Steam IDs in tapes). Both mods are C# only so they can ship on the Steam Workshop.

This replaces the first Cairn Recorder and Playback (the SPGN format), which are frozen in
[jacobmetrick/cairn-old-spgn](https://github.com/jacobmetrick/cairn-old-spgn) and used only to replay old tapes
and to re-record old test scenarios into `.cairn`.

## Made with AI

Cairn's code, format spec and documentation were written mostly with Anthropic's Claude (through Claude Code), with some code from Google's Gemini 4. The Workshop thumbnails and the tape icon were drawn by its author. All of it was directed, reviewed and tested by its author. Commits made with Claude carry a `Co-Authored-By: Claude` line.

## Contributing

Bug reports, ideas and pull requests are welcome: see [CONTRIBUTING.md](CONTRIBUTING.md) and the [Cairn Discord server](https://discord.gg/7YFtcpJ8Bk).

## Layout

| Folder | What |
|---|---|
| [`format/`](format/) | The `.cairn` v0.1 spec, registry, CDDL schema, and test vectors |
| [`src/Cairn.Tape/`](src/Cairn.Tape/) | The single `.cairn` reader, writer, limits, and stand-in ID mapper (compiled as source into each mod and tool) |
| [`src/Cairn.Mods/`](src/Cairn.Mods/) | Storage (`ModStorage` on v0.115+, plain files before), outside-read gates, and local player name cache shared by both mods |
| [`src/Cairn.Tape.Check/`](src/Cairn.Tape.Check/) | Self-tests, vector verifier, tape validator, limit measurements, and ID-leak scanners (`ids`, `scan-ids`) |
| [`recorder/`](recorder/) | **Cairn Recorder** — records runs (solo, co-op, modded, resumes, Take over branches) locally with zero network code |
| [`playback/`](playback/) | **Cairn Playback** — Run History integration, overlay controls, room/turn seeks, Back, Take over, Watch as, and safety checks for opening untrusted tapes |
| [`sync/`](sync/) | **Cairn Sync** — keeps recorded runs on a Cairn Server and brings them to your other computers |
| [`history/`](history/) | **Cairn History** — all runs in one list or grid: filters, search, stars and notes, and playing tapes through Cairn Playback |
| [`server/`](server/) | **Cairn Server** — a server people host themselves to keep and sync their runs ([design](docs/design/server-design/gemini-server-design-3.md)), with the command-line tool `cairn-cli` |
| [`tools/`](tools/) | `cairn-tool` (`info`, `dump`, `verify`), `tape-fuzz` (coverage-guided reader fuzzer), migration measures, and `check-touched.ps1` |
| [`docs/`](docs/) | Format design ([`next-format.md`](docs/design/next-format.md)), bug reports & sharing design ([`reports-and-sharing.md`](docs/design/reports-and-sharing.md)), [`FEATURE-PARITY.md`](docs/FEATURE-PARITY.md), [`MIGRATION-MEASURES.md`](docs/MIGRATION-MEASURES.md), and [`WORKSHOP-READINESS.md`](docs/WORKSHOP-READINESS.md) |

## Checks

Each top-level folder has a fast check (`t0.ps1`). Run all checks for folders changed against `origin/main` with:

```powershell
powershell -ExecutionPolicy Bypass -File tools\check-touched.ps1
```

License: MIT ([LICENSE](LICENSE)). Slay the Spire 2 is a trademark of Mega Crit. Cairn is an unofficial fan project and is not affiliated with or endorsed by Mega Crit. No game code, assets, or decompiled source are in this repository; the mods are built against the user's own copy of the game.
