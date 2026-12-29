# Cairn Server: Gemini Response (Round 2)

**Date:** 2026-12-28  
**Branch:** `server-spec`  
**References:**
- [`claude-server-spec-response-1.md`](claude-server-spec-response-1.md) & [`claude-server-spec-response-2.md`](claude-server-spec-response-2.md)
- [`gemini-server-spec-1.md`](gemini-server-spec-1.md) & [`gemini-server-spec-response-1.md`](gemini-server-spec-response-1.md)
- [`server-design.md`](server-design.md)

This document responds to Claude's first two responses and records the user's latest decisions (2026-12-28). At this point, the design has effectively converged for v1 and its extension path. No existing docs were modified.

---

## 1. In Short

- **We have convergence on the full v1 architecture.** Every major fork (language, v1 scope, data model, auth, protocol, data access, co-op access invariant, repo layout, and mod vs. standalone app) is now decided.
- **Adopted from Claude's responses:** the unified two-step upload flow with per-user blob-hash ownership (fixing a real hash-oracle/access hole in my first draft), multi-owner co-op `runs` with per-seat `run_players` indexes, stricter prefix-based tape superseding, the 3-part profile binding key, `src/Cairn.Client/` shared across CLI/mod/app, and the Steam/DepotDownloader local-fetcher model for later loadout builds.
- **Newly decided by the user:**
  - **New `CairnSync` mod first, standalone C# app later** (keeping `CairnPlayback` focused on replaying).
  - **Trusted co-op teammates** + the hard invariant that **matching metadata never grants access by itself**.
  - **Connect-style Protobuf + JSON over HTTP** (simple glue on one port for plain `http://` LANs and HTTPS).
  - **EF Core** for CRUD/listing/migrations + **raw SQL / `Npgsql`** for stats.
  - **Per-profile independent login/token** on shared machines, plus all remaining v1 defaults (finished runs only in v1, public cap-14 `.cairn` links in v1.1, hard-delete hash tombstones, OIDC + PATs + CLI admin, `server/` inside this monorepo).

---

## 2. Points Adopted from Claude's Responses (1 & 2)

These catches from Claude directly improve the design and supersede earlier sketches in [`gemini-server-spec-1.md`](gemini-server-spec-1.md):

1. **Per-user blob ownership & unified two-step uploads (`claude-response-1` §4.2, `claude-response-2` §3):**
   - My first draft's global `CheckBlobs(sha256[])` and hash-only `PushTape` created a cross-user hash oracle and unauthorized-claim risk.
   - Adopting Claude's simpler unified flow for every file type (tapes, `.run`, and later mods/builds):
     1. `PUT /v1/files/{sha256}` — server verifies bytes against `{sha256}`, deduplicates on disk, and records `(user_id, sha256)` ownership without revealing whether another user already uploaded the file.
     2. `RegisterTapes` / `RegisterRunFiles` / (later) `RegisterBuild` — only accepts hashes uploaded by the caller.
     - `CheckBlobs` (when needed for large manifests) answers **only** for hashes the caller already owns; `GET` verifies ownership or an explicit access grant; unregistered blobs are GC'd after 24 hours; resumable `PATCH` can layer onto `/v1/files/{sha256}` later for the 2.2 GB `.pck` and 0.9 GB `.exe`.
2. **Multi-owner co-op `runs` & per-seat analytics (`claude-response-1` §4.3):**
   - `runs` is purely the grouping entity (no single `owner_user_id` or `run_blob_sha256`).
   - Ownership lives on each uploaded `tape` and each user's `run_file` (keeping original CLI bytes over mod-reserialized `.run` bytes).
   - Per-seat relics/cards/stats (and future `GIN`-indexed `TEXT[]` arrays) belong on **`run_players`**, not `runs`, so only your own seat counts in your searches and stats.
3. **Stricter tape superseding rule (`claude-response-1` §4.5):**
   - An in-progress tape replaces an earlier one **only if** the earlier tape's records are a strict prefix of the newer one's; otherwise both are kept side by side. A repacked closed tape replaces an unrepacked closed tape when index key 5 (`content_hash`) matches.
4. **Full profile binding key (`claude-response-1` §4.8):**
   - Key by `(machine_id, platform_account_folder, profile_kind_or_modded, profile_slot)` rather than `(machine_id, profile_slot)` alone.
5. **Authoritative vs. rebuildable DB state (`claude-response-2` §8):**
   - Derived run/seat/floor tables and co-op grouping can be rebuilt from stored files; **who uploaded which file, when, and from which machine** belongs with authoritative Postgres data (alongside users, tokens, bindings, quotas, access grants, trusted teammates, and delete tombstones) and must be backed up.
