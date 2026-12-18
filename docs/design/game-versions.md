# Several game versions: one mod build, one tape format, frozen old builds

**Proposal for review, 2026-12-18. Nothing here is built.** It follows the v0.111.1 investigation
(`../research/PUBLIC-BRANCH-V0111.md`) and a look at how Spire Mentor (the old world's `engine/`, cairn-old-spgn) runs
one mod on four game builds. It replaces, if agreed, the "one build per game version" rule in
`../WORKSHOP-READINESS.md` and the compile-time symbols of `../../src/Cairn.Mods/Cairn.Mods.props`.

## 1. Why

- **Two branches at once.** Steam's `public` branch ships v0.111.1 and `public-beta` ships v0.115.0 (2026-12-17). The
  mods build for one game version each, so a Workshop item reaches one branch. The game refuses the v0.115 build on
  v0.111.1 with its own "game version unsupported" message.
- **Archive.** Tapes should stay playable after the game moves on. Later, a tape browser or game runner outside the
  game may restore or download the game version a tape needs and replay it there. Supporting several game versions
  is then a permanent need, not a one-off port.

So the code will grow with each version we keep. This document says how to keep that growth in one place, checked,
and removable.

## 2. Goals and non-goals

Goals:
- One build of each mod that loads and works on every game line in a **supported window** (section 4.1).
- Every tape ever written stays readable by the one reader, and says exactly which game it needs.
- A game line that leaves the window is **frozen**: a tagged release that still plays its tapes, paired with that game
  by the future runner.
- Version differences are found by a check in T0, not by players.

Not goals:
- Replaying a tape on a game line other than the one that recorded it. The game's rules and content change between
  lines; Playback keeps refusing that (`playback/CLAUDE.md`, "Mod build check").
- Building the outside-the-game runner. Only what it will need from the mods and the format is settled here.
- Any change to how mods other than Cairn are handled: product code still names no mod.

## 3. Principles

1. **The tape format is the permanent contract.** `src/Cairn.Tape` reads every `.cairn` tape ever written, forever.
   Where a field's meaning depends on the game line, the format spec says so (for example header key 3, the game mode:
   3 is Custom on v0.111 and Dread from v0.113). A reader never guesses from context.
2. **A tape names its game exactly.** The header already carries the game version (key 2), the build's commit (101)
   and its platform and main assembly hash (122), so a runner can fetch the exact build. Playback replays only on the recorded line
   (major.minor), as today; a different patch is a note in the log.
3. **One DLL per mod covers the window.** Each mod compiles against the newest line in the window and declares the
   oldest as `min_game_version`. The game's own loader then keeps it off older games.
4. **Every game difference lives in one layer.** A game-calls layer (section 4.3) is the only code that names a
   member whose shape differs across the window, or a type an older line lacks. The rest of each mod calls the layer
   and never asks which version is running.
5. **The running game line is a value read at run time.** It is read once from the game's `ReleaseInfoManager` and
   kept as an ordered enum (`GameLine.V0_111 < V0_114 < V0_115`). A hotfix belongs to its line (v0.111.1 is
   v0.111). Code outside the layer never compares versions.
6. **Differences are named by what differs, not by version.** The layer offers `Shop.HasPurchaseMessages` or
   `Treasure.HasPickRounds`, set from the line in one table. Call sites read as game facts, and a later line that
   changes one fact again changes one row.
7. **A missing feature is switched off openly.** A Harmony patch whose target a line lacks has a `Prepare()` that
   returns false. The mod logs which features are off on this line. The Recorder leaves out the capability bits it
   can't promise (pings, Blitz, treasure rounds). Playback shows "not on this game version" rather than failing.
8. **The compiler's checks are replaced by a binding check.** T0 runs a metadata check of each built DLL against
   every game build in the window (section 4.5). It covers direct references and members named in strings. A name
   a line lacks on purpose is listed, with the code that copes with it.
9. **Every line in the window is tested before a release.** Each line has a tape corpus and runs the game tests. One
   DLL means one release for all lines, so a release waits until every line passes.
10. **The window is small and closes on purpose.** It holds the lines Steam ships now (`public`, `public-beta`), plus
    lines we choose to keep for their tapes, at most three or four. A line leaves the window by freezing (section 4.8),
    and its code is deleted in one change.
11. **Workshop rules hold.** Members are found by name (`AccessTools`, `GetMethod`) and bound once with
    `Delegate.CreateDelegate`. No `Expression.Compile`, `Reflection.Emit`, `DynamicMethod` or `Assembly.Load` (rules
    R1–R5; `src/t0.ps1` scans for most of these). Paths that run every frame use the cached delegates.

## 4. Design

### 4.1 The supported window

A list in one place (`src/Cairn.Mods`), oldest first, used by both mods, the build and the checks. Example today:

| Line | Why it is in the window | Corpus |
|---|---|---|
| v0.111 | Steam `public` (v0.111.1) | to be made (section 4.7) |
| v0.114 | route-A tapes, the first `.cairn` corpus | route A, solomon |
| v0.115 | Steam `public-beta` | tours, v0.115 re-records |

