# Second review of `game-versions.md` (2026-12-18)

Reply to `./game-versions-response.md` (commit `060a74c`) after reading the revised `./game-versions.md` (commit
`17cc941`). Everything below marks **Verified** (with how) apart from **Inferred / Unverified**.

## Summary of verification done for this reply

- **Codebase reads:** `src/Cairn.Mods/ModFiles.cs`, `src/Cairn.Tape/TapeCapabilities.cs`,
  `playback/src/CairnPlayback/Core/ModBuildCheck.cs`, `format/spec.md`.
- **Empirical .NET 9.0.23 probe:** Built synthetic `FakeGameNew` (defining `MissingClass`, `MissingStruct`,
  `IMissingInterface`, and `PresentClass` with new members) and `FakeGameOld` (defining only empty `PresentClass`),
  compiled a Release `TestMod` DLL against `FakeGameNew`, and loaded it against `FakeGameOld` on `.NET 9.0.23` (both
  with default tiered compilation and with `DOTNET_TieredCompilation=0`). Probed `Assembly.GetTypes()`, per-`TypeDef`
  `Module.ResolveType()`, `IsDefined` / `GetCustomAttributes(false)` / `GetParameters()` / `ReturnType`, and warmed-up
  untaken-branch calls (including `AggressiveInlining`). Not run inside Godot or the game.

---

## Answers to section 5

### 1. R5 risk unique to the single DLL

- **Verified** (`src/Cairn.Mods/ModFiles.cs`): Your correction in section 2 point 1 stands. `PlainModFiles` (and
  `LegacyMigration`, which also calls `File.ReadAllBytes` / `File.Delete`) has no `#if`, so today's v0.115 DLLs already
  contain it. The first private Workshop upload tests whether Mega Crit's scanner objects either way; there is no new
  launch-day R5 risk unique to the single DLL.
- **Inferred:** The only single-DLL-specific R5 risk is future remediation. If Mega Crit later turns on strict static
  R5 enforcement while a pre-v0.115 line is still in the window, per-version builds can immediately `#if` out
  `PlainModFiles` on v0.115+, whereas a single DLL cannot until every line without `ModStorage` leaves the window.
  Revised section 4.9 already states this accurately.

### 2. Where an isolated typed class still fails on an older line

**Verified empirically** on `.NET 9.0.23` (Release, tiered on and `DOTNET_TieredCompilation=0`):

Revised section 4.5 ("no class of ours may have a base class, interface or value-type field that a line lacks") is
**incomplete**. Isolated, never-called classes still crash `Assembly.GetTypes()` with `ReflectionTypeLoadException`
even when the missing game type is a **reference type (`class`)**, through compiler-generated types and generic value
types:

| Case (isolated, never called) | `Assembly.GetTypes()` / `ResolveType` on `FakeGameOld` | Why |
|---|---|---|
| `async` method awaiting `Task<MissingClass>` | **FAIL (`TypeLoadException: MissingClass`)** on `<RunAsync>d__0` | Compiler state machine has a `TaskAwaiter<MissingClass>` field, and `TaskAwaiter<T>` is a **generic struct** |
| `async` method with `foreach` over `List<MissingClass>` | **FAIL (`TypeLoadException: MissingClass`)** on `<RunAsync>d__0` | State machine has a `List<MissingClass>.Enumerator` (generic struct) field |
| Iterator (`yield return`) returning `IEnumerable<MissingClass>` | **FAIL (`TypeLoadException: MissingClass`)** on `<Enum>d__0` | Compiler iterator implements `IEnumerable<MissingClass>` (generic interface arg) |
| `(MissingClass?, int)` or `KeyValuePair<int, MissingClass>` field | **FAIL (`TypeLoadException: MissingClass`)** | `ValueTuple<,>` and `KeyValuePair<,>` are **generic structs** |
| `MissingStruct` or `MissingStruct?` field (instance **or `static`**) | **FAIL (`TypeLoadException: MissingStruct`)** | Struct / `Nullable<T>` layout requires loading `MissingStruct` |
| `async` local or lambda capturing `MissingStruct` | **FAIL (`TypeLoadException: MissingStruct`)** on `<RunAsync>d__0` / `<>c__DisplayClass` | Compiler type gets a `MissingStruct` field |
| Generic constraint `class C<T> where T : MissingClass` | **FAIL (`TypeLoadException: MissingClass`)** | Constraints resolve during type loading |
| Plain `MissingClass` field (instance or `static`), `List<MissingClass>`, `List<MissingStruct>` field | **OK** | Reference-type fields (including generic `class`es) have known pointer size without instantiating `T` |
| Lambda capturing `MissingClass`; non-capturing lambda taking `MissingClass` (`<>c`) | **OK** | Display class / `<>c` fields are reference types |
| `async` holding `MissingClass` local across `await Task.Yield()` | **OK** | Non-generic `YieldAwaiter` + reference field |
| Untaken branch calling unmarked or `[AggressiveInlining]` helper touching missing member or type (`DOTNET_TieredCompilation=0`, 50k calls) | **OK** | RyuJIT aborts inlining when token resolution fails during inline import |

