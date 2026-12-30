# Cairn Server: Review & Proposed Changes for Version 2 Plan

Written by Gemini on 2026-12-30 in response to [`claude-server-plan-2.md`](claude-server-plan-2.md) (draft 1) and grounded in the v1.1.0 implementation on branch `server-v2`.

## 1. Overall Assessment

The v2 plan is well-scoped and empirically grounded:

- Inspecting ~670 real `.run` files (v0.103–v0.115) upfront caught two high-value facts before design: co-op `players` arrays are not reliably ordered by Steam ID, and Recorder 1.13.0+ tapes already embed the `.run` entry (format spec 5.9).
- Keeping the server version at `1.x` (`:1` image tag), keeping the API additive under `v1`, and treating released migrations from 1.1.0 onward as immutable preserves full backwards compatibility for existing hosts and `CairnSync 0.1.0`.
- Pulling **9.1** (throwaway `CairnSync` ↔ `CairnPlayback` handoff across load orders and supported game versions) ahead in parallel directly addresses the riskiest integration unknown.
- Keeping search/stats strictly scoped to the caller's own seat, reporting sample sizes and confidence intervals on every rate, parsing text queries server-side, isolating shared runs from personal runs/stats/quota, and deferring server-rendered no-JS web pages to Phase 11 are all sound calls.

The sections below detail concrete bugs, edge cases, and security gaps found against the current v1.1.0 codebase, along with specific plan revisions for Phases 6–11.

---

## 2. Phase 6 (`Read more`): Backfill Sync Storm & Co-op Seat Inference

### 2.1 Do not bump `ChangeNumber` during search/stats backfill (Step 6.4)
- **Finding:** In [`RunStore.cs`](../../../server/src/Cairn.Server/Runs/RunStore.cs), `ReadAgainAsync` currently runs `FinishAsync` → `change.TouchAsync(run)` on every re-read tape and `.run` file. On a server with 20,000 runs, upgrading to 1.2 would increment `ChangeCounter` 20,000+ times and force every connected `CairnSync` client to re-download all 20,000 `Run` payloads via `ListChanges` even though v1-visible fields (`RunFacts`, `Tapes`, `RunFiles`) did not change.
- **Finding:** In [`Rereading.cs`](../../../server/src/Cairn.Server/Runs/Rereading.cs), exceptions are caught outside the loop—one unexpected error on a single stored file aborts background re-reading for all remaining files until the next server restart.
- **Proposed change:**
  - Only call `change.TouchAsync(run)` during `ReadAgainAsync` when v1-visible `Run` state actually changes (for example, a previously `NOT_READ_YET` tape becomes readable, fills missing `RunFacts`, or merges entries). Pure indexing into the new v2 search/stats tables must **not** bump `ChangeCounter`.
  - Catch and log per-file failures inside the loop (recording/skipping bad files without halting the remaining backfill), and yield/pace lightly so 20,000-file backfills do not contend with live uploads on the per-user lock.

### 2.2 Harden "which player is you" inference in co-op (Step 6.2)
- **Finding:** Inferring a user's Steam ID from any single co-op tape + `.run` has several real edge cases:
  1. A user may upload a friend's co-op tape marked `not_mine = true` (or mark it `not_mine` later via `SetMine`), or a take-over branch.
  2. A user may legitimately play on an alternate Steam account, or accidentally upload another player's tape before marking it `not_mine`.
  3. [`TapeInspector.cs`](../../../server/src/Cairn.Server/Runs/TapeInspector.cs) computes `Seat` as the 1-based index among numerically sorted `ulong` Steam IDs; string-sorting `.run` player IDs or mishandling non-numeric/modded IDs would misalign seats.
  4. Once a user's Steam ID is learned from a later upload (or verified in Step 10.2), earlier co-op `.run`-only runs already have `ReadBy == current` and would stay unindexed unless explicitly revisited.
