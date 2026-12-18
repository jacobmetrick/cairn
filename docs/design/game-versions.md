# Several game versions: one mod build, one tape format, frozen old builds

**Agreed and partly built (2026-12-18), after four reviews by another agent.** Built: all three steps of section 7:
the version gate, one build of each mod, and v0.111 in it (Recorder 1.27.0, Playback 0.50.0). Not built: freezing a line.
How to work with it is in `../../src/CLAUDE.md`, "What differs between game versions", and `../../tools/binding-check/CLAUDE.md`.
It follows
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
8. **The compiler's checks are replaced by a binding check.** T0 loads each built DLL against every game build in the
   window, has .NET compile every method and Harmony apply every patch, then checks access and the names in strings
   (section 4.5). A name a line
   lacks on purpose is listed, with the code that copes with it.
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
its own gate. Until 1.25.0 the Recorder had none: on a newer game whose names all still matched, it would have patched and
recorded, untested. **Built (2026-12-18):** both mods ask one gate, `GameGate` in `src/Cairn.Mods/Game/`, for the
lines the build is for.

**What a failed patch means differs.** Playback applies its patch classes one at a time and goes on without one that fails
(`PatchEach`). The Recorder must not: it would write tapes that lack records, with nothing to say so. One class that throws
turns recording off, as it does today, and the patches already applied are taken off again. A patch a line lacks on
purpose says so through `Prepare()`.

- a line in the window: runs;
- a patch release of a line in the window: runs, with a note in the log;
- a line older than the window: the game's loader never loads the mod;
- a line newer than the window: refused, with a clear log line; `allow_untested_game_version` in `config.json` (off by
  default) overrides it for testing. A tape recorded wrongly on an untested line can't be recorded again.

### 4.3 The game-calls layer

- **Where:** `src/Cairn.Mods/Game/` for what both mods share (the game line, storage, release info), and one
  `Game/` folder in each mod for its own calls (`playback/src/CairnPlayback/Game/`,
  `recorder/src/CairnRecorder/Game/`). Playback's `GameCalls.cs` and `GameBuild.cs` move there
  when v0.111 makes their calls differ; between v0.114 and v0.115 they do not.
- **Grouped by game area**, one file each: `RunFlow` (room changes, proceed, card selector stack, run end), `Shop`,
  `Map`, `Treasure`, `Rewards`, `Combat`, `TopBar`, `Console`, `Blitz`, `Storage`. The v0.111 investigation's groups
  are the first content.
- **What it holds:** the fact table of principle 6, and the calls themselves, in one of two forms:
  - *Members the newest line has* (it is the line we compile against): ordinary typed calls, in a class or method of
    their own that runs only where the fact is true. The compiler still checks them. `GameModFiles`, the `ModStorage`
    backend, already has this shape. A method that is called from a branch is marked `NoInlining`. Such a class is a
    plain class, never a Godot node.
  - *But no `async`, `yield`, tuple or enumerator over a type a line lacks.* The compiler then makes a hidden type with a
    field such as `TaskAwaiter<Missing>` or `List<Missing>.Enumerator`, and one such type makes the game's `GetTypes()`
    call throw, so **the whole mod fails to load** on that line, used or not. Playback's v0.115 DLL has one today: the
    Blitz shop tour of the UI check (`UiCheck.BlitzTourAsync`), on v0.111.1. The wrapper returns a plain `Task` or an
    object, and the `async` code stays outside it.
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

- Each mod compiles once, against the newest line in the window. `build.ps1` finds that game copy beside the one it is given
  and stamps `min_game_version` with the oldest line.
- The window is one property, `CairnGameLines` in `src/Cairn.Mods/Cairn.Mods.props`. The `STS2_*` compile symbols are gone.
- **What it took for v0.114 and v0.115:** three facts (`ModStorage`, `DreadStreakInHistory`, `ShopExitMessage`) in one table,
  and three classes behind them. The rest of both mods did not change. A player who changes branch keeps their tapes: both
  storage backends use the same folder.

### 4.5 The binding check

Built as `tools/binding-check` (its `CLAUDE.md` says what it reports and what it cannot). It loads each built DLL with each
game's own `sts2.dll`, without starting the game, and:
1. calls `GetTypes()` as the game does and has .NET compile every method;
2. reads every method's code, generic ones too, for members that are missing, not public there, or named in a string;
3. has Harmony apply every patch class, and the patches two classes apply by hand.

Each mod's T0 runs it on every game version the mod is for, about 1 s each. On the single builds it finds nothing on v0.114.0
and v0.115.0. On v0.111.1, which they are not for, it finds 16 faults in the Recorder and 58 in Playback, among them every
kind found by hand earlier: the private members, the string names and the overloaded patch target. Its own T0 seeds ten faults
in a small mod and must report each one, and nothing on the matching game.

**What changed from the plan:** a class says itself which fact guards it (`[GameNeeds]`, `[GameLacks]`), so the check reads the
mod's own table instead of a list of allowed faults; `optional-names.txt` is only for names looked up on purpose on every
game, and is empty. It also reports a fact that no longer differs within the window, so dropping a line shows what to delete.

