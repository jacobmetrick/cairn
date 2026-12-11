# Hand-over: from the old world (SPGN) to this repository (2026-12-10)

For the session that leads the new work (the new "parent" session). It gathers what the old world's sessions learned
and left open, so the new work can start without them. The design itself is [`design/next-format.md`](design/next-format.md);
the measures to keep are in [`MIGRATION-MEASURES.md`](MIGRATION-MEASURES.md). Read both first, then the repository's
`CLAUDE.md`.

## Where things are

| What | Where |
|---|---|
| This repository | github.com/jacobmetrick/cairn (public), local `C:\Users\jacob\Development\cairn-next` (the folder names may be swapped with the old checkout later) |
| The old world | github.com/jacobmetrick/cairn-old-spgn, local `C:\Users\jacob\Development\cairn` (27 worktrees under `.claude\worktrees`). Frozen: changes only to keep the old mods runnable |
| Test environments, game builds, CI | `C:\Users\jacob\Development\sts2-envs` (github.com/jacobmetrick/sts2-envs, branch `master`, its own push rule in its `CLAUDE.md`). Game builds in `builds\` (v0.111.0, v0.113.1, v0.114.0, v0.115.0); `sts2env.ps1` makes and runs envs; solomon CI in `ci\solomon` and `.github\workflows\solomon.yml` (now pointing at cairn-old-spgn) |
| Tapes | `C:\Users\jacob\Development\cairn-tapes` (`CAIRN_TAPES`): `recorder\` (57 Cairn Recorder tapes), `spirebird\` (70), `history\` (run files), `jsonl\` (Spire Codex journals). sts2-envs: `played-tapes\`, `smoke-tapes\`, `synthetic-tapes\`, `regression\manifest.json`. All the user's data: copy, never commit |
| Kept game saves (seek study) | env `sts2-envs\envs\gameseek-proto`, `host\AppData\Roaming\SlayTheSpire2\cairn-playback\seek-cache\` |
| Old sessions' notes | `C:\Users\jacob\AppData\Local\Claude-Data\claude_pzs8sxrjxfjjc\side-session-notes\local_24d66067-c0c5-4b55-93fb-e9b94250b717\` (the old parent's: ~45 notes, below) and one folder per other session |
| Decompiling the game | `ilspycmd` 9.1 (needs `DOTNET_ROLL_FORWARD=Major` here), on `sts2-envs\builds\<ver>\data_sts2_windows_x86_64\sts2.dll`. Keep decompiled code outside every repository |

## Old-world documents worth reading (in cairn-old-spgn unless noted)

| Document | Why |
|---|---|
| `playback/docs/GAME-SEEK.md` | The seek study this design comes from: loading the game's own saves, the counters a save lacks, why not a C# rewrite or a node-free driver |
| `playback/docs/PROFILE-CHECK.md` | CPU profile of a headless replay: node and Godot work 63% of a step, game logic 17%, logging 9%, GC 7%; a screen-free replay estimated at 4–8 s per run, not worth building now |
| `playback/docs/BACK-ROOM-LOADS.md` | Every Back path and every case that still loads a room, with timings. Section 11.4–11.5 of the design builds on it |
| `playback/docs/UNDO-VIA-SIMULATOR.md` §8.2, 8.14, 8.18, 8.21, 8.24, 8.28, 8.33, 8.38 | In-memory copies: what they must hold (synchronizers as roots, `TaskCompletionSource`s replaced), per-room-kind screen rebuilds, memory, the faster room load |
| `playback/docs/FAST-HEADLESS.md` | Fast-forward switches and why `TestMode` is rejected (it changes game logic) |
| `playback/docs/UNSUPPORTED-MODS.md`, `ATTENTION.md`, `COOP-PLAN.md`, `RUN-TIME.md` | Mod limits, attention data, co-op replay, run-time accounting |
| `recorder/docs/FORMAT.md` | What the old Recorder captures and where (the Harmony points to port), with the evidence for each |
| `spec/spec/core.md`, `spec/spec/extensions/cairn.md` | What a run's record holds and why each extension was added; the new format keeps their numbers by convention |
| `spec/design/*.md` | Mod designs (net messages, screen choices, declared data, mod state), mid-room saves, FTUE, more data |
| sts2-envs `TESTING.md`, `TEST-PLAN.md`, `regression\coverage.md` | The old test tiers and coverage: the bar the new suite must meet |
| sts2-envs `docs/MOD-RULES-COMPLIANCE.md` | Workshop rules R1–R5 and what each mod must do |
| sts2-envs `docs/V0115-SUPPORT.md` | What game v0.115.0 changes for recording and replay |
| sts2-envs `PLAYED-RUNS.md`, `PLAY-NEXT.md` | Hand-played test runs and the ones still queued |

## Facts learned the hard way

- **Counters a save lacks:** next action ID, hook ID, each player's next choice ID and reward set ID. All four are in
  the state checksum. A resumed session starts them at 0. A resume after a choice inside an action takes a new action
  ID. The game reserves a choice ID for a choice it settles itself (a hand select with no more cards than must be
  picked, a discard select over a small hand). Every rest-site heal begins a reward set, an empty one too; a chest's
  set is one per player and room whatever its pick rounds. Recording them live (design 5.3) removes all of this.
- **In-memory copies** must include the synchronizers (rewards, rest site, merchant, event, one-off, treasure relic)
  as roots; the state checksum covers none of them, so a copy can pass its checksums and still diverge. Completed
  `TaskCompletionSource`s must be replaced after a write-back. A copy is taken only when the room is idle.
- **`TestMode`** changes game logic (auto-picked rewards, test events, no checksums); never use it to go faster.
  A combat win writes progress even with saving off (`SaveManager.UpdateProgressAfterCombatWon`).
- **Out-of-combat inputs** are net messages, not net actions, except map votes, relic picks, the next-act vote,
  potions and console commands (design section 6).
- **v0.115.0** (V0115-SUPPORT.md): end-of-turn hook actions are held back (IDs can shift), co-op shop exit waits for
  every player, buying withdraws your map vote, new `play` and `drink` console commands, a points value in an event
  the old tapes don't record, progress save v27. Recording hooks were not renamed.
- **Runtime:** the game ships `System.IO.Compression.Native`, so `BrotliEncoder` and `GZipStream` are available to
  mods without shipping native code (checked on Windows only).
- **Linux:** one unexplained crash in the old `back-cases` sweep; if it recurs, keep the core dump.

## The old world's sessions and where their work is

On 2026-12-11 every session of the old world is archived except the old parent ("Cairn replay parent session") and
the solomon nightly fix. An archived session can be reopened from the app's Archived list, but everything worth
keeping is in the places below. "Notes" means a folder under
`C:\Users\jacob\AppData\Local\Claude-Data\claude_pzs8sxrjxfjjc\side-session-notes\` (shortened `notes\`).

| Session | State | Where its work is | For the new world |
|---|---|---|---|
| Cairn replay parent session | **Open** until the new parent starts | Its ~45 notes: `notes\local_24d66067-c0c5-4b55-93fb-e9b94250b717\` (seek, simulator, co-op, console, mods, played runs, builds per game version) | The history of every old-world decision; read notes by topic as needed |
| Fix the solomon nightly: grouping, re-record, trigger | **Open**: finished 2026-12-11 (full run 48712105161: replays start, re-record 15/15, sweeps 12/12, 3 replays worse; sts2-envs `TEST-LOG`, d566e7a) | sts2-envs `ci\solomon\`, `.github\workflows\solomon.yml`, `TESTING.md` | The CI machinery is reused for the new lane; the old lane becomes the frozen baseline once it runs green |
| Testing gaps (test-standard) | Archived | sts2-envs `TESTING.md` "Top gaps (2026-12-10)" (the full list) and `TEST-PLAN.md`; notes `notes\local_a6830436-a782-473b-b3dc-56346b5585a9\` (full regression, re-record gate and round trip, shared judge, Back sweeps, schemas, T0) | The bar the new suite must meet. Gaps for both worlds: co-op Back never tested; no complete T3 run passed yet; co-op mod net messages without a tape |
| Seek and back session & testing | Archived | cairn-old-spgn `playback/docs/BACK-ROOM-LOADS.md`, `UNDO-VIA-SIMULATOR.md` §8.11–8.40, sweeps in `playback/tools/sweeps/` with baselines; notes `notes\local_7d88d047-2b44-4128-bd34-d3a55ec98b46\` (`handoff-2026-12-11.md`: final sweep state and open items, incl. `engine-moves.tsv` missing from installs and the v0.111 package) | Back's design (11.4) ports this; the sweeps are the Back-time baseline |
| Reward-screen Back from in-memory copies | Archived | UNDO-VIA-SIMULATOR.md §8.18, 8.21, 8.28, 8.33; notes `notes\local_8077fc8d-edea-41e0-aeba-2fefb909bdaa\` | Room and event copies to port |
| Measure Back room-load speed-ups from UndoAndRedo | Archived; merged as Playback 0.9.117 | UNDO-VIA-SIMULATOR.md §8.38, BACK-ROOM-LOADS.md (load timings) | The covered, faster room load to port |
| The Hunt's card rewards after a mid-fight load, and its two sessions (L865 room saves, L865 floor 4) | Archived; pushed as Playback 0.9.118–0.9.119 | UNDO-VIA-SIMULATOR.md §8.37, 8.39, 8.40; `playback/tools/sweeps/savediff.py`; notes `notes\local_00467807-0a0a-4df6-aa7e-29650b35a694\` | Engine and loader work: not needed by the new mods, but it raised the old replay-coverage baseline. `savediff.py` (game save vs save, field by field) is useful for checkpoints |
| Prototype C# seek using the game's own code, and profile-check | Archived | cairn-old-spgn `playback/docs/GAME-SEEK.md`, `PROFILE-CHECK.md`, `playback/src/CairnPlayback/GameSeekCache.cs` (flag `--cairn-game-seek`) | Superseded by checkpoints in the tape; its load path and counters code start the new Playback's seek |
| Design a recording format beyond SPGN (the session that wrote this hand-over) | To be archived once the new parent starts | This repository's `docs/`; cairn-old-spgn `spec/design/HANDOFF-next-format.md` | — |
| Assess what v0.115 support needs | Archived | sts2-envs `docs/V0115-SUPPORT.md` | v0.115 comes after v0.114 (decided) |
| STS2 mod rules: what we must do to comply | Archived | sts2-envs `docs/MOD-RULES-COMPLIANCE.md` | R1–R5 apply; its open question was about the engine's game-derived data, not relevant here |
| Fix seedfind: act-1 roll and Ancient event slot | Archived | Upstream pull request [tfriedel/spire-mentor#60](https://github.com/tfriedel/spire-mentor/pull/60) (open) | Engine only; not needed by the new mods |

## Decided for the start (the user, 2026-12-10)

1. **Target game v0.114.0 first**; v0.115.0 after.
2. **The folder swap**: prepared, not yet run. sts2-envs finds the old monorepo under either name (c60aec0), and
   `sts2-envs\tools\Swap-CairnFolders.ps1` (`-WhatIf` first) renames `cairn` to `cairn-old-spgn` and `cairn-next` to
   `cairn` and repairs the worktrees. It runs from a terminal outside both folders, after the session that wrote this
   hand-over is archived. Once it has run, start the new parent in `Development\cairn` and update the docs, both
   `CLAUDE.md` files, sts2-envs `TESTING.md` and the memory note that still name `cairn-next`.
3. **Start two sessions at once**, each in its own worktree of this repository: (a) the `.cairn` format spec,
   registry and vectors with `src/Cairn.Tape` (design 11.3 step 1); (b) the scenario inventory and the old world's
   baselines for the four measures (design 12.1–12.2), working read-only in cairn-old-spgn and sts2-envs and writing
   its results to `docs/MIGRATION-MEASURES.md` here. They touch different files and need nothing from each other.
4. **The previous room's copies** (design 11.5) are left out for now.
5. **Turn off old-world CI now; retire the old world's resources** once its migration work is done (the user, 2026-12-11): tokens,
   secrets, workflows, the old CI lane and worktrees, then archive the repository. See "Retiring the old world's
   resources" below.

The new parent session starts those two sessions; this hand-over is its brief.

## Retiring the old world's resources

The new parent also cleans up what the old world leaves running or holding access, **once the old world's work for
the migration is done**: the old baselines (design 12.2) are measured and every old scenario is re-recorded with the
old Playback and the new Recorder. Make the list now, show it to the user, and retire each item only on the user's
yes. Revoking a token and deleting a secret are done by the user on GitHub (Settings pages); the session never
handles token values and never prints them.

### Old-world CI: off now, by hand when needed (the user, 2026-12-11)

The user doesn't want old-world CI to run without a good reason, so turn the automatic runs off **first thing**, not
at the end. As of the swap, these still run on their own:

- **The solomon nightly, every day.** sts2-envs `solomon.yml` has a cron (09:30 UTC), and solomon's
  `cairn-nightly.timer` starts it again at 09:45 UTC. The gate skips a nightly only when that tip passed a full run
  *in the last 20 hours*. cairn-old-spgn's main no longer moves, so this means a full regression of the same frozen
  commit every day: replays, simulator and sweeps, hours of the runner. Turn it off. Remove the `schedule:` block
  from `solomon.yml`, or make the gate skip when a full run of that sha has passed *at any time*, an sts2-envs
  commit. Don't use `gh workflow disable solomon.yml`: that also blocks the runs started by hand. Then the user
  removes the timer on solomon. The user ran its installer on 2026-12-11. The solomon session (which can't read
  `cairn-ci`'s units as `jacob`) saw no nightly start that day, so it may not have taken effect. Check with
  `sudo systemctl --user -M cairn-ci@ list-timers --all`, then:

  ```bash
  sudo systemctl --user -M cairn-ci@ disable --now cairn-nightly.timer
  sudo rm -f /srv/cairn-ci/.config/cairn-nightly.env /srv/cairn-ci/.local/bin/cairn-nightly.sh \
    /srv/cairn-ci/.config/systemd/user/cairn-nightly.service /srv/cairn-ci/.config/systemd/user/cairn-nightly.timer
  sudo systemctl --user -M cairn-ci@ daemon-reload
  rm -rf /tmp/cairn-nightly
  ```

  The user then revokes the timer's fine-grained token (sts2-envs only, Actions read/write) on GitHub. If the new
  lane later wants a nightly, it gets its own trigger and token.
- **Stays on: the runner and the prune.** `cairn-ci-runner.service` (the self-hosted runner for sts2-envs; it runs
  only jobs sent to it) and `cairn-ci-prune.timer` (weekly podman and cache prune) are `cairn-ci` user units, kept
  running by linger. The new lane reuses both, so leave them. If solomon is ever retired, the full undo is at the
  top of sts2-envs `ci/solomon/setup-solomon.sh`. No system cron is involved: solomon has no crontab.
- **On each push to cairn-old-spgn's main:** `solomon-dispatch.yml` (a premerge solomon run, for changes under
  `playback/`, `recorder/`, `spec/` or `engine/`), plus `engine-ci.yml` and `engine-cairn-sim-native.yml` (for
  `engine/` changes). The frozen repository is pushed only to keep the old mods runnable for re-recording, so these
  rarely fire, and when they do they check a real change. Keep them until the repository is archived, or disable
  them in its Actions tab if the user prefers.

A good reason to run the old lane is a run asked for by hand. Start one from sts2-envs' Actions tab
(`workflow_dispatch`, any tier) when the old baselines are measured (design 12.2), when an old-world fix needs
checking, or to freeze one last green full run as the baseline. Nothing else needs a scheduled run.

| Resource | Where | What it does | Retire by |
|---|---|---|---|
| `SOLOMON_DISPATCH_TOKEN` (fine-grained token: sts2-envs only, Actions read/write) | Actions secret in cairn-old-spgn; the token itself under GitHub > Settings > Developer settings > Fine-grained tokens | cairn-old-spgn's `solomon-dispatch.yml` uses it to start sts2-envs' `solomon.yml` on each push to main | The user revokes the token and deletes the secret. If the new repository needs a dispatch, it gets its **own** new token and secret (sts2-envs `ci/solomon/README.md` setup step 3); never move the old one |
| cairn-old-spgn's workflows (`solomon-dispatch.yml`, `engine-ci.yml`, `engine-cairn-sim-native.yml`) | cairn-old-spgn > Actions | Run on pushes to the frozen repository | Disable them in the Actions tab (or let archiving the repository stop them) |
| The old lane of solomon | sts2-envs `.github/workflows/solomon.yml` (cron 09:30 UTC, dispatch), `ci/solomon/cairnci.py`, `regression/manifest.json` | Full regression of cairn-old-spgn's main (nightly until turned off, above) | Its nightly goes off first (above). Once the baseline is frozen, point the lane at the new repository or remove the old path. An sts2-envs change: commit and push there per its rules |
| `cairn-nightly.timer` and its token (a second fine-grained token, sts2-envs only, Actions read/write) | solomon: `cairn-ci`'s user timer, `~/.config/cairn-nightly.env`; `ci/solomon/cairn-nightly.sh` | Starts the nightly at 09:45 UTC because GitHub's cron is unreliable | Disabled first (above). If the new lane wants a nightly, reuse the timer and token for it; if not, the user deletes the env file and revokes the token |
| Old-lane caches and inputs on solomon | solomon: podman images, caches, tapes synced by `ci/solomon/sync-inputs.sh` | Inputs for the old regression | The weekly prune removes old images; delete old tapes and caches by hand only after the baseline is frozen and only with the user's yes (tapes are the user's data) |
| Local worktrees of the old monorepo | `cairn-old-spgn\.claude\worktrees\` (26 at the swap) | Old sessions' checkouts | List them with `git worktree list`; remove only those whose branch is merged into `origin/main` and clean (`git worktree remove`, never `--force` without asking) |
| The GitHub repository cairn-old-spgn | github.com/jacobmetrick/cairn-old-spgn | The frozen old world | Archive it (read-only, reversible) on the user's yes, after the items above. Don't delete it: old tapes and baselines point at it |
| Engine fork branches | jacobmetrick/spire-mentor `cairn/*` | The old monorepo's engine subtree work | Leave them; the upstream pull request (tfriedel/spire-mentor#60) is still open |
