# Cairn Server: review notes on the spec, round 1

Written by Claude on 2026-12-27, from the review of [`server-design.md`](server-design.md) with the user. The spec is the source of truth and
has not been changed. This file says what is decided, what is only proposed, what is still open, and what the spec would change.

- **Decided:** the user said so.
- **Proposed:** Claude's suggestion, not yet accepted.
- **Open:** needs an answer or a test. Where there is a suggested answer, it is given.

## 1. In short

A self-hosted, private archive for Slay the Spire 2 runs. The server stores `.cairn` and `.run` files for several users and several machines, and
gives them back for replay.

Version 1 is **upload, list by date, download and replay**. The server is written in C#. The biggest open question is whether syncing
goes in a new mod (proposed) or in Playback.

This is a different product from the earlier design in [`reports-and-sharing.md`](../reports-and-sharing.md), which was a public, anonymous inbox
for bug reports on Cloudflare. Self-hosting for known users removes most of its moderation, takedown and cost problems.

## 2. Decided

| # | Decision |
|---|---|
| 1 | The first version is cut down to the core pieces. Search is not one of them |
| 2 | Syncing active runs and meta progress between machines is difficult and is not in the first version |
| 3 | `.resume` in the spec means the vanilla game's own mid-run save, not a file of the Run Resumer mod. Cairn does not interact with Run Resumer |
| 4 | "No network" and "no uploads" on the mods' Workshop pages are not hard rules. The text can change when a feature needs it |
| 5 | Users configure which game profiles belong to which server user |
| 6 | Two users may upload their tapes of the same co-op run. The server recognises that they belong together |
| 7 | In a co-op run, only the seat you played counts in your stats |
| 8 | Teammates' Steam IDs in co-op `.run` files are acceptable on a private server. Noted for a public instance |
| 9 | Home networks must work: local addresses are not a reason to refuse a server |
| 10 | Deletion is soft by default. Hard deletion is a separate, explicit operation |
| 11 | The spec needs a way to back up the server itself, and storage limits per user |
| 12 | Loadouts also record mod settings. File hashes may be recorded too |
| 13 | The server checks tokens, not the clients |
| 14 | Postgres holds only metadata; files live in file storage (the user is leaning this way) |
| 15 | Matching Run History Plus's search is for later |
| 16 | The server is written in **C#**, not Rust |
| 17 | `old-server/` can be removed |
| 18 | Bug reports are parked behind the publicly hosted server, a later milestone |

## 3. Needs the user's call

Each has a suggested answer. None is accepted yet.

| # | Question | Suggested answer |
|---|---|---|
| 1 | Where does syncing live? | A new mod, "Cairn Sync", which keeps a local copy of all your tapes for Playback to show (section 4.1) |
| 2 | Who can open a teammate's tape of a shared co-op run? | Both players see that the other tape exists; its owner has to allow access. Opening it to anyone who appears to have played would trust the tape, and a tape can be forged |
| 3 | What is uploaded, and when? | Finished runs only at first, automatically once signed in and the profile is mapped. An unmapped profile uploads nothing. Unfinished runs come later, as their files keep changing |
| 4 | What does deleting do on other machines? | Soft delete hides the run everywhere and can be undone. Hard delete removes the server's files and remembers the tape's hash, so another machine can't upload it again. The Recorder's own tapes are never touched |
| 5 | How do scripts sign in? | Personal access tokens that a user can create and revoke, for sts2env and scheduled uploads |
| 6 | Is an auth server required in version 1? | Yes; standalone accounts come later. Anyone the auth server lets in gets an account at first sign-in |
| 7 | How is the server managed without a website? | Commands in the command-line tool: storage limits, tokens, restoring and hard-deleting runs |
| 8 | Are public links to a run in version 1? | No, right after it |

## 4. Proposed design

### 4.1 Clients

**A new mod instead of extending Playback.** Tapes average about 43 KB, so 1,000 runs are roughly 43 MB. The sync mod can keep all of a user's
tapes on each machine, and Playback only has to read one more folder.

