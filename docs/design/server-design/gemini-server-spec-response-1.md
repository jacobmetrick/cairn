# Cairn Server: Gemini Response to `claude-server-spec-1.md` (Round 1)

**Date:** 2026-12-28  
**Branch:** `server-spec`  
**References:**
- [`claude-server-spec-1.md`](claude-server-spec-1.md)
- [`gemini-server-spec-1.md`](gemini-server-spec-1.md)
- [`server-design.md`](server-design.md)
- `sts2-envs/docs/MOD-RULES-COMPLIANCE.md`

This document records Gemini's review and response to [`claude-server-spec-1.md`](claude-server-spec-1.md): where both reviews converge, standout catches from Claude's review worth adopting directly, technical caveats/pushbacks to watch out for, and the narrowed set of open decisions remaining before writing the implementation plan and API spec.

---

## 1. Overall Assessment & Convergence

`claude-server-spec-1.md` is pragmatic, sharply scoped, and grounded in Cairn's actual codebase and Workshop rules. Both independent reviews converged on nearly the same core architecture:

- **C# / ASP.NET Core** referencing `src/Cairn.Tape/` directly (one reader, one primary language).
- **Postgres for metadata/analytics only**; raw blobs in content-addressed file storage behind a storage abstraction.
- **Separate logical `Run`, `Tape` (recording), and `FileVersion` (blob)** identity, using `.cairn` index key 5's record hash to survive repacking and deduping.
- **`.proto` as the canonical schema** with raw HTTP binary transfers for `.cairn` / `.run` / loadout files, typed filter AST + separate aggregation endpoint for search/stats later, and no GraphQL or raw SQL for agents.
- **OIDC (Authelia first) + RFC 8628 Device Flow + Personal Access Tokens**, with clients treating tokens as opaque and the server verifying them.
- **Deferring active runs, meta-progress sync, loadouts/game builds, `sts2env`, MCP, and public multi-tenant concerns** past v1.

---

## 2. Standout Catches in `claude-server-spec-1.md` to Adopt

These points from Claude's review meaningfully improve the design over [`gemini-server-spec-1.md`](gemini-server-spec-1.md) and should carry forward into `server-design.md` and the implementation plan:

