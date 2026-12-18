# Several game versions: one mod build, one tape format, frozen old builds

**Proposal for review, 2026-12-18, revised the same day after another agent's review. Nothing here is built.** It follows
the v0.111.1 investigation (`../research/PUBLIC-BRANCH-V0111.md`) and a look at how Spire Mentor (the old world's
`engine/`, cairn-old-spgn) runs one mod on four game builds. It replaces, if agreed, the "one build per game version"
rule in `../WORKSHOP-READINESS.md` and the compile-time symbols of `../../src/Cairn.Mods/Cairn.Mods.props`. Section 8
says what the review changed and what was tested.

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
   Where a field's meaning depends on the game line, the format spec says so (for example the game mode, run params key 3:
   3 is Custom on v0.111 and Dread from v0.113). A reader never guesses from context.
2. **A tape names its game exactly.** The header already carries the game version (key 2), the build's commit (101)
   and its platform and main assembly hash (122), so a runner can fetch the exact build. Playback replays only on the recorded line
   (major.minor), as today; a different patch is a note in the log.
3. **One DLL per mod covers the window.** Each mod compiles against the newest line in the window and declares the
   oldest as `min_game_version`. The game's own loader then keeps it off older games.
4. **Every game difference lives in one layer.** A game-calls layer (section 4.3) is the only code that names a type or
   member that any line in the window lacks or shapes differently. The rest of each mod calls the layer and never asks
   which version is running. This is a hard rule, not a style: .NET compiles a whole method at once, so one such name
   breaks its method on the other line **even in a branch that is never taken**.
5. **The running game line is a value read at run time.** It is read once from the game's `ReleaseInfoManager` and kept
   as a comparable `(major, minor)` value with named constants, not an enum: a line nobody listed (a new v0.116) still
   compares correctly. A hotfix belongs to its line (v0.111.1 is v0.111). Code outside the layer never compares versions.
6. **Differences are named by what differs, not by version.** The layer offers `Shop.HasPurchaseMessages` or
   `Treasure.HasPickRounds`, set from the line in one table. Call sites read as game facts, and a later line that
   changes one fact again changes one row.
7. **A missing feature is switched off openly.** A Harmony patch whose target a line lacks has a `Prepare()` that
   returns false, and names its target by string (section 4.3). The mod logs which features are off on this line. The
   Recorder leaves out the capability bits it can't promise. Playback shows "not on this game version" rather than
   failing.
8. **The compiler's checks are replaced by a binding check.** T0 runs a metadata check of each built DLL against
   every game build in the window (section 4.5). It covers direct references and members named in strings. A name
   a line lacks on purpose is listed, with the code that copes with it.
9. **Every line in the window is tested before a release.** Each line has a tape corpus and runs the game tests. One
   DLL means one release for all lines, so a release waits until every line passes.
10. **The window is small and closes on purpose.** It holds the lines Steam ships now (`public`, `public-beta`) plus at
    most one retiring line. A line leaves the window by freezing (section 4.8), and its code is deleted in one change.
11. **Workshop rules hold.** No `Expression.Compile`, `Reflection.Emit`, `DynamicMethod` or `Assembly.Load` of our own
    (rules R1-R5; `src/t0.ps1` scans for most of these). Harmony, which the game ships, generates code itself, also in
    `AccessTools.FieldRefAccess`; both mods use that already.

## 4. Design

### 4.1 The supported window

A list in one place (`src/Cairn.Mods`), oldest first, used by both mods, the build and the checks. Example today:

| Line | Why it is in the window | Corpus |
|---|---|---|
| v0.111 | Steam `public` (v0.111.1); added second (section 7) | to be made (section 4.7) |
| v0.114 | On no Steam branch now: the retiring line. It holds the main `.cairn` corpus | route A, solomon |
| v0.115 | Steam `public-beta` | tours, v0.115 re-records; no full route A yet |

Both mods support the same window. A tape a Recorder writes on a line must be playable by the Playback of the same
release.

### 4.2 The version gate

