# Cairn Server Spec — Review, Decisions, Proposals & Open Questions (1)

**Date:** 2026-12-27  
**Branch:** `server-spec`  
**References:**
- [`server-design.md`](server-design.md)
- [`../../../format/spec.md`](../../../format/spec.md) & [`../../../format/registry.md`](../../../format/registry.md)
- [`../game-versions.md`](../game-versions.md)
- [`../tape-downloads.md`](../tape-downloads.md)
- [`../reports-and-sharing.md`](../reports-and-sharing.md)
- `sts2-envs/docs/MOD-RULES-COMPLIANCE.md` & `sts2-envs/README.md`

This document captures our first round of design review on `server-design.md`: what is settled, what is proposed (architecture, API spec, query design, client split, and phased implementation plan), what changes we would make to `server-design.md`, and the open questions still to decide.

---

## 1. Points We've Decided

1. **Server language & runtime: C# / ASP.NET Core (.NET).**
   - Directly references `src/Cairn.Tape/Cairn.Tape.csproj` — zero format-reader duplication and zero parser drift as `.cairn` evolves (`CLAUDE.md`: *"there is one reader"*).
   - Keeps one primary language across the mods, tape library, CLI tools, and server.
   - Uses `Npgsql` for Postgres, ASP.NET Core OIDC/JWT middleware, built-in `System.IO.Compression.Brotli`, `Range`/`ETag` streaming, and the official C# MCP SDK.
2. **Keep blobs out of Postgres; use a `BlobStore` abstraction.**
   - Postgres holds metadata, parsed run analytics, loadout graphs, and file manifests — not raw blobs (avoiding WAL/TOAST/backup bloat, especially with ~3 GB game versions).
   - Raw bytes live behind a `BlobStore` interface: content-addressed local filesystem (`blobs/sha256/aa/bb/<hash>`, atomic write-to-temp + rename) first, S3-compatible object storage (R2/MinIO/S3) as a future backend.
3. **Deduplicate game versions and mods with content-addressed manifests.**
   - Store game builds and mods as file-level content-addressed manifests (`{ relative_path, sha256, size, mode }`) rather than monolithic multi-GB archives, enabling deduplication across OSes/versions and fast differential pulls.
4. **Separate logical `Run`, `Tape`, `RunFile`, and `Blob` identity.**
   - A `.cairn` file's bytes change across its lifecycle (`in_progress` + `.tail` → `resumed` → `closed` → `repacked` at Brotli q11, which changes the file SHA-256 while preserving index key 5's `content_hash`).
   - Blobs are deduplicated by file SHA-256; logical tapes follow monotonic precedence (`repacked closed` > `closed` > `in_progress` with higher record count / checkpoint floor), preserving diverging histories as sibling/branched tapes rather than silently overwriting.
   - Co-op runs support multiple seats (`local_net_id`) linked to one logical `Run`.
   - Enforce the privacy split: capability-14 `.cairn` tapes contain no Steam IDs, whereas `.run` files contain real Steam IDs and stay owner-private.
5. **Active saves & meta-progress semantics.**
   - Multi-slot active `.resume` saves use optimistic concurrency (`revision` / `ETag`) to prevent silent clobbering across machines.
   - Meta-progress (epochs, discovered cards/relics/potions/encounters, ascension unlocks) uses **semantic merging** (grow-only set union + `max()` for ascensions; aggregate stats derived from runs) rather than last-write-wins file overwrites.
