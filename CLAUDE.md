# Claude Code notes

Cairn: Slay the Spire 2 mods that record runs to `.cairn` tapes and replay them. The design is
`docs/design/next-format.md`. Planned folders (section 11.2 there): `format/` (the `.cairn` spec, registry, vectors,
schema), `src/Cairn.Tape/` (the one reader and writer, compiled as source into each mod and tool), `recorder/`,
`playback/`, `tools/`, `docs/`. Each folder gets its own `CLAUDE.md` with its build and T0 notes once it exists; read
the one for the folder you work in.

The old world (the SPGN format and the first Cairn Recorder and Playback) is `jacobmetrick/cairn-old-spgn`, checked out
at `C:\Users\jacob\Development\cairn-old-spgn`. It is frozen: change it only to keep it runnable for re-recording old scenarios
into `.cairn` (design section 12.2), and follow its own `CLAUDE.md` there.

## C# only, Workshop rules

The mods are meant for the Steam Workshop: C# only, no native code or P/Invoke of our own, no launching programs, no
runtime code generation or `Assembly.Load`, no hidden code, and each mod writes only to its own storage (rules R1–R5,
sts2-envs `docs/MOD-RULES-COMPLIANCE.md`). APIs the game's own .NET runtime ships (for example
`System.IO.Compression`'s Brotli) are fine. Tools outside the mods may use anything.

## Mods: generic handling only

Never write product code that references a specific mod: no mod names, IDs, types or behaviour, and no per-mod
adapters, special cases or modelling. Handle mods only through generic mechanisms (mod inventory, declared config, mod
state, overlay-screen task completion, net messages). If a mod can't be handled generically, stop and report why, and
list it as unsupported (for example `playback/docs/UNSUPPORTED-MODS.md`); don't add an adapter. The only exception is
an explicit override from the user for a particular case. Tests, test environments, docs and surveys may name mods.

Standing exception (approved by the user 2026-12-07): BaseLib's config registry (`BaseLib.Config.ModConfigRegistry`)
may be read by reflection as a generic settings source, behind an interface, with BaseLib optional (absent or another
version means no scan, never a fault). No other BaseLib feature and no mod built on it may be special-cased. Design:
`recorder/docs/BASELIB-SETTINGS-SCAN.md` in cairn-old-spgn.

## Merge and push without asking (user's rule, 2026-12-08)

Work in your own worktree (`.claude\worktrees\<name>`), never the shared main checkout. When your work is done and
its checks pass, merge it into `main` and push `main` to origin yourself; don't ask the user first. Never clobber main:
`git fetch`, then rebase onto or merge in the latest `origin/main`, resolve conflicts keeping both sides' work, rerun
the checks, and push with a plain (non-force) push. If the push is rejected, repeat from the fetch. Still ask first for
force pushes and pushes to other people's repos. This rule holds until the mods go public on the Workshop, when the
user may tighten it.

## Fast checks (T0) before merging to main

Commit everything, then run `powershell -ExecutionPolicy Bypass -File tools\check-touched.ps1`: it runs the T0 of each
top-level folder the branch changes against `origin/main` (a folder's T0 is its `t0.ps1`; `-List` shows which, `-All`
runs all of them) and merge only if it says OK. The folders run side by side, and a
pass is remembered for the same committed files, so the pre-push hook right after it doesn't repeat it (`-Force` does).
Every new folder with code adds a `t0.ps1` and says in its
`CLAUDE.md` what it checks. The root `.githooks/pre-push` runs it on any push to main (`git config core.hooksPath
.githooks` turns it on); don't skip it with `--no-verify`. Game builds come from `sts2-envs\builds`; the test tiers are
in `sts2-envs\TESTING.md` (the new world's lane is its section 8; envs with `sts2env.ps1 new -World cairn|dual`).

**Game tests while we build the MVP (user's rule, 2026-12-12).** Before merging, run T0 plus only the game tests that
prove the change: the affected tapes, the relevant Back or UI cases, a short route-A sample from the start when a change
could reach every replay. Don't run the full route-A replay with seeks or the full Back sweep per change. The full
regression is sts2-envs' `solomon-cairn` workflow, every 6 hours on main's tip on solomon (Linux, off this machine);
check its last run before starting big work, and a failure there names the window of merges to look in. The Back sweep
runs now and then on a quiet machine. After a route-A re-record, resync solomon's inputs (`bash
ci/solomon/sync-inputs.sh cairn` in sts2-envs, `CAIRN_ROUTE_A` set to the new tape folder; it needs the user's SSH
key unlocked) or every scheduled run fails as `other tape`. The user may tighten this again later.

## At most four games at once on this computer (user's rule, 2026-12-18)

No more than **four** copies of the game run on this PC at a time, all sessions' together (a four-player co-op run is four).
It has 16 GB, and sessions start games without knowing of each other. Before starting any, count what runs:
`@(Get-Process SlayTheSpire2 -ErrorAction SilentlyContinue).Count`. Start only as many as keep the total at four or less:
lower `-Parallel` (`Drive-All.ps1` takes 4 by default, which is all of them), or wait for others to end. Never stop another
session's games to make room. solomon has limits of its own.

## Releases

A Workshop upload follows `docs/RELEASE-CHECKLIST.md`, and only with the user's yes for that upload. After a change to a
`workshop/description.txt`, update its `description.schinese.txt` too, then `tools\workshop-text\workshop-text.ps1 -Reviewed`. Release
tags (`recorder-v*`, `playback-v*`) are never moved or deleted.

## Migration measures

Keep `docs/MIGRATION-MEASURES.md` current: tape size, seek time, replay coverage and Back time against the old world's
baselines (design section 12.1). A change that makes one of them worse says so in its commit message. Its tables
regenerate with `powershell -ExecutionPolicy Bypass -File tools\migration-measures\measures.ps1` from the data in
`docs/measures/` (`tools/migration-measures/README.md`).

## Data and installs

- Never install into the real game's `mods` folder unless the user asks; tests use the copies in `sts2-envs\builds`.
- Tapes, saves and run files are the user's data: copy them into a git-ignored `tapes/` folder for tests, never commit
  them. Don't print Steam IDs or tokens.
- Don't publish to the Workshop without an explicit request.

## Cross-folder changes

A format change usually changes `format/` (text, registry, vectors), `src/Cairn.Tape/`, `recorder/` and `playback/`
together: make it one branch and run every touched folder's T0. There is one reader (`src/Cairn.Tape/`); never copy it
into a mod.
