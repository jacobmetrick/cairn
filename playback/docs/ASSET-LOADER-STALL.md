# The first load that never finished (Playback 0.35.1)

(Measured on a build of 0.34.5 with the fix, numbered 0.35.1 at the merge.)

Seen 2026-12-14, twice in about 20 headless `--cairn-ui` launches on a machine near full load: a replay started from Run
History stayed on its loading screen for good, inside the game's `LoadRun` (TSTR0QMW9DE5 from the start, BHZSEBQ0SHYG
from floor 12), the game's frames going on. The same launches worked when repeated.

## Cause

A deadlock in the game's own asset preload, not in the replay. The game's `AssetLoadingSession` asks Godot's threaded
loader for up to 128 assets at once. When two of them are scenes with C# scripts, on two worker threads, one can hold
Godot's script bridge while it waits for a load, and the other can wait for the bridge. Their assets, and those that
share resources with them, stay `InProgress` for ever; the session never completes; and `NAssetLoader` works through
its sessions one at a time, so each later preload waits behind it.

The session that died was the main menu's "Common" one, which starts in the background as the menu shows. The replay's
load only queued behind it: the game's Continue or a new run would have hung as well. A Run History page or a load that
overlaps the preload is not needed.

Evidence (v0.114.0, 2026-12-15):
- The stalled log's `Preloading 'characters=FOOL' assets... count=39 vfx=104`. With "Common" finished that line says
  `count=35 vfx=9`: 4 ordinary assets and 95 VFX scenes of "Common" were still missing.
- The overlap alone is harmless: 120 launches with the menu's settle cut to 0–6 s, under CPU load, nearly all started
  the replay's load while "Common" was under way (7 of them at exactly 39/104), and no replay's load stalled. Two of them
  froze earlier, with the main thread blocked as the compendium opened during "Common" (cause not traced; the same
  preload under way).
- A test-only probe mod (sts2-envs `tools/asset-load-probe`) unloads and preloads the "Common" set over and over in one
  game held to two cores. With **nothing** beside it the preload hung at iteration 131, as reported: 10 assets
  `InProgress` for 85 s (`run.tscn`, the submenu scenes, card materials), all 96 VFX scenes left, frames going on. The
  managed stacks then: one thread in `ScriptManagerBridge.UpdateScriptClassInfo` (under
  `GetOrCreateScriptBridgeForPath`), another in `GetOrLoadOrCreateScriptForType`, neither moving. That the one waits for
  a load the other is to finish is read from those two stacks; the engine's own frames were not seen.
- The same parallel loads log `Invalid Task ID` (`worker_thread_pool.cpp:418`) in nearly every launch, and in the probe
  they crashed the game (0xC0000005) more often than they hung it.

## The fix (`src/CairnPlayback/AssetLoadInTurn.cs`)

The game already loads a session's VFX scenes one at a time, after everything else, for a race of the same kind. Playback
puts the session's other assets that refer to further files (scenes, materials, shaders) in that queue too: about 150 of
the 727 ordinary ones in "Common". Images, sounds and atlas sprites still load in parallel. To make up for the longer
queue, the loader takes as many steps as fit in 6 ms of a frame where the game takes one. The same assets go into the
same cache. It is always on while Playback is loaded: the preload that hangs is the main menu's, before any replay. No
mod or asset is named. v0.114 and v0.115 have the same loader.

Probe, game held to two cores:

| Loading | Iterations | Failures | `Invalid Task ID` |
|---|---|---|---|
| 0.34.5 (the game's own) | about 690 | 7: 6 crashes (0xC0000005), 1 hang | in most preloads |
| tried: one asset at a time, all kinds | 1,102 | 0 | none |
| tried: only scenes in turn | 446 | 0 | still some |
| 0.35.1: all that refer to others in turn | 1,494 | 0 | none |

Time of the menu's "Common" preload (in the background, behind the menu), old and new side by side: 2.3–2.9 s against
3.8–4.6 s on a quiet machine, about 16 s against 11.5 s with every core busy. One asset at a time for all kinds took 70 s
against 14 s there, which is why it was dropped.

Replay launches (`--cairn-ui=open,pick:…,start:N`, both tapes, settle 0–6 s): 80 of 80 clean on 0.35.1 with 14 CPU burners and
four games at a time, no `Invalid Task ID`; 0.34.5 had 2 of 120 freeze, under varying load. A rate that low says little by
itself: the probe is the measure. A sample of five route-A tapes replayed clean from the start (3,214 decisions).

Not covered: loads the game makes outside a preload session (an asset first used in play) still go through Godot as before.
If a load stalls again, the replay log's "Stall watch" line now ends with the loader's state (`asset loader: …`: the
session, each asset still loading with its status, the sessions queued; `Replay/AssetLoaderState.cs`).