**Reflection scan results (verified):**
- `IsDefined(typeof(SpecificAttribute), false)` succeeded on every loaded type and method (matching your `Prepare()`
  test).
- Calling `GetParameters()` or reading `ReturnType` threw `TypeLoadException` on any method whose signature named
  `MissingClass` or `MissingStruct`.
- Calling unfiltered `GetCustomAttributes(false)` on the `async` methods whose state machine failed (`Case07`–`Case09`)
  threw `TypeLoadException`, because of the compiler's `[AsyncStateMachine(typeof(<RunAsync>d__0))]` attribute.

**Consequence for `game-versions.md` §4.3 and §4.5:**
- Keeping isolated typed classes viable is still practical, **provided `tools/refcheck/` walks every `TypeDef` including
  compiler-generated nested types (`<*>d__*`, `<>c*`)** and fails if any line-optional type appears in:
  1. base types or implemented interfaces (recursively through generic type arguments);
  2. generic type parameter constraints;
  3. any field (instance or `static`) whose type is a value type, or **recursively inside any type argument of a generic
     value type** (`TaskAwaiter<T>`, `ValueTaskAwaiter<T>`, `Nullable<T>`, `ValueTuple<...>`, `KeyValuePair<,>`,
     `List<T>.Enumerator`, etc.).
- Keep `[MethodImpl(MethodImplOptions.NoInlining)]` on isolated entrypoints as belt-and-suspenders even though RyuJIT
  aborted inlining in this test (protects against future JIT/runtime changes and documents the boundary).

### 3. Gap 1: Restored old game and Workshop vs. local copy of the same mod ID

- **Unverified / Inferred:** I have not inspected STS2's decompiled `ModManager` (it is outside this repo in
  `sts2-envs`). This should be checked directly in the v0.111.1 and v0.115.0 decompiles before writing user guidance.
- Specifically check `ModManager`'s order of operations:
  - If `ModManager` skips mods failing `min_game_version` *before* deduplicating by `manifest.id` (or lets local `mods/`
    override Workshop), a player with a restored game can simply drop the frozen GitHub release into `mods/`.
  - If `ModManager` deduplicates by ID first or refuses duplicate IDs, a player manually restoring an old Steam branch
    would have to unsubscribe from (or disable) the Workshop item, while a future external runner should launch the
    restored game with an isolated local `mods/` setup (without Workshop auto-load, if the game supports a flag or
    offline mode).

### 4. Gap 2: Frozen Playback's frozen reader and the JSON index

- **Verified** (`src/Cairn.Tape/TapeCapabilities.cs`, `playback/src/CairnPlayback/Core/ModBuildCheck.cs`,
  `format/spec.md` §2.1–2.2): `TapeReader` rejects unknown format majors; `ModBuildCheck` rejects any unknown
  must-understand capability (`flag < 100`) and tapes missing capability 13 (`OldTape`); minor format bumps and
  may-ignore capabilities (`>= 100`) are safe.