### 4.6 Tapes and the format

- The spec gets a section on **line-dependent meanings**. The first is the game mode (header key 5, run params key 3),
  which the registry already defines as "numbered by the recording build": the spec adds the table for each line.
- **A v0.111 custom run:** the Recorder writes the raw mode (3) and sets run params key 7 (custom run) itself, as v0.111
  has no `IsCustomGame`. A reader maps mode 3 from a line before v0.113 to a Standard run that is custom, which is what
  the game's own save migration does (`SerializableRunV20ToV21`). Key 7 alone is not enough: an unmapped 3 reads as Dread.
- The header already records what a runner needs to fetch the exact build (keys 2, 101, 122); keep it so.
- Capabilities a line can't provide are left out of that line's tapes, never faked (principle 7).
- Playback's game-line gate is unchanged.
- **Between the two mods:** what the Recorder reads from Playback's `PlaybackStatus` by reflection (`DrivesRun`,
  `ReplayedStartTime`, `ReplayedTape`, `HandedOff`) is only ever added to, since a player may update one mod first.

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

**Where:** GitHub releases on jacobmetrick/cairn, with a JSON file that maps each game line to its tag, files, hashes and
**what its Playback reads**: the format major version and the capabilities it knows. A frozen Playback has a frozen
reader, which refuses another major version or an unknown must-understand capability. So a tool that rewrites a tape
never raises it beyond what its line's frozen Playback reads, or keeps the original beside it.

**The Workshop can't serve a frozen line**, since its item's `min_game_version` has moved on. A player who restores the
old game puts the frozen release in the game's `mods` folder and **must disable the Workshop copy** on the Mods screen, or
unsubscribe. Otherwise neither loads: with the same mod in both places the game first keeps the higher *mod* version,
which is the Workshop's, and only then refuses it for the game version. (Read in the decompiled `ModManager`, the same
on v0.111.1 and v0.115.0; not tried.) Back on a current game, the player has to switch the Workshop copy on again. A runner can start the game without Steam, which skips Workshop mods.

How a runner gets an old game build is outside this design.

### 4.9 Workshop

One item per mod, built for the whole window, `min_game_version` set to its oldest line, and the description listing
the supported game versions. No `minBranch`/`maxBranch`. The "one build per game version" item in
`../WORKSHOP-READINESS.md` changes to this.

