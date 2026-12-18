# Review of `docs/design/game-versions.md` (2026-12-18)

Review of the multi-version design proposal (`./game-versions.md`, commit `b83494c`) and its companion v0.111.1
investigation (`../research/PUBLIC-BRANCH-V0111.md`, commit `fe2530e`) against the current codebase.

## 1. Overall assessment

The design is strong. Its best contribution is the strategic shift from `PUBLIC-BRANCH-V0111.md` ("is a one-off
v0.111.1 port worth it?") to recognizing that multi-version support is a **permanent architectural need**: Steam's
`public` and `public-beta` branches will split again whenever a new minor build hits beta, and archived tapes require
long-term playability.

The four core pillars are sound:
- **One `Game/` isolation layer** separating version drift from recording/replay logic (and keeping the backing
  implementation—single DLL vs. per-version builds—swappable behind that boundary, as §5 notes).
- **Fact/capability flags** (`HasPurchaseMessages`, `HasPickRounds`) instead of version comparisons scattered through
  call sites.
- **Metadata + string-name binding checks (`tools/refcheck/`) in T0**, including dead-entry checks on
  `optional-names.txt` so the allowlist stays accurate.
- **Bounded window with freezing** (§4.8) as the exit ramp so main never accumulates unbounded historical compatibility
  code.

Before implementing, however, six concrete technical catches from the current codebase should be addressed.

## 2. Technical catches and blind spots

### 2.1 Workshop R5 static-scan risk with `PlainModFiles` inside the single DLL (highest risk)

Today, `src/Cairn.Mods/ModFiles.Game.cs` uses `#if STS2_0_115_OR_GREATER` so the v0.115 build compiles **only**
`ModStorage` and excludes `PlainModFiles` (direct `System.IO.File` / `Directory` writes to `mod_data/...`).

Under the single-DLL proposal (§4.4), `PlainModFiles` remains compiled into the shipped Workshop DLL as a runtime
fallback for v0.111/v0.114. If Mega Crit's backend Workshop review (`modstatus.megacrit.com`, `../WORKSHOP-READINESS.md`
§1 & §3) enforces rule R5 statically by scanning IL for direct filesystem writes, it could reject the upload even though
v0.115 never executes `PlainModFiles` at runtime.

**Recommendation:** Run a private `ModUploader` upload test with `PlainModFiles` compiled into the DLL (or confirm how
R5 is enforced) *before* committing to single-DLL over per-branch builds behind the same `Game/` layer.

### 2.2 .NET type-loading / JIT hazards and Harmony `Prepare()`

The design relies on runtime branches (`if (Has...)`) and Harmony `Prepare()` returning `false` (§3.7, §4.3). In .NET 9,
two CLR behaviors break that pattern whenever a type is absent from an older `sts2.dll` (e.g., `ModStorage`,
`PostRunProgressUpdateResult`, `MerchantSynchronizer`, `CardUpgradeReward`, `ExitingMerchantRoomMessage`):

1. **Harmony `Prepare()` never runs if the patch class names a missing type.**
   For example, `recorder/src/CairnRecorder/Patches.cs` (`RunEndedPatch.Postfix`) takes
   `PostRunProgressUpdateResult __result`. On v0.111, that type does not exist, so the CLR throws `TypeLoadException`
   when inspecting the class's attributes or method signatures—before Harmony can call `Prepare()`. Any patch touching a
   type absent from the oldest line in the window must avoid `typeof(MissingType)` in `[HarmonyPatch]` and avoid missing
   types in `Prefix`/`Postfix` signatures, using `TargetMethod()` + `AccessTools.TypeByName(...)` with `object`
   parameters/results instead.
2. **Unreached `if` branches still fail at JIT time.**
   Putting `ModStorage.For(modId)` directly inside `ModFiles.For()` behind `if (GameLine.Running >= GameLine.V0_115)`
   will throw `TypeLoadException` on v0.111/v0.114 as soon as `ModFiles.For()` is JITted, even when the branch is not
   taken. Any direct IL reference to a version-optional type must live in a separate helper class/method marked
   `[MethodImpl(MethodImplOptions.NoInlining)]`—or, simpler and safer, ban direct IL references to version-optional
   types completely and access them solely through `TypeByName` + `object`.
3. **Implication for `tools/refcheck/` (§4.5):**
   Simply allowing a missing type/member in `optional-names.txt` is not enough if `refcheck` permits direct IL
   `TypeRef`/`MemberRef` tokens to appear in ordinary methods. `refcheck` should either reject direct IL references to
   optional types outside isolated `NoInlining` wrappers or forbid direct IL references to optional types altogether.

### 2.3 `Delegate.CreateDelegate` does not work for open instance methods on missing types (or fields)

Section 3.11 specifies binding members via `Delegate.CreateDelegate` (avoiding `Expression.Compile`, `Reflection.Emit`,
and `DynamicMethod` under R3), and §4.3 sketches:

```csharp
private static readonly Func<object, MerchantEntry, Task<bool>>? SyncPurchase = GameMember.Delegate(...);
```

This will fail at runtime with `ArgumentException`: `Delegate.CreateDelegate` cannot bind an open instance method of
`MerchantSynchronizer` to a delegate whose first (`this`) parameter is `object` (delegate parameter variance is
contravariant, so `MerchantSynchronizer` is not assignable from `object`).

