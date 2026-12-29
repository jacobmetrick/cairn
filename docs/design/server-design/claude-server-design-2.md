# Cairn Server design (draft 2)

Written by Claude on 2026-12-28. It replaces [`gemini-server-design-1.md`](gemini-server-design-1.md) (draft 1), which merged the user's
[`server-design.md`](server-design.md) with the review rounds. It uses the user's answers of 2026-12-28.

**How to read it:** plain text is decided by the user, or was agreed in the reviews and not objected to. *(Suggested)* marks a proposal the user has not
confirmed. Section 14 lists what changed since draft 1.

**Sign-in works differently from draft 1** (section 6.1), as the user agreed. Draft 1's way would limit which sign-in providers people can use.

## 1. What it is

A server that people host themselves to keep, sync and look through their Slay the Spire 2 runs. It stores `.cairn` tapes and the game's `.run` files for several
users and several computers. Later it also keeps unfinished runs, mods and game versions.

- It is a separate product from the public bug-report server in `old-server/`. That folder is removed when work on this server starts.
- Bug reports wait until there is a public instance.
- The code goes into `server/` in this repository.

## 2. Versions

| Version | Contents |
|---|---|
| **1: archive and sync** | Upload finished tapes and `.run` files from the mod or the command line. Several users per server and per game install. Sync tapes to every computer, where Playback lists them. List by date. Soft and hard deletion. Limits per user, backup and restore, admin commands. Docker image and compose example |
| **1.1: public links** | A link to one tape that anyone can open, and that can be withdrawn |
| **2: search and stats** | Search with everything Run History Plus can do, and more. Statistics. Browsing the server inside the game. Sharing with co-op teammates |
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

    R -->|tapes| S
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
| Server | C#, ASP.NET Core, .NET 10 |
| Code shared with the mods | `src/Cairn.Tape/` and the new `src/Cairn.Client/`, both able to build for .NET 9, which the game uses |
| Data about runs | Postgres |
| Files | On disk, named by SHA-256, behind a small interface so that S3 can follow |
| Protocol | `.proto` definitions, served as JSON and as gRPC-Web. Files as plain HTTP |

## 4. Runs, tapes and files

### 4.1 The four things the server stores

| Thing | What it is | Belongs to |
|---|---|---|
| **File** | Bytes, stored once under their SHA-256, never changed | Every user who uploaded it, each on their own |
| **Tape** | One recording: one player's seat in a run, or a branch made by Take over | The user who uploaded it |
| **Run file** | The game's `.run`, at most one per user and run | The user who uploaded it |
| **Run** | One play of the game. It groups tapes and run files, and can always be worked out again from them | Nobody |

- **A tape keeps its original file name.** Playback uses the name to recognise duplicates, and branches refer to their source by it.
- **The same recording can have two file hashes,** because the Recorder compresses a finished tape again. Two finished tapes with the same content hash (index key 5) are one recording, and the
  recompressed one is kept.
- **Different recordings are never merged or overwritten.** If one run was continued on two computers, both tapes stay.
- **The mod can't send the original `.run` bytes,** as the game only gives it the parsed content. If the command-line tool later uploads the original, that one wins.

### 4.2 Which files belong to one run

- **A tape's start time** is header key 146 key 1 if present, else the one in the index's claims, else run params key 9. That is the format's own rule (spec 5.13). It matters because a co-op run
  continued from the host's save ends with a different start time than the header's.
- **Solo:** same seed, character, game mode and start time.
- **Co-op:** same seed, characters, ascension, acts and number of players, with different seats, and start times close together. *(Suggested: within 15 minutes, as a setting. Each computer uses its own clock.)*
- **Branches** are runs of their own, listed under the run they came from.

A match only groups runs in lists. **It never gives access,** because anyone can make a tape with a known seed and time.

### 4.3 Your runs and other people's

A user may upload a tape that someone else played, for example one a friend sent. It is marked **"not mine"** at upload. The mark is stored from version 1, so that those tapes never count in the
statistics of version 2.

- The mod uploads only what the Recorder made, so its uploads are always "mine".
- The command-line tool has an option for it. The mark can be changed later.
- In co-op, only the seat you played counts for you.

### 4.4 Who can read what

In version 1, only the user who uploaded a file can read it. If two users upload their own seats of one co-op run, each sees that the other tape exists, and whose it is, but can't open it.

Knowing a file's hash gives nothing. The server only confirms, registers or returns files that the caller uploaded, and never says that it already had a file from someone else.