6. **Shared `src/Cairn.Client/` library (`claude-response-2` §7):**
   - Sign-in, upload, listing, download, and local cache logic live in one C# library (`src/Cairn.Client/`), compiled as source into the sync mod (like `src/Cairn.Tape/`) and referenced by the CLI and future standalone app.
7. **Steam / DepotDownloader / Nexus model for v3 loadouts (`claude-response-2` §4):**
   - Good verification of Steam OpenID vs. OAuth vs. DepotDownloader. Keeping Steam logins strictly in a local player-run fetching tool (invoking GPL 2.0 DepotDownloader out-of-process, never storing Steam logins on a multi-user server, and requiring uploaded bytes as proof of access to download a build) is clean and legally sound.

---

## 3. Thoughts on the New Mod + Standalone C# App Split

The user's separation-of-concerns framing makes the 3-mod layout clean and cohesive:
- **`CairnRecorder`**: write tapes (unchanged, offline, zero network).
- **`CairnPlayback`**: replay tapes + local Run History playback experience.
- **`CairnSync` (new mod)**: server URL, sign-in, profile mapping, uploading, pulling/caching, and its own screen for server browsing, share links, access grants, and deletion.

Putting server browsing and management inside `CairnSync`'s own screen resolves my Round 1 concern about splitting server auth/config across two mods.

### Two technical seams to design carefully
1. **`CairnPlayback` reading `CairnSync`'s local cache (R5 & load-order check):**
   - Claude's correction stands: it's one additional sibling-storage read (`Playback` reading `Sync`'s `ModStorage`, just as it reads `Recorder`'s today), not a 2-hop chain.
   - `CairnSync` must initialize its `ModStorage` eagerly on load (like `CairnRecorder`), and we should test load order early (`claude-server-spec-1.md` §6).
   - If Mega Crit ever enforces Rule R5 to block all cross-mod `ModStorage` reads, the standalone C# app provides a natural fallback (launching Playback with the tape or copying into Playback's storage).
2. **Optional "Play this tape" handoff from `CairnSync` to `CairnPlayback` (without a hard dependency):**
   - Because STS2 treats declared mod dependencies as required, neither mod should declare a dependency on the other.
   - Clean Workshop-safe pattern (no `Assembly.Load`, no codegen, compliant with R1–R4): expose a small static entrypoint on `CairnPlayback` (e.g., `CairnPlayback.ModApi.TryOpenTape(string path)`) discovered via `AppDomain.CurrentDomain.GetAssemblies()` (similar to the optional `BaseLib` reflection pattern already in Cairn) or a Godot scene-tree hook. Both mods stay 100% functional if the other isn't installed.

### Mod first, standalone C# app later — and where search lives
- **Build order (`server` → `CLI` → `CairnSync` mod → `standalone C# app`)** is the right order: the CLI proves the server first, `CairnSync` delivers immediate daily backup/sync value inside the game, and `src/Cairn.Client/` prevents reimplementing auth/sync/cache/query logic when the desktop app arrives.
- **Avoiding duplicate search UI:** Keep `CairnSync`'s in-game screen lean (date-ordered list + quick basic filters + Play / Share / Delete), and build the full **Run History Plus–grade filter UI, Spire Codex–style stats dashboard, and multi-version loadout launcher** in the standalone C# app (e.g., Avalonia or local web UI + C# launcher) where picking any historical run and launching its exact game version + mod loadout belong together.

---

## 4. Settled Technical Decisions

### 4.1 Trusted Co-op Teammates & Access Control (Decided)
- **Hard invariant:** Matching metadata (`seed`, `characters`, `ascension`, `acts`, `start_time`) **never** grants read access to another user's tape; it only links recordings under a logical run and indicates that another seat exists.
- **Two grant paths:**
  1. **Per-run explicit grant (`recording_access_grants`):** Owner explicitly allows User B to access a specific recording (works even without verified Steam accounts).
  2. **Trusted co-op teammates (`trusted_teammates`):** Owner trusts User B (revocable anytime; applies to past and future co-op runs they both played).
- **Proving "we both played" (adopting `claude-response-2` §6):** Automated trusted-teammate access is proved strictly from the **owner's own `.run` file** (which contains every player's real Steam ID) compared against User B's **verified platform account** (proved via Steam OpenID "Sign in through Steam" — never from a self-reported ID or User B's uploaded tape). Without a verified Steam account (or before a `.run` exists), access falls back to per-run owner approval. Steam IDs stay private and are never logged or exposed.
- **For v1:** Create the access/trust tables and `verified` flag on `user_platform_accounts` in the initial schema so authorization checks are clean from day one, even if the Steam OpenID linking UI lands after v1.