Both mods support the same window. A tape a Recorder writes on a line must be playable by the Playback of the same
release.

### 4.2 Unknown game builds

Today a mod refuses to patch a game whose line it wasn't built for (`GameBuild.Matches`). With a window:
- a line in the window: runs;
- a patch release of a line in the window: runs, with a note in the log;
- a line older than the window: the game's loader never loads the mod (`min_game_version`);
- **a line newer than the window**: open question 1 (section 7). Refusing is safe but leaves players without the mods
  from a game update until our next release. Spire Mentor warns and runs.

### 4.3 The game-calls layer

- **Where:** `src/Cairn.Mods/Game/` for what both mods share (the game line, storage, release info), and one
  `Game/` folder in each mod for its own calls (`playback/src/CairnPlayback/Game/`,
  `recorder/src/CairnRecorder/Game/`). Playback's `GameCalls.cs` and `GameBuild.cs` move there.
- **Grouped by game area**, one file each: `RunFlow` (room changes, proceed, card selector stack, run end), `Shop`,
  `Map`, `Treasure`, `Rewards`, `Combat`, `TopBar`, `Console`, `Blitz`, `Storage`. The v0.111 investigation's groups
  are the first content.
- **What it holds:** for each drifted member, a lookup by name at startup and a cached delegate; for each type an older
  line lacks, a name lookup, and wrappers that report "absent" on that line; the fact table of principle 6.