## 5. Mods and tools

### 5.1 CairnSync, the new mod

Name "Cairn Sync", ID `CairnSync`. Both are final. It uploads, downloads and holds the sign-in. The Recorder never touches the network.

**Profiles.** Each game profile of each Steam account, modded ones included, can be connected to its own Cairn user. A profile that isn't connected uploads nothing. Connecting it to another user only affects later uploads.

**Which profile played a tape?** Tapes don't say, and the Recorder keeps the tapes of all profiles in one folder. So:

- **New runs:** CairnSync notes the current profile when a run ends.
- **Better, if the Recorder writes the profile into the tape** *(suggested)*: this also covers runs played before CairnSync was installed, and tapes whose `.run` is gone. See below.
- **Earlier runs:** it looks for a `.run` with the same seed and start time in each profile. After the first sign-in it asks once, with the number: "Upload your 312 earlier runs too?"
- **Tapes with no matching `.run`** are left out, for example when that profile was deleted. The mod shows how many there are. The command-line tool can upload them.

**The profile in the tape** *(suggested)*. The game tells mods the current profile, so the Recorder can add its number, and whether it is a modded one, to the header. It is a small addition to the format and only helps
tapes recorded from then on, so it is worth releasing before the server is ready.

- It only means something on the computer and Steam account that made the tape. Anywhere else it is ignored: profile 2 in a friend's tape is not your profile 2.
- It is no proof of who played, and gives no access. It only picks the user to upload to, and players can change that.
- A branch made by Take over copies its source's header, so it must get the profile of the player who took over.
- A deleted profile's number can be used again by someone else. If a matching `.run` says otherwise, the `.run` wins.

**Uploading.** A run is uploaded when it is finished and its tape is closed. Without a connection, or when storage is full, the tape stays where it is and the mod tries again later. It tells the player once.

**Synced tapes.** Each computer gets a copy of all the user's tapes. At about 43 KB each, 1,000 runs take about 43 MB.

- CairnSync keeps one folder per Cairn user, plus a small file that says which profile belongs to which folder.
- It doesn't download tapes that the Recorder on this computer already has.
- It never changes or deletes the Recorder's files. Clearing its copies never deletes anything on the server.
- Runs that have only a `.run` are stored on the server, but don't show up on other computers in version 1.

### 5.2 Changes to CairnPlayback

Playback lists CairnSync's tapes next to the Recorder's, **but only those of the current profile's user.** Today it shows every tape it finds in every profile. Without this rule, three people sharing a
computer would see each other's synced runs. The Recorder's own tapes stay mixed on that computer, as they are now.

CairnSync must open its storage when it loads, as the Recorder does. Otherwise Playback can't read it safely.

### 5.3 cairn-cli, the command-line tool

It is built before the mod and proves that the server works. It signs in, imports folders of tapes and `.run` files, lists, downloads, deletes and restores runs, exports all of a user's data, and runs the admin commands.

### 5.4 Shared client code

`src/Cairn.Client/` holds uploads, syncing and the local copies, compiled into the mod like `Cairn.Tape`. The mod talks JSON with the game's own `System.Text.Json`, so it ships no extra libraries
that could clash with other mods. The command-line tool uses the generated gRPC-Web client.

## 6. Signing in

### 6.1 One way for every client and provider

The actual login always happens at the provider, for example Authelia. The Cairn server never sees a password or passkey. It sends the browser there, like any website with "Sign in with…", and learns who signed in. The mod and the tool only talk to the Cairn server:

1. The mod or tool asks the server for a sign-in and gets a short code and a web address.
2. It opens that address in the browser. On a computer without a browser, the user opens it elsewhere.
3. The user signs in at their provider. Passkeys work, as this is a normal browser.
4. The server's page asks: "Connect *Cairn Sync* on *Desk PC*, profile 1, as *alice*?" It shows the same code as the game, and offers to use another account.
5. The mod, which has been asking the server meanwhile, receives its token.