`min_game_version` only keeps a mod off **older** games. Nothing in the game keeps it off newer ones, so each mod needs
its own gate. Playback has one (`GameBuild.Matches`, then patch classes one at a time through `PatchEach`). **The
Recorder has neither:** it calls `PatchAll` on any game at or above its minimum, and `PatchAll` stops at the first class
that fails, leaving the earlier ones patched. Both mods will share one gate and one `PatchEach` in `src/Cairn.Mods/Game/`.
That part is worth doing before the first Workshop upload, whatever is decided about the rest.

- a line in the window: runs;
- a patch release of a line in the window: runs, with a note in the log;
- a line older than the window: the game's loader never loads the mod;
- a line newer than the window: refused, with a clear log line; `allow_untested_game_version` in `config.json` (off by
  default) overrides it for testing. A tape recorded wrongly on an untested line can't be recorded again.

### 4.3 The game-calls layer

- **Where:** `src/Cairn.Mods/Game/` for what both mods share (the game line, storage, release info), and one
  `Game/` folder in each mod for its own calls (`playback/src/CairnPlayback/Game/`,
  `recorder/src/CairnRecorder/Game/`). Playback's `GameCalls.cs` and `GameBuild.cs` move there.
- **Grouped by game area**, one file each: `RunFlow` (room changes, proceed, card selector stack, run end), `Shop`,
  `Map`, `Treasure`, `Rewards`, `Combat`, `TopBar`, `Console`, `Blitz`, `Storage`. The v0.111 investigation's groups
  are the first content.
- **What it holds:** the fact table of principle 6, and the calls themselves, in one of two forms:
  - *Members the newest line has* (it is the line we compile against): ordinary typed calls, in a class or method of
    their own that runs only where the fact is true. The compiler still checks them. `GameModFiles`, the `ModStorage`
    backend, already has this shape. A method that is called from a branch is marked `NoInlining`.
  - *Members only an older line has:* found by name once, at startup.