Practical R3-compliant pattern for the `Game/` layer:
- **Cold paths** (shop purchases, map votes, run end, rewards, console, storage setup—most of the v0.111 surface): cache
  `MethodInfo` / `PropertyInfo` / `FieldInfo` and call `.Invoke` / `.GetValue`. No delegate-variance workaround needed
  for calls that happen once per room or click.
- **Hot paths** (per-frame loops, focus checks, `IsChangingRooms`) on missing types: instantiate a small generic wrapper
  once via `typeof(InstanceInvoker<,>).MakeGenericType(targetType, ...)` holding a strongly typed `Func<TTarget, ...>`
  behind a non-generic interface (pure generics, no `Reflection.Emit`, fast on .NET 9).
- **Fields:** `Delegate.CreateDelegate` cannot bind fields at all. Use cached `FieldInfo` for cold fields (or
  `AccessTools.FieldRefAccess` only on always-present compile-time types, noting that Harmony implements
  `FieldRefAccess` using `Reflection.Emit` internally—already used in `recorder/src/CairnRecorder/Patches.cs`
  `SharedEventPickPatch`).

### 2.4 Represent `GameLine` as a `(Major, Minor)` value type, not a sparse enum

Section 3.5 defines `GameLine` as an ordered enum (`GameLine.V0_111 < V0_114 < V0_115`), while §4.3 compares against
`GameLine.V0_113` (a line not in the window enum). If a future `v0.116.0` launches and fails enum lookup to
`Unknown = 0`, comparisons like `Running >= V0_113` silently evaluate to `false` and run v0.111 code paths on v0.116.

Use a comparable `readonly record struct GameLine(int Major, int Minor)` with named constants (`V0_111`, `V0_113`,
`V0_114`, `V0_115`). Any `vX.Y.Z` string parses cleanly, intermediate thresholds (`>= V0_113`) work naturally, and
`Running > WindowMax` is unambiguous.

### 2.5 Recorder currently lacks `PatchEach` and a game-version gate

`playback/src/CairnPlayback/ModEntry.cs` already has `GameBuild.Matches` and per-class `PatchEach`, whereas
`recorder/src/CairnRecorder/ModEntry.cs` still calls `new Harmony(HarmonyId).PatchAll(...)` unconditionally with no
version check. Both mods should share the window check and `PatchEach` helper in `src/Cairn.Mods/Game/`.

### 2.6 Format details: key-number typo and `IsCustomGame` on v0.111

- **Key-number typo:** Both `game-versions.md` (§3.1, §4.6) and `PUBLIC-BRANCH-V0111.md` (§2) refer to `GameMode` as
  "header key 3". In `format/registry.md`, header key 3 is `mods`; `GameMode` is **run params key 3**
  (header key 5 → key 3).
- **Synthesizing run params key 7 (`IsCustomGame`) on v0.111:** `recorder/src/CairnRecorder/GameFacts.cs` writes run
  params key 7 from `state.IsCustomGame`, which v0.111 lacks. On v0.111, the game-calls layer should compute
  `IsCustomGame` as `(int)state.GameMode == 3` so key 7 stays uniform across all `.cairn` tapes without forcing readers
  to special-case v0.111.

## 3. Recommendations on §7 open questions

1. **Game line newer than the window:** **Refuse by default**, with an opt-in config flag (e.g.,
   `allow_untested_game_version: false`) for testing/power users. Unknown patch releases within a supported minor line
   (`v0.115.x`) should run with a log note as proposed. Silently running Recorder on an untested minor update risks
   producing subtly broken tapes that cannot be re-recorded, which is worse than a clear "update pending" refusal.
2. **Window size and drop rule:** Keep the window to **currently live Steam branches (`public`, `public-beta`) plus at
   most one retiring line** while its final corpus is verified. Once a line leaves all Steam branches and its final
   tagged release passes, freeze and drop it promptly so release testing (§6) stays fast during active beta updates.
3. **Recorder vs. Playback window:** Keep **live Steam branches identical** in both mods (players on `public` need both
   to record and replay). Do **not** keep retired archival lines active in Recorder—once a line is off Steam, nobody
   records new runs on it, so either freeze it in both or keep it only in Playback until frozen.
4. **Frozen releases and the future runner:** Publish frozen mod DLLs as GitHub Releases on `jacobmetrick/cairn`
   alongside a small machine-readable JSON manifest mapping `game_line → { tag, recorder_asset, playback_asset,
   sha256 }`. Keep game-build acquisition strictly outside the mod design (rely on user-owned/user-supplied game
   installs if a runner is built later).
5. **Order of work:** **Build and prove the `Game/` layer + `tools/refcheck/` on v0.114 and v0.115 first, before
   touching v0.111.**
   - Proves the architecture (`Game/` layer, `GameLine` struct, `PatchEach` in Recorder, `refcheck` in T0, runtime
     `ModStorage` vs. `PlainModFiles`) against existing corpora and tests with zero new replay-semantics risk.
   - Surfaces any Workshop R5 static-scanner issue with `PlainModFiles` immediately.
   - Avoids sinking a week or more into v0.111's risky run-flow waits (`IsChangingRooms`, `Proceed`,
     `CardSelectorStack`) and building a v0.111 corpus right before `public` may update to v0.115. If `public` remains
     on v0.111 once the v0.114+v0.115 layer is proven and passes Workshop review, adding v0.111 on top is clean and
     low-risk.