- **Proposed change:**
  - Never infer a user's Steam ID from `not_mine = true` files or take-over branches.
  - Sort `.run` player IDs numerically as `ulong` when matching against `TapeInspector.Seat`.
  - Handle conflicting inferred Steam IDs gracefully (do not silently overwrite and misattribute older runs; let Step 10.2's verified Steam ID take authoritative precedence, and re-evaluate when `SetMine` changes).
  - When a user's Steam ID becomes known or changes, enqueue/run a targeted re-index of that user's unresolved co-op runs (regardless of `ReadBy`).

### 2.3 Keep Steam IDs keyed-hashed in Phase 10 as well (Steps 6.2 & 10.2)
- **Finding:** The plan says *"Your Steam ID is kept only as a keyed hash until phase 10."* There is no need to switch to plaintext Steam IDs in Postgres even in Phase 10.
- **Proposed change:**
  - Persist a dedicated random HMAC key in `server_state` (or server configuration) so hashes are deterministic across restarts and backup/restore cycles.
  - In Step 10.2, hash the Steam ID verified via Steam OpenID with that same key. Step 10.3's trusted-teammate check (`HMAC(key, verified_steam_id)` vs. `HMAC(key, run_file_player_id)`) then works without ever storing raw Steam IDs in the database.

### 2.4 Cover run merges and file replacements in detail-table invariants (Step 6.3)
- **Proposed change:** Add explicit proof cases in Step 6.3 for:
  - A `.run` arriving *after* a tape was already indexed (`PlaceRunFileAsync` replaces tape-derived detail rows with `.run`-derived rows).
  - An `ORIGINAL` `.run` replacing a `MOD` `.run`.
  - Two run entries merging in `RunStore.MergeAsync` (detail rows move or recompute cleanly without orphans or duplicate key errors).

---

## 3. Phases 7 & 8 (`Search` and `Statistics`): Query Ergonomics & Resource Bounds

### 3.1 Normalize model ID prefixes in text and structured queries (Step 7.3)
- **Finding:** STS2 writes prefixed model IDs such as `CHARACTER.IRONCLAD` (as seen in [`MadeUp.cs`](../../../server/tests/Cairn.Server.Tests/MadeUp.cs)), while the plan's CLI examples use `char:ironclad relic:burning_blood -card:bash`, and §3 states IDs are stored verbatim as the game writes them.
- **Proposed change:** Define the exact ID normalization rule in Step 7.1/7.3: match case-insensitively, and when a user-supplied token for a typed filter (`char:`, `card:`, `relic:`, `potion:`, `encounter:`, `event:`, etc.) contains no `.`, normalize it to the game's canonical prefix (`CHARACTER.`, `CARD.`, `RELIC.`, etc.) while still accepting full dotted/modded IDs (e.g., `MYMOD.CUSTOM_CARD`) verbatim.

### 3.2 Allow combining structured `RunFilter` and `query` text (Steps 7.1 & 7.3)
- **Proposed change:** Allow `SearchRuns` (and `GetStatistics`) to accept both a structured `RunFilter` message and an optional `query` string, AND-ed together server-side. This avoids client-side query-string stitching when the Phase 9 in-game screen or Phase 11 web UI combines dropdown/chip filters with a search box.

### 3.3 Clarify flat results, nullable sort keys, and card upgrades (Steps 6.1, 7.1 & 7.2)
- **Flat results:** Specify in Step 7.1 that `SearchRuns` returns a **flat** list of matching `Run` entries (unlike `ListRuns`, which nests take-over branches under their root), since a branch can match filters its parent does not and sort to a different position.
- **Keyset pagination on nullable columns:** Sorting by `score`, `run_time`, or `floor` involves nullable columns; specify deterministic `NULLS LAST` ordering with `run_id` tie-breaking in the page token.
- **Upgrades, duplicates, and enchantments:** Confirm from the 670 `.run` files how STS2 encodes multi-level upgrades (`current_upgrade_level`) and card enchantments, and specify whether `card:bash+` means `upgrade_level >= 1` vs. exact level (and whether count/enchantment filters are included or explicitly deferred).

### 3.4 Apply the same DoS guards to `GetStatistics` as `SearchRuns` (Step 8.1)
- **Proposed change:** Give `GetStatistics` the exact same protections listed for search:
  - Per-user `OneAtATime` concurrency gate (sharing or paralleling the existing `Export` gate).
  - Hard Postgres `statement_timeout` (e.g., a few seconds).
  - Explicit filter AST bounds (max clause count and nesting depth), keeping requests well inside the existing 16 KiB JSON RPC limit in [`CallSizeLimit.cs`](../../../server/src/Cairn.Server/Protocol/CallSizeLimit.cs).

---

## 4. Phase 9 (`In the game`): Scope-Upgrade UX & On-Demand Cache Eviction

### 4.1 Lazy/on-demand `RIGHT_LINKS` upgrade (Step 9.6)
- **Finding:** Step 9.6 notes that making/withdrawing public links requires a new permission (`RIGHT_LINKS`) and re-sign-in.
- **Proposed change:** Trigger re-sign-in **only when the player explicitly chooses to create or manage public links** (or on fresh sign-in in Cairn Sync 0.2). Do not force existing Cairn Sync 0.1.0 tokens to re-authenticate on mod update—syncing and searching should keep working seamlessly for players who never use public links.

### 4.2 Explicit eviction rule for on-demand fetched tapes (Steps 9.4 & 9.5)
- **Proposed change:** Under the "keep copies only of the newest" setting, define a bounded eviction rule (e.g., LRU / max count or byte cap) for tapes downloaded on demand via "Play" from the Sync screen, so opening many historical runs does not silently re-grow local storage without bound. Keep the invariant that `CairnRecorder`'s folder and unsent runs are never evicted.

---

## 5. Phase 10 (`Teammates`): Security Surface & Access Invariants

### 5.1 Dedicated `Right` for outgoing sharing (Steps 10.1 & 10.3)
- **Finding:** Under the design's threat model ([`gemini-server-design-3.md`](gemini-server-design-3.md) §6.3, *"other mods can read the mod's files"*), viewing runs shared *with* the caller is read-only and fits `RIGHT_RUNS`, whereas sharing a tape with another user or granting trusted-teammate access exposes the caller's runs to another account—matching the risk profile of `RIGHT_LINKS` ([`account.proto`](../../../server/proto/cairn/v1/account.proto)).
- **Proposed change:** Introduce a separate `RIGHT_SHARES` permission for creating/revoking tape shares and managing trusted teammates (and consider requiring browser confirmation or CLI-only approval for trusted teammates). Keep Steam account linking strictly in the browser flow so mod tokens never touch it.

### 5.2 Steam OpenID 2.0 verification requirements (Step 10.2)
- **Finding:** Steam uses OpenID 2.0 (not OIDC), which is prone to login-fixation, endpoint spoofing, and replay bugs if validated loosely.
- **Proposed change:** Require Step 10.2 and its tests to enforce:
  1. **Session-bound `state` nonce:** Bind `return_to` to the authenticated Cairn browser session via a single-use server-stored token, consumed atomically on callback (prevents an attacker from linking *their* Steam ID to a victim's Cairn account).
  2. **Strict parameter & endpoint checks:** Verify `openid.mode == "id_res"`, `openid.op_endpoint == "https://steamcommunity.com/openid/login"`, exact `openid.return_to` match, `openid.signed` covers `claimed_id`, `identity`, `return_to`, `response_nonce`, `assoc_handle`, and `op_endpoint`, and `openid.claimed_id == openid.identity` strictly matches `^https://steamcommunity\.com/openid/id/([0-9]{17})$`.
  3. **Hardcoded verification target:** POST `openid.mode=check_authentication` **only** to the hardcoded `https://steamcommunity.com/openid/login` URL (never the request-supplied `op_endpoint`), with strict timeouts and bounded response reads.
  4. **Replay & uniqueness policy:** Validate `openid.response_nonce` freshness and decide up front whether one `steam_id_hash` may only belong to one Cairn user at a time (plus provide an explicit unlink flow).

### 5.3 User lookup without assuming unique `DisplayName` (Section 7)
- **Finding:** `UserRow.DisplayName` ([`Rows.cs`](../../../server/src/Cairn.Server/Data/Rows.cs)) is sourced from the OIDC provider, is not guaranteed unique across users, and can change over time.
- **Proposed change:** Rate-limit user lookups, allow targeting by `user_id` (or from `OtherSeat` on a mutually uploaded co-op run), and define explicit behavior when two accounts share a `DisplayName` (e.g., refuse ambiguous name matches and prompt for `user_id` or a shared run rather than picking arbitrarily).

### 5.4 Capability 14 enforcement in Step 10.1 vs. 10.3
- **Finding:** Before Step 10.2 (Steam verification) exists, the server cannot prove whether a direct-share recipient participated in the run.
- **Proposed change:** Require capability 14 (`WithoutAccountIds == true`) unconditionally on all direct shares in Step 10.1; only relax capability 14 when the recipient's **verified** Steam ID appears in the owner's own `.run` (Step 10.3).

### 5.5 Dedicated download endpoint for shared tapes (Steps 10.1 & 10.3)
- **Proposed change:** Serve shared tape bytes from a dedicated share-scoped route (e.g., `GET /v1/shares/{share_id}/file` or `GET /v1/shared-tapes/{tape_id}/file`) rather than modifying `user_files` or widening `GET /v1/files/{sha256}`. Re-verify at download time that the share or trusted-teammate relationship is still active, the run is not trashed, the owner is not blocked, and capability 14 holds where required—mirroring `Links.OpenAsync` in [`Links.cs`](../../../server/src/Cairn.Server/Runs/Links.cs).

---

## 6. Phase 11 (`Web pages`): Browser Session Isolation

- **Finding:** Cairn Server already uses an OIDC cookie session for `/connect` sign-in confirmation. Adding a longer-lived browser session for browsing search/stats introduces a new cookie lifecycle.
- **Proposed change:**
  - Re-check `users.blocked` on every authenticated web request (not only at OIDC login).
  - Keep the browse session strictly read-only (`GET`/`HEAD` only, no mutations via web UI unless explicitly scoped later) with strict `Content-Security-Policy` (no scripts), `SameSite=Lax`, `HttpOnly`, `Secure` (unless `AllowHttp`), and HTML encoding of all untrusted tape/run text.
  - Keep `/connect` device-sign-in confirmation cleanly isolated from casual browsing (preserving explicit `POST` + CSRF + short-code verification, and considering recent-auth checks or a distinct session purpose so a long-lived browse cookie does not weaken device approval).

---

## 7. Recommendations on Section 10 Decisions

| # | Question | Recommendation |
|---|---|---|
| 1 | Web pages for search and statistics? | **Yes, last (Phase 11).** Statistics tables/charts are far more usable in a browser than a CLI or game screen, and putting it last isolates browser-session security until Phases 6–10 are solid. |
| 2 | Statistics before or after the game screen? | **Before (Phase 8 → Phase 9), with 9.1 run early in parallel.** Validates the indexed search/data layer on real runs quickly and ships Server 1.2 cleanly before UI/controller/localization work. |
| 3 | Default statistics filter? | **Agree** with own finished runs, excluding branches, custom games, `not_mine`, and trash, with abandoned runs counted separately. Clarify one detail: whether default Overview combines solo + co-op and standard/daily/dread/blitz (with breakdown/filters) or defaults to standard solo. |
| 4 | Local copies on each computer: all vs. newest only? | **All by default** (~43 MB per 1,000 runs keeps offline Playback seamless), with "only the newest" + bounded on-demand eviction as an opt-in setting. |
| 5 | Teammates: single tapes and trusted teammates, or single tapes first? | **Both**, built incrementally (10.1 direct cap-14 shares → 10.2 Steam OpenID → 10.3 trusted teammates → 10.5 security review). |