- **Calling by name:** the cached `MethodInfo`, `PropertyInfo` or `FieldInfo`, invoked directly (with
  `BindingFlags.DoNotWrapExceptions`, so a caller sees the game's own exception). That is enough for anything that
  happens once a click or a room. `Delegate.CreateDelegate` needs the exact declaring type as its first parameter and
  refuses `object`; on a path that runs every frame, a small generic wrapper made once with `MakeGenericType` holds the
  typed delegate. Fields have no delegate at all.
- **Harmony patches:** `[HarmonyPatch(typeof(T))]` with a type the line lacks throws before `Prepare()` is asked. Such a
  patch uses `TargetMethod()` with `AccessTools.TypeByName`, and takes `object` for a missing type.
- **What it never holds:** replay or recording logic. If a line works differently (v0.111's shop buys locally with no
  message; its map screen queues the vote itself), the layer offers one operation ("buy this entry for the local
  player", "vote for this map point") and does it the line's way inside. The caller is the same on every line.
- **One rule for the rest of the code:** don't name a type or member listed as drifted. The binding check enforces it,
  so it isn't left to review.

Sketch:

```csharp
internal static class Shop
{
    public static bool HasPurchaseMessages => GameLine.Running >= GameLine.V0_113;

    public static Task BuyForLocalPlayer(MerchantEntry entry) =>
        HasPurchaseMessages ? SyncedShop.Buy(entry) : LocalShop.Buy(entry);
}

// v0.113 on: typed, checked by the compiler. Never reached on v0.111.
internal static class SyncedShop
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Task Buy(MerchantEntry entry) => RunManager.Instance.MerchantSynchronizer.PurchaseLocalEntry(entry);
}

// v0.111 only: the newest line has no such member, so by name.
internal static class LocalShop
{
    private static readonly MethodInfo? Purchase = GameMember.Method(typeof(MerchantEntry), "OnTryPurchaseWrapper", ...);
    public static Task Buy(MerchantEntry entry) => (Task)GameMember.Invoke(Purchase, entry, ...)!;
}
```

### 4.4 Compiling

- Each mod compiles once, against the newest line in the window (the default `-GamePath` moves to it).
  `build.ps1` stamps `min_game_version` with the oldest line.
- The `STS2_*` compile symbols go. The few `#if`s today (storage, the run-end dread streak, run history fields, a co-op
  shop message) become facts and calls in the layer. The storage backend picks `ModStorage` when the game has it (v0.115
  on) and plain files in the same folder otherwise, as each build does now, so a player who changes branch keeps their
  tapes.
- `src/t0.ps1`'s scan for disallowed APIs adds `Expression.Compile`.

### 4.5 The binding check

A tool in `tools/refcheck/`, ported from Spire Mentor's `tests/compile/RefCheck` (MIT; keep its notice). It reads the
built DLL's metadata and, for every game build in the window (`sts2-envs\builds`), lists the references that build's
`sts2.dll` can't satisfy. Run as it is on today's v0.115 builds (2026-12-18):

| | on v0.115.0 | on v0.114.0 | on v0.111.1 |
|---|---|---|---|
| Recorder | 0 | 12 | 30 |
| Playback | 0 | 16 | 57 |

Most of the v0.114 ones are `ModStorage`; the rest are the run history entry's extra parameter, `DreadStreak` and the
merchant exit message. So the first step of section 7 is small.

Our port needs four things Spire Mentor's lacks, the first two found by comparing its output with the compiler's:
- **Access.** It passes a member that exists but is private on the other line (`NTopBar.UpdateNavigation`,
  `NCombatRoom.UpdateCreatureNavigation` and `NMerchantInventory.Close` on v0.111), which fails when called.
- **More ways to name a member in a string:** it missed `typeof(T).GetField("_currentRound")`,
  `FieldRefAccess<T, F>("_result")` and a lookup through `TypeByName` (`DebugSetRng`).
- **Where a reference stands.** A reference some line can't satisfy is allowed only inside the layer, in a class listed
  with the fact that guards it. Anywhere else it fails the check, even behind an `if`. A `typeof` in a patch attribute
  always fails.
- **Type shape.** The game calls `GetTypes()` on the whole mod DLL, so no class of ours may have a base class, interface
  or value-type field that a line lacks.

`tools/refcheck/optional-names.txt` lists the names a line may lack on purpose: `Type::member`, the lines that lack it,
and the code that copes. An entry no code looks up any more fails the check, so the list stays true. Each mod's T0
runs it; with no game builds on the machine (a Linux box, CI), the check says it skipped, not "passed".

Not caught by it: a member that exists on both lines and behaves differently, or reflection on a runtime type
(`obj.GetType().GetMethod(...)`). Game tests cover those (section 4.7).

### 4.6 Tapes and the format

- The spec gets a section on **line-dependent meanings**. The first is the game mode (header key 5, run params key 3),
  which the registry already defines as "numbered by the recording build": the spec adds the table for each line.
- **A v0.111 custom run:** the Recorder writes the raw mode (3) and sets run params key 7 (custom run) itself, as v0.111
  has no `IsCustomGame`. A reader maps mode 3 from a line before v0.113 to a Standard run that is custom, which is what
  the game's own save migration does (`SerializableRunV20ToV21`). Key 7 alone is not enough: an unmapped 3 reads as Dread.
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
   paths, and raises `min_game_version`. The binding check then proves nothing still needs them.
3. Its corpus and its results stay archived, and solomon may replay them now and then against the frozen release, to
   catch a reader change that breaks old tapes.

**When:** once the line is on no Steam branch, its final release has passed its tests, and **a line that stays has a
corpus that covers as much**. v0.114 is already on no branch, but route A, which the solomon regression replays, is v0.114
tapes: dropping it before v0.115 has their equal would leave main with no real regression test.

The frozen releases are GitHub releases on jacobmetrick/cairn, with a small JSON file that maps each game line to its
tag, files and hashes, for the future runner. How a runner gets an old game build is outside this design.

### 4.9 Workshop

One item per mod, built for the whole window, `min_game_version` set to its oldest line, and the description listing
the supported game versions. No `minBranch`/`maxBranch`. The "one build per game version" item in
`../WORKSHOP-READINESS.md` changes to this.

**Rule R5 (mod storage):** Mega Crit says it is not enforced yet. The plain-files backend (`PlainModFiles`) is compiled
into every build today, the v0.115 one too, where it is never used; so the single DLL adds no new risk, and the planned
private upload of today's build already shows whether the review objects. If it ever does, per-version builds behind the
same layer can leave that class out, and the single DLL can't while a line without `ModStorage` is in the window.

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
- **v0.111 stays the risky one.** Proving the layer on v0.114 and v0.115 does not test the run-flow waits v0.111 lacks
  (`IsChangingRooms`, `Proceed`, `CardSelectorStack`); their cost and risk come with v0.111 itself.
- **Behaviour drift:** a member that keeps its shape but changes what it does is caught only by game tests.
- **Wider release effect:** a bug in one line's path ships to every line's players, and a fix waits for every line's
  tests.
- **Testing cost:** the corpus and game tests per line dominate, whatever the code approach.
- **Readability:** name lookups are wordier, and IDE renames don't see strings; the layer keeps them in one place.

## 7. Recommended answers, for the user to decide

1. **A game line newer than the window:** refuse, with a test-only override (section 4.2).
2. **Window size and dropping:** Steam's live lines plus at most one retiring line; drop it by the rule in section 4.8.
3. **Recorder and Playback:** the same window. With at most one retiring line, a difference between them saves little.
4. **Frozen releases:** GitHub releases with a JSON index (section 4.8).
5. **Order of work:**
   1. the Recorder's version gate and the shared `PatchEach`, on today's builds (before the first upload);
   2. the layer, the binding check and one DLL for v0.114 and v0.115, against the tapes that exist;
   3. then v0.111, if `public` is still on it: its calls, its corpus, its run-flow waits.

   Until step 3 is done the mods reach `public-beta` players only.

## 8. What the review changed

Another agent reviewed the first version. Its .NET claims were tested with a small library built with and without a type
and a member, on .NET 9.0.23 with the game's own Harmony (2026-12-18).

| Review point | Result | Here |
|---|---|---|
| Shipping `PlainModFiles` is a new R5 risk of the single DLL | Not so: today's v0.115 DLLs contain it | 4.9 |
| A missing type breaks a method even in an untaken branch | Confirmed, and for a missing **member** too; a separate method is safe | principle 4, 4.3 |
| `Prepare()` never runs when a patch class names a missing type | Half: true for `typeof(Missing)` in the attribute. A missing type only in the `Postfix` signature was skipped cleanly | 4.3 |
| Ban typed references to optional types altogether | Not taken: isolated typed classes loaded fine on the older library, and the compiler still checks them | 4.3 |
| `CreateDelegate` can't bind an instance method to `object` | Confirmed: the first version's sketch would have thrown | 4.3 |
| A `(major, minor)` value instead of an enum | Taken | principle 5 |
| The Recorder has no version gate and no `PatchEach` | Confirmed | 4.2 |
| The game mode is run params key 3, not header key 3 | Confirmed, corrected here and in the research note | 4.6 |
| Set the custom-run key on v0.111 so readers need no special case | Taken, but readers still must map mode 3 | 4.6 |
| Adding v0.111 after the layer is proven is low-risk | Not so | 6 |

## 9. References

- `../research/PUBLIC-BRANCH-V0111.md`: what breaks on v0.111.1, by group and size.
- cairn-old-spgn `engine/spire-mentor-mod/`: `SimGameApi.cs` (drifted members by name, with a table of what changed per
  build), `SimBlitzShop.cs` (a type older builds lack), `SimGameVersion.cs` (the running build, hotfixes),
  `GameVersionFormat.cs`, `tests/compile/RefCheck/` and `tests/compile/build_mod.sh` (the binding check).
- cairn-old-spgn `engine/sts2-rs/crates/sts2-core/src/game_version.rs`: the game version as an ordered value carried
  through the run; the oldest build's output never changes.
- cairn-old-spgn `playback/src/CairnPlayback/GameBuild.cs`: the old world's v0.111 calls (shop, map vote, treasure).
