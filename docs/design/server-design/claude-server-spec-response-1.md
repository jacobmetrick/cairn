# Cairn Server: response to `gemini-server-spec-1.md`

Written by Claude on 2026-12-28. It answers [`gemini-server-spec-1.md`](gemini-server-spec-1.md) ("the Gemini document"). My own notes are in
[`claude-server-spec-1.md`](claude-server-spec-1.md), the user's spec in [`server-design.md`](server-design.md). Neither was changed for this.

Everything here is Claude's opinion unless it says the user decided it. I only know what the user told me; they may have told Gemini something else.

## 1. In short

The Gemini document is more concrete than mine, and I'd base the implementation plan on its data model. I'd not take over its scope or everything
it lists as decided.

- **Take over:** the data model, the tape's life cycle, the capability 14 check for public links, two sign-in flows, file manifests for game builds.
- **Fix first:** access to files by hash, who owns a co-op run, and the uploads, which are more than version 1 needs.
- **The user has to settle:** whether save syncing is decided, a new mod or Playback, and who sees a teammate's tape.

## 2. Where both documents agree

- C# and ASP.NET Core, using `src/Cairn.Tape/` directly.
- Only metadata in Postgres. Files are stored on disk, named by their SHA-256.
- The API is defined in `.proto` files, with JSON allowed on the wire. Files travel as raw HTTP.
- OIDC first with Authelia, device flow in the game, personal access tokens for scripts.
- A typed run filter shared by search, stats and MCP. No GraphQL.
- The same list of what needs a program outside the game.
- Loadout files, sts2env and MCP are separate parts that can be switched off.

## 3. What I'd take over

| Idea | Why |
|---|---|
| **Tables and endpoints** (its 3.1, 3.2) | A real starting point. Mine only sketched them |
| **Life cycle of a tape:** unfinished, closed, repacked | Says what replaces what when the same tape is sent again |
| **Diverging tapes are kept side by side** | Nothing is overwritten silently |
| **Capability 14 required for public links** | It is the format's own mark for "no platform account IDs" (format spec 5.14), a sharper rule than my "`.cairn` only". Both should apply |
| **PKCE with a browser redirect for the command-line tool** | Smoother than typing a code on a computer with a browser. Device flow stays for the mod and for machines without one |
| **File manifests for game builds and mods** | Identical files are stored once. For later |
| **Relic and card ID arrays with GIN indexes** | A simple way to answer "all of" and "any of" in Postgres. For later, and per seat (section 4.3) |
| **More filters:** has a tape, killed by, modifiers, abandoned | Useful, and cheap once the data is there |
| **A setting that turns off storing game files** | Needed before any public instance |
| **Its question 4:** one login per machine or per profile? | I had missed it. Answer in section 7 |

## 4. What I'd change

### 4.1 Active saves and meta progress are not decided

Its section 1, point 5 lists several save slots and merged meta progress as decided. The user told me that syncing these is difficult and agreed to
leave it out of the first version. Unless they decided otherwise with Gemini, this belongs under "Later".

The merge rule also has gaps to solve before it is agreed:

- Keeping everything ever unlocked can't express a removal. A player who resets a profile on purpose would get the old progress back.
- Stats worked out from runs are incomplete when runs were deleted, or were played before the server existed.
- The game's own files and Steam Cloud are still the ones that get written. A mistake destroys real progress.

### 4.2 Knowing a hash must not give access

`CheckBlobs(sha256s[])` says which files the server has, and `PushTape` registers a tape by its hash alone. Without more rules:

- a user can find out whether another user has a certain file;
- a user who knows a hash can register the file as theirs and download it.

Proposed rules:

- `CheckBlobs` only answers for files the caller already has.
- A push only accepts a hash the caller has uploaded. The server may still store the bytes once, but never says so.
- `GET /v1/blobs/{sha256}` checks that one of the caller's own recordings, or one shared with them, uses the file.

Public instances need this most, but it is cheap at the start and awkward to add later.

### 4.3 A co-op run has more than one owner

The `runs` table has one `owner_user_id` and one `run_blob_sha256`, but two users can have tapes and `.run` files of the same run.

