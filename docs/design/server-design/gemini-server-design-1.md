# Cairn Server Design Spec (Draft 1)

**Date:** 2026-12-28  
**Branch:** `server-spec`  
**Status:** Converged design draft synthesizing [`server-design.md`](server-design.md) and the Round 1–3 review notes (`gemini-server-spec-*`, `claude-server-spec-*`).  
**Related Specs:** [`../../../format/spec.md`](../../../format/spec.md), [`../../../format/registry.md`](../../../format/registry.md), [`../game-versions.md`](../game-versions.md), [`../tape-downloads.md`](../tape-downloads.md), [`../reports-and-sharing.md`](../reports-and-sharing.md), `sts2-envs/docs/MOD-RULES-COMPLIANCE.md`.

This document specifies a self-hosted, multi-user backend server designed to archive, synchronize, query, and serve *Slay the Spire 2* run resources — primarily `.cairn` tapes and `.run` history files, and over time mid-run saves, versioned mod/game loadouts, and agent/analytics access.

This is a separate product from the earlier anonymous public bug-report server ([`reports-and-sharing.md`](../reports-and-sharing.md), now in `old-server/`). Self-hosting for known users eliminates most public moderation, takedown, and abuse constraints; `old-server/` will be removed from the working tree when implementation begins, and public bug reporting is parked behind a future public-instance milestone.

---

## High-Level Features & Milestones

Features are grouped into explicit milestones so Version 1 ships cleanly without blocking on later capabilities:

- **Version 1 (Core Archive & Sync):**
  - Back up finished `.cairn` tapes and `.run` files from multiple machines running *Slay the Spire 2* (`CairnSync` mod and CLI), with a one-time prompt to upload runs recorded before first sign-in.
  - Multi-user isolation on one server instance. In-game profiles need not be 1:1 with Cairn users: one STS2 install with 3 (or 6+ modded) profiles can map each profile independently to its own Cairn user with its own sign-in/token.
  - Multi-seat co-op run grouping (recognizing when two users upload their respective seats of the same co-op run) with strict access control (owner-only read access in v1; matching metadata never grants access by itself).
  - Sync runs down to a local cache on each machine so `CairnPlayback` can list and replay them immediately (tapes average ~43 KB, so 1,000 runs are ~43 MB).
  - Chronological listing (`ListRuns`) with nested take-over branches and a server-side monotonic change sequence (`sync_seq`) for incremental sync.
  - Soft deletion by default (kept until explicitly emptied by the user, counting toward quota) and explicit hard deletion (removing server blobs and recording content-hash tombstones so other machines cannot re-upload deleted runs).
  - Per-user storage limits, full-storage safe refusal (never deleting local data), consistent DB + blob backup/restore procedure, and CLI server management.
  - Modern OIDC auth with **Authelia** as the first supported provider (Device Flow in-game, PKCE loopback in CLI, scoped Personal Access Tokens for scripts/CI), with home-LAN private IP and optional plain-`http://` support.
  - Self-hostable via a reference `docker-compose.yml` and published multi-arch Docker release images.
- **Version 1.1 (Public `.cairn` Sharing):**
  - Unlisted, revocable raw HTTP download links for individual `.cairn` runs (strictly capability-14 `.cairn` tapes only, never `.run` files), rate-limited from day one and directly compatible with `CairnPlayback`'s existing `Open from link…`.