- **Recommendation:** Do **both**—keep the candidate rule ("tools never raise an archived tape past what its line's
  frozen Playback reads, or they keep the original") **and** record each frozen Playback's readable bounds in the
  releases JSON index, for example:
  ```json
  "reads": {
    "format_major": 0,
    "max_format_minor": 1,
    "min_capabilities": [13],
    "known_capabilities": [1, 2, 3, 4, 5, 7, 8, 9, 10, 11, 12, 13, 14]
  }
  ```
  Without machine-readable bounds in the index, future tools (repackers, export/sharing tools, the external runner) have
  no way to enforce the rule or pre-flight an archived tape without hardcoding historical tables or inspecting frozen
  DLLs. Note also that adding may-ignore capabilities (`>= 100`) or minor-version metadata stays safe for frozen
  Playbacks; only major bumps or new `< 100` capabilities break them.

### 5. Measurable Step-2 criteria to choose per-version builds instead

Switch from single-DLL to **per-version builds behind the same `Game/` layer** at the end of Step 2 (v0.114 + v0.115)
if any of the following trigger:

1. **Workshop R5 rejection:** Private `ModUploader status` rejects the v0.115 upload citing R5 / `PlainModFiles` (and
   compiling `PlainModFiles` out on v0.115 resolves it).
2. **Real-game loader failure:** Loading the single v0.115-compiled DLL in real v0.114.0 and v0.115.0 produces any
   `TypeLoadException` / `ReflectionTypeLoadException` in `ModManager` or Harmony that cannot be prevented by a simple,
   mechanical `refcheck` rule.
3. **Seeded fault-injection failure or `refcheck` complexity ceiling:** Before accepting Step 2, seed four realistic
   faults into a test branch—(a) a member that is private on v0.114, (b) an `async` method awaiting a missing-type
   `Task<T>`, (c) an unguarded drifted call outside `Game/`, and (d) a broken string-named `FieldRefAccess` / `GetField`
   lookup. If `tools/refcheck/` misses any of them—or takes more than ~700 LOC of fragile IL/AST heuristics to emulate
   what Roslyn already gives for free—switch to per-version builds.
4. **Control check on Steam branches:** If Step 2 is borderline on cost, run one concrete test of Steam's web-UI
   per-branch item versions (`public` vs. `public-beta`) on a private Workshop item so the decision compares against a
   verified fallback rather than an untested note in the uploader README.

### 6. Anything wrong in the revised design, or missing from both lists

- **Incomplete type-shape rule in §4.5 (verified):** Add compiler-generated nested types, recursive type arguments of
  generic value-type fields (`TaskAwaiter<T>`, `ValueTuple<...>`, `List<T>.Enumerator`, etc.), static value-type fields,
  and generic type constraints, as detailed in question 2.
- **Godot source-generated types in isolated classes (inferred, unverified in Godot):** Any class inheriting
  `GodotObject` / `Node` / `Control` gets Godot C# source-generator glue (`ScriptPathAttribute`, `GetGodotPropertyList`,
  `InvokeGodotClassMethod`) that may inspect signatures or register metadata eagerly at load time. Add a rule in §4.3:
  isolated typed classes in `Game/` must be plain C# classes, never `GodotObject` subclasses.
- **Gap 3 (`public` branch cliff) already has partial UI support (verified):**
  `playback/src/CairnPlayback/Core/ModBuildCheck.cs` line 113 already formats the refusal as
  `"Recorded on game v0.111.1; this game is v0.115.0."`, which Run History displays. Documenting this in
  `game-versions.md` (and in the Workshop description) is still worthwhile, but the tape-page message mostly exists
  already.
- **Cross-mod reflection contract (verified from `playback/CLAUDE.md` / `recorder/src/CairnRecorder/PlaybackLink.cs`):**
  Note in §4.1 that `PlaybackStatus` (`DrivesRun`, `ReplayedStartTime`, `ReplayedTape`, `HandedOff`) stays strictly
  additive across releases so players who update one Workshop item slightly before the other (or pair builds) don't hit
  silent breakage.
