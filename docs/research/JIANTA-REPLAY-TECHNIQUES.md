# 尖塔replay's techniques, and which Cairn Playback should take (2026-12-13)

尖塔replay (Workshop 3828873686, author 樱井咲夜) is closed source and has no licence. Its loader DLL loads one of three
embedded payloads with `AssemblyLoadContext.LoadFromStream`, which the Workshop rules in the root `CLAUDE.md` forbid
for Cairn. This page reads the v1.4.0 payload it runs on v0.111.0 (`payload-Previous`, decompiled outside the repo at
`C:\Users\jacob\Development\replay-mods\decompiled\SpireReplay-sakuya\`) and notes where `payload-Beta` differs. It is
read for ideas only: no code of it is copied into Cairn. File references below are to that decompile
(`NativeReplayPlayer.cs` is `SpireReplay.Playback/NativeReplayPlayer.cs`) or to this repository.

## Summary

- **Most of the seek gap was a mismatch in what was measured.** REPLAY-MODS-MEASURES compared 尖塔replay's seek
  inside an open replay (0.31–0.38 s) with Cairn's seek from the main menu (0.9–1.0 s). Cairn's own seek inside an open
  replay (`StepBack.LoadInPlaceAsync`: the overlay's floor seek and every Back by load) measured today on the same
  reference tape takes **0.20 s median for the load (0.14–0.45 s) and 0.30 s median to the target**. That is as fast
  as 尖塔replay or faster.
  尖塔replay's room seek does what Cairn's in-place load does. It tears the run down in place, with no main menu. Then
  it builds the run from the room's checkpoint with the same calls as the game's `NGame.LoadRun`. It reuses neither the
  run nor the scene nor the combat, and it doesn't fast-forward at all when it seeks to a room's start.
- **Cairn's 0.7–1.1 s cold seek is the game's asset preloads.** `LoadRun` takes 657–792 ms from the main menu
  against 146 ms in place, where `BackLoadNoPreloads` skips the preloads. 尖塔replay pays this cost too: its first
  open takes 3.6 s.
- **Back uses the same technique in both mods.** Both write back a reflection field copy of the run's object graph
  into the same objects. Cairn's version came from the old world. Cairn's write-back is faster: a 34 ms median against
  0.16 s. Cairn also covers more: room copies, and loads everywhere else. 尖塔replay refuses a Back once the fight is
  over. One idea is new: 尖塔replay **restarts the fight's turn loop itself** after a write-back. Cairn 0.18.4 loads
  instead when the turn loop's stage differs from the copy's.
- **Its save sandbox is wider than Cairn's.** Cairn keeps the progress and puts it back. 尖塔replay swaps in a scratch
  `ProgressState`, scoped by an `AsyncLocal`, and blocks every save mutation, metrics upload, stat and achievement by
  name. Reading the game for this showed a **real gap in Cairn**. `RunManager.OnEnded` uploads a daily run's score
  outside its `ShouldSave` guard. Cairn loads a daily checkpoint with its `DailyTime`, so a replay of a daily tape to
  its end uploads a score under the viewer's account. Confirmed in the game and **fixed in Playback 0.25.1**
  (`DrivenRunGuards`).
- **Its attempt tree is like the Recorder's resume planning.** Both hash a canonical save at every save and every
  load. Its "final attempt" bug isn't about the user's Save & Quit. It takes the newest segment as the kept route. The
  last four segments of run `SYMXBW3YFNXA` are empty reloads, made after the run had ended (the measurement's loads of
  the run's saves), and the last one is at floor 4.
- **Ranked changes for Playback** are at the end. The daily score guard is done (0.25.1). The other two candidates were
  measured and are not worth building (section 7):
  - A turn-loop restart would help only co-op Backs across a turn's end (about 0.6 s each), and 尖塔replay's restart
    refuses that case.
  - Skipping the preloads on the first seek saves 0.2–0.3 s once per launch, but the replay after it stalled every
    time.
  No new seek work is needed for in-replay seeks.

## 1. Seek inside an open replay

### How it works

A whole-run archive (`ReplayArchive.FullRun`) is a list of **segments**, one per room entry. Each segment holds a
checkpoint, which is the game's `CombatReplay` with its `SerializableRun`, written with the game's `PacketWriter`
(`RunFlowRecording.cs` 643–660). Its inputs are then packed game actions, choices and out-of-combat operations.

- `SeekFull(segmentId, inputIndex)` (`NativeReplayPlayer.cs` 2457): inside the current segment, toward a target ahead
  of the cursor or one with an in-memory combat checkpoint at or before it, it is a navigation request. That restores
  the checkpoint and plays forward (section 2). For any other segment it runs `SwitchFullCore`.
- `SwitchFullCore` (2472): `StopSession(session, returnToMenu: false)`, then two frames, then `StartFullCore` with
  the original progress kept.
  - `StopCore` (1287) cancels the feed, waits for the session's native tasks to drain (`full.CancelAndDrain`), and runs
    `RunManager.CleanUp(false)`.
  - It puts a plain `ColorRect` in the root scene container and waits two frames. No main menu, no fade.
- `StartFullCore` (2276):
  - It decodes the target segment's checkpoint and makes a new scratch progress (section 3).
  - It calls `RunState.FromSerializable` and `RunManager.SetUpReplay`, then sets `ShouldSave` to false by reflection,
    turns the combat replay writer off and disables combat state sync.
  - It awaits `PreloadManager.LoadRunAssets` and `LoadActAssets`, then calls `RunManager.Launch()` and
    `NRun.Create(state)`.
  - It awaits `GenerateMap()`, then fast-forwards the action, hook, checksum, choice and reward IDs from the
    checkpoint.
  - It starts `LoadIntoLatestMapCoord(...)` **without awaiting it** (`full.RoomLoad`, 2362). It then marks the session
    ready and starts `FeedFull`.
- `FeedFull` (2518), when the seek lands at the segment's start (input 0, the case measured), waits until the room
  node exists (`NRun.Instance.CombatRoom` or `EventRoom` …), then pauses. Only when the target is an input inside the
  segment does it run with `Engine.TimeScale` 8 (`EffectiveSpeed`, 1796; set at 2372) until it reaches the input.

The game's `NGame.LoadRun` (v0.114.0 `sts2.dll`, decompiled with ilspycmd) is the same sequence:
`LoadRunAssets`, `LoadActAssets`, `Launch`, `SetCurrentScene(NRun.Create)`, `GenerateMap`, then an awaited
`LoadIntoLatestMapCoord`. Cairn calls exactly that (`playback/src/CairnPlayback/CheckpointLoad.cs`), after
`SavedRun.SetUp` in place of `SetUpReplay`.

### Why it takes 0.3 s

It reloads the room as Cairn does. What it saves comes from where it is measured:

- **Preloads are free on later seeks.** The run's and act's assets are loaded already, so `LoadRunAssets` and
  `LoadActAssets` have little to do. Cairn skips them outright on an in-place load (`BackLoadNoPreloads`).
- **No JSON.** The checkpoint is the game's packet form. Cairn parses a save's JSON
  (`SaveManager.FromJson<SerializableRun>`), which costs 2 ms median warm (below) and 200–250 ms the first time in a
  launch.
- **The clock stops earlier.** The harness stopped on the first frame the mod reported ready on the target floor
  (REPLAY-MODS-MEASURES). The session is ready before the room has finished loading, because the room load isn't
  awaited. Cairn's seek stops when the room is ready for a decision: 3 quiet frames, and in a fight the player's turn
  (`Seek.WaitReadyAsync`, 26 ms median).

It reuses nothing. `RunManager.CleanUp` drops the run, a new `NRun` replaces the scene, and the combat is made again
by the room's entry. It skips the main menu, the fades and the save file. Cairn's in-place load skips those too, as
design 11.4 requires ("Cover, never leave the run").

### Cairn, measured today

Game v0.114.0, Playback 0.25.0 (env `rm-base`, reference tape `7X40QM2N7HKV`, headless, this PC):

| What | How | Total | open | save | set-up | `LoadRun` | ready |
|---|---|---|---:|---:|---:|---:|---:|
| Seek from the main menu, floors 19 / 30 / 46 | `--cairn-check-seek=19,30,46` | 1.12 / 0.69 / 0.69 s | 0 ms | 250 / 7 / 4 ms | 18 / 1 / 0 ms | 792 / 657 / 679 ms | 50 / 28 / 8 ms |
| Load in place (a Back into the previous room, every room: 50 Backs, 43 load lines in the log) | `--cairn-check-back=first:1` | load 201 ms median (141–452) | 0 ms | 2 ms | 0 ms | 146 ms (110–369) | 26 ms (p90 114) |
| The same, from the Back to the game idle at the target (with the replay of the few decisions after the checkpoint) | | 297 ms median, p90 399, max 744 | | | | | |

Teardown (`RunManager.CleanUp`) took 1 ms median, the script 3 ms and the decode 1 ms. The overlay's floor seek during
a replay goes through the same `StepBack.LoadInPlaceAsync` with preloads skipped. So it is this load plus the loading
screen, which wasn't measured in a window here.

**Where the cold seek's 0.7–1.1 s goes.** `LoadRun` with the preloads (each preload ends in a full garbage collection:
`BackLoadNoPreloads`'s comment, REPLAY-SPEED.md section 1: 551 → 275 ms) and the first read of the save JSON in a
launch (250 ms, then 4–7 ms). The first seek of a launch also pays the game's asset warm-up (MIGRATION-MEASURES "Seek
to a room": 1.3–1.8 s).

### Verdict

- **Skip** the in-replay seek redesign. Cairn's in-place load is already 0.2 s. To reuse the run, scene or combat
  across rooms, the game would have to load a save into a live run, which it can't do. Design 11.4 ruled it out:
  "keep the run alive across a Back … the game cannot load a save into a live run".
- **Skip** storing checkpoints in the game's packet form. It saves about 2 ms warm, and the JSON save is what the
  format and the Recorder's resume hash are built on.
- **Skip** not awaiting the room load. It would make the number smaller without making the player wait less. Cairn's
  check needs the room ready.
- **Measure, then maybe adapt:** skip the preloads on the first seek too (ranked change 3).
- **Fix the record:** the REPLAY-MODS-MEASURES line "three times Cairn's checkpoint seek" compares unlike things. It
  now points here.

## 2. Back: in-memory combat checkpoints

### What it copies, and when

A `PlaybackCheckpoint` (`PlaybackCheckpoint.cs`) is five parts:

1. **`PlaybackStateGraph`** (`PlaybackStateGraph.cs`, made through `PlaybackSnapshotRuntime.Snapshot`).
   - Roots: the `CombatState`, `CombatManager.History` and `PlayerChoiceSynchronizer._choiceIds`.
   - It walks every reachable object whose type is a mutable `AbstractModel`, `RunState`, `RunRngSet`,
     `ExtraRunFields`, `RelicGrabBag`, a `System.Collections` type, or a type in the game's `Entities`, `Combat`,
     `Random`, `Odds`, `MonsterMoves`, `Localization`, `ValueProps` and `Runs.History` namespaces.
   - For each one it keeps every instance field's value (cached `FieldInfo[]`) and clones every array. Each `Rng` is
     kept as `ToSerializable()`.
   - It never walks Godot objects, delegates, tasks, reflection or threading types. In `RunState` it skips
     `_currentRooms`, `Acts`, `Map` and `UnlockState`.
   - Restore writes the values back into the same objects: arrays first, then fields, then the `Rng`s.
2. **The action IDs**: the next action and hook IDs and the action queue synchronizer's `CombatState`.
3. **`PlaybackCardDbSnapshot`**: `NetCombatCardDb`'s two maps, next ID and pile subscriptions. It is restored before
   and after the graph.
4. **`PlaybackCombatLifetimeSnapshot`**: what the graph can't reach.
   - `CombatManager._turnState`, with its in-progress flags and the players ready to end the turn or begin the enemies'
     turn.
   - The room's pre-finished flag and gold proportion, and the win time.
   - The checksum tracker's ID and its local and remote lists.
   - The received choices, hook actions and deferred actions, and the reward sets' states.
   - The monsters that share the run's RNG.
   - It refuses to capture while a choice, hook or reward is pending.
5. **`PlaybackCombatViewSnapshot`**: the combat screen. `DetachCurrent` frees the card nodes, and `Restore` makes them
   again with `NCard.Create`.

`TryCaptureFullCheckpoint` (`NativeReplayPlayer.cs` 2102) captures one copy at every safe boundary in a fight: the
player's side, play phase, not starting or ending a turn. It captures another before each action executes
(`BeforeFullActionExecute`, from a Harmony hook). It keys the copies by input index and clears them all when the
combat changes. There's no budget: a long fight keeps every copy until it ends.

The restore (`ProcessFullNavigation`, 2180; `PlaybackCheckpoint.Restore`) goes like this:

1. It pauses the executor and skips any open reward sets.
2. It waits up to 240 frames for the action queue and the turn's end phases to be idle.
3. It writes the graph back, then the lifetime state, and re-subscribes every creature, card and pile to the state
   tracker.
4. It rebuilds the views.
5. Last, **`ResumeTurnLoopIfNeeded`**. If the turn loop's task has finished, or is waiting on signals that no longer
   fit, it makes new end-turn and begin-enemy-turn completion sources. Then it starts a new loop of its own,
   `ContinueFromPlayerBoundary`, which calls the private `CombatManager.AwaitTurnEndAndSwitchSides` and `StartTurn` by
   reflection, and stores it as `CombatManager._turnLoopTask`.

Back is refused once the fight is over: `CanRestore` needs the same segment, world version, combat and room, and the
parent operations unchanged. Then the UI says to use a node jump.

### Cost

Measured: Back one action, 0.16 s (REPLAY-MODS-MEASURES, three launches). The capture time is summed in
`session.CaptureMilliseconds` but wasn't read out. Cairn's `Memento` is the same walk (ported from the old world's
`UndoMeasure.cs`). Its capture was about 3% of a sweep's profile (REPLAY-SPEED.md section 3), and its write-back is a
34 ms median for a whole Back (MIGRATION-MEASURES "Back time"). Most of 尖塔replay's extra time is likely the view
rebuild and its waits for frames. It also captures before every action, as Cairn does.

### Risks

- **A graph walk copies what it reaches, not what matters.** An object that the copy doesn't reach (outside the
  namespaces, behind a Godot object, or created after the capture) isn't rewound. 尖塔replay patches the known holes
  one by one: the card DB, the turn state, the shared-RNG monsters and the state tracker's subscriptions. Cairn's
  `Memento` has the same exposure. Its old-world audit (UNDO-VIA-SIMULATOR §8.2) found 3,897 of 3,897 write-backs
  exact.
- **Mods' own state.** A mod's statics and non-model objects are outside both mods' roots. Cairn handles this
  generically: on a tape that keeps mod state, it loads instead where that state is live (`ModStateSpans`).
- **No budget.** All copies are held until the fight ends. Cairn has a 256 MB budget (`FightCopies.Trim`).
- **The turn loop restart.** It re-implements the game's private loop from two private methods. If the game changes
  that loop, the restart silently runs the old shape. Two loops at once would corrupt the fight: 尖塔replay checks
  that the old task is finished and throws otherwise.
- **Beta** drops the `MultiplayerScalingModel.OnCombatEntered` call after restore
  (`PlaybackCombatLifetimeSnapshot.cs` in `payload-Beta`). Re-entering scaling on each Back was presumably wrong for
  co-op.

### Verdict

- **Skip** the snapshot itself: Cairn already has it, and it's faster and wider.
- **Adapt, after measuring:** restart the turn loop after a write-back whose loop stage differs. Cairn 0.18.4
  (`FightCopies.TurnStage`) loads in that case. The design parked a loop restart over an **ended** fight
  (cairn-old-spgn UNDO-VIA-SIMULATOR §8.18). Inside a live fight the case is narrower:
  - the combat is live;
  - only the loop's task and its two signals are wrong;
  - the restart starts from a player-play boundary, which 尖塔replay checks with `IsPlayerPlayBoundary`.

  The gain is each such Back going from a load of about 1 s ("Room load into a fight with no copy", 1.01 s median) to
  a copy of 34 ms. Count those Backs first: the sweep's `back-*.tsv` tags them `load-in-fight`, but that tag mixes in
  choices paused inside an action. It is game-generic and names no mod.
- **Skip** capturing at every safe boundary in addition to before each action. Cairn's copies before each decision
  already cover every Back target.

## 3. Save sandbox

### How it works

- **A scratch progress.** At a session's start, `CreateScratchProgress` (`NativeReplayPlayer.cs` 920) round-trips
  `SaveManager.Instance.Progress` through the game's JSON into a new `ProgressState` and sets it as
  `SaveManager.Instance.Progress`. The original is kept and goes back at the end (`Restore`, 1397) and before a return
  to the menu. Each room switch makes a new scratch copy from the kept original (`StartFullCore` with
  `originalOverride`). So nothing a replay does to progress carries from one room to the next.
- **A scoped getter.** `ReplayExecutionContext` (`ReplayExecutionContext.cs`) is an `AsyncLocal` frame holding the
  scratch progress and a cancellation token, entered by the feed (`FeedFull`) and the start. `ReplayScratchProgressGetter`
  patches the progress getter to return the scratch copy inside that context. Work that leaves the replay, like the
  return to the menu, runs under `ReplayExecutionContext.Detach()`.
- **Write guards**, active whenever a replay session runs or the current async flow is a replay's (`IsProtected`):
  - `ReplayVoidWritesGuard` skips:
    - every public void `SaveManager` method named `Save*`, `Delete*`, `Mark*` or `UpdateProgress*`, plus
      `IncrementNumReloads`, `ResetTimelineProgress` and `ResetFtues` (`GuardTargets.IsSaveMutation`);
    - `RunHistorySaveManager.SaveHistory` and `ProgressSaveManager.SaveProgress`;
    - every void `Upload*` and `Increment*` on `MetricUtilities`, `StatsManager` and `SteamStatsManager`, and every
      void method on `AchievementsHelper`.
  - `ReplayAsyncWritesGuard` returns a completed task for:
    - the matching `Task`-returning `SaveManager` methods;
    - `RunSaveManager.SaveRun`;
    - every `DailyRunUtility.Upload*`.
  - **Beta** adds `ReplayProgressResultGuard` for `SaveManager.UpdateProgressWithRunData` and
    `ProgressSaveManager.UpdateWithRunData`, which return a result and so slipped past both name filters in v1.4.0.

### Cairn today

- `SavedRun` sets the run up with `shouldSave: false` and no `IncrementNumReloads`.
- `ReplayProgress` (`playback/src/CairnPlayback/Ui/ReplayProgress.cs`) keeps the progress as JSON and puts it back
  when the session ends. While the replay lasts, it blocks `ProgressSaveManager.SaveProgress`,
  `AchievementsUtil.Unlock` and the three `MarkXAsSeen` methods.
- The unattended check has no session and changes nothing, since its envs are throwaway.

**The gap.** `RunManager.OnEnded` (v0.114.0 and v0.115.0, decompiled) runs progress, history, metrics, achievements
and the current run's deletion inside `if (ShouldSave)`, so Cairn's `shouldSave: false` covers those. But:

- `if (DailyTime.HasValue)` comes after that block and calls `DailyRunUtility.UploadScore` whatever `ShouldSave`
  says.
- `SavedRun.SetUp` passes `save.DailyTime` (`SavedRun.cs` line 36). So a replay of a daily run that reaches its end
  (death or victory) posts a leaderboard score.
- The game posts only one score per player per daily (`ShouldUploadScore`). That makes it harmless for a player
  replaying their own daily. A tape someone else recorded, imported for a day the viewer hasn't played, would post
  under the viewer's account.

**Confirmed and fixed (Playback 0.25.1, 2026-12-13).** The route-A daily `25_11_2026_1P` was re-recorded by a replay,
so its saves have no `dailyTime` and never reach the upload. A test copy with `dailyTime` put into its 14 checkpoint
saves (env `cn-drg-daily`, Steam off) replayed clean to its death (174 of 174 checksums). The log shows the game
calling `DailyRunUtility.UploadScore` there, and `DrivenRunGuards` skipping it. A tape recorded live from a daily
keeps `dailyTime`, so before 0.25.1 its replay would have posted.
`CheckUpdateEnemyDiscoveryAfterLoss` also writes to progress in memory outside the guard. Cairn's restore puts that
back.

### Verdict

- **Adopted, narrowly (0.25.1):**
  - `DrivenRunGuards` blocks `DailyRunUtility.UploadScore`, and, as belt and braces, the four
    `MetricUtilities.Upload*`, both `IncrementArchitectDamage` and `SaveManager.SaveRunHistory`, while Playback
    drives the run (`PlaybackStatus.Driving`), in the check too.
  - Alternatively, load with `DailyTime` null where nothing reads it. But the daily's modifiers come from the save, and
    `DailyTime` feeds the score, so a guard is safer.
  - These are game methods, so the guard is generic and names no mod.
  - Prefer an explicit list over 尖塔replay's name prefixes: a prefix rule misses methods by return type (its own
    v1.4.0 bug) and silently catches new ones.
- **Adapt later:** a scratch progress in place of keep-and-restore. Then reads during a replay would see the progress
  as it was at the replay's start, not as the replay changed it (for example, an enemy discovered by a replayed death,
  or `encounter_stats`). This matters only if something shown during a replay reads progress. Note it, don't build it
  now.
- **Skip** the `AsyncLocal` scoping. Playback drives one run at a time, and `DrivesRun` is the scope.

## 4. Attempt tree and the "final attempt" mistake

### How it works

- On every run save, `RunFlowRecording.Saving` (`RunFlowRecording.cs` 804) hashes the save. On `Saved`, it appends
  `RunSavePoint{Key, SegmentId, InputCount}`.
- The key (`RunFlowSaveKey.Create`) is a SHA-256 of the save's JSON with `save_time`, `run_time`, `win_time`,
  `num_reloads` and `map_drawings` removed and every object's keys sorted. The save is put through the game's JSON
  round trip first.
- A prefix on `RunManager.InitializeSavedRun` (`RunFlowLoadHook.cs`) hashes the loaded save the same way.
- The next segment made for that run (at the room's checkpoint, 694–728) looks the key up among the save points:
  - Found: the new segment's `ParentId` is that save's segment, and `ParentInputCount` its input count.
  - Not found: it has no parent.
  - Either way, `IsReload = true` and `SourceSaveKey` is the key.
- `RunFlowRoute.Build` (`RunFlowRoute.cs`) makes the **kept route** by walking `ParentId` back from
  `Recording.RetainedSegmentId`. Unlinked earlier floors are prepended with `GapBefore`. "Show all attempts" lists
  every segment by ID instead.
- `RetainedSegmentId` is set to **the newest segment**, both when a segment is made (728) and on every input appended
  (200).

The Recorder's resume planning works the same way:

- `TapeCatalog.PlanResume` hashes the loaded save (from a `RunState.FromSerializable` prefix) and the tape's
  checkpoint saves through the game's load round trip.
- It writes a Session: 0 continue, 1 rollback, 2 gap.
- The records the reload undid stay, marked superseded (format spec 5.6).

### Why run `SYMXBW3YFNXA`'s kept route is floors 0–4

The archive (`rm-play111-a`, `1797182470.spire-replay.json.gz`) holds 22 segments and `retainedSegmentId` 22.

- Inputs run as one sequence, 1–817, over segments 2–18. Segment 18 is floor 14 (Byrdonis elite, where the run ended,
  `completed: true`).
- There are two reloads during play:
  - **Segment 6 (floor 3, the shop).** It reloads key `43E8DFFD`, the save at segment 4's end. The 2-input segment 5
    is the undone attempt.
  - **Segment 11 (floor 7's elite).** It reloads `C883C277`, the save at segment 9's end; its first input is a resume.
    Segment 10, with 28 inputs, is the fight before the Save & Quit.
- **Segments 19–22 have no inputs.** They're reloads of the run's saves at floors 4, 9, 13 and 4 again (keys
  `BE76057F`, `2A4F0E69`, `719573EE`, `BE76057F`), made after the run had ended.
  - The archive was last written at 12:24:43, after play. Those are the measurement's loads of this run's saves:
    RunReplays' `LoadFloor`, installed alongside in that env, goes through the game's load and so through
    `InitializeSavedRun`.
  - Each load made a new segment and moved `RetainedSegmentId` to it.
  - The last, segment 22, traces 22 → 6 → 4 → 3 → 2 → 1: floors 0–4.

So the "final attempt" is the newest segment, not the one the run ended on. Any load of the run's save after the end
(another mod's, a tool's, a second look at a save) rewrites the kept route. It isn't the Save & Quit's doing: the
Save & Quit's segment 11 is on the route that ends at floor 14.

### Verdict

- **Skip** the tree: the Recorder already does save-hash resume planning, and Cairn's tape is linear with superseded
  records.
- **Keep the lesson.** The kept route should be the one that reaches the run's end: the RunEnd record (kind 23).
  Loads after a run has ended aren't attempts.
  - Cairn already never resumes a closed tape (`PlanResume` skips `TapeStatus.Closed`), and records nothing Playback
    drives (`DrivesRun`).
  - The open case: a load by another mod of an earlier save of a run still in progress. Cairn writes it as a rollback.
    That is what the game did, so that's right too.
- **One check worth adding** to the Recorder's tests: a load of an earlier save after the run is closed writes
  nothing. That is a test of today's behaviour, not a change.

## 5. Undo And Restart: the adapter Cairn must not have

`SpireReplay.Compatibility/UndoRecording.cs` binds to one named mod:

- It finds `UndoAndRestartCode.CombatSnapshot`, `UndoRedoManager.CaptureBeforeAction`,
  `ReplayCardSelector.GetSelectedCards` and `CardChoiceCheckpointService.InterruptActiveChoiceAsync` by type name.
- It patches them, and stores `UndoModVersion` from the manifest whose id is `"UndoAndRestart"` (lines 114–219).
- Its playback side (`UndoReplayTimeline`, `UndoSnapshotRuntime`, `UndoChoiceInterruptionRuntime`) replays that mod's
  undo, redo and re-pick.

This is a per-mod adapter, which the root `CLAUDE.md` ("Mods: generic handling only") forbids. If an undo mod's rewinds
can't be replayed through Cairn's generic paths (mod state, overlay-screen task completion, net messages), Cairn
lists it as unsupported (the root `CLAUDE.md`'s example is a `playback/docs/UNSUPPORTED-MODS.md`, not written yet) and doesn't model it.

## 6. Smaller things seen

- **A mod list check.** It compares sorted `ModManager.GetGameplayRelevantModNameList()` with the clip's
  (`NativeReplayPlayer.cs` 905), plus a model ID hash and game version (860–891). Cairn 0.25.0's `ModBuildCheck` is
  the same rule, with versions, and says why in Run History.
- **The fast-forward is at `Engine.TimeScale` 8** (`EffectiveSpeed`), with a 100 ms pause between inputs when
  watching. Cairn's fast-forward (x25, fast mode Instant, awaited tweens run to their end at once, REPLAY-SPEED.md) is
  faster. Nothing to take.
- **A seek inside a fight to a later point already played** restores the latest copy at or before it
  (`FullCheckpointAtOrBefore`), not only earlier ones. Cairn's turn seeks already write back a kept turn copy
  (`docs/TURN-SEEKS.md`).

## 7. Follow-up measurements (2026-12-13)

These were run to decide on ranked changes 2 and 3. All are headless, on game v0.114.0 and Playback 0.25.1, on this
PC with no other check running.

### 7.1 How often a Back loads because of the turn loop

A fight copy is written back only where the turn loop waits as it waited at the copy (`FightCopies.SameTurnStage`).
Otherwise the Back loads and logs "the fight copy of record #N was taken with the turn loop at …; not written back".

- **The whole Back sweep** (`new-back-cases.tsv`, all 10 cases, `tapes\rra17`, envs `cn-tl-back` and
  `cn-tl-back-coop`) was clean in every case, with 1,277 Backs. Not one Back refused a copy for the turn loop.
  - The 16 `load-in-fight` Backs are all Backs from a choice paused inside an action, which load by design. Each
    follows a `fight-copy+game` in the same chain.
  - In single player the loop's second wait passes at once, so a copy and the live fight always agree.
- **The sweep's co-op cases** Back only at room exits, so I ran co-op Backs inside fights too (env
  `cn-tl2-back-coop`): 743C77T9VBXN at `45:4,72:4,113:2,122:4,239:4,264:4,338:4,382:4` and 0HMKWXD21573 at
  `58:4,83:4,112:4,135:4,190:4`.
  - Both played on clean, with 50 Backs: 22 `fight-copy` (median 33 ms), 14 `fight-copy+game` and 14
    `load-in-fight`.
  - 35 copies were refused for the turn loop. In 12 of the 13 chains, the Back that crossed a turn's end (from the
    turn's first decision back over the end turn) loaded, in 0.24–1.49 s, median about 0.65 s.
  - In every case the turn loop stood waiting for the teammate's ready ("turn end signalled") while the copy had been
    taken before the turn's end ("turn end awaited"), or the other way round.
- **尖塔replay's restart doesn't cover this case.** `ResumeTurnLoopIfNeeded` starts a new loop only when the old
  loop's task has finished, or when both its signals are still pending. Otherwise it throws. Here the old loop is
  alive and waiting on the begin-enemy-turn signal.
  - A restart would have to abandon that live loop: replace its completion sources and leave the old task waiting
    forever.
  - Or it would have to drive the old loop on to where the copy's stage is.
  - Both go further than 尖塔replay does, inside the game's own turn machinery.
- **Verdict: parked.** The gain is co-op only: about 0.6 s on one Back per turn crossed while stepping back through a
  co-op fight. The risk is a fight with two loops, or a loop that never ends.

### 7.2 Skipping the asset preloads on a seek from the main menu

I used a throwaway build (not committed): `BackLoadNoPreloads` also skipped the run, act and room preloads while a
seek's `NGame.LoadRun` ran. Env `cn-xpre-seek` ran 24 launches, each a cold seek to floor 19, 30 or 46 on the two
seek-measure tapes (7X40QM2N7HKV, N5WQALPVD6BR from `tapes\playback`), then the replay to the tape's end. The two
builds alternated, twice through. Each launch seeks both tapes, so the first seek of a launch is the cold one a player
gets from Run History, and the second is a different run in the same launch.

| Floor | First seek of a launch: preloads / skipped | Second seek: preloads / skipped | `LoadRun`, first seek: preloads / skipped |
|---|---|---|---|
| 19 | 1.11 / 0.90 s | 0.86 / 0.30 s | 768 / 537 ms |
| 30 | 1.22 / 0.99 s | 0.83 / 0.34 s | 840 / 590 ms |
| 46 | 1.00 / 0.72 s | 0.91 / 0.68 s | 754 / 427 ms |

Each cell is a median of 4. Every seek landed clean.

- **The gain is about 0.2–0.3 s on the cold seek a player sees**, once per launch. The first seek still pays the
  game's first loads of that run's assets as they are used. The second seek gains more (0.5 s), because the game
  already has much of it loaded from the first.
- **Every replay after a skipped-preload seek stalled.** That was all 12 launches with both tapes each, 24 replays. In
  each, the replay waited 20 s for its next room entry and stopped "stuck: the game did not reach this point", while
  the game showed itself in that room, idle (`WaitWatch`: "room RestSiteRoom (stack 1), floor 47; changing rooms False;
  executor idle"). The 24 replays after a normal seek were all clean.
  - So the game entered the room without the replay seeing its `RoomEntered`, or entered it differently. The cause was
    not looked into further.
  - A Back's load can skip the preloads safely because the run's assets are already loaded in that launch.
- **Verdict: not built.** The gain is a quarter of a second once per launch, under a loading screen, against a broken
  replay whose cause is unknown.

### 7.3 Playback's use of private game members, and what happens when they change

Playback already reaches into the game's private fields and methods in about 33 files, roughly 70 places. For
example:
- Run History's patches (`RunHistoryTapes`, 17);
- the screen driving (`UiDriver`, 9);
- the fight copies' screen and turn-loop reads (`FightCopies`, 8);
- the input guard (`ReplayInputGuard`, 5);
- the event fight load (`RunManager.EnterRoomInternal`, `ExitCurrentRooms`);
- the combat leftovers (`PlayerCombatState._stars`, `TurnNumber`'s backing field);
- `Memento` itself, which copies every private field it reaches by design.

What happens when the game changes one of them:

- **Most fail safe**, because the member is looked up once into a nullable field and the feature is skipped when it's
  missing. Examples:
  - `FightCopies.TurnStage` returns null, and then copies are used as before.
  - Each `EventFightLoad` reflection target is checked before use.
  - Run History's eight patches are each applied on their own (`RunHistoryTapes.Install`); one the game lacks leaves
    that part of the screen the game's own.
  - The new `DrivenRunGuards.Install` patches each method on its own too.
- **Seven are fragile:** Harmony patches that name a game method by string (most of them private) and go through
  `PatchAll`.
  - `TreasureAwards` (`AnimateRelicAwards`), `DeclaredConfigReplay` (`NGame.Quit`), and five in `ReplayInputGuard`
    (`OnDiscardButtonPressed`, `SelectCard`, `OnAlternateRewardSelected`, `OnProceedButtonPressed`,
    `OnChestButtonReleased`).
  - If the game renames one, `PatchAll` throws inside `ModEntry.Initialize` and the patching after it doesn't happen.
  - **Fixed in Playback 0.25.2:** `ModEntry.PatchEach` patches class by class, and the five `ReplayInputGuard`
    guards on private methods are classes of their own; a class whose target is missing is logged and left out. A test
    build with a deliberately missing target patched the other 52 methods, replayed clean and passed the UI check.
    `NGame.Quit` is public, so it is named with `nameof` now.
- **Game updates are caught before players see them.** The mod refuses a game whose major.minor differs from the build
  it was compiled for (`GameBuild.Matches`). So every new game version means a new build, T0 against the new game copy
  and the route-A and Back runs, which catch a renamed or reshaped member.
- **A turn-loop restart could fall back, but only partly.** It could check for its two private methods at start, with
  the expected signatures. If either is missing it could stay off, so the Back loads as today: that's the fallback
  asked about. What can't be checked that way is a change in what the methods do, with the same names and signatures.
  The replay's recorded checksums would catch the result as a divergence, but only after the Back, in the player's
  replay. A version check doesn't help there: a patch release (v0.114.0 to v0.114.1) can change behaviour under the
  same names. So yes, a fallback for a missing method is easy, but a changed one would mean fixing our code after the
  fact. That, together with the small gain, is why 7.1 is parked.

## Ranked changes for Playback

| # | Change | Expected gain | Risk and notes |
|---|---|---|---|
| 1 | **Done in 0.25.1: guard the run's end while Playback drives the run** (`DrivenRunGuards`: the daily score upload, run metrics, Architect stats, the history write; confirmed in a game check). | No leaderboard score posted under the viewer's account from a daily tape. Safety, not speed. | Low: an explicit list of game methods, each patched only if present. Generic. |
| 2 | **Measured, parked:** restart the turn loop after a fight copy's write-back (section 7.1). Solo: none of 1,277 Backs needed it. Co-op: a Back across a turn's end loads instead (12 of 13 chains), and 尖塔replay's restart refuses that very case (the old loop is still waiting for the teammate's ready). | Co-op only: such a Back takes 0.24–1.49 s (median about 0.65 s) instead of about 35 ms. | Needs abandoning the game's live turn loop, which goes further than 尖塔replay. Not worth it for co-op Backs alone. |
| 3 | **Measured, not built:** skip the asset preloads on the first seek too (section 7.2). | The first seek of a launch goes from 1.0–1.2 s to 0.7–1.0 s, once per launch. | Every replay after such a seek stalled at its next room entry, on both tapes and every floor. Cause not found. |
| 4 | **Correct REPLAY-MODS-MEASURES' seek comparison.** Done with this page: Cairn's in-replay seek is 0.20 s load and 0.30 s median to target, against 尖塔replay's 0.31–0.38 s. | Accurate docs. | None. |
| 5 | (Later, only if needed) a scratch progress during a replay instead of keep-and-restore. | Reads during a replay see the player's real progress. No measured problem today. | Low. |

Not recommended: an in-replay seek that reuses the run or scene (the game can't load into a live run; Cairn's load is
already 0.2 s), checkpoints in packet form (about 2 ms), a fast-forward at `TimeScale` 8 (slower than Cairn's), an
attempt tree, and any adapter for a named mod.
