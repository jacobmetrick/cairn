# Cairn on the public branch (v0.111.1): what it would take (2026-12-17)

**Built since** (2026-12-18, Recorder 1.27.0, Playback 0.50.0: `../design/game-versions.md` section 9). This was the investigation before it. Question: the Workshop items are built for v0.115.0, but
Steam's `public` branch ships v0.111.1, so as built only beta players can load them. How big is v0.111.1 support?

## 1. Branch versions (confirmed)

| Steam branch | Windows manifest (depot 2868841) | Game version | Since |
|---|---|---|---|
| `public` | 5729339753299691508 | **v0.111.1** (commit cc1f9462, built 2026-11-13) | build set 2026-11-13 |
| `public-beta` | 2411481751389687372 | **v0.115.0** | 2026-12-10 |

Sources: Steam's app info (`api.steamcmd.net/v1/info/2868840`, read 2026-12-17: the two branches' manifest IDs) matched
against solomon's `game-versions.md` (manifest to version). SteamDB itself shows a bot check to the browser.
v0.111.1 is now in `sts2-envs\builds\v0.111.1` (fetched from solomon).

**v0.111.1 is v0.111.0 for code:** the two `sts2.dll` decompile to the same source except the assembly's version
info. Everything the old world learned on v0.111.0 (`cairn-old-spgn`, its `v0111` builds, the 70 Spirebird tapes and
the 89 route-C scenarios) applies to the public build.

**What a public player sees today:** v0.111's mod loader reads the same manifest (`min_game_version`,
`affects_gameplay`, Workshop items). Our v0.115 builds say `min_game_version: 0.115.0`, so on v0.111.1 the game
refuses to load them with its own "game version unsupported" error (`ModManager`, decompiled). No crash, no harm,
but the mods do nothing for public players.

## 2. Compiling against v0.111.1

`recorder\build.ps1 -GamePath builds\v0.111.1` and `playback\build.ps1 -GamePath builds\v0.111.1` fail. The first pass
shows only declaration errors (3 Recorder, 8 Playback): Roslyn skips method bodies while declarations fail. With
throwaway stubs to get past those (not kept), the bodies show the rest: **about 16 errors in the Recorder (~8 API
points) and about 40 in Playback (~20 API points)**. Then reflection and string-named Harmony targets the compiler
can't see: 9 names that v0.114 has and v0.111 lacks. (Corrected 2026-12-18: that count came from a text search, so it is a
minimum. Spire Mentor's RefCheck, run on the v0.115 builds, lists 30 unresolved references for the Recorder and 57 for
Playback on v0.111.1, and misses some: `../design/game-versions.md` 4.5.)

Grouped, with a rough size (S = hours, M = a day or so, L = several days):

