# Fifth review: Step 2 & Step 3 (v0.111.1) implementation (2026-12-19)

Code review of the completed multi-version implementation (`eb61f4f`, `390f883`, `c140f2f`, and current `origin/main`):
the single-DLL `Game/` layers (`src/Cairn.Mods/Game/`, `recorder/src/CairnRecorder/Game/`,
`playback/src/CairnPlayback/Game/`), `tools/binding-check/`, and `format/spec.md` §5.15. Everything below marks
**Verified** (by reading the code on `origin/main`) apart from **Inferred / Unverified**.

## 1. Overall assessment

This came out remarkably clean—even better than the earlier design sketches:
- **`[GameNeeds]` / `[GameLacks]` + `GamePatches.Of`** is a major improvement over `Prepare()` + `TypeByName`: skipping
  version-gated patch classes before Harmony inspects `[HarmonyPatch(typeof(...))]` keeps newer-line patches strongly
  typed and compiler-checked while staying safe on v0.111.1.
- **`tools/binding-check/`** is very solid: dead `GameHas` fact detection, `Enums.cs` catching renumbered enums
  (`GameMode` 3 = Custom vs. Dread), manual `Install(Harmony)` dry-run patching with `GD.PrintErr` captured as faults,
  and 11 seeded fault kinds in `tools/binding-check/t0.ps1`.
- **v0.111.1 workarounds** (`RoomChanges`, `EncounterSeedByClock`, `BuyersMessages`, `GoldAfterParasol`) are cleanly
  isolated in `Game/`, and both private Workshop uploads passed Mega Crit's review (`390f883`).

## 2. Concrete bugs and edge cases to fix

### 2.1 Stale static `_paid` (and `ByTheGame`) in `playback/src/CairnPlayback/Game/ShopPurchases.cs` (Verified)

- `BuyersMessages._paid` (`private static int? _paid;`) is **never reset in `RunManager.CleanUp`**
  (`LocalPurchases.OverWithTheRun` clears `Running` and `ByTheGame`, but does not touch `BuyersMessages._paid`).
- In `BuyersMessages.PerformAsync`, if `await UiDriver.WaitForPurchaseSlotAsync(c, step)` returns `false` (abort,
  cancel, or timeout), the method returns early before `_paid = null`.
- If a replay stops, seeks, or steps Back between a `GoldLostMessage` and its matching `RewardObtainedMessage`, `_paid`
  leaks into a later purchase (or the next replay) and can pick the wrong duplicate shop entry.
- Similarly, a **room-copy Back** inside a v0.111 shop does not run `RunManager.CleanUp`, so leftover `_paid` or
  `LocalPurchases.ByTheGame` entries (Lord's Parasol) can survive across the Back.

**Fix:** Reset `BuyersMessages._paid = null` in `LocalPurchases.OverWithTheRun`, on `WaitForPurchaseSlotAsync`
returning `false`, and clear both `_paid` and `LocalPurchases.ByTheGame` when restoring a shop copy on Back.

**Done otherwise in Playback 0.50.16:** a Back can land between the two messages, where a cleared `_paid` no longer tells two
like entries apart, so the price is read from the tape (`ReplayScript.PaymentFor`); `ByTheGame` goes back with the copy.

### 2.2 Nested enums collide in `tools/binding-check/Enums.cs` (Verified)

`Enums.Read` and `Enums.Named` both key enums by `$"{Namespace}.{Name}"`. For a nested enum (`Outer+InnerEnum`),
`Namespace` is `""`, producing `".InnerEnum"`—dropping the enclosing type name and colliding if two types define nested
enums with the same name (e.g., `.State`, `.Mode`).

**Fix:** Walk `GetDeclaringType()` in `Enums.Read` and `TypeReference.ResolutionScope` (when it is a
`TypeReferenceHandle`) in `Enums.Named` so nested enums are keyed by their full `Namespace.Outer+Inner` name.

### 2.3 Dead entries in `tools/binding-check/optional-names.txt` are not checked yet (Verified)

Design §4.5 (and the comments) promise that unused entries in `optional-names.txt` fail the check, matching how `Facts`
already catches dead `GameHas` facts. Right now neither `References.cs` nor `Enums.cs` records which entries were
matched, so stale entries stay silently forever. Only two entries exist today (`GameMode::numbers`,
`RewardType::numbers`), so nothing is stale yet, but tracking a shared `used` set across `References` and `Enums` (or
across the window's game builds in `check.ps1`) will keep the list honest when lines are frozen.

Note: because `BindingCheck` runs one process per game build, an entry may be used on v0.111 and unused on v0.115—so
dead-entry detection needs to aggregate used entries across *all* builds in the window (e.g., printing used optional
names from `BindingCheck` and checking the union in `check.ps1`).

### 2.4 Manual `Install(Harmony)` classes ignore `_facts.Excuse` in `tools/binding-check/Patches.cs` (Verified)

In `Patches.Apply()`, attribute-based patch classes check `if (_facts.Excuse(type)) continue;`, but the manual
`Install(Harmony)` loop skips that check. If a future class with `static void Install(Harmony)` is marked with
`[GameNeeds]` or `[GameLacks]`, `binding-check` will still invoke it on the wrong game line.

**Fix:** Add `&& !_facts.Excuse(t)` to the `.Where(...)` filter on the `Install(Harmony)` loop.

### 2.5 Minor wording bug for intermediate versions in `src/Cairn.Mods/Game/GameGate.cs` (Verified)

With `CairnGameLines = 0.111 0.114 0.115`, `GameGate.Check` only tests `game.Value.CompareTo(builtFor[^1]) > 0` for
`"newer"` and falls through to `"an older version it was not built for"` for everything else. Running on `v0.112.0` or
`v0.113.0` therefore logs `"an older version"` even though it is newer than `v0.111`.

**Fix:** Check `game.Value.CompareTo(builtFor[0]) < 0` for `"an older version it was not built for"`, and use
`"a version it was not built for"` for versions between `builtFor[0]` and `builtFor[^1]`.

## 3. Non-code reminder (already noted in `game-versions.md` §9)

Headless coverage on v0.111.1 is thorough (25 SP + 8 co-op scripts, 12 full Back sweeps, 6 overlay scripts), while
windowed/manual play on v0.111.1 has not been done yet. Before going public on the Workshop, one quick windowed pass on
v0.111.1—especially checking keyboard/controller focus around `CharmAtTopBarEnd`
(`playback/src/CairnPlayback/Ui/CharmNavigation.cs`) and a hand-played shop/map run—will cover the last unverified
surface.
