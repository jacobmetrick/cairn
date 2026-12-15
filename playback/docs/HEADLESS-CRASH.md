# The headless 0xC0000005 crash (Playback 0.19.1)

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
  running the finalizers every millisecond) beside Playback, headless, eight multi-act `tapes\rra17` tapes per launch
  set (v0.114.0, Spirebird none, envs `gcs-a`, `gcs-b`, `gco-1`, `gco-2`). Without the fix the game died or hung at
  the loader, the `_ref` error the last line of its log and event 1026's stack as above (table below). The probe with
  no Cairn mod, calling the binding in a loop from its own thread, hit nothing in 1.6 million calls: called directly
  the temporary stays alive in the binding's own frame; the game's call is inlined into its method, where it does not.
- The same stress showed the second site once the loader was fixed: `Tween.TweenProperty(node, "scale", ...)`, whose
  binding hands over a temporary `NodePath` made from the string (`FATAL: Index p_index = 0 is out of bounds` at
  `cowdata.h:187` under `NCardSmithVfx.PlayAnimation` and `CardPileCmd.AppendPileLerpTween`).

Not ours: Playback and the Recorder make no such call on a hot path; their threads (the Recorder's tape writer, repack
and hashing) touch no Godot objects. Ours only in rate: a fast replay preloads and animates far more per hour than play,
and allocates about 1.6 GB a tape (0QMW9DE588F4: 261 gen-0, 159 gen-1 and 31 gen-2 collections in its 74 s replay),
each collection a chance. The old per-frame `GetChildren()` polls (0.10.0's raw feed, the old world's `PLAN.md`) only
added finalizer work.

## The fix (0.19.1, `src/CairnPlayback/AssetLoadKeepAlive.cs`)

- `AssetLoadKeepAlive`: a Harmony transpiler on the loader's methods that call `LoadThreadedGetStatus` (found by their
  IL: `CheckLoadingStatus`, `ProcessVfxQueue` on v0.114 and v0.115) sends each call through
  `AssetLoadKeepAlive.Status`, which passes an array it holds until the call returns and then frees at once. The
  status is the same; the progress written into the array is unused, as before. The log says `Asset loader keep-alive:
  2 method(s) of the game's loader patched (ProcessVfxQueue, CheckLoadingStatus)`.
- `TweenPropertyKeepAlive`: a postfix on `Tween.TweenProperty` that reads its `NodePath` argument, so the argument
  lives until the native call has returned.

Both always on while Playback is loaded, replay or not: the bug is the same in play, only rarer. Generic: no mod is
named, and nothing a run computes changes.

## Results (GC stress probe, 2026-12-12)

| Build | Tape replays | Deaths or hangs | Where |
|---|---|---|---|
| 0.18.5 (no fix) | 27 | 9 (5 crashes 0xC0000005, 4 hangs with no CPU) | all at the loader: 8 with the `_ref` error as the log's last line, 1 at the next preload |
| loader fix only | 15 | 4 | none at the loader: `TweenProperty` twice, a finalizer, heap corruption |
| 0.19.1 (both) | 16 | 0 | |

The rounds vary (one 0.18.5 round of 8 had none), but no loader death with the fix, and none at all with both.
Without the probe the rate was about one per long sweep (Windows logged 24 such crashes of headless envs from
2026-12-06 to 12-12); it is too rare to measure in a day of normal runs, so the stress numbers are the measure.

Still possible: other temporaries of the same kind in the game's code (a finalizer or a Spine call: 9 of the 16
logged stacks), at the rate of ordinary calls. `sts2env.ps1 check` keeps its relaunch. Not adopted, but measured: a
256 MB gen-0 budget (`DOTNET_GCgen0size=0x10000000` in the game's environment) cut that tape's gen-0 collections from
261 to 51; worth trying in sts2env if crashes are still seen.

Another source of 0xC0000005 at the asset loader, and of hangs with frames going on, is its parallel loading itself:
`ASSET-LOADER-STALL.md` (0.35.1).
