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

## Open threads from the old world's sessions

| Thread | State | For the new world |
|---|---|---|
| Solomon nightly (grouping, re-record, trigger) | A test run was in progress on solomon at hand-over (session still open) | The CI machinery is reused for the new lane; the old lane becomes the frozen baseline once it runs green |
| Testing gaps (test-standard) | A list of open gaps, kept in sts2-envs `TESTING.md` | Gaps that matter for both worlds carry over: co-op Back never tested, v0.113 rooms missing from Back sweeps, no full `Test.ps1 full` or nightly run end to end yet, co-op mod net messages without a tape (played run 10) |
| v0.115 support | Assessed, nothing built | Which game version the new mods target first is an open question (below) |
| Mod rules compliance | Report done; one question left about the engine's game-derived data | Not relevant to the new mods (no engine); R1–R5 apply |
| C# game-save seek | Prototype in the old Playback (`GameSeekCache`, flag `--cairn-game-seek`) | Superseded by checkpoints in the tape; its load path and counters code are the starting point for the new Playback's seek |

## Decided for the start (the user, 2026-12-10)

1. **Target game v0.114.0 first**; v0.115.0 after.
2. **The folder swap is put off**: the new repository stays at `cairn-next` for now.
3. **Start two sessions at once**, each in its own worktree of this repository: (a) the `.cairn` format spec,
   registry and vectors with `src/Cairn.Tape` (design 11.3 step 1); (b) the scenario inventory and the old world's
   baselines for the four measures (design 12.1–12.2), working read-only in cairn-old-spgn and sts2-envs and writing
   its results to `docs/MIGRATION-MEASURES.md` here. They touch different files and need nothing from each other.
4. **The previous room's copies** (design 11.5) are left out for now.

The new parent session starts those two sessions; this hand-over is its brief.
