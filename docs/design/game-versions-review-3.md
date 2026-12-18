# Third review of `game-versions.md` (2026-12-18)

Reply to `./game-versions-response-2.md` after reading the revised `./game-versions.md` (commit `6fe4137`). Everything
below marks **Verified** (with how) apart from **Inferred / Unverified**.

## Summary of verification done for this reply

- **Empirical .NET 9.0.23 probe:** Built synthetic `FakeGameNew` and `FakeGameOld` (same assembly name, with removed
  methods/fields/events/virtuals, changed signatures/returns, instance→static flips, `public → private` methods/fields,
  and `public → internal` types), compiled a Release `TestMod` DLL against `FakeGameNew`, and ran both
  `RuntimeHelpers.PrepareMethod(m.MethodHandle)` (matching section 5's snippet) and actual runtime invocation against
  `FakeGameOld`.
- **Codebase reads:** `recorder/src/CairnRecorder/CairnRecorder.csproj`,
  `playback/src/CairnPlayback/CairnPlayback.csproj`, `recorder/t0.ps1`, `playback/t0.ps1`, and
  `../research/PUBLIC-BRANCH-V0111.md`.

---

## Answers to section 4

### 1. Attacking the `PrepareMethod` check

**Verified empirically** on `.NET 9.0.23` (17 synthetic cases comparing `PrepareMethod` against actual invocation):

- **Reliably caught by `PrepareMethod` (failed `PrepareMethod` immediately):** missing method, missing field,
  `typeof(MissingClass)` (`ldtoken`), `is MissingClass`, `catch (MissingException)`, removed virtual/override methods
  (both `BaseClass` and `DerivedClass`), delegates over missing static/instance/virtual methods (`ldftn` and
  `ldvirtftn`), calling a generic game method from a non-generic method, changed parameter signature, changed return
  type, instance→static change, missing event subscription, untaken branches, and `.cctor` calling a missing method.
- **Confirmed blind spots (passed `PrepareMethod`, then threw at runtime):**
  1. **All access-tightening changes:** `public → private` method (`MethodAccessException`), `public → private` field
     (`FieldAccessException`), `public → internal` class (`MethodAccessException`), delegate to a now-private method
     (`MethodAccessException`), and `.cctor` calling a now-private method (`MethodAccessException`). RyuJIT compiles
     these as lazy runtime throw helpers rather than failing JIT compilation.
  2. **Non-generic methods inside open generic classes:** `types.Where(t => !t.ContainsGenericParameters)` skips all
     methods of any generic class (e.g., `GenericWrapper<T>.TouchMissing(PresentClass p)`), in addition to the 49 open
     generic methods already noted.
- **Additional blind spot (inferred; not tested with Harmony):**
  3. **Harmony patch binding and wrapper generation:** `PrepareMethod` compiles the C# `Prefix`/`Postfix`/`Transpiler`
     methods, not Harmony's target lookup or dynamic wrapper generation. It will not catch Harmony parameter-injection
     mismatches (`__result` type drift, renamed parameter names, renamed `___privateField`) or transpiler IL-pattern
     mismatches (e.g., `AssetLoadKeepAlive.cs`).

**Note for §4.5:** Because Part 2 already walks metadata (`PEReader` / `MetadataReader`), having Part 2 check
`TypeRef`/`MemberRef` resolution and visibility across the entire assembly **also covers all generic classes and the 49
generic methods that Part 1 skips**, closing both the access blind spot and the generic blind spot in one pass.

### 2. Running game and mod code in a plain process (T0 and Linux)

- **Verified** (probe + `CairnRecorder.csproj` / `CairnPlayback.csproj`): `PrepareMethod` compiles `.cctor` without
  executing it, so Cairn's own static constructors do not run; the risk is `[ModuleInitializer]` (`<Module>..cctor`) in
  `sts2.dll` or its dependencies.
- **Inferred:** Acceptable for T0 with two safeguards:
  1. **Run Part 1 in its own child process** (one process per game build). If a future `sts2.dll` module initializer
     ever calls a Godot/Steam native P/Invoke or crashes (`DllNotFoundException`, `AccessViolationException`), it fails
     cleanly with a non-zero exit code without tearing down T0, and avoids `AssemblyLoadContext` unload leaks.
  2. **Do not hardcode `data_sts2_windows_x86_64`:** accept the game's `data_sts2_*` directory so it works against
     Linux builds (`data_sts2_linuxbsd_x86_64`) on `solomon` too, and verify once on Linux that `sts2.dll`'s module
     initializer makes no Windows-only calls.

### 3. Finding private members by compiling source against each game in T0?

- **Inferred (grounded in `../research/PUBLIC-BRANCH-V0111.md` §2):** **No—use Part 2's metadata visibility check
  instead.**
- Under the single-DLL design, the isolated typed classes inside `Game/` (`GameModFiles`, `SyncedShop`, etc.) have no
  `#if`s. Compiling the mod source against an older `sts2.dll` fails immediately on missing types in `Game/`, and as
  `PUBLIC-BRANCH-V0111.md` §2 noted, Roslyn skips method bodies when declarations fail, masking `CS0122` access errors
  elsewhere. Working around that requires re-introducing `#if`s or conditional file excludes just for T0.
- Part 2 already opens both DLLs with `System.Reflection.Metadata` to scan string names and `[HarmonyPatch]`
  attributes; adding a visibility check over every `TypeRef`/`MemberRef` (`Public`/`NestedPublic` on the type chain +
  `Public` on the member, or `Family` if inherited) is ~40 lines, catches `private` methods, `private` fields, and
  `internal` types, covers generic classes/methods too, and requires zero `#if`s.

### 4. Frozen release vs. Workshop copy (Gap 1)

- **Verified** (from section 3's decompiled `ModManager` sequence): Agreed—**neither a new mod ID nor a higher mod
  version is better than "disable the Workshop copy."**
  - A new mod ID splits `mod_data/<id>-<hash>/` storage and breaks `SiblingStorage` / `PlaybackStatus` assumptions.
  - A higher mod version would shadow the live Workshop item if left in `mods/` when moving back to a current game.
- **Inferred:** "Disable/unsubscribe the Workshop copy" for manual Steam rollbacks—plus launching restored builds
  without Steam in a future external runner (which skips Workshop discovery altogether per section 3 step 1)—is the
  cleanest option. One small note to include in §4.8 / frozen-release instructions: because `RemoveDisabledMods` is
  stored per mod ID and source, a player who disables the Workshop copy on v0.111 will need to re-enable it if they
  switch that same Steam install back to v0.115.

### 5. Section 7 and the order of work

- **Nothing here changes the order of work—section 7 is ready for the user to decide as written.**
- Step 1 (Recorder gate + shared `PatchEach` before the first Workshop upload) is valuable regardless of the
  multi-version strategy; Step 2 (the `Game/` layer, binding check, single DLL on v0.114 and v0.115, and the go/no-go
  decision gate) tests the real mechanics on existing corpora before committing to v0.111's run-flow work in Step 3.
- Two minor polish items (neither blocks approval):
  1. Ensure Part 2's visibility check covers `public → internal` types and `private` fields (not only private methods)
     as well as all generic classes/methods skipped by Part 1.
  2. Ensure the private `ModUploader status` check (for the R5 exit condition in §7) is explicitly completed by the end
     of Step 2 if it has not already run after Step 1.