6. **Protocol direction: Protobuf-first over HTTP (not pure gRPC) + Raw HTTP for blobs & public `.cairn` downloads.**
   - Canonical `.proto` schema served via Connect-style HTTP (`application/proto` binary + `application/json` dual encoding on the same RPC routes).
   - Large binary uploads/downloads and public `.cairn` run links stay on raw HTTP (`PUT`/`PATCH` resumable uploads, `GET` with `Range`/`ETag`, compatible with `CairnPlayback`'s existing `Open from link…`).
7. **Auth architecture: OIDC-first (Authelia) + RFC 8628 Device Flow + PKCE Loopback + PATs, behind `AuthProvider`.**
   - Authelia is the first supported OIDC reference (supports both Authorization Code + PKCE and RFC 8628 Device Authorization Grant).
   - Support **PKCE loopback** (desktop CLI/launcher), **RFC 8628 Device Flow** (in-game mod via `ModHelper.OpenLink`, Steam Deck, headless hosts), and **scoped Personal Access Tokens (PATs)** (CI/`sts2env`, daemons, IdPs without Device Flow, MCP fallback).
   - Put auth behind an `AuthProvider` abstraction so standalone local auth can be added cleanly as a secondary feature.
8. **Network policy on `CairnPlayback`.**
   - `CairnPlayback` is **not** constrained to a "no network" promise (it already has `HttpClient` as of 0.55.0 for `Open from link…`). Keeping `CairnRecorder` network-free remains desirable so offline-only recorders retain zero network surface.
9. **Infrastructure:** Self-hostable via a reference `docker-compose.yml` (`cairn-server` + Postgres + Authelia + reverse-proxy example) and published Docker release images.

---

## 2. Thoughts & Architectural Analysis

### 2.1 Four Distinct Domains & Blast Radii
`server-design.md` combines four workloads with very different sizes and legal/security properties:
1. **Personal Run Archive & Sync** (`.cairn`, `.tail`, `.run`, `.resume`, meta-progress) — small files (50–500 KB), user-scoped, high write frequency.
2. **Analytics & Query Engine** (Run History Plus parity, Spire Codex–style stats, MCP) — derived SQL tables indexed from `.run` and `.cairn` header/index/`RunEnd`.
3. **Loadout & Binary Registry** (mods + ~3 GB/OS game versions) — huge files, content-addressed, **copyright-sensitive**. Private self-hosters can archive their own STS2 builds; any future public multi-tenant instance must be able to disable game-binary hosting via config/RBAC while keeping loadout *metadata* and run sync.
4. **`sts2env` Test/CI Integration** — developer/CI-only corpora and replay results.

Modeling (3) game-binary serving and (4) `sts2env` + MCP as **config-gated modules/extensions** keeps the same server binary clean for homelabs, CI, and a potential public instance.

### 2.2 In-Game Mod (`CairnPlayback`) vs. 3rd Mod vs. Standalone Program
- **Backup UX:** Running backup inside the game means it runs automatically on Windows, macOS, Linux, and Steam Deck right when tapes/runs change — avoiding "forgot to run the daemon" failures and filesystem-watcher race conditions. (If the game crashes or closes mid-upload, idempotent startup catch-up handles it on next launch.)
- **Extending `CairnPlayback` vs. a 3rd mod:**
  - `CairnPlayback` already owns Run History UI, reads `CairnRecorder`'s sibling `ModStorage`, reads `.run` files via `ModHelper`, vets/imports downloaded `.cairn` tapes (`TapeVet`), and has a vetted `HttpClient` boundary.
  - Splitting push (backup) and pull (remote Run History browsing/replay) across two mods would duplicate server config and OIDC tokens — which Workshop Rule R5 discourages sharing across mods.
  - The main argument for a separate 3rd mod is isolating Workshop review risk on *uploads* (Rule R3 explicitly allows *downloading* data and is silent on uploading) or supporting backup without `CairnPlayback`.
- **Hard Workshop Rules Boundary (R1–R5):**

| Capability | In-Game Workshop Mod (`CairnPlayback`) | Separate Out-of-Game Program (CLI / Launcher / `sts2env`) | Rule / Reason |
|---|---|---|---|
| OIDC Device Flow (`ModHelper.OpenLink`) or PAT auth | Yes | Yes (plus browser PKCE loopback) | R2 allows `https://` `OpenLink`; outbound polling avoids binding a local TCP port in-game. |
| Push `.cairn` (+ `.tail`) & `.run` backups | Yes (reads Recorder `ModStorage` + `ModHelper` run history) | Optional (same idempotent `SyncService`) | R5-compliant reads; upload untested in Workshop review (ship in dedicated release). |
| Remote Run History browsing & Run History Plus filtering | Yes | Yes | Pure data fetch (R3). |
| Download & replay matching-version tapes | Yes | Yes | Explicitly allowed by R3 (`Open from link…` precedent). |
| Create/copy public raw `.cairn` share links | Yes | Yes | Pure API call; enforce cap 14 (no Steam IDs). |
| Read-only meta-progress upload | Yes (`ModHelper.GetProgress`) | Yes | R5 allows reading progress via `ModHelper`. |
| Write merged `progress.save` & switch `.resume` save slots | **No** | **Required** | Enforced R5 blocks writing outside `ModStorage`; Steam Cloud races live profile files. |
| Upload/download game builds & mod binaries (`.dll`/`.pck`) | **No** | **Required** | R3 forbids downloading code; R5 forbids reading/writing game & Workshop folders (mod DLL hashing is currently behind `IOutsideFiles`). |
| Launch another game version / loadout to replay a tape | **No** | **Required** | R2 forbids launching processes; R3 forbids loading code at runtime. |
| `sts2env` test runs, 4-game slot queue, sealed VM | **No** | **Required** | R1, R2, R5. |

### 2.3 Why Dual Protobuf + JSON (Connect-Style) Beats Pure gRPC
- Heavy binary payloads travel over raw HTTP anyway; Protobuf's main win on RPCs is **single-schema cross-language typing** for complex query/stats/manifest payloads.
- Supporting `application/json` on the exact same RPC routes (built directly into `Google.Protobuf.JsonFormatter`/`JsonParser`) costs almost nothing and unlocks:
  - `curl` / PowerShell (`sts2env.ps1`) / Python (`cairnci.py`) scripting and self-hoster troubleshooting.
  - Native browser support for a future web UI without JS protobuf plumbing.
  - Zero-extra-DLL `System.Text.Json` option inside Workshop C# mods if desired.
  - Clean alignment with MCP (which is JSON-RPC 2.0 over Streamable HTTP).
- Avoids HTTP/2 trailer issues through reverse proxies (Caddy, Nginx, Traefik, Cloudflare Tunnel).

### 2.4 Why C# Won Over Rust (and Go)
- `src/Cairn.Tape/` is ~155 KB across 13 C# files, already fuzzed (`tools/tape-fuzz`) and verified against `format/vectors/`. Referencing it directly eliminates ongoing dual-implementation tax across format changes.
- Rust's main advantages (tiny ~25 MB container image, ~15 MB idle RAM, single static cross-platform binary for CLI/launcher, and proving spec independence via a ~1k LOC read-only reader) are real, but C# is already memory-safe, fast enough for homelab and multi-user scale, and far higher-leverage for the whole Cairn repo.
- Go would add a third language to the repo while still requiring a `.cairn` reader port.

---

## 3. Points That Are Proposed

### 3.1 Proposed Postgres Data Model

| Table | Key Columns & Purpose |
|---|---|
| `users`, `user_identities`, `api_tokens` | Cairn user accounts, OIDC `(issuer, sub)` links, SHA-256 hashed scoped PATs (`crn_...`), roles (`user`, `admin`, `ci`). |
| `machines`, `profile_bindings` | Registered machines and `(machine_id, profile_slot) -> user_id` mapping (supports 3–6 in-game profiles per install across multiple users). |
| `blobs`, `manifests`, `manifest_entries` | Content-addressed `sha256` blobs (`size_bytes`, `storage_key`, `created_at`), plus multi-file manifests for game builds & mods. |
| `game_builds` | `(version, major, minor, patch, commit, platform, main_assembly_hash)` + nullable `manifest_id` (metadata-only if binaries aren't hosted). |
| `mod_builds` | `(mod_id, version, source, workshop_id, affects_gameplay, dll_sha256, pck_sha256)` + nullable `manifest_id`. |
| `loadouts`, `loadout_mods` | Deterministic `fingerprint_sha256` over `(game_build_id, ordered mod_builds[])` + optional declared mod config. |
| `runs` | Logical run: `id`, `owner_user_id`, `seed`, `start_time`, `game_mode`, `is_daily`, `is_custom`, `ascension`, `player_count`, `characters[]`, `acts[]`, `result`, `floor_reached`, `score`, `run_time_sec`, `badge_count`, `card_count`, `relic_count`, `game_version`, `loadout_id`, `run_blob_sha256`, plus **denormalized `GIN`-indexed arrays** (`relic_ids TEXT[]`, `card_ids TEXT[]`, `modifier_ids TEXT[]`, `character_ids TEXT[]`) for instant Match All (`@>`) / Match Any (`&&`) queries. |
| `run_players`, `run_relics`, `run_cards`, `run_floors` | Normalized analytics tables extracted from `.run` / `RunEnd` (kind 23) for Spire Codex–style stats and floor-by-floor MCP inspection. |
| `tapes` | One seat/branch recording attached to `run_id`: `local_net_id`, `lifecycle` (`in_progress`/`closed`/`repacked`), `record_count`, `content_hash`, `tape_blob_sha256`, `tail_blob_sha256`, `capabilities`, `branched_from_tape_id`, `integrity_json`, `console_summary_json`, `loadout_id`. |
| `active_saves` | Multi-slot `.resume` saves per user (`slot_name`, `is_coop`, `run_id`, `loadout_id`, `save_blob_sha256`, `floor`, `revision`, `etag`). |
| `profile_meta_state` | Mergeable meta-progress state (unlocked epochs, discovered cards/relics/potions/encounters, max ascension per character, `revision`). |
| `share_links` | Public/unlisted raw `.cairn` download tokens (`token_hash`, `tape_id`, `expires_at`, `revoked_at`) — cap-14 tapes only. |
| `ext_testing.*` *(optional extension)* | `corpora`, `corpus_entries`, `test_runs`, `replay_results`. |

### 3.2 Proposed API Surface

- **RPC convention:** `POST /rpc/cairn.v1.<Service>/<Method>` with `Content-Type: application/proto` or `application/json`, `Authorization: Bearer <jwt|pat>`.
- **Raw HTTP convention:** `/v1/...` with streaming `PUT`/`PATCH` uploads, `GET` with `Range`/`ETag`/`Content-Disposition: attachment`.

1. **`AuthService`**
   - `WhoAmI`, `RegisterMachine`, `BindProfile`, `CreateToken`, `ListTokens`, `RevokeToken`.
2. **`BlobService` + Raw HTTP**
   - RPC: `CheckBlobs(sha256s[])`, `InitUpload`, `CommitUpload`, `CreateManifest`, `GetManifest`.
   - Raw HTTP:
     - `PUT` / `PATCH /v1/uploads/{upload_id}` (single-shot or resumable offset uploads).
     - `GET /v1/blobs/{sha256}` (authenticated, `Range` + `ETag`).
     - `GET /v1/tapes/{tape_id}/download` (authenticated raw `.cairn`).
     - `GET /v1/shares/{token}/{filename}.cairn` (public/unlisted direct HTTPS download — works directly with `CairnPlayback`'s `Open from link…`).
3. **`SyncService` (Idempotent Backup Client API)**
   - `PushTape(machine_id, profile_slot, tape_blob_sha256, tail_blob_sha256?, ...)` — validates via `Cairn.Tape`, extracts header/index/`RunEnd`, links/creates `Run` + `Loadout`, applies monotonic progression (`CREATED | UPDATED | ALREADY_CURRENT | CONFLICT_BRANCHED`).
   - `PushRunFile(machine_id, profile_slot, run_blob_sha256)` — parses `.run`, links to `Run`, populates analytics tables.
   - `GetSyncState(machine_id, since_cursor)` — fast startup reconciliation.
4. **`RunsService` (Run History Plus Parity + Spire Codex Stats)**
   - `QueryRuns(QueryRunsRequest)` — typed `RunFilter` AST supporting Run History Plus parity (characters, win/loss/abandoned/in-progress, game modes, player count range, ascension range, date range, relics & cards with `MATCH_ALL` / `MATCH_ANY`, modifiers, seed prefix, game versions, loadout, `has_tape`, `killed_by_encounter`), composable boolean combinators (`all_of`, `any_of`, `not`), sorting (`DATE`, `BADGE_COUNT`, `RUN_TIME`, `RELIC_COUNT`, `CARD_COUNT`, `FLOOR_REACHED`, `ASCENSION`, `SCORE`), keyset cursor pagination, and optional `facets`.
   - `GetRun(run_id, include_floors, include_tapes)`, `DeleteRun`, `DeleteTape`.
   - `CreateShareLink(tape_id, expires_in?)`, `RevokeShareLink`.
   - `GetStats(RunFilter, group_by, metrics)` — reuses the exact same `RunFilter` AST to compute win rates, card pick/skip/win rates, relic win rates, encounter avg damage/death rates, grouped by character/ascension/game version/time.
5. **`SavesService`**
   - `ListActiveSaves`, `GetActiveSave`, `PutActiveSave(expected_revision)`, `DeleteActiveSave(expected_revision)`.
   - `GetMetaProgress`, `MergeMetaProgress(deltas..., expected_revision)`.
6. **`LoadoutsService`**
   - `UpsertGameBuild`, `ListGameBuilds`, `UpsertModBuild`, `ListModBuilds`.
   - `ResolveLoadout(tape_id | header_fingerprint)` — returns matching `GameBuild` + `ModBuild[]`, missing artifacts, and whether binary downloads are enabled on this server instance.
7. **Optional Extension: `TestingService` (`ext-testing`)**
   - `UpsertCorpus`, `ListCorpusEntries`, `PromoteTapeToCorpus`, `StartTestRun`, `ReportReplayResult`, `QueryTestRuns`.
8. **Optional Extension: MCP Endpoint (`/mcp`, `ext-mcp`)**
   - Streamable HTTP MCP authenticated with the caller's Bearer JWT/PAT, strictly enforcing user boundaries.
   - Tools: `search_runs`, `get_run_detail`, `get_player_stats`, `inspect_tape`, `list_loadouts`.

### 3.3 Proposed Query Stack (Three Layers)
1. **Wire contract:** Typed Protobuf `RunFilter` AST (shared by `QueryRuns`, `GetStats`, and MCP JSON Schema). Skip GraphQL and OData.
2. **Optional text search bar / CLI:** Google AIP-160 or Scryfall-style syntax compiled down into the exact same `RunFilter` AST (never raw SQL).
3. **Postgres execution:** Parameterized SQL builder (`SqlKata` or a small typed builder over `Dapper`/`Npgsql`), Postgres `GIN` array indexes (`@>` for Match All, `&&` for Match Any), normalized child tables for deep stats, and keyset cursor pagination on `(sort_key, run_id)`.

### 3.4 Proposed C# Solution Layout & Phased Implementation Plan

```text
server/
  Cairn.Server.slnx
  t0.ps1                       # dotnet build, format check, unit + Testcontainers/Postgres + format/vectors tests
  proto/cairn/v1/*.proto       # canonical Protobuf IDL
  src/
    Cairn.Server.Proto/        # generated Protobuf types + Connect-style Proto/JSON codec
    Cairn.Server.Storage/      # IBlobStore (LocalFsBlobStore first, S3 later) + manifests
    Cairn.Server.Data/         # Npgsql + migrations + query builder + meta-progress merge
    Cairn.Server.Auth/         # IAuthProvider, OIDC/Authelia JWKS, PATs, RBAC
    Cairn.Server.Ext.Mcp/      # optional MCP Streamable HTTP extension
    Cairn.Server.Ext.Testing/  # optional sts2env corpus & replay-result extension
    Cairn.Server/              # ASP.NET Core host, extension registration, raw HTTP endpoints
    Cairn.Cli/                 # out-of-game CLI (PKCE/Device login, sync, loadout pull/launch)
  tests/
    Cairn.Server.Tests/        # unit + integration tests (incl. hostile .cairn ingest via format/vectors)
  deploy/
    Dockerfile
    docker-compose.yml         # cairn-server + postgres + authelia (+ reverse proxy example)
    authelia/                  # minimal working Authelia OIDC config example
```

- **Phase 0 — Foundations & Infra:** Solution layout, `ProjectReference` to `src/Cairn.Tape/`, Postgres schema/migrations, `LocalFsBlobStore`, Authelia + Postgres Docker Compose smoke test, `server/t0.ps1`.
- **Phase 1 — Auth, Blobs & Idempotent Sync:** `AuthService`, `BlobService` + raw HTTP upload/download, `SyncService` (`PushTape`, `PushRunFile` with monotonic lifecycle & co-op seat linking), initial backup client.
- **Phase 2 — Query Engine (Run History Plus Parity), Raw Share Links & In-Game Browser:** Normalized analytics extraction, `QueryRuns` + `GetStats`, raw HTTP `/v1/tapes/{id}/download` & `/v1/shares/{token}/{name}.cairn` tested with `CairnPlayback`'s `Open from link…`, in-game Run History browser integration.
- **Phase 3 — Multi-Slot Active Saves & Semantic Meta-Progress:** `SavesService` (`revision`/`ETag` conflict detection + CRDT union/max meta-progress merge) + out-of-game save sync / Steam Cloud safety.
- **Phase 4 — Loadout Binary Registry, `sts2env` Extension & Replay Launcher:** Content-addressed manifests for game builds/mods, `ResolveLoadout`, config gate for game binaries, `ext-testing` wired to `sts2env`, prototype out-of-game loadout replay launcher.
- **Phase 5 — MCP Extension, S3 Backend & Release Packaging:** `ext-mcp` (`/mcp`) with user-scoped auth, `S3BlobStore`, optional standalone `LocalAuthProvider`, multi-arch Docker image CI releases (`linux/amd64`, `linux/arm64`).

---

## 4. Proposed Changes to `server-design.md`

Once the open questions below are settled, these are the updates to fold into [`server-design.md`](server-design.md):
1. **Server language:** Update line 63 from Rust to **C# / ASP.NET Core** (noting direct reuse of `src/Cairn.Tape/`).
2. **Protocol & APIs:** Specify **Protobuf IDL via Connect-style HTTP (`application/proto` + `application/json`)** + raw HTTP streaming for blobs/uploads and public/private `.cairn` downloads (explicitly tying public downloads to `CairnPlayback`'s `Open from link…` and capability 14).
3. **Data & Identity model:** Document the split between `Run`, `Tape` (monotonic lifecycle `in_progress` → `closed` → `repacked` keyed by content hash, multi-seat co-op, branches), `RunFile` (owner-private due to Steam IDs), and `Blob`.
4. **Storage:** Record that Postgres stores metadata/analytics/manifests only (no blobs in DB), behind an `IBlobStore` abstraction (local FS first, S3-compatible later) with content-addressed file manifests for game versions & mods.
5. **Active saves & meta-progress:** Specify optimistic concurrency (`revision`/`ETag`) for `.resume` slots and semantic CRDT merging (union/max) for meta-progress, noting Workshop Rule R5 and Steam Cloud boundaries.
6. **Client & Workshop boundary:** Document what lives in-game (Workshop-compliant) vs. what requires an out-of-game client (launching loadouts, binary mod/game transfers, writing `.resume` / `progress.save`).
7. **Auth flows:** Document OIDC primary (Authelia first) with **PKCE loopback**, **RFC 8628 Device Flow**, and **scoped PATs**, behind an `IAuthProvider` abstraction.
8. **Extensions & copyright gating:** Specify config-gated modules (`ext-testing`, `ext-mcp`, and a toggleable gate on serving copyrighted game binaries), plus what moves from `sts2env` vs. stays local.

---

## 5. Points We Still Need to Decide

### Client Shape & UI Strategy
1. **`CairnPlayback` vs. 3rd mod for in-game server integration:** Fold server auth, backup push, and remote Run History browsing into **`CairnPlayback`** (dormant unless a server URL is configured, keeping `CairnRecorder` network-free), or split them into a separate 3rd mod?
2. **In-game Run History UI:** Build the Run History Plus–style filter/sort UI natively inside `CairnPlayback` (staying compliant with `CLAUDE.md`'s no-mod-specific-coupling rule), or investigate forking/coexisting with Run History Plus?
3. **Out-of-game client form factor:** Web UI served by Cairn Server + a small local CLI/helper (for launching loadouts & save syncing), or a dedicated desktop app (e.g., Avalonia/Tauri)?

### Multi-User, Co-op & Public Sharing
4. **Profile-to-user auth on shared machines:** When one STS2 install has 3–6 profiles mapped to different Cairn users, should each profile authenticate with its own OIDC login / PAT, or should one device login be able to push on behalf of multiple mapped users?
5. **Co-op run visibility across users:** When User A and User B on the same server play a co-op run together, should the server auto-link/show each other's seats, or keep users strictly isolated unless they opt in / share?
6. **Public `.cairn` sharing scope:** Unlisted random-token link only (no public browse list, matching `reports-and-sharing.md` decision 11), or an optional browsable public feed? Confirm strictly requiring capability 14 (no Steam IDs) for public links?

### Active Saves (`.resume`) & Meta-Progress
7. **Steam Cloud & `progress.save` coexistence:** Do we assume users of active-save sync disable Steam Cloud for STS2, or do we investigate/handle Steam Cloud coexistence (and inspect every `progress.save` field across v0.111–v0.115 before Phase 3)?
8. **Co-op active save slots:** Owned strictly by the host user, or also visible/pullable by co-op teammates on the same server?

### Loadouts, Binary Storage & `sts2env`
9. **Deduplication granularity for ~3 GB game builds:** Start with file-level manifests and measure `.pck` overlap across v0.111–v0.115 first, or plan **content-defined chunking (FastCDC)** for large files (like `.pck`) up front?
10. **Scope of `sts2env` inside Cairn Server's `testing` extension:**
    - *Minimal:* Game builds, mod builds, and regression tape corpora/manifests (replacing `fetch-build.sh` and `sync-inputs.sh`).
    - *Expanded:* Also track test runs, replay/seek/Back results, and regression history in Postgres (replacing `TEST-LOG.md` and `runs-dashboard`).
11. **Relationship to `old-server/` (Cloudflare Workers bug reports):** Keep `old-server/` permanently separate as an untrusted public edge, or ever fold bug reporting into Cairn Server as an optional extension?

### Analytics, Indexing & MCP
12. **Indexing depth on `.cairn` ingest:** Index header + index + `RunEnd` (kind 23) / `.run` (floors, cards, relics, encounters, deck) initially, or also parse/index per-record `.cairn` telemetry (think times, attention/hovers, rollbacks, gaps) into Postgres?
13. **MCP scope:** Strictly **read-only** (`search_runs`, `get_run_detail`, `get_player_stats`, `inspect_tape`, `list_loadouts`) for now, or also include write/action tools (tagging runs, creating share links, triggering `sts2env` checks)?
14. **Human text query syntax:** Start strictly with the typed Protobuf `RunFilter` AST, or also design an AIP-160 / Scryfall-style text syntax in v1?

### v1 Scope & Repo Layout
15. **What defines v1 (first shippable slice)?** E.g., Auth (OIDC/Authelia + PATs) + Blob store + Idempotent `.cairn`/`.run` sync + Query API (Run History Plus parity) + Raw `.cairn` downloads + Docker Compose — deferring active saves, loadout binaries/`sts2env`, and MCP to Phase 2+?
16. **Repo placement:** Live in `server/` inside `jacobmetrick/cairn` (directly referencing `../src/Cairn.Tape/Cairn.Tape.csproj`, wired into `tools/check-touched.ps1` + `t0.ps1`), or in a separate repository?
17. **C# RPC wire layer:** Confirm **Connect-style Protobuf-over-HTTP** (`application/proto` + `application/json` on standard ASP.NET Core endpoints) vs. ASP.NET Core gRPC + gRPC-JSON transcoding.