- **Version 2 (Search, Stats, Live Browsing & Trusted Co-op):**
  - Full search parity with [Run History Plus](https://github.com/MaT1g3R/sts2-mods/tree/master/run-history-plus) plus additional Cairn filters (dates, ascension, game version, seed, cards, modifiers, `has_tape`, killed-by encounter), backed by a typed `.proto` filter AST.
  - User run statistics (`AggregateRuns`), inspired by [Spire Codex](https://github.com/ptrlrd/spire-codex), counting **only your own seat** in co-op runs.
  - Live server browsing screen inside `CairnSync` (shrinking the local copy to an on-demand/pinned cache) with an optional versioned handoff to `CairnPlayback`.
  - Co-op teammate access sharing: per-run owner grants and **trusted co-op teammates** (verified via the owner's own `.run` Steam IDs + the teammate's Steam OpenID sign-in).
- **Version 3 (Standalone App, Loadouts, Active Saves, `sts2env`, MCP & Standalone Auth):**
  - Standalone out-of-game C# app for browsing/searching runs, inspecting stats, managing loadouts, and launching `CairnPlayback` with the exact historical game version and mod loadout a tape needs.
  - Versioned mod and game-build archiving (recording mod versions, file hashes, and declared mod settings), fed via CLI copy of an installed game, archive upload, or an optional off-by-default **Steam downloader** extension (`SteamKit2`).
  - Unfinished `.cairn` + `.tail` tape syncing.
  - Arbitrary numbers of active mid-run saves (`current_run.save` / `current_run_mp.save`) and semantically merged meta-progress (epochs, stats, discovered cards/relics/encounters, ascension unlocks).
  - Optional `sts2env` testing extension (build/mod storage and regression tape corpora/manifests).
  - Optional read-only **MCP** extension respecting user auth boundaries.
  - Secondary standalone account auth (without an external OIDC provider) and S3-compatible `IBlobStore` backend.
- **Version 4 (Public Multi-Tenant Instance):**
  - Hardened public hosting (game-binary hosting and Steam downloader strictly disabled, Steam ID privacy handling for `.run` files, moderation/takedown/legal compliance from [`reports-and-sharing.md`](../reports-and-sharing.md) §7.4, and bug-report intake).

---

## Architecture

```mermaid
flowchart LR
    U([User])

    subgraph InGame ["In-Game Mods (Workshop, C# / net9.0)"]
        R[CairnRecorder\nOffline recording]
        SMod[CairnSync\nAuth, upload, cache, browse]
        P[CairnPlayback\nReplay & local Run History]
    end

    subgraph OutOfGame ["Out-of-Game Clients (C# / .NET 10)"]
        CLI[cairn-cli\nImport, sync, admin]
        App[Standalone C# App\nLoadouts, launcher, search]
        Env[sts2env\nTest environments]
        MCP[MCP Agents]
    end

    A[Auth Server\nAuthelia / OIDC]

    subgraph Server ["Cairn Server (ASP.NET Core, .NET 10)"]
        API[JSON Transcoding + gRPC-Web\n+ Raw HTTP /v1/files & /v1/shares]
        Tape[src/Cairn.Tape\nCanonical reader & limits]
        Ext[Optional Extensions\nSteam, sts2env, MCP]
    end

    D[(Postgres\nMetadata & Analytics)]
    F[(Blob Storage\nLocal FS / SHA-256)]

    U --> InGame
    U --> OutOfGame
    SMod <-->|RFC 8628 Device Flow| A
    CLI <-->|OIDC PKCE / PAT| A
    App <-->|OIDC PKCE / PAT| A
    MCP <-->|OIDC / PAT| A

    R -->|ModStorage| SMod
    R -->|ModStorage| P
    SMod -->|Local cache + Play handoff| P

    SMod -->|JSON + Raw HTTP| API
    CLI -->|gRPC-Web / JSON + Raw HTTP| API
    App -->|gRPC-Web + Raw HTTP| API
    Env -->|gRPC-Web / JSON + Raw HTTP| API
    MCP -->|/mcp| Ext

    API --> Tape
    API --> D
    API --> F
    Ext --> D
    Ext --> F
```

---

## Glossary & Domain Model

### Files
- **Run files**
  - `.cairn` (and `.cairn.tail` while a run is in progress): Cairn's deterministic replay tape ([`format/spec.md`](../../../format/spec.md)). Capability-14 tapes contain stand-in player IDs (`1, 2, 3…`) and no platform account IDs.
  - `.run`: The game's own end-of-run `RunHistory` JSON. In co-op runs, `.run` files contain real Steam IDs.
  - `current_run.save` and `current_run_mp.save`: The vanilla game's active mid-run save files (solo and co-op). Cairn does not interact with or depend on the Run Resumer mod.
- **Loadout files**
  - A **loadout** captures the exact execution environment of a run: a game build (version, commit, OS platform, `main_assembly_hash`, and Steam depot/manifest IDs when known) paired with an ordered list of mods (mod ID, version, Workshop ID, `affects_gameplay`, DLL/PCK file hashes, and declared mod settings).
  - **Mods:** Full mod artifacts with versioning and file hashes (version numbers alone are insufficient because a mod can be rebuilt without bumping its version).
  - **Game versions:** Archived STS2 builds across versions and OS platforms (Windows, Linux, macOS; ~3 GB per OS build, dominated by a ~2.2 GB `.pck` and ~0.9 GB executable).

### Core Identity Hierarchy (`Run` → `Tape` / `RunFile` → `FileVersion`)
A file's SHA-256 hash cannot identify a logical run or recording: a tape grows while a run is played and is recompressed at Brotli quality 11 when repacked on close (changing the file SHA-256 while preserving index key 5's record content hash). Similarly, `ModHelper`/`SaveManager` gives an in-game mod a parsed `RunHistory` object rather than raw `.run` file bytes, so a mod-uploaded `.run` and a CLI-uploaded `.run` can differ byte-for-byte for the same run.

The server models four distinct layers:

1. **Logical `Run` (grouping entity — no single owner):**
   - Ties together all recordings and `.run` files belonging to one play of the game.
   - Single-player matching: `(seed, start_time)`.
   - Co-op matching: because each player's machine stamps `start_time` with its own clock ([`format/spec.md`](../../../format/spec.md) §5.6), co-op runs match by `(seed, characters, ascension, acts, player_count)` (mirroring `JoinCoopRecords` in `playback/src/CairnPlayback/Core/RunHistoryShelf.cs`) **plus** `start_time` values within a configurable tolerance window (default e.g. ±15 minutes) so unrelated groups playing the same Daily seed are not merged.
   - Grouping is derived from stored files and can be recomputed if the rule is tuned.
2. **`Tape` (Recording — owned by uploading user):**
   - Represents one player's seat (`local_net_id`) or a take-over branch (header key `121`, nested under its source run in `ListRuns`).
   - Tracks lifecycle state: `in_progress` → `closed` → `repacked` (plus `unsupported_version` for tapes written by a Recorder newer than the server).
   - **Monotonic superseding rules:**
     - A closed **repacked** tape replaces an unrepacked closed tape when index key 5 (`content_hash`) matches.
     - An in-progress tape replaces an earlier in-progress tape **only** when the earlier tape's records are a strict prefix of the newer tape's records.
     - Diverging histories (e.g. continuing from the same checkpoint on two machines) are never silently overwritten; both recordings are preserved side by side.
3. **`RunFile` (`.run` JSON — owned by uploading user, one per user per run):**
   - Each user keeps their own `.run` copy (since `.run` files hold Steam IDs and are never shared across users).
   - If both the mod and CLI upload a `.run` for the same user and run, the server retains the original raw bytes from the CLI over mod-reserialized bytes.
4. **`Blob` / `FileVersion` (immutable bytes on disk):**
   - Stored once on disk by SHA-256, never mutated.
   - **Per-user upload ownership (`user_blobs`):** The server records `(user_id, sha256, uploaded_at, machine_id)` when a user uploads bytes. Knowing a SHA-256 hash never proves access: registration APIs accept only hashes the caller uploaded, existence checks answer only for the caller's own blobs, and downloads verify ownership or an explicit access grant.

### Users, Profiles, Co-op Access & Trusted Teammates
- **Profile bindings:** One STS2 installation can host multiple Steam accounts, multiple profile slots, and modded profiles. Each binding is keyed by `(machine_id, platform_account_folder, profile_kind, profile_slot)` and holds an **independent sign-in/token** for its mapped Cairn user. An unmapped profile uploads nothing. Reassigning a profile to another Cairn user affects only future uploads; earlier runs remain with the original user.
- **Platform accounts:** Each user may have a strictly private list of `(platform, account_id, verified_by_signin)` entries. Steam IDs are never printed in logs or returned on public endpoints.
- **Hard co-op access invariant:** **Matching run metadata (`seed`, `characters`, `acts`, `start_time`) never grants access to another user's tape.** Anyone can forge a tape header with a known seed and timestamp (e.g. from a Daily run or a Discord screenshot). A match only informs both users that another seat's tape exists for that run.
- **Access grants (v2):**
  - **Per-run grant:** A tape's owner can explicitly grant another user read access to that recording (works without verified platform accounts).
  - **Trusted co-op teammates:** An owner can add another user as a revocable **trusted teammate** (*"this user may open my tapes of co-op runs we both played"*, covering past and future runs). Automated trusted-teammate access is proved strictly from the **owner's own `.run` file** (which lists every player's real Steam ID) compared against the teammate's **verified Steam account** (proved via Steam OpenID "Sign in through Steam" — never trusting a self-reported ID or a teammate's uploaded tape). Without a verified account or `.run` file, access falls back to explicit per-run approval.
  - **Version 1 posture:** Access checks enforce owner-only reads cleanly in v1; `trusted_teammates` and per-run grant tables are added via migrations when v2 builds the feature.