**When a branch moves to a new line, its players' tapes stop replaying** in their updated game: `public` going from v0.111
to v0.115 does this to every tape recorded there. Playback already says why ("Recorded on game v0.111.1; this game is
v0.115.0."). The Workshop description should say it beforehand.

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

**It is a closer call than it first looked.** Per-version builds keep the compiler's checks, have none of section 4.3's
rules about missing types, and ship exactly what was tested on each line. The single DLL wins on what players and the
future runner need: one item on every branch, one Playback for several lines, fixes everywhere. Its price is the binding
check and those rules. Both work behind the same layer, so the choice can still change, and section 7 says when.

The fallback's open point is Steam serving a different build per branch. The game does read an item's branch ranges, but
only to show an error: it loads the mod anyway (`CheckSteamBranchSupport`). Whether Steam itself then delivers the right
build is untested. Frozen-only builds are kept as the way a line leaves the window, not as the main mechanism.

## 6. Costs and risks

- **Size:** Spire Mentor's whole cross-version layer is about 540 lines (`SimGameApi.cs`, `SimBlitzShop.cs`) for four
  builds in a 44,000-line mod. Playback reaches further into the run flow; for v0.111 to v0.115, expect about 1,000 to
  2,000 lines in the layers, a guess.
- **Thin evidence:** the .NET behaviour was tested outside the game. No single-DLL Cairn has been loaded in two game
  versions yet.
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
   1. a version gate shared by both mods, on today's builds (before the first upload). **Done 2026-12-18**;
   2. the layer, the binding check and one DLL for v0.114 and v0.115, against the tapes that exist. **Built 2026-12-18**; the decision is below;
   3. then v0.111, if `public` is still on it: its calls, its corpus, its run-flow waits.
      **Built 2026-12-18**, after Mega Crit approved the private upload of step 2's builds: section 9.

**After step 2, go to per-version builds behind the same layer if any of these holds:**
- the single DLL fails to load or patch in the real v0.114 or v0.115 game, in a way the binding check can't be made to
  report;
- the binding check misses one of its five seeded faults, or reports faults on the game a DLL was built for;
- Mega Crit rejects an upload for rule R5 because of `PlainModFiles`, and leaving it out is accepted. The private upload
  and its `ModUploader status` must be done by the end of step 2.

If it is close, first try Steam's per-branch versions on a private item, so the choice is between two things that work.

## 8. What the reviews changed

The first review's .NET claims were tested with a small library built with and without a type
and a member, on .NET 9.0.23 with the game's own Harmony (2026-12-18).

| Review point | Result | Here |
|---|---|---|
| Shipping `PlainModFiles` is a new R5 risk of the single DLL | Not so: today's v0.115 DLLs contain it | 4.9 |
| A missing type breaks a method even in an untaken branch | Confirmed, and for a missing **member** too; a separate method is safe | principle 4, 4.3 |
| `Prepare()` never runs when a patch class names a missing type | Half: true for `typeof(Missing)` in the attribute. A missing type only in the `Postfix` signature was skipped cleanly | 4.3 |
| Ban typed references to optional types altogether | Not taken: isolated typed classes loaded fine on the older library, and the compiler still checks them | 4.3 |
| `CreateDelegate` can't bind an instance method to `object` | Confirmed: the first version's sketch would have thrown | 4.3 |
| A `(major, minor)` value instead of an enum | Taken | principle 5 |
| The Recorder has no version gate and no `PatchEach` | The gate: confirmed. `PatchEach` would be wrong for it | 4.2 |
| The game mode is run params key 3, not header key 3 | Confirmed, corrected here and in the research note | 4.6 |
| Set the custom-run key on v0.111 so readers need no special case | Taken, but readers still must map mode 3 | 4.6 |
| Adding v0.111 after the layer is proven is low-risk | Not so | 6 |

The second review (2026-12-18), checked against the real DLLs and the decompiled game:

| Review point | Result | Here |
|---|---|---|
| `async`, `yield`, tuples and enumerators over a missing class break `GetTypes()` | Confirmed (`yield` not retested), and in our own code: one Playback type, on v0.111.1 | 4.3 |
| RefCheck should walk every compiler-made type and generic argument | Same aim, simpler means: .NET loads and compiles the DLL itself | 4.5 |
| Which copy wins, Workshop or local | Left open by the review; read in the game's loader | 4.8 |
| State in the JSON index what each frozen Playback reads | Taken, with the rule for tools | 4.8 |
| Criteria for going back to per-version builds | Taken, without the 700-line limit: the seeded faults decide, not the size | 7 |
| Layer classes are never Godot nodes; `PlaybackStatus` only grows | Taken | 4.3, 4.6 |

The third review (2026-12-18) found nothing that changes section 7 and calls it ready for the user to decide:

| Review point | Result | Here |
|---|---|---|
| Compiling misses every access change and all generic code | Taken: part 3 covers both | 4.5 |
| It can't see Harmony binding faults | True, so Harmony now applies the patches in the check; tried on the real DLLs | 4.5 |
| One process per game build; don't assume the Windows folder name | Taken. Not yet tried on Linux | 4.5 |
| Don't compile the source against older games to find private members | Agreed | 4.5 |
| Disabling the Workshop copy is the best option; it must be switched on again later | Taken | 4.8 |
| Finish the private upload check by the end of step 2 | Taken | 7 |

## 9. What v0.111 took (2026-12-18)

- **Code:** 16 Recorder and 58 Playback faults of the binding check became 12 facts and 16 small files in the `Game/` folders.
  About a third needed no fact: one call works on every version (a private method by its name, a field, a node's path).
- **Run-flow waits,** the part called risky: `IsChangingRooms` is worked out by watching the three methods newer games set
  their flag in (`RoomFlow.cs`), and a running purchase by its task (`ShopPurchases.cs`). `Proceed` and the card selector have a
  v0.111 call each.
- **Patch classes** marked with a fact are left out before Harmony sees them (`GamePatches`): `Prepare()` comes too late for one
  whose attribute names a missing type.
- **A new kind of fault the check lacked: renumbered enums.** Values are compiled in as numbers; `GameMode` 3 is Custom on
  v0.111 and Dread since. The check compares every game enum the mods name (part 7).
- **Not on v0.111:** a teammate's map pings (the game raises no event).
- **Lord's Parasol in co-op** takes a shop for nothing, but its owner's v0.111 game tells the others the full price; the next room
  entry puts their gold right. Replays do the same. Watched as that owner from a teammate's tape, one line still reports the
  gold the teammate's game had wrong (no checksum differs).
- **Tested 2026-12-18:** 25 single-player and 8 co-op scripts of sts2-envs (every card and potion, nearly every event, fight and relic)
  recorded on v0.111.1 and replayed from every seat; a Back at every decision on 12; six overlay scripts; all v0.115 tapes again.
  Back fails only where a console `fight` starts an act before any map move, which no run played on the map has.
  Not played there: a run by hand, Steam co-op, the overlay in a window.

## 10. References

- `../research/PUBLIC-BRANCH-V0111.md`: what breaks on v0.111.1, by group and size.
- cairn-old-spgn `engine/spire-mentor-mod/`: `SimGameApi.cs` (drifted members by name, with a table of what changed per
  build), `SimBlitzShop.cs` (a type older builds lack), `SimGameVersion.cs` (the running build, hotfixes),
  `GameVersionFormat.cs`, `tests/compile/RefCheck/` and `tests/compile/build_mod.sh` (the binding check).
- cairn-old-spgn `engine/sts2-rs/crates/sts2-core/src/game_version.rs`: the game version as an ordered value carried
  through the run; the oldest build's output never changes.
- cairn-old-spgn `playback/src/CairnPlayback/GameBuild.cs`: the old world's v0.111 calls (shop, map vote, treasure).
