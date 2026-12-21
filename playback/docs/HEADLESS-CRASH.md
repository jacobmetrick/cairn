# The headless 0xC0000005 crash (Playback 0.19.1)

**The commonest Linux crash, `0x2f93958`, is explained: the last section (2026-12-21).** It is a race in Godot 4.5.1, not the finalizers.

The faults in the game and the engine, with Godot's issues for them: `ENGINE-BUGS.md`.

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

## The second cause, and one fix for all of it (Playback 0.50.6, 2026-12-18)

0.19.1 fixed two call sites. Crashes went on: nearly every solomon run had one or more (signal 11, relaunched), and Windows logged nine
from 2026-12-13 to 12-16, five of them in the game's Spine calls (`CreatureAnimator` → `MegaAnimationState.SetAnimation`) and two on
the finalizer thread. Three faults, all of the game's engine and bindings, all from releasing engine objects on .NET's
finalizer thread:

1. **Signals on two threads.** Each animation event of a Spine sprite hands the game a new `SpineTrackEntry`, connected to its sprite
   by a signal. `CreatureAnimator`'s handlers (and the event handlers of some effects) ignore it, so a finalizer destroys it, which
   disconnects the signal while the main thread connects the next entry to the same sprite. Godot's signal map is not made for
   that. The game's own comments on `MegaSpineBinding` describe the fault (their PRG-6985) and dispose the wrappers the game makes
   itself; these it does not make. Counted in one replay of 0QMW9DE588F4: 3,173 track entries, 1,092 Spine events and their data,
   and 354 shader materials destroyed on the finalizer thread.