- **Co-op statistics rule:** In a co-op run, **only the seat you played** counts toward your statistics and per-seat relic/card filters.

---

## Clients & Workshop Boundary

### Shared Client Library (`src/Cairn.Client/`)
Core client logic — OIDC sign-in/token refresh, unified upload, `ListRuns` + `sync_seq` incremental sync, downloads, and local cache management — lives in `src/Cairn.Client/` (targeting `net9.0`, compiled as source into the sync mod just like `src/Cairn.Tape/`, and referenced by `cairn-cli` and the future standalone C# app).

To avoid shipping `Google.Protobuf.dll` or `Grpc.Net.Client.dll` inside a Workshop mod (where assembly versions can clash with other installed mods), `Cairn.Client` separates sync/cache logic from wire serialization behind a small `ICairnApiClient` interface:
- **`Cairn.Client.Json`:** Built on `HttpClient` + the game's built-in `System.Text.Json` (zero extra third-party DLLs); used by `CairnSync`.
- **`Cairn.Client.Grpc`:** Built on generated `.proto` clients + Microsoft's `GrpcWebHandler` over `HttpClient`; used by `cairn-cli` and the standalone C# app.

### In-Game Mods (Workshop, C# / `net9.0`)
Keeping a clean separation of concerns across three focused mods:

1. **`CairnRecorder` (unchanged):** Writes `.cairn` tapes locally. No server code, no network dependency.
2. **`CairnSync` (new mod — Workshop name `"Cairn Sync"`, mod ID `CairnSync`):**
   - Owns the server address setting, OIDC Device Flow sign-in (or PAT entry), per-profile user mapping, automatic upload of finished runs, and downloading/caching the user's synced runs into its own `ModStorage`.
   - **Home-network support:** Explicitly allows private IP addresses, `.local`, `localhost`, and optional plain `http://` (with a clear UI warning that tokens travel unencrypted) **only** for the user-configured Cairn Server address.
   - **Pre-existing runs:** On first sign-in for a mapped profile, prompts once with the count (*"Upload your N earlier runs too?"*) rather than silently flooding the server.
   - **Local cache as a mirror:** In v1, keeps a local copy of all the user's synced tapes (~43 MB per 1,000 runs) in `CairnSync`'s `ModStorage`, initialized eagerly at mod load. The server is always the source of truth: clearing the cache never deletes runs on the server, and `CairnSync` never deletes files from `CairnRecorder`'s folder.
   - **Version 2 screen:** Adds its own in-game screen for live server browsing (shrinking the local copy to an on-demand/pinned cache), creating/revoking public share links, managing co-op access, and deleting runs. Triggers replay via an optional, versioned zero-dependency handoff to `CairnPlayback` (e.g., `CairnPlayback.ModApi.ApiVersion` + `TryOpenTape(string path)` discovered via already-loaded assemblies, since STS2 treats declared mod dependencies as required).
3. **`CairnPlayback` (focused on replaying):**
   - Continues to own replaying tapes and the local Run History screen.
   - Reads `CairnSync`'s `ModStorage` folder alongside `CairnRecorder`'s today so synced tapes appear seamlessly in Run History.
   - Existing `Open from link…` keeps its strict HTTPS / public-address SSRF rules and works directly with Cairn Server's v1.1 public `.cairn` links.
   - Any future Run History search screen inside Playback will be written cleanly by us (not forked from Run History Plus, which is MPL 2.0 and builds its list from `.run` files alone, hiding tape-only runs).

### Out-of-Game Clients (Required by Workshop Rules R1–R5)
Mega Crit's Workshop rules prohibit native code/scripts (R1), launching processes (R2), downloading or loading code/DLLs at runtime (R3), and plan to restrict filesystem access outside `ModStorage` (R5). The following clients live outside the game:

1. **Command-Line Tool (`cairn-cli` — built first, before any mod work):**
   - Proves the server end-to-end before any mod work begins.
   - Supports OIDC PKCE loopback sign-in (opening the user's browser, supporting passkeys) and PATs.
   - Bulk-imports historical `.cairn` and `.run` archives, lists/downloads runs, uploads local game builds later, and provides server admin commands (storage quotas, PAT creation/revocation, restoring or hard-deleting runs, per-user data export, user removal, failed-upload/storage inspection).
2. **Standalone C# Desktop App (Version 3):**
   - Built on `src/Cairn.Client/` and `src/Cairn.Tape/` (e.g., Avalonia or local web UI + C# launcher).
   - Owns everything a Workshop mod cannot safely do: downloading and materializing game + mod loadouts, launching the exact STS2 build into `CairnPlayback` for any historical tape, managing multiple active `current_run.save` / `current_run_mp.save` slots and writing semantically merged `progress.save` outside Steam Cloud races, and hosting the full Run History Plus–grade search UI + Spire Codex–style stats dashboard (avoiding duplicating complex search UI in Godot).
3. **`sts2env` Integration (Version 3, optional `testing` extension):**
   - Moves build/mod archiving and regression tape corpora/manifests to Cairn Server (replacing manual `solomon` `fetch-build.sh` and `sync-inputs.sh` workflows).
   - Keeps local machine concerns inside `sts2env`: hard-linked `envs/<name>/game` sandboxes, the 4-game PC concurrency slot queue, `--fastmp` co-op port locking, headless game execution, and sealed VM execution on `solomon`.
4. **Agents / MCP (Version 3, optional `mcp` extension):**
   - Exposes a Streamable HTTP `/mcp` endpoint with read-only tools (`search_runs`, `get_run_detail`, `get_player_stats`, `inspect_tape`, `list_loadouts`) backed by the exact same typed `RunFilter` AST and per-user access checks.
   - Because Authelia does not support OAuth Dynamic Client Registration (DCR), self-hosters register a static MCP client ID in Authelia (or authenticate MCP clients with scoped PATs).

---

## Auth Server & Security

### OIDC Primary (Authelia First) & Token Lifecycle
- **OIDC required in v1:** Authelia is the first reference provider. Any authenticated user accepted by the OIDC provider is auto-provisioned a Cairn account on first sign-in. Standalone local auth can be added later as a secondary ASP.NET Core authentication scheme without adding a custom auth wrapper prematurely.
- **Sign-in flows:**
  - **OAuth 2.0 Device Authorization Grant (RFC 8628):** Used by `CairnSync` (opens Authelia's `verification_uri_complete` via `ModHelper.OpenLink` and polls over HTTPS — no local socket listener inside the game) and headless machines. Works with passkeys because approval happens in a real browser.
  - **Authorization Code + PKCE (localhost loopback):** Used by `cairn-cli` and the standalone app on desktop machines.
  - **Personal Access Tokens (PATs):** User-created, revocable, SHA-256 hashed tokens with narrow scopes for scripts, `sts2env`, CI, and MCP fallback.
- **Token verification:** Clients always treat tokens as opaque; the server validates them.
  - Because Authelia issues opaque access tokens by default unless configured for JWTs, our reference Authelia configuration enables **short-lived JWT access tokens** validated locally via JWKS, paired with multi-week refresh tokens. Optional cached RFC 7662 token introspection can be added later if an operator needs opaque-token IdP support.
- **`ModStorage` token threat model:** Other loaded mods can read files inside a mod's `ModStorage`. Therefore, tokens persisted by `CairnSync` must carry **narrow scopes** (upload/download own runs only — never admin, quota, or hard-delete rights) and be trivially revocable via CLI/OIDC.

### Untrusted Input & Hostile Tape Defense
- Every uploaded `.cairn` tape is treated as untrusted and parsed through `src/Cairn.Tape/` enforcing [`format/spec.md`](../../../format/spec.md) §6.4 limits (**8 MiB** tape/tail, **2 MiB** header, **128 MiB** decompressed body, **96** CBOR nesting depth) plus a strict parse timeout. A failing tape never blocks the upload queue.
- **Forward compatibility (newer Recorder than server):** If an upload has valid 8-byte `CAIRN` magic and passes the ≤8 MiB size cap, but uses a newer format version or unknown required capability the server cannot yet parse, the server stores it with `parse_status = UNSUPPORTED_VERSION` so backups are never lost, and re-parses it after the server is upgraded. Truly malformed/corrupt files are still rejected immediately (`422`).
- **Sanitized text & logs:** Player names, seeds, mod names, and error texts are treated as untrusted plain text. Server logs never record bearer tokens, PATs, Steam tokens, Steam IDs, or player names.

---

## Cairn Server & APIs

### Runtime & Repository Placement
- **Language & runtime:** C# / ASP.NET Core on **.NET 10 (LTS)** (supported through November 2028; .NET 9 reached EOL on 2026-11-10). Shared libraries (`src/Cairn.Tape/`, `src/Cairn.Client/`) target `net9.0` for STS2 mod compatibility and are referenced directly by the `.NET 10` server and CLI.
- **Location:** `server/` inside `jacobmetrick/cairn` with its own `server/t0.ps1` integrated into `tools/check-touched.ps1`.

### Wire Protocol: `.proto` + ASP.NET Core JSON Transcoding + gRPC-Web
All RPC APIs are defined once in canonical `.proto` files and implemented once in ASP.NET Core `ServiceBase` classes, served over **one HTTP/1.1 port** (working identically on plain `http://` home LANs and HTTPS, behind any reverse proxy, without requiring native HTTP/2 gRPC):

- **JSON (REST) via ASP.NET Core JSON Transcoding:** Idiomatic HTTP paths (e.g. `GET /v1/runs`, `POST /v1/tapes:register`) returning `application/json` and standard HTTP status codes (`200`, `400`, `401`, `403`, `404`, `409`, `413`, `422`, `429`). Used by `CairnSync` (`System.Text.Json`), `curl`, PowerShell, and web UIs.
  - `WriteInt64sAsStrings = true` is enabled from day one for standard Protobuf JSON fidelity.
  - Explicit `MaxRequestBodySize` (e.g. 1–2 MiB) is enforced on JSON RPC routes (since gRPC's default 4 MB limit does not apply to transcoded JSON).
  - Unknown fields from newer clients are ignored safely.
- **Binary Protobuf via gRPC-Web:** Generated typed `Client` classes + Microsoft's `GrpcWebHandler` over HTTP/1.1 (`/cairn.v1.<Service>/<Method>`, `application/grpc-web`). Used by `cairn-cli`, the standalone C# app, and `sts2env`. Because gRPC-Web returns HTTP `200` with `grpc-status` inside the response, server-side structured logging explicitly records gRPC status codes.
- **Raw HTTP binary transfers (outside gRPC):** Used for all file payloads (`.cairn`, `.run`, saves, mods, game builds) and public share links.

### Unified Two-Step File Uploads & Raw Downloads
Every file type uses the exact same ingestion contract:

1. **Upload bytes:** `PUT /v1/files/{sha256}` (raw `application/octet-stream`).
   - Streams to a unique temporary file, computes SHA-256 on the fly, verifies it matches `{sha256}`, atomically renames into content-addressed storage, and records `(user_id, sha256)` ownership (`ON CONFLICT DO NOTHING` for safe retries and concurrent uploads).
   - Never reveals whether another user already uploaded the same hash.
   - Resumable `PATCH /v1/files/{sha256}` layers onto the same endpoint in v3 for large build files (2.2 GB `.pck`, 0.9 GB `.exe`).
2. **Register metadata:** Batch RPC calls (`RegisterTapes`, `RegisterRunFiles`, and later `RegisterBuild`) referencing uploaded hashes.
   - Accepts only hashes the caller uploaded.
   - Unregistered orphan blobs older than 24 hours are reclaimed by background GC.
3. **Download bytes:**
   - Authenticated: `GET /v1/files/{sha256}` (or `GET /v1/tapes/{tape_id}/download`) with `Range`, `ETag`, and `Content-Disposition: attachment`, verifying caller ownership or an explicit access grant.
   - Public (v1.1): `GET /v1/shares/{token}/{filename}.cairn` — unguessable revocable token, rate-limited from day one, strictly capability-14 `.cairn` tapes only (never `.run`), directly consumable by `CairnPlayback`'s `Open from link…`.

### API Surface by Milestone

- **Version 1:**
  - `GET /v1/info` — server version, `min_client_version`, `max_tape_bytes`, enabled extensions/features.
  - `AuthService` — `WhoAmI`, `RegisterMachine`, `UpsertProfileBinding`, `CreateToken`, `ListTokens`, `RevokeToken`.
  - `FileService` — raw `PUT /v1/files/{sha256}`, raw `GET /v1/files/{sha256}`, `CheckMyFiles(sha256s[])` (answers only for caller's own blobs).
  - `RunsService` — `RegisterTapes`, `RegisterRunFiles`, `ListRuns(page_size, page_token, since_sync_seq)` (date-ordered, returning nested take-over branches, soft-delete tombstones since `since_sync_seq`, and whether other co-op seats exist), `GetRun`, `SoftDeleteRun`, `RestoreRun`, `HardDeleteRun`, `EmptyTrash`.
  - `AdminService` (CLI-driven) — per-user quota configuration, storage/failed-upload summary, user data export, full user removal.
- **Version 1.1:**
  - `ShareService` — `CreateShareLink(tape_id, expires_in?)`, `RevokeShareLink`, raw `GET /v1/shares/{token}/{filename}.cairn` with per-IP/global rate limits.
- **Version 2:**
  - `RunsService.ListRuns` extended with a typed `.proto` `RunFilter` AST (full Run History Plus parity: outcome, characters, game modes, player count range, relics with `MATCH_ALL`/`MATCH_ANY`; plus cards, modifiers, ascension range, date range, game versions, seed prefix, `has_tape`, `killed_by_encounter`; sorts by date, badges, run time, relic count, card count, floor, ascension, score; keyset pagination). Optional text query syntax (e.g. `char:ironclad relic:dead_branch`) compiles into the same `RunFilter` AST.
  - `RunsService.AggregateRuns(RunFilter, group_by, measures)` — Spire Codex–style win rates, card pick/skip/win rates, relic win rates, and encounter damage/death rates, always scoped to the caller's own seat.
  - `CoopAccessService` — per-run access grants, `trusted_teammates` management, Steam OpenID account verification.
- **Version 3 (Optional Extensions — Off by Default):**
  - `SavesService` — multi-slot `current_run.save` / `current_run_mp.save` with `expected_revision`/`ETag` optimistic concurrency, plus semantic `MergeMetaProgress` (noting profile-reset edge cases and Steam Cloud coexistence to be validated before implementation).
  - `LoadoutsService` — `RegisterGameBuild`, `RegisterModBuild`, `ResolveLoadout`, and "what builds/mods do my tapes need vs. what is missing".
  - **Steam Downloader Extension:** Off by default; hard-refuses to start if `IsPublic = true` or if no external encryption key is configured. Uses `SteamKit2` (LGPL 2.1, `.NET 10`) in a separate module usable by both server and standalone app (never in a mod). Users connect their own Steam account via QR code; refresh tokens (never passwords) are encrypted with AES-256-GCM bound to `user_id` via an external key outside the DB/backup, with an optional **ephemeral mode** (memory-only for one job, never saved to disk). Jobs run 1-at-a-time globally with polite backoff, disk-space checks, cancellation, and resume. User-initiated by default (auto-archiving new builds off by default), with explicit disclaimers noting Valve Subscriber Agreement §4.B/§4.C risks and that server admins can access the host machine. Downloaded builds belong strictly to the fetching user (same proof-of-access rule as uploads).
  - **`sts2env` Testing Extension & MCP Extension:** Config-gated ASP.NET Core modules.

---

## Database, File Storage & Operations

### Postgres & Data Access
- **Postgres holds metadata and analytics only — no file blobs.**
- **EF Core (`Npgsql.EntityFrameworkCore.PostgreSQL`)** is used for CRUD, v1 listings (`.AsNoTracking()` by default on reads), and migrations.
- **Raw parameterized `Npgsql` SQL** is used for v2 `AggregateRuns` stats and complex analytics (with per-seat `GIN`-indexed `TEXT[]` arrays on `run_players` for `relic_ids @> $1` Match All and `relic_ids && $1` Match Any, plus keyset pagination).
- **Authoritative vs. rebuildable state:**
  - *Authoritative (must be backed up):* `users`, `user_identities`, `user_platform_accounts`, `api_tokens`, `machines`, `profile_bindings`, `user_blobs` (who uploaded which file, when, and from which machine), soft/hard delete states & hard-delete record-hash tombstones, quotas, and (v1.1/v2+) `share_links`, access grants, and `trusted_teammates`.
  - *Rebuildable from stored blobs:* `runs` grouping, `tapes` parsed headers/indices, `run_files` parsed summaries, and (v2) `run_players`, `run_cards`, `run_relics`, `run_floors`.
- **Clock safety:** Store both the player's run `start_time` and server `received_at`, but drive all incremental sync (`since_sync_seq`) from a monotonic Postgres sequence (`sync_seq BIGINT`), never wall-clock timestamps.
- **Startup migrations:** Run automatically at server startup behind a Postgres advisory lock (`pg_advisory_lock`), with a config flag (`AutoMigrate=false` / `--migrate-only`) for cautious operators. The server refuses to start against a database schema newer than itself.

### File Storage (`IBlobStore`)
- Backed by a small `IBlobStore` interface: content-addressed local filesystem (`blobs/sha256/aa/bb/<hash>`) first, with an S3-compatible backend (R2/MinIO/S3) as a future swap.
- **Game build deduplication (v3):** Builds are stored via content-addressed manifests rather than monolithic 3 GB archives. Before storing the first build, we will measure dedup ratios across 3–4 archived STS2 builds on `solomon` (`v0.111.1`, `v0.114.0`, `v0.115.0`) comparing whole-file manifests against deterministic **FastCDC (~1 MB)** chunking on the 2.2 GB `.pck` + 0.9 GB `.exe` (preferring FastCDC over Steam-proprietary chunk boundaries if chunking pays off, so CLI copies, archive imports, and SteamKit2 fetches all deduplicate identically against one another).

### Quotas, Deletion & Backup/Restore
- **Storage quotas:** Separate configurable limits for run files and (in v3) ~3 GB game builds. When a user hits their quota, uploads are refused cleanly (`507`/`413`) without deleting anything; `CairnSync` keeps local tapes, notifies the player once, and retries later.
- **Soft vs. hard deletion:** Soft delete hides runs across all synced machines, is reversible, and still counts toward the user's quota until explicitly emptied. Hard delete removes server metadata/blobs (once unreferenced) and stores the tape's record content hash as a tombstone so other machines cannot silently re-upload it. Deleting a local file never deletes the server's copy, and syncing never deletes files from `CairnRecorder`'s folder.
- **Backup & restore consistency:** Because blobs are immutable and written to disk *before* their Postgres rows are committed:
  1. Pause orphan/hard-delete blob GC.
  2. Run `pg_dump` on Postgres.
  3. Snapshot or `rsync` the blob directory.
  4. Resume blob GC.
  Any blob written after the DB dump is harmless orphan data (reclaimed later by 24h GC), never a dangling DB reference. Restore documentation explicitly warns that restoring an older backup resurrects runs hard-deleted since that backup.
- **Health & diagnostics:** `/healthz` endpoint for Docker, sanitized structured logs (zero tokens, Steam IDs, or player names), and CLI commands reporting per-user storage usage, trash size, and failed/unparsed uploads.

---

## Infrastructure, Testing & Rollout Plan

### Deployment
- Reference `server/deploy/docker-compose.yml` vending `cairn-server` + `postgres` + `authelia` (with a working JWT-configured OIDC client example) + reverse-proxy guidance.
- Automated multi-arch Docker image releases (`linux/amd64`, `linux/arm64`) published alongside server releases.

### Testing Strategy
- **Local `server/t0.ps1` (fast, zero Docker/Postgres required on the dev PC):** `dotnet build`, formatting check, unit tests, `src/Cairn.Tape/` ingest & hostile conformance vector checks (`format/vectors/hostile-*.cairn`), and in-process JSON Transcoding + gRPC-Web HTTP tests.
- **CI / `solomon` integration suite:** Real Postgres (EF Core migrations, `sync_seq`, co-op grouping, hash-isolation, concurrent `PUT` races, backup/restore) + real Authelia OIDC Device Flow / JWT tests.

### Pre-Implementation Spikes (Phase 0)
1. **Authelia Device Flow + JWT spike:** Run Authelia in Docker, verify RFC 8628 Device Flow from a small C# program, confirm JWT access token validation in ASP.NET Core and multi-week refresh token renewal.
2. **Mod integration spike:** Verify `CairnPlayback` reliably reads `CairnSync`'s eagerly initialized `ModStorage` regardless of load order, and prototype the versioned zero-dependency `"Play this tape"` handoff.
3. *(Deferred until v3)* **SteamKit2 & FastCDC dedup spike:** QR sign-in + measure whole-file vs. ~1 MB FastCDC overlap across 3–4 archived STS2 builds on `solomon`.

### Implementation Order
1. **Server Core (v1):** `.NET 10` solution in `server/`, `.proto` definitions + JSON Transcoding & gRPC-Web + raw `/v1/files/{sha256}`, EF Core schema + migrations, `IBlobStore`, `src/Cairn.Tape/` validation & `UNSUPPORTED_VERSION` handling, OIDC JWT auth + PATs, `ListRuns` (`sync_seq`, nested branches), soft/hard delete + tombstones, quotas, `/v1/info`, `/healthz`, Docker Compose + Authelia config.
2. **Shared Client & CLI (`src/Cairn.Client/` + `cairn-cli`):** PKCE loopback & PAT auth, unified upload, incremental sync, bulk import, and admin commands — proving the entire server before writing mod UI.
3. **`CairnSync` Mod + `CairnPlayback` Integration:** Device Flow sign-in, per-profile mapping, one-time earlier-runs prompt, automatic finished-run backup, local cache mirror read by `CairnPlayback`.
4. **v1.1 Public `.cairn` Links:** Revocable unlisted links, capability-14 enforcement, rate limiting, verified end-to-end with `CairnPlayback`'s `Open from link…`.
5. **v2 Search, Stats, Live Browsing & Trusted Co-op:** Typed `RunFilter` AST, per-seat `GIN` indexes, `AggregateRuns` (raw `Npgsql` SQL), `CairnSync` live browse/share/delete screen + versioned Playback handoff, Steam OpenID account verification & trusted co-op teammates.
6. **v3 Standalone C# App & Optional Extensions:** Desktop app (full search/stats UI + loadout launcher), build/mod manifests, SteamKit2 extension, unfinished `.tail` sync, active `current_run*.save` & semantic meta-progress sync, `sts2env` extension, MCP extension, S3 `IBlobStore`, standalone accounts.
