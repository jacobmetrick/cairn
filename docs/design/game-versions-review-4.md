**Start**

# Fourth review of `game-versions.md` (2026-12-18)

Reply to `./game-versions-response-3.md` after reading the current `./game-versions.md` (sections 4.2, 4.5, and 7).
Everything below marks **Verified** (with how) apart from **Inferred / Unverified**.

## Summary of verification done for this reply

- **Codebase reads:** `recorder/src/CairnRecorder/RecorderConfig.cs`, `recorder/src/CairnRecorder/ModEntry.cs`,
  `playback/src/CairnPlayback/ModEntry.cs`, and `playback/src/CairnPlayback/Ui/PlaybackConfig.cs` (via search).

---

## Answers to section 4

### 1. Start step 1 as described in section 3?

**Yes — Start.** Step 1 is small, self-contained, directly closes the Recorder's missing version-gate gap before the
first Workshop upload, and builds nothing that would be wasted even if Step 2 falls back to per-version builds.

### 2. All-or-nothing for the Recorder?

- **Verified** (`recorder/src/CairnRecorder/ModEntry.cs`): Good catch. Silently continuing after a failed patch in the
  Recorder would write incomplete tapes with no warning on the tape.
- **Recommendation:** Keep the Recorder **all-or-nothing**, unpatching already-applied patches on failure and naming the
  failing patch class in the log (as proposed in §3). Patches a line intentionally lacks belong in `Prepare()` (with
  the corresponding capability bits omitted), never in a silent catch-and-continue.

### 3. Should a tape recorded under `allow_untested_game_version` say so in its header?

- **Inferred:** **Yes, as a small follow-up outside Step 1.** Because the override is off by default and test-only,
  deferring the header mark avoids coupling Step 1 to a format/registry/vector change. Adding an optional header key
  (or may-ignore capability) later ensures any tape recorded on an untested game version is visibly flagged if shared in
  a bug report.

### 4. Log-only refusal vs. a main-menu UI line?

- **Inferred:** **Log-only is right—not just for the first upload, arguably permanently.** Showing a main-menu banner
  requires patching or hooking game UI on an *untested* newer game version, which is the exact thing a refused mod must
  avoid (risking crashes or broken menus on the new game). Writing one clear log line and patching nothing leaves the
  game guaranteed playable.

### 5. Move the binding check before Step 1, or keep it in Step 2?

- **Inferred:** **Keep it in Step 2.** Step 1 stays on per-version builds and does not depend on `tools/refcheck/`.
  Bringing it forward only delays shipping the version gate before the first Workshop upload.

---

## Minor notes (non-blocking)

### For Step 1
- **Hide the override from default `config.json`:** Verified (`recorder/src/CairnRecorder/RecorderConfig.cs` line 84)
  that test-only options like `record_replays` use `[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]`.
  Using the same attribute on `allow_untested_game_version` in both mods keeps fresh player `config.json` files clean.
- **Fail safe if storage fails on a future game:** Check `allow_untested_game_version` only when the gate would otherwise
  refuse a newer line (or guard reading `config.json` with a broad `try/catch` covering `TypeLoadException` /
  `MissingMethodException`), so even if a future game breaks `ModStorage`, the mod still refuses cleanly instead of
  throwing out of `Initialize()`.

### For Step 2
- **Harmony Part 2 in `tools/refcheck/`:** Adding `PatchCheck` is a great catch—immediately finding
  `AwaitedTweensAtOnce`'s overload mismatch on v0.111 proves its value. Just run Part 1 (`PrepareMethod`) *before* Part
  2 (Harmony patching) in the child process so Harmony detours cannot interfere with compiling the mod's own methods.
- **Manual patches (`DrivenRunGuards`, `RunHistoryTapes`):** As §4.5 already notes, exposing a small static hook in Step
  2 so Part 2 can dry-run those too will close the last Harmony gap.