| | New mod | Playback |
|---|---|---|
| Players without a server | Never get upload code | Everyone gets it, unused |
| Workshop review trouble | Holds up only syncing | Holds up Playback updates |
| After a game update | Touches little of the game, so it could return sooner | Waits until replay works again |
| Playback changes | Small: read one more folder | Sign-in, uploads, settings and downloads |
| Cost to us | A third Workshop item to maintain | None extra |
| Cost to players | One more mod to install | None extra |
| Live search of the server later | Needs a way for the two mods to talk | Simpler |

If browsing the server live from inside the game were needed soon, Playback would be the better place. The game treats every mod dependency
as required, so the mods can't declare each other and each must cope with the others being absent
([`../../WORKSHOP-READINESS.md`](../../WORKSHOP-READINESS.md), section 2).

| Piece | Where |
|---|---|
| Server address, sign-in, profile-to-user mapping | Sync mod |
| Upload tapes and `.run` files, retry when offline | Sync mod |
| Download your tapes from other machines | Sync mod, into its own storage |
| Show and replay them; later, filters and sorting | Playback |
| Recording | Recorder, unchanged |
| Bulk import of old runs, scripting, server management | Command-line tool |

The command-line tool comes first: it tests the server before any mod work.

**What needs a program outside the game.** Because of the Workshop rules: starting the game with another loadout, downloading or installing mods
and game builds, and freely reading or changing files outside a mod's own storage (that rule is announced but not enforced yet). For practical
reasons: syncing while the game is closed, and managing sts2env. Version 1 needs none of these.

**Plain http** is allowed only for the server address the user typed in, with a note that the sign-in token isn't encrypted. Playback's checks on
pasted links stay as they are.

**A program outside the game for backup** was looked at too. It would work with the game closed or updated, see every profile, and could grow into
a loadout launcher. Against it: a second install that must start by itself, and Windows warnings about unknown programs. The user was open to
it. Claude first recommended it, then a mod, because players then need nothing outside the Workshop.

### 4.2 Runs, recordings and files

A hash of the file is not enough to recognise a run: a tape grows during play and is recompressed when it closes.

| Level | What it is | Recognised by |
|---|---|---|
| Run | One play of the game, by one or more players | Single player: seed and start time. Co-op needs more, see below |
| Recording | One player's tape of it, or a branch from a take-over | Seat, and the branch details in the tape's header |
| File version | The exact bytes | SHA-256 of the file |

- **Co-op can't use the start time alone.** Each player's computer stamps a new run with its own clock (format spec 5.6), so two players' tapes of one
  run can differ. Run History joins co-op tapes by seed, characters, ascension, acts and players, and ignores the time (`JoinCoopRecords` in
  `playback/src/CairnPlayback/Core/RunHistoryShelf.cs`). On a server with many users that could join two groups who played the same seed, a
  daily for example. Proposed: the same rule, plus start times that are close together. How close is open.
- Run History lists a take-over branch as a run of its own. Whether the server does the same or shows it under its source is open (section 5).
- Files are stored unchanged. The grouping is worked out from them and can be recomputed if the rule turns out wrong.
- A closed tape carries a hash of its records (index key 5) that survives recompression. It catches duplicates.
- **A match never gives access.** Anyone can make a file with a chosen seed and start time.
- A tape says which seat is its owner's. A co-op `.run` lists only Steam IDs, so the profile mapping stores the user's Steam ID.

**Example.** Ann and Bob play one co-op run, and both upload. Later Ann replays it and takes over from floor 12. That is one run with three
recordings: Ann's seat, Bob's seat, and Ann's branch (if branches are shown under their source). If Ann's tape was uploaded once before and
once after it was recompressed, her recording has two file versions with the same record hash.

**Other ways to model it.** The user asked what else is worth considering. These are Claude's assessments; the user has not ruled any out.

| Way | For | Against |
|---|---|---|
| **Run, recording and file version, grouped by the server (proposed)** | Works for old tapes. A wrong grouping can be recomputed, as the files are untouched | The matching rule can be wrong, mostly in co-op |
| Plain files with tags | Simplest server | Every client has to work out which files belong together |
| A random run ID written by the Recorder | Exact, no guessing | Old tapes and `.run` files lack it, co-op players would have to agree on one, and the tape format changes |
| Syncing single tape records | Smallest uploads, and unfinished runs work well | Far more complex, for files that are already small |