- **Owner:** put it on each upload (tape or `.run`). A run is then only the thing that ties uploads together.
- **`.run` file:** one per user, as each user's file is their own and holds Steam IDs.
- **Relics, cards and stats:** per seat. The user decided that only your own seat counts in your stats. One relic list per run would also find runs
  in which only your teammate had the relic.
- **Your seat:** a tape says which one it is. A co-op `.run` lists only Steam IDs, so the profile binding must store the user's Steam ID.

### 4.4 No rule for matching co-op tapes

It links co-op seats to "one logical run" but doesn't say how. Seed and start time are not enough: each player's computer stamps a new run
with its own clock (format spec 5.6). Run History ignores the time and compares seed, characters, ascension, acts and players
(`JoinCoopRecords` in `playback/src/CairnPlayback/Core/RunHistoryShelf.cs`). With many users that can join two groups who played the same daily.

Proposed: the same comparison, plus start times that are close together. The grouping is worked out from the stored files and can be recomputed.
A match never gives access to anything, since anyone can make a file with a chosen seed and time.

### 4.5 "Newer" needs a stricter test

A higher record count doesn't prove that one tape continues another. Two sessions can go on from the same point on two machines. A tape should
replace an earlier one only when the earlier one's records are the start of the new one's. Otherwise both are kept. A closed tape and its repacked form have the same
record hash (index key 5), so there the repacked file can always replace the other.

### 4.6 Uploads are more than version 1 needs

`InitUpload`, resumable `PATCH` and `CommitUpload` are three steps for files that average about 43 KB. The format limits a tape and its tail to
8 MiB each. One upload request with the file in its body, checked and registered at once, is enough. If it breaks off, the client sends it again.
Resumable uploads can come with game builds.

### 4.7 The protocol layer

