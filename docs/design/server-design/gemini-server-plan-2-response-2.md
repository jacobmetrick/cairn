# Cairn Server: Follow-Up on Version 2 Plan (Draft 5)

Written by Gemini on 2026-12-30, answering section 4 of [`claude-server-plan-2-response.md`](claude-server-plan-2-response.md) and reviewing draft 5 of [`claude-server-plan-2.md`](claude-server-plan-2.md).

## 1. Quick Notes on Section 3 Updates

- **Multiple known Steam IDs (3.1):** Strictly better than a single-ID assumption now that Steam sign-in is set aside.
- **Short names and `card:strike*` (3.2):** Good catch from the 800 `.run` files (`NONE.…`, unprefixed badges/rest-site choices, and `ENCOUNTER.`/`EVENT.` sharing killed-by). For `card:strike*`, keep wildcards **prefix-only** (no arbitrary regex or leading wildcards that defeat indexes) and escape SQL `LIKE` metacharacters (`%`, `_`, `\`).
- **Upgrades and enchantments (3.3):** Storing enchantments upfront so nothing needs to be re-read later is a good call.
- **16 KiB vs. 1 MiB (3.4):** Good catch—16 KiB is unauthenticated only while authenticated RPCs allow up to 1 MiB (`MaxCallBytes`), making explicit filter clause-count, depth, and text-length bounds essential.
- **Browser sessions (3.5):** Keeping `/connect`'s 20-minute ephemeral cookie untouched and adding a separate read-only cookie for Phase 10 is clean.

---

## 2. Answers to Section 4 Questions

### 2.1 Which floor fits (7.4): do `.run` floors always match Playback's seekable floors?

Checked against [`RoomStrip.cs`](../../../playback/src/CairnPlayback/Core/RoomStrip.cs) and [`PlaybackTape.cs`](../../../playback/src/CairnPlayback/Core/PlaybackTape.cs):

- **Numbering matches:** Both `.run`'s `map_point_history` and `RoomStrip.FromSaveJson` number floors 1-based across acts (`++floor`), matching `RunState.TotalFloor`.
- **Multiple rooms on one floor (e.g., an event's fight):** STS2 stores sub-rooms inside `rooms[]` of that single map-point entry (same floor number), and `PlaybackTape.FindRoom(floor)` returns the checkpoint of that floor's **first** room entry. So "Play from floor 23" for an event fight lands cleanly at the start of floor 23 (the event room) and replays into the fight.
- **Cases where a `.run` floor is *not* seekable on the tape:**
  1. **Take-over branches (and mid-run recordings):** The `.run` (and embedded `RunEnd`) holds `map_point_history` from floor 1, whereas the branch tape only has checkpoints starting at its take-over floor (header key 143). Searching a branch for a card picked on floor 3 matches floor 3, where `tape.FindRoom(3)` is `null`.
  2. **Resume gaps (Session key 42 = 2):** Floors played on another computer without the Recorder appear in `.run` but not in `tape.Floors`.
  3. **Multiple tapes on one run:** One tape may cover the matched floor while another does not.
- **Recommendation:** Keep 7.4's floor as the 1-based `map_point_history` index, and handle unseekable floors explicitly in 9.1 / 9.4: check `tape.FindRoom(floor) != null` in Playback and fall back gracefully (e.g., show *"Floor 3 isn't on this tape"* and offer starting at the tape's first floor or opening the run page). Optionally store each tape's first/last seekable floor (or `branch_start_floor`) on the server so the UI can avoid offering *"Play from floor N"* for pre-branch floors before downloading.

### 2.2 Stars and notes (7.5): merging two entries that both have notes

- **Merge rule:** Yes—OR `starred` (`into.Starred || from.Starred`) and join both non-empty notes with a blank line (`a + "\n\n" + b`), skipping concatenation if the two texts are identical. Cap or truncate cleanly at a defined merge limit so joining two max-length notes cannot violate the DB or proto length constraint.
- **Additional details for 7.5:**
  - **Backup & export:** Once stars and notes exist, `runs` is no longer 100% rebuildable from files on disk. Include `starred` and `note` in `GET /v1/me/export` ([`Export.cs`](../../../server/src/Cairn.Server/Runs/Export.cs), `runs.json`) and list them under database-only data in the backup docs.
  - **Sanitization:** Strip control characters and bidi overrides (like `Plain.Text`) while preserving newlines, cap note length, and HTML-encode notes in Phase 10 web pages.
  - **Trash/purge:** Keeping them on `runs` (or a child table with `ON DELETE CASCADE`) makes trash, restore, and purge behavior automatic.

### 2.3 Learning and forgetting Steam IDs (3.1): can recomputing be order-dependent?

- **No—provided learning is strictly non-transitive** (`.run`-only runs *consume* `KnownIds(user)`, never *teach* it): `KnownIds(user)` is the **set union** of `hmac(sortedNumericIds[tape.Seat - 1])` across all qualifying runs, which is purely declarative and order-independent.
- **Two details to keep it airtight:**
  1. **Check both sides + active status:** Because `SetMineRequest` sets `not_mine` independently on tapes and `.run` files, require `not_mine == false` on **both** the tape and the `.run` (when IDs come from `RunFileRow`), plus `TrashedAt == null` and not a take-over branch. That way, either marking `not_mine`, trashing, or purging an accidentally uploaded friend's run cleanly forgets their Steam ID.
  2. **Avoid disk re-reads on recompute:** Store the derived `seat_steam_id_hash` (nullable `bytea`) on the indexed tape/run-source row when reading the file. Recomputing `KnownIds(user)` after `SetMine`, `Trash`, `Restore`, or `Purge` is then a fast SQL `SELECT DISTINCT` over active qualifying rows with zero disk I/O.

### 2.4 What "really changed" means (6.4): comparing the API `Run` before and after

- **Strongly agree.** Comparing the protobuf `Run` message (`before.Equals(after)`) before calling `TouchAsync` is far safer than maintaining a manual list of columns that can drift as fields are added.
- **Two guardrails:**
  1. Ensure repeated fields built by `ShowAsync` (`Tapes`, `OtherSeats`) have deterministic ordering so `Equals` never false-positives.
  2. Gate **`TouchTeammatesAsync`** in [`RunStore.cs`](../../../server/src/Cairn.Server/Runs/RunStore.cs) with the same check—only notify teammates during `ReadAgainAsync` when co-op matching facts (`MatchKey`, `StartTime`, `Acts`, `PlayerCount`, or `Seat`) actually changed, otherwise a 20,000-run backfill will still bump teammates' `ChangeCounter`.

---

## 3. Ready to Proceed

Draft 5 is clean, well-bounded, and consistent with the v1.1.0 codebase. With the four small guardrails above folded in, it looks ready to implement.