A run ID could be added later as a further way to match, without changing the rest.

### 4.3 API

The user leaned towards protobuf, as neither agents nor programs need messages to be readable. Claude first suggested plain JSON with OpenAPI; the
proposal below keeps protobuf for the definitions and allows both on the wire.

- **Defined in `.proto` files.** ASP.NET can serve one definition as both gRPC and JSON. The mod uses JSON, so it ships no protobuf DLL that could
  clash with another mod's copy.
- **Files travel as raw bytes over HTTP.** Tapes are already compressed, so a binary message format saves little on them. Public links need plain
  downloads anyway.
- **Listing:** `ListRuns(filter, sort, page_size, page_token)`. Version 1 needs date order only; the filter comes later without breaking clients.
- **Search, later:** a typed filter message, turned into parameterised SQL. Run History Plus has five filters (outcome, character, game type,
  number of players, relics) and five sorts (date, badges, run time, relic count, card count). Worth adding: dates, ascension, game version, seed
  and cards.
- **Stats, later:** a separate `AggregateRuns(filter, group_by, measures)` with fixed lists of both.
- **Database:** tables for runs, players, cards, relics and floors, all rebuildable from the stored files. EF Core for listing, handwritten SQL for
  stats.

A first idea of the filter:

```proto
message RunFilter {
  repeated string characters = 1;
  optional Outcome outcome = 2;
  repeated GameMode modes = 3;
  IntRange players = 4;
  IntRange ascension = 5;
  TimeRange started = 6;
  IdMatch relics = 7;   // all or any
  IdMatch cards = 8;
  repeated string game_versions = 9;
}
```

Not proposed: GraphQL (query-cost limits and a second schema for little gain) and raw SQL for agents (needs strict per-user row security; look
again if typed stats prove too limiting). A text search box like Spire Codex's (`char:`, `relic:`, `asc:`) can be added later and translated into
the same filter.

**Agents** use the same filters through MCP, so the same access checks apply to them.

**The search screen** should be our own. Run History Plus is under the MPL 2.0: files with copied code stay under that licence, with their source
available. Reading both mods' code also suggests they clash: Run History Plus builds its list from the `.run` files, so runs that exist only
as tapes probably disappear. Not tested.

### 4.4 Language and storage

**C# (decided).** The server can use our tape reader directly, share code with the mods, and keep the project's rule of one reader and one main language. Rust
would have given smaller images and less memory, but needs a second tape reader. Speed did not decide it at this size.

**Files outside Postgres.** Keeping tapes and runs inside Postgres would work at their size and leave one thing to back up, but not for game
builds of about 3 GB. Proposed: local files named by their hash, with only metadata in Postgres. The price is that a backup has to cover both together.

### 4.5 Sign-in

- **Device flow** (RFC 8628) for the mod: the game shows a code, the user approves it in a browser, the game waits. It is a standard OAuth 2.0
  extension, not part of core OIDC and not specific to Authelia. The usual alternative needs a temporary web server inside the game, which our
  own checks forbid.
- Clients treat tokens as opaque. The server checks them.
- Passkeys work if the auth server supports them, since sign-in happens in a real browser.
- **Authelia**, from its documentation on 2026-12-27: device flow is listed as supported, OIDC is still called an open beta, and access tokens are
  opaque unless a client is configured for JWTs.
- **MCP, later:** MCP clients prefer to register themselves with the auth server. Authelia doesn't support dynamic registration, and its pages we read
  don't mention the newer method (Client ID Metadata Documents). So the admin registers one client ID and each user enters it. Claude Code's
  documentation describes such an option.

### 4.6 Public links

The user added these to the spec (raw download of a `.cairn` for a run made public). Proposed rules: `.cairn` only, never `.run`, as that holds Steam
IDs; links can't be guessed and can be revoked; the user is told that teammates' play is in a co-op tape. Playback's "Open from link" should
open them as it is when the server has a public https address; not tested.