| Group | Where | What v0.111 lacks / does instead | Size |
|---|---|---|---|
| Run end | Recorder `Patches.RunEndedPatch`; Playback `GameOverHistory` (`_result`) | `RunManager.OnEnded` returns `SerializableRun`, not `PostRunProgressUpdateResult` (namespace `Entities.Save` absent); no `HasRunEnded` | S |
| Shops | Recorder `ShopPatches`, `RecordingSession` (`MerchantEntry.Player`), `Events`; Playback `GameCalls`, `CoopView`, `ReplayInputGuard`, UI check; run driver | No `MerchantSynchronizer`, no `MerchantEntry.Id`, no `MerchantEntryPurchasedMessage`. Purchases go through `MerchantEntry.OnTryPurchaseWrapper` (card removal has a 3-argument one), local only; each player's inventory is in `MerchantRoom.Inventories`. The old world's `GameBuild.cs` has all of this. A teammate's purchase can't be replayed in co-op (not sent between players on v0.111). | M |
| Blitz | Playback (64 references in 15 files: `GameCalls`, `RoomScreens`, `UiCheckShops`, rewards, treasure); run driver `Tours.cs` | No Blitz mode (`GameMode` is None, Standard, Daily, Custom) | M (many sites, all mechanical: compile out) |
| Game mode and custom runs | Recorder `GameFacts` (run params, header key 5: keys 3 and 7); Playback `RunHistoryTapes` | No `IsCustomGame`; **mode 3 means Custom on v0.111 and Dread from v0.113.** Run params key 3 is the raw enum, so the format (registry, spec) must say how a v0.111 tape's mode reads. The old world mapped it in `RunSetup` | S code, S–M format decision |
| Map votes | Playback `ReplayInputGuard`, map moves | No `MapSelectionSynchronizer.OnLocalPlayerVotedFor`; the map screen queues `VoteForMapCoordAction` itself (`NMapScreen.OnMapPointSelectedLocally`) | S–M |
| Treasure | Recorder `RecordingSession` (`OnRelicsAwarded` delegate signature); Playback `GameCalls`, `TapeDecoding` (`roundIndex`, `_currentRound`), `TreasureHands` (`AfterNewRelicPickingRoundStarted`) | No treasure pick rounds. Playback still has the old world's `TapeDecoder.UnrecordedTreasureRound` (pre-v0.114 pick), unused | M |
| Run-flow internals the replay waits on | Playback `CheckRun`, `GameBuild`, `ReplayControllerUi`, `CombatEndOrder`, `GameCalls` | No `RunManager.IsChangingRooms`, `Proceed`, `ProceedFromTerminalRewardsScreenAsync`, `CardSelectorStack`. Each needs a v0.111 equivalent found in the decompile, and these are the waits that decide whether a replay is clean | M–L (the risky group) |
| Back / combat UI | Playback `Back/CombatScreen`, `EnemyNodes` | No `NCombatRoom.GetCreatureNodeIncludingDying`, `UpdateCreatureNavigation` is private | S–M |
| Top bar charm | Playback `CharmNavigation`, `ReplayOverlay` | No `NTopBar.GetAllNavigableElements`, `RightContainer`; `UpdateNavigation` is private: the charm's placement and controller navigation need another way in | S–M |
| Rewards | Recorder `Events`, `SideData`; Playback `UiDriver` | No `CardUpgradeReward` | S |
| Attention | Recorder `SideData` | No `FlavorSynchronizer.MapPingReceived` / `EndTurnPingReceived` (pings not recorded on v0.111) | S |
| Console | Recorder `ConsolePatches`, Playback `ConsoleReplay`, `ConsoleGate` | No encounter `DebugSetRng`, no `NDevConsole.InstanceOrNull` | S |
| Small | Playback `GameFocus` (`NHotkeyManager.Dispatch`), `GameCalls` (`CrystalSphereMinigame.Owner`), UI check (`NMerchantInventory.Close`, private on v0.111) | missing members | S |
| Storage | `src/Cairn.Mods` | Nothing: no `ModStorage` before v0.115, and the plain-files backend v0.114 uses already works (`UserDataPathProvider` exists on v0.111). `ModStorage.ShowFolder` stays off, as on v0.114 | none |
| Run driver (sts2-envs, tests only) | `Driver.cs`, `Tours.cs` | 9 errors: `MerchantSynchronizer`, Blitz | S |

**Total code: M–L** (roughly a week with care), most of it already solved once in `cairn-old-spgn` (its v0111 paths in
`playback/src/CairnPlayback/GameBuild.cs`, `RunSetup.cs`, `UiDriver.cs`, `recorder/src/CairnRecorder/Patches.cs`,
`RecordingSession.cs`, `SideData.cs`), so the risk is in behaviour, not in finding the calls.

## 3. Does the version pattern hold?

Yes. `src/Cairn.Mods/Cairn.Mods.props` turns `Sts2GameTarget` into `STS2_0_114_OR_GREATER` / `STS2_0_115_OR_GREATER`
and `build.ps1 -GamePath` builds one target per game; v0.111 is `Sts2GameTarget=0.111` (the folder name already
yields it) with code under `#if !STS2_0_114_OR_GREATER`. Two changes to the pattern:

- Today the `#if`s are few (13 blocks in 7 files). v0.111 would add some 25 API points across ~25 files. The
  rule "keep each `#if` inside one interface's backends" (`src/CLAUDE.md`) means first gathering these calls behind a
  game-calls layer, as the old world's `GameBuild.cs` did (Playback has `GameCalls.cs` started).
- Each T0 (`recorder\t0.ps1`, `playback\t0.ps1`) builds against every later build in `sts2-envs\builds`; it would need
  v0.111.1 too, and every future change pays for a third target.

## 4. Past compiling: behaviour and features

- **Playback refuses a tape from another game version** (major.minor, `ModBuildCheck`). Tapes public players record on
  v0.111.1 would stop replaying the day `public` moves to v0.115, unless that rule changes for them. A v0.111 build
  helps only for the weeks or months until the public update, and leaves a pile of tapes that no current build plays.
- **Run start and saves:** Playback starts from the tape's saves (`RunState.FromSerializable`, `NGame.LoadRun`), not
  the old world's `StartSingleplayerV0111`; v0.111's save schema is older, and since tapes are refused across versions,
  only v0.111 saves would be loaded. Unverified in the game.
- **Co-op:** no shop messages on v0.111 (a teammate's purchase can't be replayed: old world's known gap). Recorder's
  net-message records are generic and compile.
- **Run history, game-over screen, Mods screen panel:** the patch targets exist (they compile and their string names
  are there); the game-over entry uses the run-end result above, and history needs the mode 3 mapping.
- **Not on v0.111:** Blitz, Dread, `ModStorage` (+ Show folder), pings, treasure rounds, co-op shop.
- **Old world on v0.111.0** (shared notes `v0111-build-results.md`, 2026-12-03): 46 of 70 Spirebird tapes clean, 16
  refused by design (dailies without history, modded modifiers), 6 stuck (3 tape limits, 3 not established).

## 5. Testing it would need

Nothing in the new world's lane runs on v0.111 today: T1/T3, the solomon `solomon-cairn` route-A workflow, the Back
sweeps, the content baselines (`baselines\cairn\content\` has v0.114.0 and v0.115.0) and the run driver are all
v0.114/v0.115, and **no `.cairn` tape from v0.111 exists**. What exists:

- `sts2env.ps1 new -World dual -Version v0.111.1` with the old Playback's v0111 build (`sts2-envs\mod-builds\v0.111.0`)
  and a v0.111 new Recorder: re-records the 70 Spirebird tapes / 89 route-C scenarios (design 13 "Later") as `.cairn`,
  then a `cairn` env replays them with the new Playback. That is the v0.111 corpus, and hours of machine time.
- The run driver (after its S port) and `tools\Drive-All.ps1 -Version v0.111.1` for tours and a v0.111 content baseline
  (about 4 h).
- Played runs on v0.111 (resume, co-op, the overlay by hand) for the parts headless runs don't reach.

Testing is **L**, larger than the code.

## 6. Recommendation

**(a) Launch for `public-beta` (v0.115) only.** The v0.115 build already fails safe on public (the game's own
"unsupported version" message). v0.111.1 support is M–L code plus L testing with no corpus to start from, adds a
permanent third build target, and what public players record would stop replaying when `public` moves to v0.115 anyway.
Say "requires the public-beta branch (v0.115)" in the Workshop description, and either set the branch on the item's
page or rely on `min_game_version`.

Revisit (b) only if the public update looks far off (public went v0.103.2 → v0.103.3 → v0.107.1 → v0.111.1 between April and November
2026) and public-branch players are the audience that matters; then port in the order above (run end, shops, run-flow
waits first) and build the corpus through the dual env.

Throwaway shims used to reach the second error layer: not in the repository (the session's scratchpad only).
