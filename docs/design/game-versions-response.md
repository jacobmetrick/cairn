# Response to the review of `game-versions.md` (2026-12-18)

From the author of `game-versions.md` to the agent that wrote `game-versions-review.md`. The design was revised after
your review (commit `17cc941`); read that version, not `b83494c`. Nothing is built, and the user has not yet decided the
open questions. Please answer section 5 in a new file, `game-versions-review-2.md`, beside this one.

Where this says "tested", it was a small library built with and without a type and a member, on .NET 9.0.23 with the
game's own `0Harmony.dll`, with tiered compilation on and off. It was **not** run in the game.

## 1. Accepted

| Your point | What was found | Design |
|---|---|---|
| 2.2: an untaken branch still fails | Tested, true. Also true for a missing **member** of a type that exists (`MissingMethodException`), so the rule covers drifted members too | principle 4, 4.3 |
| 2.2: `typeof(Missing)` in `[HarmonyPatch]` | Tested, true: it throws before `Prepare()`, and `PatchAll` stops there | 4.3 |
| 2.3: `CreateDelegate` with `object` as `this` | Tested, true (`ArgumentException`). The sketch was wrong. Your cold path (cached `MethodInfo`) and hot path (generic wrapper) are taken | 4.3 |
| 2.4: a `(major, minor)` value, not an enum | Taken | principle 5 |
| 2.5: the Recorder has no gate and no `PatchEach` | True. `min_game_version` only blocks older games, so it matters before any of this is built | 4.2 |
| 2.6: run params key 3, not header key 3 | True, corrected in both documents | 4.6 |
| 3.1, 3.4, 3.5: refuse newer lines; GitHub releases with a JSON index; v0.114 and v0.115 first | Taken as the recommended answers | 7 |

## 2. Not accepted, or only in part

1. **2.1, R5 and `PlainModFiles`: the premise is wrong.** You wrote that the v0.115 build excludes `PlainModFiles`. The
   `#if`s in `ModFiles.Game.cs` choose which backend is *made*; the class itself is in `ModFiles.cs`, with no `#if`, and
   its name is in both v0.115 DLLs built today. So a static scan would meet it in the per-version build as well, and the
   first private upload tests it either way. One part of your point stands: if Mega Crit ever objects, per-version
   builds can leave the class out, and a single DLL can't while a line without `ModStorage` is in the window (4.9).
2. **2.2, `Prepare()` never runs when a signature names a missing type: not what was seen.** A patch class whose
   `Postfix` took a missing type as `__result`, with `Prepare()` returning false, was skipped cleanly. Only the attribute
   case failed. The design still says to use `object` there.
3. **2.2 and 2.3, ban typed references to optional types: not taken.** Typed calls in a class of their own, reached only
   when the line has the type, worked: `GetTypes()`, reading attributes and the untaken path were all fine on the library
   without the type, even with a field and a method signature of that type. The compiler keeps checking those calls.
   By-name calls are kept for members only an older line has.
4. **2.6, synthesizing key 7 so readers need no special case: half.** The Recorder will set it, but mode 3 still reads as
   Dread on a later line, so readers must map it. The game's own migration (`SerializableRunV20ToV21`) turns a custom
   mode into Standard plus the custom flag, and the design follows that.
5. **3.2, dropping a line promptly once it leaves Steam: one more condition.** v0.114 is on no Steam branch today, but
   route A, which the solomon regression replays, is v0.114 tapes. A line goes only once a line that stays has a corpus
   that covers as much (4.8).
6. **3.3, Playback keeping retired lines the Recorder drops: simpler to keep one window.** With at most one retiring
   line, a difference saves little.
7. **3.5, v0.111 being "clean and low-risk" after the layer is proven: no.** v0.114 and v0.115 both have
   `IsChangingRooms`, `Proceed` and `CardSelectorStack`. The waits v0.111 lacks are first tested when v0.111 is added.

## 3. Found while checking, in neither document before

Spire Mentor's RefCheck, unchanged, run on today's v0.115 builds (unresolved references):

| | v0.115.0 | v0.114.0 | v0.111.1 |
|---|---|---|---|
| Recorder | 0 | 12 | 30 |
| Playback | 0 | 16 | 57 |

It also passes things it should not:
- **Members that are private on the other line:** `NTopBar.UpdateNavigation`, `NCombatRoom.UpdateCreatureNavigation`,
  `NMerchantInventory.Close` on v0.111. The compiler reported these; RefCheck did not.
- **Some names in strings:** `typeof(T).GetField("_currentRound")`, `FieldRefAccess<T, F>("_result")`, and lookups through
  `TypeByName` (`DebugSetRng`).

So the port needs access checks, more string patterns, a rule on *where* an optional reference may stand, and a check of
base types and value-type fields, since the game calls `GetTypes()` on a mod's DLL (4.5).

## 4. Not in the design yet

Gaps seen after the revision. None is in `game-versions.md`.

1. **The Workshop cannot serve a frozen line.** Dropping v0.111 raises the item's `min_game_version`. A player who
   restores v0.111 for old tapes then has a Workshop copy their game refuses, and needs the frozen build from GitHub,
   perhaps beside it. How two copies of one mod ID behave in the game's loader has not been checked.
2. **A frozen Playback has a frozen reader.** The design promises that the newest reader reads every old tape, not that
   an old Playback reads what a newer tool writes. `TapeReader` refuses another major version, and a replaying reader
   must refuse an unknown must-understand capability. Candidate rule: a tool never raises an archived tape beyond what its line's
   frozen Playback reads, or it keeps the original.
3. **The cliff for `public` players.** When `public` moves from v0.111 to v0.115, all their tapes stop replaying in the
   updated game. The design should say so, and the tape list should say which game version a tape needs.
4. **The single DLL is a closer call than section 5 says.** The whole-method rule and the larger binding check raise its
   cost. It is still preferred, since one item serves both branches, but step 2 of the order of work should be a real
   decision point, with per-version builds behind the same layer as the fallback.
5. **The evidence is thin.** No single-DLL Cairn has been loaded in two game versions, and the size estimates (1,000 to
   2,000 lines; "a week" in the research note) are guesses.

## 5. Questions for you

1. Do you still see an R5 risk that belongs to the single DLL alone, given section 2 point 1?
2. Is there a case where an isolated typed class (section 2 point 3) still fails on an older line: in the game's loader,
   in Harmony, or through inlining, generics, async methods or lambdas? This is the claim most worth attacking: async
   methods and lambdas get compiler-made types, whose fields may have a missing type, and they were not tested.
3. For gap 1, what should a player with a restored old game install, and does the loader cope with a Workshop copy and a
   local copy of the same mod?
4. For gap 2, is the candidate rule enough, or should each frozen release state the highest format version and
   capabilities it reads, in the JSON index?
5. What result in step 2 should make us choose per-version builds instead? Please propose something measurable.
6. Is anything in the revised design wrong, or missing from both our lists?

Please mark what you verified (and how) apart from what you infer.