- **What it never holds:** replay or recording logic. If a line works differently (v0.111's shop buys locally with no
  message; its map screen queues the vote itself), the layer offers one operation ("buy this entry for the local
  player", "vote for this map point") and does it the line's way inside. The caller is the same on every line.
- **One rule for the rest of the code:** don't name a type or member listed as drifted. The binding check enforces it,
  so it isn't left to review.

Sketch:

```csharp
internal static class Shop
{
    // v0.111: MerchantEntry.OnTryPurchaseWrapper(inventory, ignoreCost); v0.113+: MerchantSynchronizer.PurchaseLocalEntry(entry)
    private static readonly Func<object, MerchantEntry, Task<bool>>? SyncPurchase = GameMember.Delegate(...);
    private static readonly Func<MerchantEntry, MerchantInventory, bool, Task>? LocalPurchase = GameMember.Delegate(...);

    public static bool HasPurchaseMessages => GameLine.Running >= GameLine.V0_113;

    public static Task BuyForLocalPlayer(MerchantEntry entry) => HasPurchaseMessages
        ? SyncPurchase!(RunManager.Instance.MerchantSyncOrNull()!, entry)
        : LocalPurchase!(entry, Inventory.LocalOrNull()!, false);
}
```

### 4.4 Compiling

- Each mod compiles once, against the newest line in the window (the default `-GamePath` moves to it).
  `build.ps1` stamps `min_game_version` with the oldest line.
- The `STS2_*` compile symbols go. The few `#if`s today (13 blocks in 7 files: storage, the run-end dread streak, run
  history fields) become runtime checks in the layer. The storage backend picks `ModStorage` when the game has it
  (v0.115 on) and plain files in the same folder otherwise, as each build does now, so a player who changes branch
  keeps their tapes.
- `src/t0.ps1`'s scan for disallowed APIs adds `Expression.Compile`.

### 4.5 The binding check

A tool in `tools/refcheck/`, ported from Spire Mentor's `tests/compile/RefCheck` (MIT; keep its notice). It reads the
built DLL's metadata and, for every game build in the window (`sts2-envs\builds`), lists:
- every type, method and field reference (with its signature) that build's `sts2.dll` lacks;
- every member named in a string: `[HarmonyPatch(typeof(T), "Name")]`, `nameof`, and
  `AccessTools.Method/Field/Property(typeof(T), "name")`.

`tools/refcheck/optional-names.txt` lists the names a line may lack on purpose: `Type::member`, the lines that lack it,
and the code that copes. An entry no code looks up any more fails the check, so the list stays true. Each mod's T0
runs it; with no game builds on the machine (a Linux box, CI), the check says it skipped, not "passed".

Not caught by it: a member that exists on both lines and behaves differently, or reflection on a runtime type
(`obj.GetType().GetMethod(...)`). Game tests cover those (section 4.7).

### 4.6 Tapes and the format

- The spec gets a section on **line-dependent meanings**, starting with header key 3 (game mode). The registry marks
  each such field. `Cairn.Tape` stays version-free except for those documented mappings.
- The header already records what a runner needs to fetch the exact build (keys 2, 101, 122); keep it so.
- Capabilities a line can't provide are left out of that line's tapes, never faked (principle 7).
- Playback's game-line gate is unchanged.

### 4.7 Testing

Per line in the window:
- **T0:** the binding check against that line's `sts2.dll`; the unit tests are game-free and don't change.
- **Corpus:** a set of `.cairn` tapes recorded on that line. For v0.114 and v0.115 they exist. For v0.111, the `dual`
  env re-records the 70 Spirebird tapes and the 89 route-C scenarios (old Playback's v0111 build replays them while
  the new Recorder records), and the run driver records its scripts.
- **Game tests:** the change's own tapes on every line it can reach (the rule of 2026-12-12, applied per line); the
  short route-A-style sample from the start on each line for changes that could reach every replay; solomon's
  scheduled regression run per line; `Drive-All.ps1` and a content baseline per line.
- **The run driver** (sts2-envs) becomes one DLL the same way, since it uses the same drifted members (shop, Blitz).

### 4.8 Freezing a line

When a line leaves the window:
1. The last release that supports it gets a tag per mod (`recorder-v0.111-final`, `playback-v0.111-final`) and its
   built DLLs are kept as release assets.
2. One change deletes that line from the window list, its rows in the fact tables, its optional names and its code
   paths. The binding check then proves nothing still needs them.
3. Its corpus and its results stay archived, and solomon may replay them now and then against the frozen release, to
   catch a reader change that breaks old tapes.

The future runner pairs a tape's line with the matching game build and the newest release whose window holds that
line.

### 4.9 Workshop

One item per mod, built for the whole window, `min_game_version` set to its oldest line, and the description listing
the supported game versions. No `minBranch`/`maxBranch`. The "one build per game version" item in
`../WORKSHOP-READINESS.md` changes to this.

## 5. Alternatives considered

| | One DLL for the window (this proposal) | One build per game version (today's pattern) | Frozen builds only |
|---|---|---|---|
| Workshop | one item, every branch | one build per branch; per-branch item versions untested | as per-version |
| Errors found | binding check in T0, then game tests | compiler, then game tests | compiler, then game tests |
| Code | one layer; lookups by name are wordier | `#if`s, which spread unless held to one place | no old code in main |
| A fix or feature | reaches every line at once | ported per build | old lines never get it |
| A release | waits for every line's tests | per line | per line |
| Testing per line | needed | needed | needed once, at freezing |

Per-version builds keep the compiler's checks and ship exactly what was tested on each line, and they would also work
behind the same layer: the layer is the main decision, and either way of filling it could replace the other later.
The single DLL wins on what players and the future runner need (one item on every branch, one Playback for many lines,
fixes everywhere), at the cost of the binding check and tests on every line before each release. Frozen-only builds
are kept as the way a line leaves the window, not as the main mechanism.

## 6. Costs and risks

- **Size:** Spire Mentor's whole cross-version layer is about 540 lines (`SimGameApi.cs`, `SimBlitzShop.cs`) for four
  builds in a 44,000-line mod. Playback reaches further into the run flow; for v0.111 to v0.115, expect about 1,000 to
  2,000 lines in the layers, a guess.
- **Run-time errors:** a drifted reference that slips past the check fails when its method is first run, on one line
  only. Mitigated by the check and tests on every line.
- **Behaviour drift:** a member that keeps its shape but changes what it does is caught only by game tests.
- **Wider release effect:** a bug in one line's path ships to every line's players, and a fix waits for every line's
  tests.
- **Testing cost:** the corpus and game tests per line dominate, whatever the code approach.
- **Readability:** name lookups are wordier, and IDE renames don't see strings; the layer keeps them in one place.

## 7. Open questions for review

1. A game line newer than the window: refuse (safe, mods off until our release) or warn and run (Spire Mentor's
   choice)?
2. How many lines the window holds, and the rule for dropping one (Steam no longer ships it and N weeks have passed?
   its corpus is frozen?).
3. Does the Recorder need the same window as Playback, or could it support only the lines Steam ships while Playback
   keeps older lines for archived tapes?
4. Where frozen releases live for the future runner (GitHub releases on jacobmetrick/cairn?), and whether a runner may
   fetch old game builds the way solomon's archive does (it needs the player to own the game; Mega Crit and Valve may
   object).
5. Order of work: first the layer and the binding check on v0.114 and v0.115 alone (no new line, proves the approach),
   then v0.111 as the first older line, or v0.111 at once?

## 8. References

- `../research/PUBLIC-BRANCH-V0111.md`: what breaks on v0.111.1, by group and size.
- cairn-old-spgn `engine/spire-mentor-mod/`: `SimGameApi.cs` (drifted members by name, with a table of what changed per
  build), `SimBlitzShop.cs` (a type older builds lack), `SimGameVersion.cs` (the running build, hotfixes),
  `GameVersionFormat.cs`, `tests/compile/RefCheck/` and `tests/compile/build_mod.sh` (the binding check).
- cairn-old-spgn `engine/sts2-rs/crates/sts2-core/src/game_version.rs`: the game version as an ordered value carried
  through the run; the oldest build's output never changes.
- cairn-old-spgn `playback/src/CairnPlayback/GameBuild.cs`: the old world's v0.111 calls (shop, map vote, treasure).