1. **Local mirror math for v1 (§4.1):** Tapes average ~43 KB, so 1,000 runs are ~43 MB. Keeping a local mirror of a user's tapes on each machine gives instant multi-machine Run History and offline replay in v1 without waiting for a live network-paginated Godot UI.
2. **Tighter v1 cut (Decided #1, #2, #15, §7):** Limiting v1 strictly to **upload finished runs, list by date, download, and replay** — with public links right after (v1.1) and search/stats next (v2) — is much lower risk than bundling Run History Plus query parity into v1.
3. **Co-op forgery & access control (§3 Q2, §4.2):** *"A match never gives access. Anyone can make a file with a chosen seed and start time."* Grouping two users' co-op tapes under one logical run must **never** automatically grant cross-user read access; the tape's owner must explicitly allow teammate access.
4. **Token exposure in `ModStorage` (§5):** Any other loaded mod can read a mod's `ModStorage` (especially before R5 is enforced). Therefore, any token persisted inside an in-game mod must carry **narrow least-privilege scopes** (sync/read own runs only — never admin or hard-delete) and be trivially revocable.
5. **Avoiding `Google.Protobuf.dll` clashes inside game mods (§4.3):** In STS2's shared .NET load context, shipping `Google.Protobuf.dll` inside a Workshop mod risks assembly version conflicts with other mods. Having the in-game mod speak JSON via the game's built-in `System.Text.Json` while keeping `.proto` as the server/CLI contract avoids DLL hell cleanly.
6. **Run History Plus license & `.run`-only conflict (§4.3):** Confirming Run History Plus is MPL 2.0 and builds its list from `.run` files (dropping tape-only runs) cleanly resolves the UI strategy — we should build our own filter/sort UI later rather than forking or coupling to Run History Plus.
7. **`ModHelper.LoadRunHistory` vs. raw `.run` file bytes (§5):** `ModHelper.LoadRunHistory` returns the parsed object, not the raw file bytes on disk, so a mod's re-serialized `.run` won't byte-match the CLI's upload of the original `.run` file. Server deduplication for `.run` payloads must key on logical run identity and canonicalized/parsed content, not raw file SHA-256 alone.
8. **Hard-delete record-hash tombstones (§3 Q4, §4.8):** Soft delete by default; explicit hard delete removes the server's blobs and records the tape's content hash as a tombstone so another synced machine cannot silently re-upload a deleted run. Deleting a local file never deletes the server's copy.
9. **Home-LAN & local addresses (Decided #9, §4.1):** Explicitly allow private IPs, `.local`, and `localhost` (and optionally plain `http://` with a clear unencrypted-token warning) *only* for the user's configured Cairn Server address, while keeping `Playback`'s `Open from link…` SSRF/https-only rules untouched.
10. **Authelia operational details (§4.5, §6):** Flagging that Authelia access tokens are **opaque by default** unless the client is configured for JWTs, that Authelia lacks Dynamic Client Registration (DCR) for MCP (requiring an admin-registered client ID), and that Device Flow + multi-week refresh lifetime should be spike-tested with Authelia first.
11. **Vanilla save terminology (Decided #3, §4.7):** Replacing `.resume` in the glossary with the vanilla files `current_run.save` and `current_run_mp.save` (and explicitly keeping Cairn independent of Run Resumer).
12. **Quotas & DB/blob backup consistency (Decided #11, §5):** Designing per-user storage limits and a consistent backup/restore procedure up front. *(Note: because content-addressed blobs are immutable, a simple consistent backup order is: pause blob GC → `pg_dump` Postgres → snapshot/rsync blob directory. Any blob written after the dump is harmless orphan data, never a dangling DB reference.)*

---

## 3. Pushbacks, Technical Caveats & Refinements

### 3.1 Kestrel Plain-HTTP Single-Port Trap with gRPC + JSON Transcoding (§4.3 vs. Decided #9)
`claude-server-spec-1.md` §4.3 proposes serving one `.proto` definition via ASP.NET Core **gRPC + JSON transcoding** (`Grpc.AspNetCore` + `Microsoft.AspNetCore.Grpc.JsonTranscoding`).

**The caveat:**
- Native gRPC requires **HTTP/2** end-to-end, while raw HTTP downloads, JSON clients, and many reverse-proxy defaults use HTTP/1.1.
- In ASP.NET Core **Kestrel**, serving HTTP/1.1 and HTTP/2 on the **same port requires TLS (ALPN)**. On plain `http://` — which Decided #9 explicitly requires for home-LAN setups (e.g., `http://192.168.1.50:8080`) — Kestrel cannot serve both HTTP/1.1 and HTTP/2 cleartext (`h2c`) on one port, forcing either mandatory TLS or two separate ports.

**Recommended refinement:**
- Keep `.proto` as the single canonical IDL, but serve **Connect-style Protobuf-over-HTTP** (`POST /rpc/cairn.v1.<Service>/<Method>` with `Content-Type: application/proto` or `Content-Type: application/json` via `Google.Protobuf` + `JsonFormatter`/`JsonParser`).
- Works identically over **HTTP/1.1 and HTTP/2, with or without TLS, on a single port**, behind every reverse proxy (Caddy, Nginx, Traefik, Cloudflare Tunnel), with zero HTTP/2 trailer issues — while still letting the in-game mod use `System.Text.Json` and the CLI/`sts2env` use compact binary Protobuf.

### 3.2 `CairnSync` (New Mod) vs. Extending `CairnPlayback` — The R5 Cross-Mod Tradeoff (§4.1, §6)
Claude's argument that a standalone **`CairnSync` mod** touches almost none of the game (so it can return faster after a game patch than `CairnPlayback`) and isolates Workshop upload-review risk is genuinely compelling.

**The hidden tradeoff to weigh before deciding §3 Q1:**
- `CairnPlayback` already has one cross-mod storage read (`CairnPlayback` → `CairnRecorder`'s `ModStorage`). Adding a 3rd mod (`CairnSync`) creates a **two-hop cross-mod read chain**: `CairnRecorder` → `CairnSync` → `CairnPlayback`.
- Per `sts2-envs/docs/MOD-RULES-COMPLIANCE.md`, cross-mod `ModStorage` reads are the exact surface most threatened if Mega Crit enforces **Rule R5** strictly — plus `ModStorage.For(id)` has load-order side effects (`claude-server-spec-1.md` §6 already flags testing load order).
- Once v2 arrives (creating public share links from Run History, deleting a run from Run History, live server search), `CairnPlayback` will either need its own server client/config anyway or need an awkward IPC/file bridge to `CairnSync` (since STS2 treats mod dependencies as required).

**How to decide cleanly:**
- Choose **new `CairnSync` mod** if **patch-day backup uptime** and **isolating Workshop upload review from Playback** are top priorities — accepting that Playback either reads `CairnSync`'s synced folder (subject to the §6 load-order test and future R5 enforcement) or later adds its own optional server hooks for v2 actions.
- Choose **inside `CairnPlayback`** if **minimizing cross-mod storage coupling** and **having one auth/config/UI surface for v1 + v2** are top priorities — accepting that upload review and patch-day readiness travel with Playback.

### 3.3 Authelia Opaque Access Tokens vs. JWTs (§4.5 & Decided #13)
Because Authelia issues **opaque access tokens by default** unless a client is configured for JWT access tokens:
- Inside `IAuthProvider`, support **local JWKS JWT validation** as the fast default (and explicitly configure JWT access tokens in our reference `deploy/authelia/` config so every request doesn't require a network round-trip to Authelia), **plus** optional cached **OAuth 2.0 Token Introspection (RFC 7662)** so self-hosters with opaque-token IdP configs still work cleanly.

### 3.4 Data Access: EF Core + Handwritten SQL vs. Unified `Npgsql` + SQL Builder (§4.3)
`claude-server-spec-1.md` §4.3 suggests EF Core for listing and handwritten SQL for stats. That works, but:
- When v2 adds Run History Plus **Match All / Match Any** relic & card filters, denormalized Postgres `TEXT[]` arrays with **`GIN` indexes** (`relic_ids @> $1` for Match All, `relic_ids && $1` for Match Any) + keyset cursor pagination on `(sort_key, run_id)` are dramatically faster and cleaner in plain parameterized SQL than fighting EF Core's Postgres translation layer.
- Using **`Npgsql` + `Dapper` / lightweight SQL builder (`SqlKata` or a small typed builder) + explicit SQL migrations (`DbUp` / `FluentMigrator`)** keeps one consistent data-access style for both listing and stats. (EF Core remains fine if you prefer its CRUD/migration ergonomics and don't mind dropping to raw `Npgsql` for complex queries.)

### 3.5 Modeling Platform Account IDs on Profile Mappings (§4.2)
Claude rightly notes that matching co-op `.run` files requires knowing the user's Steam ID. Model this as a generic, strictly private list of `(platform, account_id)` pairs on the user/profile mapping (rather than a single hardcoded Steam ID column) so non-Steam/local/test runs and multi-platform accounts fit cleanly, while keeping all platform account IDs out of logs and public responses.

### 3.6 Authoritative vs. Rebuildable DB State & Forward-Compatible `IBlobStore` (§4.3, §4.4, §4.9)
- **Great invariant to formalize:** Keep a crisp boundary between **rebuildable derived tables** (`runs`, `run_players`, `run_cards`, `run_relics`, `run_floors`, tape header/index summaries — all deterministically recomputable from stored blobs) and **authoritative Postgres state** (`users`, `user_identities`, `api_tokens`, `profile_bindings`, `share_links`, soft/hard delete tombstones, co-op access grants, quotas).
- **Blob store forward-compatibility:** Flat hash-named files (`blobs/sha256/aa/bb/<hash>`) are ideal for v1. Keeping a clean `IBlobStore` interface lets v3 layer **content-addressed file manifests** (and optional FastCDC chunking if `.pck` overlap is low) on top of the exact same blob store without migrating v1 storage when ~3 GB game builds and mods arrive.

---

## 4. Consolidated Open Decisions Remaining

Your decisions in `claude-server-spec-1.md` §2 resolved roughly half of the open questions from [`gemini-server-spec-1.md`](gemini-server-spec-1.md) (lean v1 without search/active saves/meta progress, remove `old-server/`, park bug reports behind a public instance, soft+hard delete, quotas & backups, own search UI instead of Run History Plus, co-op stats count only your seat, home-LAN support).

What remains to lock in before drafting the implementation plan and API spec is a short, concrete list:

| # | Decision Needed | Options / Notes |
|---|---|---|
| 1 | **Sync client placement** (`claude` §3 Q1) | New `CairnSync` mod (patch-day resilience + review isolation, but 2-hop cross-mod `ModStorage` read) vs. inside `CairnPlayback` (one config/auth/UI surface, no extra cross-mod read). |
| 2 | **Co-op teammate tape access** (`claude` §3 Q2) | Proposed: both see the linked seat exists, but owner must explicitly grant access (never auto-granted from a seed/time match). |
| 3 | **What v1 uploads & when** (`claude` §3 Q3) | Proposed: finished runs only in v1, automatically once signed in and profile is mapped; unfinished runs (`.tail`) later. |
| 4 | **Delete behavior across machines** (`claude` §3 Q4) | Proposed: soft delete hides everywhere (reversible); hard delete removes server blobs + stores hash tombstone so other machines won't re-upload; Recorder's local tapes are never deleted. |
| 5 | **Wire protocol on ASP.NET Core** | **Connect-style Protobuf+JSON over HTTP** (single port on plain `http://` LANs + HTTPS, zero HTTP/2 proxy issues) vs. `Grpc.AspNetCore` + JSON transcoding (needs TLS or two ports for plain-HTTP LANs). |
| 6 | **PATs, OIDC requirement & CLI admin** (`claude` §3 Q5–Q7) | Confirm: OIDC required in v1 (auto-provision user on first login), PATs for scripts/`sts2env`, CLI commands for quotas/tokens/restore/hard-delete. |
| 7 | **Public `.cairn` links timing & scope** (`claude` §3 Q8) | Right after v1 (v1.1); unlisted random token only (no public browse list), strictly capability-14 `.cairn` only (never `.run`). |
| 8 | **Profile auth on shared machines** (`gemini` §5 Q4) | Independent OIDC login / PAT per mapped profile vs. one machine login pushing for multiple mapped users. |
| 9 | **Repo layout & data access** (`claude` §5, `gemini` §5 Q16) | Confirm `server/` inside `jacobmetrick/cairn` (referencing `../src/Cairn.Tape/Cairn.Tape.csproj`, wired into `tools/check-touched.ps1` + `t0.ps1`), and preference between `Npgsql` + SQL builder vs. EF Core + raw SQL. |

**Spike tests to run first (from `claude-server-spec-1.md` §6):**
1. Authelia RFC 8628 Device Flow end-to-end (including JWT access token config and multi-week refresh token behavior).
2. If choosing `CairnSync` as a separate mod: verify `CairnPlayback` reliably reading `CairnSync`'s `ModStorage` regardless of mod load order.
3. Workshop review behavior on a mod that uploads (when ready for Workshop release).