2. **Freed under the call**, as above, at every other site: a `NodePath` (`GetNode` finds nothing, or **another node**: "Unable to cast
   MarginContainer to MegaLabel"; a replay then parted, with a card that had no parts), the `Dictionary` of `NAudioManager.PlayOneShot`
   (a dump shows `Dictionary::_ref` under `GDScriptFunction::call`), an `Array` in `MegaRichTextLabel._Ready`.
3. **A null written over a moved object.** An array's, dictionary's, path's, name's or variant's native value sits inside its managed wrapper.
   Its finalizer gives the engine a bare pointer to it (`DangerousSelfRef`, `CustomUnsafe.AsPointer`), and the engine sets the value to null. A
   collection that moves the wrapper during that call leaves the null in another object: "Internal CLR error (0x80131506)" at a
   later collection (a dump: the background collector reads an object whose type pointer is 0).

`ReleasedOnMainThread`: a prefix on the six wrapper types' finalizers (`GodotObject`, `Variant`, `Array`, `Dictionary`, `NodePath`, `StringName`)
keeps the wrapper in a queue, and the main thread runs the same release between two frames, with the wrapper pinned. For the engine
that is a finalizer that came a little later. Only while Playback drives a run (`PlaybackStatus.Guarded`: from before a
tape's run loads until the main menu), the user's choice: the player's own games are left as the game makes them, with all three faults, and so are
the main menu and a live game of the run driver. The two patches of 0.19.1 stay always on.

GC stress probe, the same six multi-act tapes (v0.114.0), five rounds of four games each:

| Build | Games | Replays | Crashes | Games with a wrong or missing node, or a null reference |
|---|---|---|---|---|
| 0.49.4 | 20 | 120 | 7, in 6 games | 3 |
| The fix, always on | 20 | 120 | 0 | 0 |
| 0.50.6 (the fix during a replay only) | 20 | 120 | 0 | 0 |
| 0.50.7 (and through a whole test launch) | 20 | 120 | 0 | 0 |

Tried first and not enough: objects and paths alone (a crash at `PlayOneShot`); all six without the pin (one crash of fault 3 in 16 games).
The cost: about 3 million wrappers in a replay of three acts, 1.7 s of its 40 s on the main thread (single replays vary more than that from run to run).
In play it is far less. Memory does not grow: the queue is emptied each frame.

**Not covered, or not known:** releases the engine's own loader threads make. The crash seen most on solomon since 2026-12-16 is at one
address (`RefCounted::unreference` of an object already freed, `0x2f93958` in the Linux v0.114.0 and v0.115.0 engines), on the main thread and, about
one time in three, on a `WorkerThread` during a preload. A freed object reaches it by any of the faults above, but that is inferred; the number of
relaunches in solomon's runs after 0.50.6 is the measure (before: 16 in its last 9 full runs). A temporary used on a thread other than the main one
is no longer freed on the finalizer thread, but can be freed by the main thread meanwhile. Without a replay open the game has all three faults.

### After the merge (2026-12-18): not enough on Linux

- In a game window on Windows (v0.114.0): an overlay script (Play, Back, floor and turn seeks, quit, a second replay) and two whole tapes (2,207
  decisions), clean.
- Solomon, 0.50.6 (sts2-envs run 50404137739): every result as expected, but **three crashes**, no fewer than before. All three were
  `RefCounted::unreference` (`0x2f93958`), two on the main thread and one on a `WorkerThread`. The other frequent address, `0x348ba27` (a `Callable`
  compared in a broken signal map: fault 1), was not among them; one run is too few to call it gone.
- The kernel log and `coredumpctl info` on solomon give each crash's address and thread. Two of the three came in one group's floor seeks (`p1`, which crashed
  most in earlier runs too), the third in a group's replays from the start.
- **Not confirmed:** each run of a check goes back through the main menu, where the fix is off, and a run's leftovers are collected about then. If the
  crashes come there, the fix has to hold through a whole check; if they come inside a replay, `0x2f93958` has a cause of its own. Since sts2-envs 7315ce4
  the job prints the last lines of a crashed game's log, which tells the two apart (first such run: 50410360613).
- The second run on 0.50.6 (50410360613): no crash in the 36 launches of replays, one in an overlay script (`openings-back`), on a `WorkerThread`. Its peak
  memory was 650 MB, the other scripts' over 900, so it most likely died at the game's start or the main menu, where the fix was off. It leaves no log to read.

### 0.50.7: through a whole test launch

With `--cairn-check` or `--cairn-ui` on the command line (`CheckRun.TestLaunch`) the fix holds from the mod's start to the game's end. A player's launch is as in
0.50.6: during a replay only. So a crash at a player's main menu no longer shows in the tests. On solomon: the end of this section.

Seven of its 20 stress games logged "Handle is not initialized" (one of 20 on 0.50.6, 13 of 20 on 0.49.4): Godot's wrapper of a cached resource was collected, and the
resource was used again before the release. Godot logs it and makes a new wrapper; every replay was clean.

Also: an engine object is released without the pin (its pointer is passed by value; only the value types need it), and the boxed `false` is made once.
`t0.ps1` lets through exactly the four lines of `ReleasePinned`, and refuses `Unsafe.` and `MemoryMarshal.` anywhere else, in the Recorder and the shared code too.

**Solomon, 0.50.7** (sts2-envs runs 50421393518 and 50426013216, 2026-12-18): both passed, no crash and no relaunch in either, and none in the kernel log while
they ran. Before the fix a full run had 1.8 on average (16 in 9), so two clean ones by luck would be about 1 in 35 if crashes came independently: good
evidence, not proof. The scheduled runs go on counting; a relaunch there after a signal 11 is the sign that it is not gone.
The one crash of that evening (`0x2f93958` again, run 50416695366, `tour-cards-6`, 17 s after its start) was a game the run driver played live, on 0.50.6. No
replay was open there, so the fix was off, as it is on 0.50.7: expect such crashes in the drive runs, which play the script again.

**It is rarer, not gone (2026-12-19).** The scheduled run 50484467335 (Playback 0.50.13) had two crashes in replay launches, both `0x2f93958` on the main
thread, both relaunched, every result as expected: `w3` as a seek began (the last line is the tape's mod settings being applied), `c4` at the game's start, just after
the main menu, while the atlases loaded. The fix was on in both, so `0x2f93958` has a cause beside the finalizers as well; not traced.

Three more that day in games the run driver played live, where the fix is off, each clean when played again:
- `coop-undo` (v0.115.0, run 50502402604), a joiner, and `coop-four` (v0.111.1, run 50504042308), a joiner: `0x2f93958`, main thread. `coop-undo`'s died in the
  lobby, during the preload of the `Common` assets, before any run.
- `coop-acts` (v0.111.1, run 50504042308), the host: signal 6, .NET's `AccessViolationException` in `godot_node_path.Dispose` under
  `DisposablesTracker.OnGodotShuttingDown`: the engine closing down, after the run was over and the Recorder had written every tape.

## `0x2f93958` explained: two threads drop one image (2026-12-21)

The game can write its own dump when it dies (.NET's `createdump`), and solomon's jobs now do that and print the stacks (sts2-envs `ci/solomon/README.md`, "When a
game dies"). A hunt (sts2-envs run 50795637149: groups `p1` and `p3`, seeks only, Playback 0.53.6, v0.114.0, two games at a time) had 3 crashes in 36 launches, all
`0x2f93958`, with the release fix on. Read from their dumps:

- **The object is an `Image`**: 74x74 and 283x268 (RGBA8), and a 128x1 gradient. Its memory was already freed (in two of them glibc's free-list key stands in its second word).
- **Two dumps: the main thread**, destroying a queued `texture_2d_initialize(RID, Ref<Image>)` of the rendering server's command queue. .NET's side:
  `AssetLoadStepsPerFrame.Postfix` -> `AssetLoadingSession.Process` -> `LoadThreadedGetStatus`. **One: a `WorkerThread`**, in `CompressedTexture2D`'s load, dropping its own reference to the image.
- **The count went from 2 to 1 on the crashed thread in all three** (`die` is 0 in `ebp`), so the other thread still held the image.

So: a loader thread makes a texture and hands its image to the main thread through the queue; both then drop it at about the same moment. In Godot 4.5.1
`RefCounted::unreference()` goes on reading the object after its own decrement when the count is 1 or 0. The thread that left it at 1 reads its `_extension` while the other
one, at 0, frees it. Godot's own fix: [118678](https://github.com/godotengine/godot/pull/118678), in 4.7; its comment describes this case.

**Who can meet it.** Only a renderer that queues textures made on other threads (`can_create_resources_async()` false): the headless one, and OpenGL
(`launch_opengl`). Forward+ (Vulkan, Direct3D 12: the game's default, and all 105 local windowed logs that name a renderer) makes the texture on the loader thread, with no
queue. That is read from the source; no OpenGL game was tested. The race itself is possible for any object two threads drop at once; none was seen elsewhere.

**Playback's part.** The engine's bug, but Playback most likely makes it commoner where textures are queued. A second `LoadThreadedGetStatus` for the same asset in one frame
makes the engine empty the rendering queue (`_ensure_load_progress`), and `AssetLoadStepsPerFrame` (0.35.1, 2026-12-15) asks many times a frame while the loader
threads are at work. The first `0x2f93958` in solomon's journal is of 2026-12-16; none of the seven crashes kept there from 2026-12-12 to 15 was one. Not measured with and without it.

**What it means for the sections above.** The release on the main thread is still right for the faults it was made for (the stress probe's crashes, `0x348ba27`), but it cannot stop
this one. "A cause beside the finalizers" is this. No sign of a cause in 0.53.

**Beside it**, `Parameter "t" is null` (`texture_storage.h:84`) and `Initializing already initialized RID` in the logs are a second race, of the headless renderer only: its list of
textures has no lock while loader threads add to it ([124139](https://github.com/godotengine/godot/issues/124139), fixed by [121958](https://github.com/godotengine/godot/pull/121958) in 4.8). None of the three crashes was that one.

A way to make it rarer in tests and OpenGL games, left for now (the user, 2026-12-21; `docs/FEATURE-PARITY.md`, "Open follow-ups"): one loader step a frame where the renderer queues textures. A step more a frame is there to make up for the
longer queue of 0.35.1, so preloads would take longer there.