"Connect-style" endpoints might mean writing that layer ourselves: one quick search found no Connect library for C#. That is not proof there is none.
ASP.NET Core has [JSON transcoding](https://learn.microsoft.com/en-us/aspnet/core/grpc/json-transcoding?view=aspnetcore-10.0), which serves gRPC services as JSON over
HTTP/1.1 as well. It has limits: each method needs an HTTP annotation, only server streaming works, and the JSON can't be shaped freely. None of
them matters for the calls planned so far.

Proposed: start with transcoding. The mod uses the JSON side and ships no protobuf DLL.

### 4.8 Smaller points

- **Rule 5 is not enforced yet.** Its table says "Enforced R5 blocks writing outside `ModStorage`". Our notes say Mega Crit has announced it but
  doesn't enforce it (`docs/WORKSHOP-READINESS.md`, `src/CLAUDE.md`). Designing as if it were enforced is still right.
- **`.run` files:** Playback reads them through the game's `SaveManager` today, not `ModHelper`. Either way a mod gets the parsed run, not the file's bytes. The mod and the command-line
  tool can therefore send different bytes for one run.
- **Profile bindings:** `(machine_id, profile_slot)` is not unique. The game keeps separate folders per Steam account, and separate modded profiles. The
  key needs all three.
- **`AuthProvider` and `BlobStore` interfaces:** a small file storage interface is fine from the start. For sign-in, ASP.NET's own authentication schemes already
  allow a second method later, so I'd not add a layer of our own before there is one.

## 5. What it leaves out

- **Deletion.** The user decided on soft deletion by default and a separate hard deletion. A hard-deleted tape's hash must be remembered, or the
  next machine to sync uploads it again. Deleting a local file must never delete the server's copy.
- **Storage limits per user**, and what happens when one is reached.
- **Backup and restore of the server itself**, with the database and the files consistent with each other.
- **Home servers on plain http.** The user wants home networks to work. Playback's rules for pasted links refuse local addresses and http, so the server
  address needs a setting of its own.
- **An early test of Authelia.** Device flow and a login that lasts for weeks should be proved before a mod depends on them.
- **Old and new versions together:** an older mod with a newer server, and the reverse.

## 6. New mod or Playback

The Gemini document leans towards Playback. Its argument is that uploading in one mod and browsing in another would need the server address and
the sign-in twice. That is right for that split.

There is a third way. A new mod does both the uploading and the downloading and keeps a local copy of all the user's tapes: about 43 MB for 1,000
runs. Playback only reads its folder, as it reads the Recorder's today. There is one sign-in, and Playback needs no server code.

| | New sync mod with a local copy | Playback |
|---|---|---|
| Sign-in | Once | Once |
| Players without a server | Never get upload code | Get it unused |
| Review trouble over uploads | Holds up only syncing | Holds up Playback's updates |
| After a game update | Could return before replay works again | Waits for Playback |
| Watching runs while offline | Yes | Only what was downloaded |
| Browsing the server live from the game | Needs a way for the mods to talk | Simple |
| Cost | A third Workshop item, one more install | None extra |

**I still prefer the new mod, if a synced copy is enough.** If browsing the server live from inside the game matters soon, Playback is the better place.
Whether Playback can read the new mod's folder reliably, whichever loads first, needs a test.

## 7. Answers to its open questions

"Decided" means the user has already told me. The rest are my suggestions.

| # | Question | Answer |
|---|---|---|
| 1 | Playback or a third mod | A third mod, with the condition in section 6 |
| 2 | In-game Run History screen | Our own, in Playback, after version 1. Run History Plus is a source of ideas; copied code would stay under the MPL 2.0 |
| 3 | Program outside the game | Only the command-line tool in version 1. Decide between a website and a desktop app when launching loadouts is next |
| 4 | Several users on one computer | Each profile signs in as its own user, so nobody can upload as someone else |
| 5 | Teammates' tapes | Decided: both may upload, and the server ties them together. Suggested: each sees that the other's tape exists, and its owner allows access |
| 6 | Public links | Unlisted links only, no public list. Capability 14 required. Revocable |
| 7 | Steam Cloud | Later, with save syncing. Read every field of the progress save first |
| 8 | Co-op saves | Later. The host's only, since a co-op run continues from the host's save |
| 9 | Splitting large files into chunks | Not up front. Measure first how much the builds we have share |
| 10 | sts2env | The minimal scope, later |
| 11 | `old-server/` | Decided: it can be removed. Bug reports are parked until there is a public instance |
| 12 | How much of a tape to index | Version 1: only what the list shows. Later the header, index, RunEnd and `.run`. More can be added at any time, as the files are kept |
| 13 | MCP | Read-only, later |
| 14 | Text search | Typed filter first. A text box can be translated into it later |
| 15 | What version 1 is | Upload, list by date, download, replay. Decided: search is not a core piece. Section 8 |
| 16 | Where the code lives | `server/` in this repository, with its own `t0.ps1`. The name is free on this branch |
| 17 | Protocol layer | JSON transcoding first (4.7) |

## 8. A version 1 from both documents

Its phases 0 and 1 are close to this. The differences are the early Authelia test, simpler uploads, deletion from the start, and search left out.

1. **Prove sign-in.** Authelia in Docker, device flow from a small program, a login that renews itself for weeks, tokens checked by a bare server.
2. **Server core.** Users, profile bindings, file storage, one-request upload, checks with our tape reader, runs, recordings and file versions, listing by date, download.
3. **Looking after it.** Soft and hard deletion, storage limits, backup and restore, access tokens, the Docker Compose example.
4. **Command-line tool.** Sign-in, bulk upload, list, download, server management. From here the server is usable without any mod.
5. **In the game.** The sync mod, or the same work in Playback, and Run History showing the synced tapes.

Then public links, search and stats; after that MCP, loadout files, sts2env and saves; last a public instance.

From its data model, version 1 needs `users`, `user_identities`, `api_tokens`, `machines`, `profile_bindings`, `blobs`, `runs`, `tapes` and a table for
`.run` files, with the changes of 4.2 to 4.5. The others can wait.

## 9. For the user to settle

1. **Save syncing:** later, as you told me, or decided, as the Gemini document says?
2. **New mod or Playback:** is a synced local copy enough, or do you want to browse the server live from the game soon?
3. **A teammate's tape:** does its owner have to allow access, or is it open to everyone in the run?

After that, one merged document can replace both sets of notes and feed the changes into `server-design.md`.
