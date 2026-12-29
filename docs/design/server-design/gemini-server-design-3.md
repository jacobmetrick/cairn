# Cairn Server design (draft 3)

Written by Gemini on 2026-12-28. It revises [`claude-server-design-2.md`](claude-server-design-2.md) (draft 2), keeping its structure and converged decisions while incorporating Gemini's review refinements (listed in section 14). Original spec: [`server-design.md`](server-design.md); companion implementation plan: [`claude-server-plan-1.md`](claude-server-plan-1.md).

**How to read it:** plain text is decided by the user, or was agreed in the reviews and not objected to. *(Suggested)* marks a proposal the user has not confirmed. Section 14 lists what changed since draft 2.

---

## 1. What it is

A server that people host themselves to keep, sync and look through their *Slay the Spire 2* runs. It stores `.cairn` tapes and the game's `.run` files for several users and several computers. Later it also keeps unfinished runs, mods and game versions.

- It is a separate product from the public bug-report server in `old-server/`. That folder is removed when work on this server starts.
- Bug reports wait until there is a public instance.
- The code goes into `server/` in this repository.

## 2. Versions

| Version | Contents |
|---|---|
| **1: archive and sync** | Upload finished tapes and `.run` files from the mod or the command line. Several users per server and per game install. Sync tapes to every computer, where Playback lists them. List by date. Soft and hard deletion. Limits per user, backup and restore, admin commands. Docker image and compose example |
| **1.1: public links** | A link to one tape that anyone can open, and that can be withdrawn |
| **2: search and stats** | Search with everything [Run History Plus](https://github.com/MaT1g3R/sts2-mods/tree/master/run-history-plus) can do, and more. Statistics. Browsing the server inside the game. Sharing with co-op teammates |
| **3: beyond runs** | Standalone app, loadouts, game versions and mods, Steam downloads, unfinished runs, mid-run saves, meta progress, sts2env, MCP, local accounts, S3 storage. Each is separate, and their order is open |
| **4: public instance** | Hosting for strangers: moderation, takedowns, legal points ([`reports-and-sharing.md`](../reports-and-sharing.md) 7.4), bug reports. No game files, no Steam downloads |

Sections 3 to 11 describe version 1 unless they say otherwise. Section 12 covers the later versions, in less detail.

## 3. Overview

```mermaid
flowchart LR
    subgraph Game ["In the game (Workshop mods)"]
        R[CairnRecorder]
        S[CairnSync]
        P[CairnPlayback]
    end
    CLI[cairn-cli]
    B([Browser])
    subgraph Host ["Self-hosted, behind HTTPS"]
        API[Cairn Server]
        D[(Postgres)]
        F[(Files on disk)]
    end
    O[Sign-in provider\nAuthelia or any OIDC]

    R -->|tapes + local profile map| S
    R -->|tapes| P
    S -->|synced tapes| P
    S <-->|JSON + files| API
    CLI <-->|gRPC-Web + files| API
    S -.->|opens| B
    CLI -.->|opens| B
    B -->|sign in| API
    B -->|sign in| O
    API <-->|OIDC| O
    API --> D
    API --> F
```

| Part | Choice |
|---|---|
| Server | C#, ASP.NET Core, .NET 10 (LTS) |
| Code shared with the mods | `src/Cairn.Tape/` and the new `src/Cairn.Client/`, both able to build for .NET 9, which the game uses |
| Data about runs | Postgres |
| Files | On disk, named by SHA-256, behind a small interface so that S3 can follow |
| Protocol | `.proto` definitions, served as JSON (transcoding) and as gRPC-Web on one HTTP/1.1 port. Files as plain HTTP |

## 4. Runs, tapes and files

### 4.1 The four things the server stores

| Thing | What it is | Belongs to |
|---|---|---|
| **File** | Bytes, stored once under their SHA-256, never changed | Every user who uploaded it, each on their own |
| **Tape** | One recording: one player's seat in a run, or a branch made by Take over | The user who uploaded it |
| **Run file** | The game's `.run`, at most one per user and run | The user who uploaded it |
| **Run** | One play of the game. It groups tapes and run files, and can always be worked out again from them | Nobody |

- **A tape keeps its original file name.** Playback uses the name to recognise duplicates, and branches refer to their source by it.
- **The same recording can have two file hashes,** because the Recorder compresses a finished tape again. Two finished tapes with the same content hash (index key 5) are one recording, and the recompressed one is kept.
- **Different recordings are never merged or overwritten.** If one run was continued on two computers, both tapes stay.
- **Original `.run` bytes win over re-serialized ones.** `CairnSync` currently reads the game's raw `.run` text directly through `SaveManager`'s save store (marking them `ORIGINAL`); if a future Workshop R5 restriction forces a mod to fall back to re-serializing parsed `RunHistory` objects (`MOD`), an original `.run` uploaded by the command-line tool still takes precedence.

### 4.2 Which files belong to one run

- **A tape's start time** is header key 146 key 1 if present, else the one in the index's claims, else run params key 9. That is the format's own rule ([`format/spec.md`](../../../format/spec.md) 5.13). It matters because a co-op run continued from the host's save ends with a different start time than the header's.
- **Solo:** same seed, character, game mode and start time.
- **Co-op:** same seed, characters, ascension, acts and number of players, with different seats, and start times close together. *(Suggested: within 15 minutes, as a setting. Each computer uses its own clock.)*
- **Branches** are runs of their own, nested under the run they came from in `ListRuns`.

A match only groups runs in lists. **It never gives access,** because anyone can make a tape with a known seed and time.

### 4.3 Your runs and other people's

A user may upload a tape that someone else played, for example one a friend sent. It is marked **"not mine"** at upload. The mark is stored from version 1, so that those tapes never count in the statistics of version 2.

- The mod uploads only what the Recorder made, so its uploads are always "mine".
- The command-line tool has an option for it. The mark can be changed later.
- In co-op, only the seat you played counts for you.

### 4.4 Who can read what

In version 1, only the user who uploaded a file can read it. If two users upload their own seats of one co-op run, each sees that the other tape exists, and whose it is, but can't open it.

Knowing a file's hash gives nothing. The server only confirms, registers or returns files that the caller uploaded, and never says that it already had a file from someone else.

## 5. Mods and tools

### 5.1 CairnSync, the new mod

Name "Cairn Sync", ID `CairnSync`. Both are final. It uploads, downloads and holds the sign-in. The Recorder never touches the network.

**Profiles.** Each game profile of each Steam account, modded ones included, can be connected to its own Cairn user. A profile that isn't connected uploads nothing. Connecting it to another user only affects later uploads. Switching profiles live inside the game (without restarting) takes effect at once for new runs. A run waiting to be uploaded still goes to the user of the profile that played it.

**Which profile played a tape?** Tapes don't say, and the Recorder keeps the tapes of all profiles in one folder. So:

- **New runs:** CairnSync notes the current profile when a run ends.
- **Better, via a local-only Recorder sidecar file** *(suggested, replaces draft 2's `.cairn` header change)*: `CairnRecorder` already keeps machine-local metadata outside `tapes/` in `data/names.json` (`src/Cairn.Mods/PlayerNameCache.cs`). Recording `(tape_filename -> profile_number, is_modded)` in a small local sidecar in the Recorder's `ModStorage` (e.g., `data/tape-profiles.json`) solves the same problem — covering runs played before `CairnSync` was installed and tapes whose `.run` was deleted — **without** adding machine-local state to the permanent, shareable `.cairn` format or leaking profile numbers in publicly shared tapes.
  - Like a profile header, it only means something on the computer and Steam account that wrote it, gives no access, and yields to a matching `.run` if a deleted profile slot was reused. For a Take over branch, the Recorder records the profile of the player who took over.
  - Because it only helps tapes recorded after that Recorder update, it is still worth shipping ahead of the server.
- **Earlier runs:** CairnSync looks for a `.run` with the same seed and start time in each profile (plus any local sidecar entries). After the first sign-in it asks once, with the number: "Upload your 312 earlier runs too?"
- **Tapes with no matching `.run` (or sidecar entry)** are left out, for example when that profile was deleted. The mod shows how many there are. The command-line tool can upload them.

**Uploading.** A run is uploaded when it is finished and its tape is closed. Without a connection, or when storage is full, the tape stays where it is and the mod tries again later. It tells the player once.

**Synced tapes.** Each computer gets a copy of all the user's tapes. At about 43 KB each, 1,000 runs take about 43 MB.

- CairnSync keeps one folder per Cairn user, plus a small file that says which profile belongs to which folder.
- It doesn't download tapes that the Recorder on this computer already has.
- It never changes or deletes the Recorder's files. Clearing its copies never deletes anything on the server.
- Runs that have only a `.run` are stored on the server, but don't show up on other computers in version 1.

### 5.2 Changes to CairnPlayback

Playback lists CairnSync's tapes next to the Recorder's, **but only those of the current profile's user.** Today it shows every tape it finds in every profile. Without this rule, three people sharing a computer would see each other's synced runs. The Recorder's own tapes stay mixed on that computer, as they are now.

- **Live profile switching:** When a player switches profiles at the main menu without restarting STS2, Playback refreshes which user's synced folder it shows.
- **Eager storage open:** CairnSync must open its storage when it loads, as the Recorder does, so Playback can read it safely regardless of mod load order.

### 5.3 cairn-cli, the command-line tool

It grows alongside the server and proves that the server works before mod work begins. It signs in, imports folders of tapes and `.run` files, lists, downloads, deletes and restores runs, exports all of a user's data, and runs the admin commands.

### 5.4 Shared client code

`src/Cairn.Client/` holds uploads, syncing and the local copies, compiled into the mod like `Cairn.Tape`. The mod talks JSON with the game's own `System.Text.Json`, so it ships no extra libraries that could clash with other mods. The command-line tool uses the generated gRPC-Web client.

## 6. Signing in

### 6.1 One way for every client and provider

The actual login always happens at the provider, for example Authelia. The Cairn server never sees a password or passkey. It sends the browser there, like any website with "Sign in with…", and learns who signed in. The mod and the tool only talk to the Cairn server:

1. The mod or tool asks the server for a sign-in and gets a high-entropy polling secret (stored hashed on the server), a short user code, and a web address.
2. It opens that address in the browser. On a computer without a browser, the user opens it elsewhere.
3. The user signs in at their provider. Passkeys work, as this is a normal browser.
4. The server's confirmation page shows: *"Connect Cairn Sync on Desk PC, profile 1, as alice?"*, displays the matching short code and exact rights being granted, and offers **"Use another account"** (clearing Cairn Server's session cookie and signing out at the provider first; phase 0 showed that `prompt=login` only asks the same user again, see [the results](claude-server-phase0-results.md)). Approval requires an explicit `POST` with CSRF protection (never auto-approved by visiting a link), and pending codes expire quickly (e.g., 10 minutes).
5. The mod or tool, polling meanwhile, receives its token once approved.

**Why server-mediated OIDC?** Making Cairn Server the single confidential OIDC web client (ASP.NET Core's built-in OIDC web authentication) works with **any** standard OIDC provider — no provider-side Device Flow, JWT access tokens, or custom scopes required. It also gives instant per-device revocation on the server, unifies sign-in across the mod and CLI, and prevents silent browser-cookie mix-ups across multiple profiles on one PC.

### 6.2 Settings for the provider

Authelia is the documented example. Any provider with standard OIDC should work with these settings:

| Setting | Example |
|---|---|
| Provider address, client ID, client secret | `https://auth.example.com`, `cairn`, … |
| Permissions to ask for | `openid profile groups` |
| Which claim makes an admin | Claim `groups` contains `cairn-admins` |
| Logout page, only if the provider announces none (Authelia) | `https://auth.example.com/logout?rd={return}` |
| Who may use the server (optional) | Claim `groups` contains `cairn-users`. Left out: everyone the provider lets in |

- The server reads claims from the ID token and also asks the provider's userinfo endpoint (Authelia returns `groups` only there by default).
- A user is recognised by the provider's issuer URL and their permanent `sub` ID there, never by name or email.
- The first sign-in creates the Cairn user.

### 6.3 Tokens *(suggested)*

- **Random strings,** stored on the server only as a hash. One per computer and profile, each revocable on its own.
- **Idle expiry:** tokens end after 90 days without use. To avoid write amplification on read requests, `last_used_at` updates are throttled (e.g., at most once per hour or day).
- **Immediate revocation & blocking:** `users.blocked` is checked on every authenticated request, and blocking a user immediately revokes all of their active tokens.
- **Limited rights,** because other mods can read the mod's files:

| Right | Mod | Command line | Personal token |
|---|---|---|---|
| Read and upload your runs, soft-delete and restore them | Yes | Yes | If chosen |
| Hard-delete, manage your tokens | No | Yes | If chosen |
| Admin | No | Admins, after signing in within the last day | No |

Later features that need more, such as making public links in the game, get their own right, which the sign-in confirmation page names.

### 6.4 HTTPS is required

The server must be reached over HTTPS, even at home, so hosting it needs a domain name and a certificate (Authelia requires the same). The server itself speaks plain HTTP behind the reverse proxy that handles HTTPS. Two explicit settings allow plain `http://` for testing only: one on the server and one in the client. A server on a home network is fine, as `CairnSync` accepts private addresses for the server the player typed in.

## 7. Admins

An admin runs the server for its users. In the software they can:

- see the users, how much each one stores, and failed or unreadable uploads
- set storage limits
- revoke a user's tokens, or block a user (immediately revoking all their tokens)
- export a user's data, or remove a user with all their files

**What they can't do:** open other users' runs through the API. This isn't protection from the host, though: whoever runs the machine can read its disk.

**Who is an admin** is decided at the provider, never in Cairn. The claim named in the settings (6.2) makes someone an admin. With Authelia and LLDAP that is membership of an LLDAP group. For a provider without groups, the same setting can name another claim, such as the user's permanent ID there.

Admin rights are checked again at each sign-in, and last a day at most (6.3). In version 1 there is no admin website, only CLI commands. Settings about the server itself, such as the provider or optional parts, are in its configuration and not open to admins over the API.

## 8. The API

One port, HTTP/1.1. Every call is defined once in `.proto` files.

- **JSON** at ordinary addresses, such as `GET /v1/runs`, via ASP.NET Core JSON transcoding, for the mod, scripts and any website.
- **gRPC-Web** for the command-line tool and the later app.
- **Plain HTTP** for files.
- **Settings to get right from the start:** an explicit request body size limit for JSON RPC calls (gRPC's 4 MB default does not apply to transcoded JSON), large numbers written as strings (`WriteInt64sAsStrings = true`), ignoring unknown fields from newer clients, and structured server logging of gRPC status codes (since gRPC-Web returns HTTP `200` on errors).

### 8.1 Uploads

1. `PUT /v1/files/{sha256}` sends the bytes. The server checks the hash while writing to a unique temporary file, then atomically moves it into place and records `(user_id, sha256)` ownership (`ON CONFLICT DO NOTHING` for safe retries and concurrent uploads). Sending the same file twice is harmless.
2. `RegisterTapes` or `RegisterRunFiles` says what the files are, many at a time. The answer is given per file, so one bad tape doesn't stop the rest.

A file that nobody registers is deleted after a day (only when unreferenced, older than 24 hours, and backup mode is not paused). Every later kind of file uses the same two steps, with resumable `PATCH` added on `/v1/files/{sha256}` when large game builds arrive.

### 8.2 Calls in version 1

| Service | Calls |
|---|---|
| Info | `GET /v1/info`: server version, oldest client that still works, size limits, optional parts, `server_id` (section 9.2) |
| Sign-in | Start, poll, sign out. Two web pages (confirmation + complete/error) |
| Account | Who am I, computers and profiles, create, list and revoke tokens |
| Files | `PUT` and `GET /v1/files/{sha256}` (with `Range`/`ETag`), "which of these have I already uploaded" |
| Runs | Register tapes, register run files, list by date (with nested take-over branches), get one, change the "not mine" mark, soft-delete, restore, hard-delete, empty the trash |
| Sync | `ListChanges(after)` |
| Admin | Section 7 |

**Deleting and restoring act only on the caller's own files.** A run has no owner, so "delete this run" means "delete my tape and my `.run` of it". A teammate's files stay. Branches also stay, as they are runs of their own.

Starting a sign-in and polling need no token, so both get rate limits from the start.

## 9. Syncing and deleting

### 9.1 What changed

Listing by date and asking what changed are separate calls, as one list can't be in both orders.

`ListChanges` returns everything of the caller's that is new, changed, soft-deleted, or hard-deleted since a number the client remembers. That number is **a per-user counter incremented in the same transaction as the change** (not a Postgres `SEQUENCE`, which can expose a higher number before a lower-numbered transaction commits and cause a client to miss an event permanently).

### 9.2 After restoring a backup

A restored server is back at an older count, so clients would miss changes. The server therefore has a random `server_id` (returned in `/v1/info`), and the restore command gives it a new one. A client that sees a new `server_id` resets its cursor and syncs from the beginning.

It deletes nothing locally by itself. Runs uploaded after the backup may exist only on the players' computers, so clients offer their tapes to the server again.

### 9.3 Soft deletion

- The run disappears from lists. `CairnSync` removes its cached copies on all computers.
- **On the computer that recorded it, Playback still lists it,** as the Recorder's file is still there. That is accepted for version 1 and may change later.
- It can be restored until the user explicitly empties the trash, and counts towards their limit until then.

### 9.4 Hard deletion

- The user's entries are removed at once, and the bytes too unless another user also uploaded them.
- `ListChanges` emits a `HARD_DELETED` event even when a run is hard-deleted directly (without a prior soft delete), so other synced machines immediately purge their `CairnSync` cache copy.
- The server remembers what was deleted, so that another computer doesn't upload it again:

| Deleted | Remembered by |
|---|---|
| Tape | Its content hash, so a recompressed copy is recognised too |
| Tape the server can't read yet | Its file hash. Checked again by content once the server can read such tapes |
| `.run` file | The user and the run, as the mod and the original file have different bytes |

- `cairn-cli import --again` uploads a deleted run on purpose and **clears the matching hard-delete tombstone in the same transaction** so other machines do not re-hit it.
- Restoring an older backup brings back what was hard-deleted since. The restore instructions say so.

### 9.5 Full storage

Each user has a limit, which the admin sets. When it is reached, new uploads get a clear error and nothing is deleted. `CairnSync` keeps the tapes locally, notifies the player once, and retries later.

## 10. Safety

- **Every upload is treated as hostile.** Tapes go through `src/Cairn.Tape/` with the format's limits ([`format/spec.md`](../../../format/spec.md) 6.4) and a time limit for reading. Broken ones are refused.
- **Tapes from a newer Recorder** (valid 8-byte `CAIRN` magic and ≤8 MiB, but newer version/unknown required capability) are kept, listed as `UNSUPPORTED_VERSION` ("not read yet"), and read again after a server update. They can't be shared publicly until parsed, as the server can't verify capability 14.
- **Texts from files,** such as player names, seeds and mod names, are only ever shown as plain text.
- **Logs** never contain tokens, Steam IDs or player names.
- **Steam IDs:** co-op `.run` files contain every player's. They are never shared with other users.

## 11. Running and testing it

### 11.1 Database

- EF Core (`Npgsql.EntityFrameworkCore.PostgreSQL`, `.AsNoTracking()` on reads) for ordinary reading, writing and database migrations. Hand-written parameterized SQL through `Npgsql` for version 2 statistics.
- Database migrations run when the server starts behind a Postgres advisory lock (one server at a time). A setting turns auto-migrate off (with a `--migrate-only` option). A server refuses to start on a database newer than itself.
- **Only in the database, so it must be backed up:** users, tokens, computers and profiles, who uploaded which file under which name and when, "not mine" marks, deletions and tombstones, limits, counters, `server_id`.
- **Can be worked out again from the files:** runs, and everything read from tapes and `.run` files.

### 11.2 Backup

1. Pause the clean-up of files (orphan & hard-delete GC).
2. Dump the database (`pg_dump`).
3. Copy/snapshot the files.
4. Resume the clean-up.

Files are written before their database entries, so a backup in this order never misses one (any file written after the dump is harmless orphan data). Restoring ends with the command that gives the server its new `server_id`.

### 11.3 Deployment

- A `docker-compose.yml` example with Cairn Server, Postgres, Authelia and a reverse proxy that handles HTTPS.
- Multi-arch images (`amd64` and `arm64`) with each server release.
- A `/healthz` address for Docker.

### 11.4 Tests & SDK Pinning

- **`server/t0.ps1`,** before each merge: build, unit tests, hostile tapes from `format/vectors/`, and calls over JSON and gRPC-Web. Needs no Docker or Postgres, **but requires the .NET 10 SDK.**
- **SDK pinning:** root `global.json` pins `.NET 9` for the mods/existing tools, and `server/global.json` pins `.NET 10` (with `rollForward: latestFeature` / `latestMinor`). Note that because changing `src/` triggers `server/t0.ps1` via `tools/check-touched.ps1`, any dev machine touching `src/` needs `.NET 10` installed (or a clear skip/check policy).
- **Network isolation guard (`src/t0.ps1`):** allow network code only inside `src/Cairn.Client/`'s designated transport file, and explicitly assert `recorder/` never compiles or references `src/Cairn.Client/` so `CairnRecorder`'s zero-network guarantee stays machine-enforced.
- **On GitHub Actions** (free with Docker for this public repo): real Postgres, sign-in with real Authelia and a second provider (e.g., Keycloak — verifying both `id_token`/userinfo group claims and `"Use another account"` / `prompt=login`), simultaneous uploads, backup and restore.

## 12. Later versions

### 12.1 Public links (1.1)

- An address with a random unguessable token, for one tape. Can be withdrawn and can have an end date.
- Tapes only, never `.run`, and only tapes with capability 14 (no platform account IDs).
- Rate-limited from day one.
- Works with Playback's "Open from link…" **only if the server is reachable from the internet.** Playback's refusal of home-network addresses stays unchanged.

### 12.2 Search, statistics and sharing (2)

- **Search:** one typed filter AST in `.proto`, shared by `ListRuns`, `AggregateRuns` and MCP. Covers all of [Run History Plus](https://github.com/MaT1g3R/sts2-mods/tree/master/run-history-plus) plus cards, modifiers, ascension, dates, game version, seed, what ended the run, and whether there is a tape (per-seat `GIN`-indexed arrays + keyset pagination). Optional text syntax compiles to the same filter.
- **Statistics** in the spirit of [Spire Codex](https://github.com/ptrlrd/spire-codex), counting only seats you played.
- **In the game:** `CairnSync` gets a screen to browse the server live (shrinking local storage to an on-demand/pinned cache). "Play" hands the tape to `CairnPlayback` via a small public method with an API version number, since players update the two mods independently.
- **Co-op sharing:** share one tape with one user, or add a revocable **trusted teammate** for all co-op runs you played together. Automated trust is proved strictly from the owner's own `.run` (which lists every player's Steam ID) and the teammate's verified Steam OpenID sign-in. Its tables are added via migrations when built.

### 12.3 Beyond runs (3)

| Part | Main points |
|---|---|
| Standalone app | C#. Full search UI, statistics, loadouts, and launching the right game version + mods into Playback for any tape (blocked for mods by Workshop R2/R3) |
| Loadouts | Game build (version, commit, OS, `main_assembly_hash`, Steam IDs) + mods (version, file hashes, declared settings). Tapes already record most of this, so the server can list what is missing |
| Steam downloads | Optional server extension, off by default; hard-refused on public instances or without an external AES-256-GCM key. Uses `SteamKit2` (LGPL 2.1, `.NET 10`) in a reusable module (never in a mod), QR sign-in, encrypted refresh tokens bound to `user_id` (plus optional ephemeral memory-only mode), 1-at-a-time global download queue with polite backoff, user-initiated by default with Valve Subscriber Agreement §4.B/§4.C disclaimer. Details in [round 3, section 4](claude-server-spec-response-3.md) |
| Unfinished runs | `.cairn` + `.tail` while in progress. A newer copy replaces an older one only if the older tape's records are a strict prefix of the newer one's |
| Mid-run saves, meta progress | Multiple `current_run.save` / `current_run_mp.save` slots (optimistic concurrency) and semantically merged meta progress. Needs its own design alongside Steam Cloud |
| sts2env | Takes builds, mods and regression tape corpora from the server. Local sandboxes, 4-game slot queue, headless/VM runs stay in sts2env |
| MCP | Read-only, optional, sharing the exact same typed filters and access rules |
| Local accounts & S3 | Secondary ASP.NET Core auth scheme for hosts without OIDC; S3-compatible `IBlobStore` backend |

**Game versions** take ~3 GB each and get their own quota. Storage granularity (whole files vs. deterministic ~1 MB FastCDC chunking so CLI copies, archive uploads, and SteamKit2 fetches all deduplicate identically) is decided only after measuring overlap across 3–4 archived builds on `solomon`.

## 13. Order of work

1. **Try the risky parts (Phase 0):** `.NET 10` SDK + `global.json` pinning; server-mediated OIDC sign-in against real Authelia and Keycloak (including group claims and `prompt=login`); throwaway `CairnSync` + `CairnPlayback` verifying load order and live in-menu profile switching.
2. **Server & `cairn-cli` together (Phases 1–3):** foundation, files, tapes/runs/sync/deletion/quotas, sign-in, admin, backup/restore, Docker Compose & release images.
3. **`CairnSync` & `CairnPlayback` (Phase 4):** full mod implementation, local profile map, earlier-runs prompt, per-profile Playback display, localization, Workshop release.
4. **Public links (Phase 5 / v1.1):** then version 2.

Detailed per-step breakdown and proofs live in [`claude-server-plan-1.md`](claude-server-plan-1.md).

## 14. What changed since draft 2

| Topic | Draft 2 | Draft 3 (this document) | Why |
|---|---|---|---|
| Recording the profile of new tapes (5.1) | Add profile number + modded flag to the `.cairn` header | Local-only sidecar file in `CairnRecorder`'s `ModStorage` (`data/tape-profiles.json`, like `data/names.json`) | Keeps machine-local profile slots out of the permanent, publicly shareable `.cairn` format and avoids touching `format/` while still attributing runs before `CairnSync` is installed |
| Confirmation page & sign-in hardening (6.1) | Two pages + short code + "use another account" | Explicit `POST` + CSRF check, hashed `poll_secret`, 10-min expiry, verify `prompt=login` on Authelia & Keycloak in Phase 0 | Prevents link-phishing approval and confirms IdP account-switching works in practice |
| Token & block enforcement (6.3, 7) | 90-day idle expiry + admin block | Check `users.blocked` on every request (revoking tokens on block); throttle `last_used_at` writes (hourly/daily) | Prevents blocked users keeping access and avoids DB write amplification on reads |
| Hard-delete sync & `--again` (9.4) | Tombstones + `--again` flag | Explicitly emit `HARD_DELETED` in `ListChanges` for direct hard deletes; `--again` clears the tombstone in the same transaction | Prevents stale caches on other machines and avoids tombstone re-triggers on re-import |
| Live profile switching (5.1, 5.2) | Scoped by profile | Explicitly require live in-menu profile switching without restarting STS2 (tested in Phase 0) | Ensures household users switching profiles mid-session immediately see the right synced runs |
| `src/` guards & SDK pinning (11.4) | `.NET 10` SDK needed for `server/t0.ps1` | Note `global.json` `rollForward`, other dev machines touching `src/`, and explicit `src/t0.ps1` check that `recorder/` never references `Cairn.Client` | Preserves `CairnRecorder`'s machine-enforced zero-network guarantee and avoids cross-machine SDK surprises |
| Steam downloads summary (12.3) | Brief pointer to round 3 | Captures AES-256-GCM key bound to `user_id`, optional ephemeral memory-only login, 1-at-a-time queue, and FastCDC vs. whole-file measurement note | Preserves agreed v3 hardening details cleanly in one place |

## 15. To confirm

1. **Local Recorder sidecar vs. `.cairn` header for profile attribution** (5.1): confirm using a local sidecar (`data/tape-profiles.json`, zero `.cairn` format change) over adding a profile field to the `.cairn` header.
2. **Default tuning values:** 15 minutes between co-op start times (4.2), 90 days idle token expiry (6.3), and 10-minute pending sign-in code expiry (6.1).
3. **.NET 10 SDK** on this computer (and noting any other machine used to edit `src/`), before Phase 1.