### 4.7 Mid-run saves

The game's files are `current_run.save` and, in co-op, `current_run_mp.save`. Proposed: not in version 1. Tapes already hold the game's save at each
room entry, though with stand-ins for real Steam IDs.

Restoring a save or progress is the risky half: it writes to the game's real saves, has to merge two machines' progress, and has to get along with
Steam Cloud. A bug there can destroy a player's progress.

### 4.8 Deletion

The suggested rules are in section 3, question 4. Also: deleting a file on one machine never deletes the server's copy, or the backup would be
worth little.

### 4.9 Loadouts, later

A version number isn't enough to say what ran: a mod can be rebuilt without a new one. Tapes already record mod versions, file hashes and some
settings. A game build is about 3 GB, so storing builds is a feature of its own. Game builds and other people's mods must not be handed out by a
public instance.

## 5. To settle in the implementation plan

- **Run matching:** how close two co-op start times must be, how take-over branches are grouped, and how a `.run` from the mod matches the original from the command-line tool. The game's
  supported call gives a mod the parsed run, not the file, so the bytes can differ.
- **Limits:** default storage per user, and what happens when it is full.
- **Checks on upload:** our own reader (`src/Cairn.Tape/`) with its existing size limits.
- **Backup and restore:** keeping the database and the files consistent with each other.
- **Compatibility:** an older mod with a newer server, and the other way round.
- **The token in the mod's storage:** other mods can read it, so it needs narrow rights and easy revoking.
- **Repo layout:** where the server, the sync mod and the command-line tool live, and how Docker images are published.

## 6. Only a test can answer

| Question | Why it matters |
|---|---|
| Does device flow work end to end with Authelia, and can a login last for weeks? | The mod depends on it. Test this first |
| Does Mega Crit's Workshop review accept a mod that uploads? | The rules don't mention uploads either way. Other mods that upload runs are on the Workshop, but some may predate the rules |
| Can Playback reliably read the sync mod's folder, whichever loads first? | The local copy depends on it |

## 7. Milestones (proposed)

1. **Version 1:** upload, list by date, download, replay.
2. **Next:** public links, search, stats.
3. **Later:** MCP, loadout files, launching loadouts, sts2env, unfinished runs, syncing saves and progress, standalone accounts.
4. **Public instance:** including bug reports, moderation and the legal points in `reports-and-sharing.md` section 7.4.

## 8. Changes the spec would get

Not made. Items marked * depend on an answer in section 3 or on accepting a proposal in section 4.

| Spec section | Change |
|---|---|
| High level features | Add the milestones of section 7*. Move active save runs and meta progress to "Later" |
| High level features | Loadouts: add mod settings and file hashes |
| Glossary | Replace `.resume` with `current_run.save` and `current_run_mp.save`. Define run, recording and file version* |
| Backup client | Name the sync mod and the command-line tool*. Say what is uploaded and when* |
| In game replay viewer | Playback shows the synced local copy*. Launching loadouts belongs to a program outside the game |
| Users (new) | Profile mapping with the Steam ID*, matching co-op tapes, access to a teammate's tape*, whose stats count |
| Auth server | Device flow*, tokens checked by the server and not by clients, personal access tokens* |
| Cairn server | "Written in rust" becomes C#. The protocol line becomes `.proto` definitions with JSON, and raw file downloads* |
| APIs | Public links and their rules*. Search and stats marked as later |
| Database and file storage | Postgres holds only metadata |
| Storage and deletion (new) | Soft and hard deletion*, storage limits per user, server backup and restore |
| Agents | MCP marked as later, with the client ID set-up* |
| Out of scope (new) | Bug reports, parked behind the public instance |

## 9. Housekeeping

- `old-server/` is committed on the branch `server-spec` (moved there from `server/`). Proposed: remove it when implementation starts, and update the documents that point to `server/` in the same change. The committed
  version stays in git history. Only ideas carry over, such as size limits and treating uploaded text as untrusted.
- Next steps: answer section 3, write the implementation plan, then the API spec.
