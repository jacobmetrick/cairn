# Bugs of the game and its engine that Playback works around

Nothing here has been reported by us, to Mega Crit or to Godot. Godot's issues were read on 2026-12-18. The game (v0.114.0 and
v0.115.0) ships Godot 4.5.1; the newest Godot was 4.8 (2026-12-10), and upgrading to it would not fix faults 1 to 3.

| Bug | Godot issue | State on 2026-12-18 | Our workaround |
|---|---|---|---|
| 1. Signals changed on two threads | [106494](https://github.com/godotengine/godot/issues/106494) | Open, no fix linked | `ReleasedOnMainThread` |
| 2. A temporary freed during its native call | [125198](https://github.com/godotengine/godot/issues/125198) | Open, partly fixed in 4.8 | `ReleasedOnMainThread`, `AssetLoadKeepAlive` |
| 3. A null written over a moved object | [124016](https://github.com/godotengine/godot/issues/124016) | Open, a developer's test branch | `ReleasedOnMainThread` |
| 4. The asset preload hangs | [103674](https://github.com/godotengine/godot/issues/103674), perhaps | Closed as fixed in 4.5 | `AssetLoadInTurn` |
| 5. An image dropped by two threads at once | [118678](https://github.com/godotengine/godot/pull/118678) | Fixed in 4.7 | None: headless and OpenGL games only |

Faults 1 to 3 are .NET's finalizer thread releasing engine objects: `HEADLESS-CRASH.md`. `ReleasedOnMainThread` is on only during a
replay or a test launch; the other two workarounds always. Bug 4: `ASSET-LOADER-STALL.md`.

## 1. Signals changed on two threads

Each Spine animation event makes a `SpineTrackEntry` connected to its sprite by a signal. `CreatureAnimator`'s handlers and those of some
effects ignore it, so the finalizer thread destroys it and disconnects the signal while the main thread may be connecting the next one.
About 3,000 in one replayed run. The game's comments on `MegaSpineBinding` know the fault (Mega Crit's PRG-6985) and dispose the wrappers
the game makes itself; these are missed.

- Mega Crit can fix this one in the game: dispose the track entry in those handlers.
- Godot 106494 is the same race for an `AnimationRootNode`. A comment of 2026-07-30, from a spine-godot customer's crashes, reproduces it in
  plain Godot 4.5.1, 4.7.1 and 4.8 dev2, and says that on 4.5.1 moving the finalizers' disposal to the main thread stopped it: our approach.

## 2. A temporary freed during its native call

A `NodePath`, `Array` or `Dictionary` made for one call can be finalized before the engine has taken its reference. The busiest place is the game's asset
loader (`LoadThreadedGetStatus`); also `TweenProperty`, `GetNode`, `NAudioManager.PlayOneShot`.

- Godot 125198 shows our log error (`Condition "!success" is true`, `Array::_ref`), reported after crashes in another game (Thrive).
- [124714](https://github.com/godotengine/godot/pull/124714) (merged, 4.8) keeps the object the method is called on alive, not its arguments.
  [124820](https://github.com/godotengine/godot/pull/124820) is for the arguments: open, changes requested.

## 3. A null written over a moved object

The finalizer of an `Array`, `Dictionary`, `NodePath`, `StringName` or `Variant` gives the engine an unpinned pointer into itself (`DangerousSelfRef`); if the
collector moves the object meanwhile, the engine's null lands in another one: "Internal CLR error (0x80131506)" later.

- Godot 124016: testers reproduced it on 4.7.2. A Godot developer's [branch](https://github.com/neikeq/godot/commits/tentative-124016/) stopped the corruption
  in a tester's 24 runs (12 of 24 failed on `master`). `DangerousSelfRef` was unchanged in 4.8 and on `master`.
- [125385](https://github.com/godotengine/godot/issues/125385) explains it best, with a dump and a fix (pin the pointer). Closed because an AI wrote it, not on its merits.

## 4. The asset preload hangs

Two scenes with C# scripts, loaded on two threads, can wait for each other for ever; every later load queues behind them. Seen on the game with no Cairn mod,
under a test mod that preloads over and over. 103674 describes such a deadlock, but the game's 4.5.1 should have its fix: another bug, or
a fix that is not complete. Not worked out.

## 5. An image dropped by two threads at once

`RefCounted::unreference()` reads the object after its decrement, while another thread may free it: the commonest Linux crash, `0x2f93958`. Headless and OpenGL games queue the
textures that loader threads make, so an image is dropped on two threads; Forward+ does not. `HEADLESS-CRASH.md`, last section.

## If we report them

- **To Godot:** no new issues needed. They refuse reports written by an AI, so a comment there must be the user's own words.
- **To Mega Crit:** bug 1 first. Say that our crashes came from modded games, mostly fast replays and many under a stress tool, none shown in an unmodded game; and
  that the commonest Linux crash (`RefCounted::unreference`) is another bug (5), which an upgrade to Godot 4.7 fixes.
