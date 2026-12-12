# The headless 0xC0000005 crash (Playback 0.18.10)

About once per long sweep or route-A run a headless game died with 0xC0000005 (sometimes heap corruption,
0xC0000374), and `sts2env.ps1 check` relaunched it for the remaining tapes. Seen since the old world (2026-12-06 and
earlier) and with every new Playback, Spirebird or not (the old world's `backload` env had only BaseLib and Playback).

## Cause

A use-after-free in Godot's C# bindings, hit by the game's own asset loader. The binding of
`ResourceLoader.LoadThreadedGetStatus(string path, Array progress = null)` is

```csharp
NativeCalls.godot_icall_2_1179(MethodBind1, GodotObject.GetPtr(Singleton), path, (godot_array)(progress ?? new Array()).NativeValue);
```

The temporary `Array` is unreachable once its native value is read (the JIT inlines this into the caller), but the
engine takes its own reference to it only inside the native call, after the path string is converted. A garbage
collection started by another thread in between lets the finalizer thread free the array; the engine then references
freed memory (and writes the progress into it). The game's `AssetLoadingSession.CheckLoadingStatus` calls it, without a
progress array, for every asset still loading, every frame (up to 128 assets), and `ProcessVfxQueue` for each VFX
scene. Every room, act and run start preloads, so a fast replay at an uncapped frame rate makes these calls far more
often per hour than play does. The same kind of temporary (a `NodePath` or `StringName` made from a string for one
native call, such as `TweenProperty(node, "scale", ...)`) is in other bindings too; the loader is the hot one.

Evidence:
- Windows' Application log (event 1026, the managed stack of the dying thread) for the game since 2026-12-06: of 16
  stacks, 6 end in `godot_icall_2_1179` (`LoadThreadedGetStatus`) under `AssetLoadingSession.CheckLoadingStatus` /
  `NAssetLoader._Process`, 5 in `GodotObject.Finalize` on the finalizer thread, 4 in Spine calls
  (`MegaAnimationState.SetAnimation`, `GetCurrentAnimationName`), 1 in `ResourceLoader.Load`; event 1000 always
  names `coreclr.dll` at the same offset (the runtime's fail-fast; the fault itself is in native code), and 4 more
  crashes are heap corruption (0xC0000374 in `ntdll`). The later sites are what freed-memory writes look like
  afterwards.
- Two kept logs (`cn-feed-raw` 2026-12-12, `rs2-g-all` 2026-12-06) have, just before their crash,
  `ERROR: Condition "!success" is true. at: _ref (core/variant/array.cpp:63)` with the C# backtrace
  `AssetLoadingSession.CheckLoadingStatus`: the engine taking a reference to an `Array` whose count was already 0.
- Reproduced: sts2-envs `tools/gc-stress-probe` (a test-only mod: a background thread forcing a gen-0 collection and
  the finalizers every millisecond) beside Playback, headless, eight multi-act `tapes\rra17` tapes (v0.114.0, envs
  `gcs-a`, `gcs-b`). Without the fix the game crashed in `CheckLoadingStatus` (event 1026 stack as above, the `_ref`
  error in its log) and at the next preload; with it, no crash in the loader (results below). The same probe with
  no Cairn mod calling the binding in a loop from its own thread hit nothing in 1.6 million calls, there the
  temporary stays alive in the caller's frame: it takes the inlined call in the game's own method.

Not ours: Playback and the Recorder make no such call; their threads (the Recorder's tape writer, repack and hashing)
touch no Godot objects. The old per-frame `GetChildren()` polls (0.10.0's raw feed, the old world's `PLAN.md`) only
added finalizer work.

## The fix (0.18.10, `src/CairnPlayback/AssetLoadKeepAlive.cs`)

A Harmony transpiler on the loader's methods that call `LoadThreadedGetStatus` (found by their IL:
`CheckLoadingStatus`, `ProcessVfxQueue` on v0.114 and v0.115) sends each call through `AssetLoadKeepAlive.Status`,
which passes an array it holds until the call returns and then frees at once. The status is the same; the progress
written into the array is unused, as before. Always on while Playback is loaded, replay or not (the bug is the same in
play). The log says `Asset loader keep-alive: 2 method(s) of the game's loader patched (...)`.

The other binding temporaries stay: they are in the game's code all over, at the rate of animations rather than of
frames. Under the stress probe one fixed launch died in `NCardSmithVfx.PlayAnimation` (`TweenProperty` with a string
property path, `Index p_index = 0 is out of bounds (size() = -86...)`), so a crash a long time apart remains
possible and `sts2env.ps1 check` keeps its relaunch.

## Results

RESULTS