**Why not draft 1's way?** There, the mod and tool signed in directly at the provider and the server checked the provider's tokens. That needs a provider with device sign-in, readable (JWT) access tokens and
custom permissions. Authelia can do these with extra setup, but its [access tokens are not JWTs by default](https://www.authelia.com/configuration/identity-providers/openid-connect/clients/), and other providers differ.

| | This design | Draft 1 |
|---|---|---|
| What the provider must support | An ordinary OIDC website sign-in | Device sign-in, JWT access tokens, custom permissions |
| What the player enters | The server's address | The same, if the server passes on the provider's details |
| Ways to sign in that we build | One, for mod and tool | Two: device flow and a local redirect |
| Three profiles on one computer | The page shows which user is being connected | The browser may silently reuse the first user |
| Disconnecting one computer | At once, on the server | When its token runs out |
| Cost | Two small web pages, and our own tokens to look after | More setup for the host |
| A user blocked at the provider | Keeps access until the token ends or an admin removes them | Loses access within a short time |

ASP.NET Core has the [website sign-in built in](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/configure-oidc-web-authentication?view=aspnetcore-9.0). Our own tokens aren't extra work, since scripts need personal tokens either way.

### 6.2 Settings for the provider

Authelia is the documented example. Any provider with standard OIDC should work with these settings:

| Setting | Example |
|---|---|
| Provider address, client ID, client secret | `https://auth.example.com`, `cairn`, … |
| Permissions to ask for | `openid profile groups` |
| Which claim makes an admin | Claim `groups` contains `cairn-admins` |
| Who may use the server (optional) | Claim `groups` contains `cairn-users`. Left out: everyone the provider lets in |

- The server reads claims from the ID token and also asks the provider's user info address. Authelia, for one, gives [groups only there by default](https://www.authelia.com/integration/openid-connect/openid-connect-1.0-claims/).
- A user is recognised by the provider's address and their permanent ID there, never by name or email.
- The first sign-in creates the Cairn user.

### 6.3 Tokens *(suggested)*

- **Random strings,** stored on the server only as a hash. One per computer and profile, each revocable on its own.
- **They end** after 90 days without use.
- **Limited rights,** because other mods can read the mod's files:

| Right | Mod | Command line | Personal token |
|---|---|---|---|
| Read and upload your runs, soft-delete and restore them | Yes | Yes | If chosen |
| Hard-delete, manage your tokens | No | Yes | If chosen |
| Admin | No | Admins, after signing in within the last day | No |

Later features that need more, such as making public links in the game, get their own right, which the sign-in page names.

### 6.4 HTTPS is required

The server must be reached over HTTPS, even at home, so hosting it needs a domain name and a certificate. Authelia needs [the same](https://www.authelia.com/configuration/session/introduction/). The server itself
speaks plain HTTP behind the proxy that handles HTTPS. Two settings allow plain `http://` for testing only: one on the server and one in the client. A server on a home network is fine, as CairnSync accepts private addresses for the server the player typed in.

## 7. Admins

An admin runs the server for its users. In the software they can:

- see the users, how much each one stores, and failed or unreadable uploads
- set storage limits
- revoke a user's tokens, or block a user
- export a user's data, or remove a user with all their files

**What they can't do:** open other users' runs through the API. This isn't protection from the host, though: whoever runs the machine can read its disk.

**Who is an admin** is decided at the provider, never in Cairn. The claim named in the settings (6.2) makes someone an admin. With Authelia and LLDAP that is membership of an LLDAP group. For a provider without
groups, the same setting can name another claim, such as the user's permanent ID there.

Admin rights are checked again at each sign-in, and last a day at most (6.3). In version 1 there is no admin website, only commands. Settings about the server itself, such as the provider or optional parts, are in its configuration and not open to admins over the API.

## 8. The API

One port, HTTP/1.1. Every call is defined once in `.proto` files.

- **JSON** at ordinary addresses, such as `GET /v1/runs`, for the mod, scripts and any website.
- **gRPC-Web** for the command-line tool and the later app.
- **Plain HTTP** for files.
- **Settings to get right from the start:** a size limit for JSON calls, which isn't there by itself, large numbers written as text (`WriteInt64sAsStrings`), and gRPC errors in the log.

### 8.1 Uploads

1. `PUT /v1/files/{sha256}` sends the bytes. The server checks the hash while writing to a temporary file, then moves it into place. Sending the same file twice is harmless.
2. `RegisterTapes` or `RegisterRunFiles` says what the files are, many at a time. The answer is given for each file, so one bad tape doesn't stop the rest.

A file that nobody registers is deleted after a day. Every later kind of file uses the same two steps.

### 8.2 Calls in version 1

| Service | Calls |
|---|---|
| Info | `GET /v1/info`: server version, oldest client that still works, size limits, optional parts, server ID (section 9.2) |
| Sign-in | Start, poll, sign out. Two web pages |
| Account | Who am I, computers and profiles, create, list and revoke tokens |
| Files | `PUT` and `GET /v1/files/{sha256}`, "which of these have I already uploaded" |
| Runs | Register tapes, register run files, list by date, get one, change the "not mine" mark, soft-delete, restore, hard-delete, empty the trash |
| Sync | `ListChanges(after)` |
| Admin | Section 7 |

**Deleting and restoring act only on the caller's own files.** A run has no owner, so "delete this run" means "delete my tape and my `.run` of it". A teammate's files stay. Branches also stay, as they are runs of their own.

Starting a sign-in and polling need no token, so both get a limit on requests from the start.

## 9. Syncing and deleting

### 9.1 What changed

Listing by date and asking what changed are separate calls, as one list can't be in both orders.

`ListChanges` returns everything of the caller's that is new, changed, soft-deleted or hard-deleted since a number the client remembers. That number is **a counter for each user, raised in the same transaction as the
change.** A plain Postgres sequence isn't safe here: a [lower number can become visible after a higher one](https://dev.to/yugabyte/no-gap-sequence-in-postgresql-and-yugabytedb-3feo), and a client that had
already read the higher one would miss it for good.

### 9.2 After restoring a backup

A restored server is back at an older count, so clients would miss changes. The server therefore has a random ID, and the restore command gives it a new one. A client that sees a new ID starts syncing from the beginning.

It then deletes nothing by itself. Runs uploaded after the backup may exist only on the players' computers, so clients offer their tapes to the server again.

### 9.3 Soft deletion

- The run disappears from lists. CairnSync removes its copies on all computers.
- **On the computer that recorded it, Playback still lists it,** as the Recorder's file is still there. That is accepted for version 1 and may change later.
- It can be restored until the user empties the trash, and counts towards their limit until then.

### 9.4 Hard deletion

- The user's entries are removed at once, and the bytes too unless another user also uploaded them.
- The server remembers what was deleted, so that another computer doesn't upload it again:

| Deleted | Remembered by |
|---|---|
| Tape | Its content hash, so a recompressed copy is recognised too |
| Tape the server can't read yet | Its file hash. Checked again by content once the server can read such tapes |
| `.run` file | The user and the run, as the mod and the original file have different bytes |

- `cairn-cli import --again` uploads a deleted run on purpose.
- Restoring an older backup brings back what was hard-deleted since. The instructions say so.

### 9.5 Full storage

Each user has a limit, which the admin sets. When it is reached, new uploads get a clear error and nothing is deleted.

## 10. Safety

- **Every upload is treated as hostile.** Tapes go through `Cairn.Tape` with the format's limits (spec 6.4) and a time limit for reading. Broken ones are refused.
- **Tapes from a newer Recorder** are kept, listed as "not read yet", and read again after a server update. They can't be shared publicly until then, as the server can't tell whether they hold account IDs.
- **Texts from files,** such as player names, seeds and mod names, are only ever shown as text.
- **Logs** never contain tokens, Steam IDs or player names.
- **Steam IDs:** co-op `.run` files contain every player's. They are never shared with other users.

## 11. Running and testing it

### 11.1 Database

- EF Core for ordinary reading, writing and database changes. Hand-written SQL through Npgsql for statistics.
- Database changes run when the server starts, one server at a time. A setting turns this off. A server refuses to start on a database newer than itself.
- **Only in the database, so it must be backed up:** users, tokens, computers and profiles, who uploaded which file under which name, "not mine" marks, deletions, limits, counters.
- **Can be worked out again from the files:** runs, and everything read from tapes and `.run` files.

### 11.2 Backup

1. Pause the clean-up of files.
2. Dump the database.
3. Copy the files.
4. Resume the clean-up.

Files are written before their database entries, so a backup in this order never misses one. Restoring ends with the command that gives the server its new ID.

### 11.3 Deployment

- A `docker-compose.yml` example with Cairn Server, Postgres, Authelia and a proxy that handles HTTPS.
- Images for `amd64` and `arm64` with each server release.
- A health address for Docker.

### 11.4 Tests

- **`server/t0.ps1`,** before each merge: build, unit tests, hostile tapes from `format/vectors/`, and calls over JSON and gRPC-Web. It needs no Docker or Postgres, **but it needs the .NET 10 SDK, and this computer has only .NET 9.**
- **On GitHub Actions,** which has Docker and is free for this public repository: real Postgres, sign-in with a real Authelia and with one other provider, simultaneous uploads, backup and restore.
- `server/` also has to be checked when `src/Cairn.Tape/` changes.

## 12. Later versions

### 12.1 Public links (1.1)

- An address with a random part, for one tape. It can be withdrawn and can have an end date.
- Tapes only, never `.run`, and only tapes that promise to hold no account IDs (capability 14).
- Limited requests from the first day.
- They work with Playback's "Open from link…" **only if the server can be reached from the internet.** Playback refuses addresses on a home network, and that stays.

### 12.2 Search, statistics and sharing (2)

- **Search:** one typed filter in the `.proto`, used by lists, statistics and MCP. It covers all of [Run History Plus](https://github.com/MaT1g3R/sts2-mods/tree/master/run-history-plus), plus cards, modifiers, ascension, dates, game version, seed, what ended the run, and whether there is a tape.
- **Statistics** in the spirit of [Spire Codex](https://github.com/ptrlrd/spire-codex), counting only seats you played.
- **In the game:** CairnSync gets a screen to browse the server and may then keep fewer copies. "Play" hands the tape to Playback through a small public method with a version number, as players update the two mods at different times.
- **Co-op sharing:** share one tape with one user, or trust a teammate for all runs you played together. Trust is proved by the owner's own `.run`, which lists the players' Steam IDs, and the teammate's Steam sign-in. Its tables are added when it is built.

### 12.3 Beyond runs (3)

| Part | Main points |
|---|---|
| Standalone app | C#. Search, statistics, loadouts, and starting the right game version with the right mods for a tape. Mods may not start programs, so this can't be a mod |
| Loadouts | A game version plus mods, each with version and file hashes. Tapes already record most of this, so the server can list what is missing |
| Steam downloads | An optional part of the server, off by default. Details in [round 3, section 4](claude-server-spec-response-3.md) |
| Unfinished runs | Tapes still being recorded. A newer one replaces an older one only if it continues it exactly |
| Mid-run saves, meta progress | Any number of saves, solo and co-op. Progress is merged by meaning, not by newest file. Needs its own design, above all next to Steam Cloud |
| sts2env | Takes builds, mods and test tapes from the server. Running games stays in sts2env |
| MCP | Read-only, optional, with the same access rules |
| Local accounts | For hosts without a sign-in provider |

**Game versions** take about 3 GB each, so they get their own limit. How to store them is decided after measuring how much several versions share.

## 13. Order of work

1. **Try the risky parts:** sign-in through a real Authelia and the server's pages, and Playback reading CairnSync's folder for the right profile.
2. **Server:** files, tapes, runs, sync, deletion, limits, sign-in, admin.
3. **Command-line tool,** which tests all of it.
4. **CairnSync,** together with the change to Playback.
5. **Public links,** then version 2.

The implementation plan splits these into small steps that can be tested, once this document is agreed.

## 14. What changed since draft 1

| Topic | Draft 1 | Now | Why |
|---|---|---|---|
| Sign-in | The mod and tool are the provider's clients | The server is, for all of them | Works with any OIDC provider |
| Admins | Not defined | Section 7 | The user's question |
| HTTPS | Plain `http://` at home as an option | Required, plain only for testing | The user's answer |
| Synced tapes | One list for everyone on a computer | By profile | Playback shows all tapes in all profiles |
| Earlier runs | Asked per profile | Also how a tape's profile is found, and a suggestion to record it | Tapes don't name it |
| Soft deletion | "Hidden on all machines" | Still listed where it was recorded | The Recorder's files are never touched |
| Hard deletion | Remembers the content hash | Also covers `.run` and unreadable tapes | They have no content hash the server can use |
| Sync counter | Postgres sequence, mixed into the list | Counter per user, own call | Changes could be missed |
| Restoring a backup | Warning only | New server ID, full sync | Clients would miss changes |
| Deleting a run | Acts on the shared run | Acts on the caller's own files | A run has no owner |
| Other people's tapes | Not covered | Allowed, marked "not mine" | The user's answer |
| File names, start time | Not covered | 4.1 and 4.2 | Playback and the format depend on them |
| Steam and game storage details | In the main text | Shortened, linked | Not needed until version 3 |

## 15. To confirm

1. **The profile in new tapes** (5.1): a small change to the format and the Recorder, ahead of the server.
2. **Smaller values:** 15 minutes between co-op start times (4.2), and tokens that end after 90 days without use (6.3).
3. **.NET 10 SDK** on this computer, before the first server code.