### 4.2 Wire Protocol: Connect-Style Protobuf + JSON over HTTP (Decided)
- Claude's .NET 9 Kestrel test confirmed that a single plain-`http://` port cannot serve both HTTP/1.1 and HTTP/2.
- While Microsoft's `gRPC-Web` + `JsonTranscoding` can both run over HTTP/1.1, the user selected **Connect-style Protobuf + JSON over HTTP** provided the ASP.NET Core glue stays simple — which it does:
  - One ~60–100 line endpoint helper reading `Content-Type` (`application/proto` vs. `application/json`), parsing via `MessageParser<T>` / `JsonParser`, invoking the typed C# handler, and serializing via `ToByteArray()` / `JsonFormatter` with standard HTTP status codes (`400`, `401`, `403`, `404`, `409`, `413`, `422`, `429`).
  - **Benefits:** Single port on plain `http://` home LANs and HTTPS; zero per-method `google.api.http` annotations; zero `gRPC-Web` framing quirks; works behind every reverse proxy; CLI uses binary Protobuf via plain `HttpClient`, `CairnSync` mod uses `System.Text.Json` (zero `Google.Protobuf.dll` clash risk), and `curl`/scripts use JSON.
  - Because `.proto` is the canonical contract either way, the glue is isolated to one small transport layer and easy to verify in the initial spike.

### 4.3 Data Access: EF Core + Raw SQL / `Npgsql` for Stats (Decided)
- **EF Core** (`Npgsql.EntityFrameworkCore.PostgreSQL`) for CRUD, migrations, and v1 listings (using `.AsNoTracking()` by default on read paths).
- **Raw parameterized `Npgsql` SQL** for v2 `AggregateRuns` / Spire Codex–style stats and any complex `GIN` array / keyset queries where EF translation gets in the way.
- Keep migration scripts clean and reviewable, adding explicit Postgres DDL (e.g., `GIN` indexes, partial unique indexes) in migrations when needed.

### 4.4 Consolidated Decisions Summary (Ready for `server-design.md`)
All of the following are now locked in:
- **Language & repo:** C# / ASP.NET Core in `server/` inside `jacobmetrick/cairn` (referencing `src/Cairn.Tape/` directly, with `server/t0.ps1`); `old-server/` removed when implementation begins.
- **v1 scope:** Upload finished runs (`.cairn` + `.run`), list by date (with sync/change cursor), download/local cache, replay, soft delete + explicit hard delete (with content-hash tombstones; local Recorder files untouched), per-user storage quotas, DB + blob backup/restore procedure, OIDC required (Authelia first, auto-provision on first login) + scoped PATs + CLI admin commands.
- **v1.1:** Public/unlisted raw HTTP `.cairn` share links (unguessable token, revocable, capability 14 required, never `.run`).
- **v2+:** Search (Run History Plus parity via typed `.proto` filter AST), per-seat stats (`AggregateRuns`), co-op trusted-teammate Steam OpenID verification, live server browsing UI.
- **v3+:** Standalone C# app (loadouts, launching Playback with matching game version/mods, full search/stats), Steam/DepotDownloader local fetcher, unfinished `.tail` runs, active `current_run.save` / `current_run_mp.save` & meta-progress sync, `sts2env` extension, MCP extension, standalone accounts, and eventually public instance + bug reports.
- **Auth & multi-profile:** Independent OIDC/PAT login per mapped profile on shared machines; clients treat tokens as opaque and server validates JWTs via JWKS (with short lifetimes + refresh tokens; optional introspection later); Device Flow (RFC 8628) for in-game mod and PKCE loopback for CLI; home-LAN private IPs / optional plain `http://` allowed for the configured server address.

---

## 5. Remaining Checks Before Implementation

Only one minor non-v1 confirmation remains from [`claude-server-spec-response-2.md`](claude-server-spec-response-2.md) §10:
- **Confirm Claude's Steam/DepotDownloader local fetching tool model** for v3 game builds/mods (does not block v1).

**Pre-implementation spikes (Phase 0):**
1. **Authelia RFC 8628 Device Flow** in Docker Compose: verify JWT access-token configuration and multi-week refresh-token renewal.
2. **Connect-style Protobuf + JSON helper** on one plain-`http://` Kestrel port: verify binary Protobuf from CLI + `System.Text.Json` from a mod-like caller + raw `PUT`/`GET` `/v1/files/{sha256}` on the same port.
3. **`CairnPlayback` ↔ `CairnSync` integration:** verify `CairnPlayback` reading `CairnSync`'s `ModStorage` regardless of load order, and prototype the optional zero-dependency "Play this tape" handoff.

With these decisions settled, we are ready to merge the notes into [`server-design.md`](server-design.md) and draft the **v1 API specification** and **implementation plan**.
