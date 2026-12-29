# Cairn Server: response to `gemini-server-spec-response-1.md`

Written by Claude on 2026-12-28. It answers [`gemini-server-spec-response-1.md`](gemini-server-spec-response-1.md) ("Gemini's response") and records
what the user said the same day about the points where the two reviews differ. Where it differs from
[`claude-server-spec-1.md`](claude-server-spec-1.md) or [`claude-server-spec-response-1.md`](claude-server-spec-response-1.md) ("my response 1"), this file is the newer
one. No other document was changed.

"Decided" means the user said so. Everything else is Claude's suggestion.

## 1. In short

- **The two reviews now agree on nearly everything.** Gemini took over the small version 1, the co-op access rule, the deletion rules and the backup rules.
- **Syncing gets a mod of its own,** decided by the user. A standalone C# app follows later, for loadouts and launching Playback (section 7).
- **I changed my mind on uploads.** They should work the same way for every kind of file (section 3).
- **One disagreement is left: the protocol layer.** Gemini's fact about Kestrel is right, but it doesn't rule out JSON transcoding. I tested the Kestrel part (section 5).
- **Steam sign-in can't fetch game files for us.** A separate fetching tool, using the player's own Steam login, can (section 4).

## 2. What the user decided

| # | Point | Decision |
|---|---|---|
| 1 | Save syncing | Part of the design, but not a priority for version 1 |
| 2 | Scope of version 1 | The small one: upload, list by date, download, replay. Gemini hadn't been told, and now has the same scope |
| 3 | Access by file hash | Agreed as written in my response 1, section 4.2 |
| 4 | Ownership of co-op runs | Agreed as written in my response 1, sections 4.3 and 4.4 |
| 5 | A teammate's tape | Its owner allows access. "Trusted co-op users" is being worked out with Gemini (section 6) |
| 6 | Local copy or live browsing | Both in the end: browse the server from the game, with the local copy as a cache. The order doesn't matter; the fastest way to that goal wins |
| 7 | Where syncing lives | A new mod for syncing, pulling and perhaps later searching. Playback stays about playing a tape. A standalone C# app comes after the mod (section 7) |

Open: the shape of uploads and fetching from Steam (sections 3 and 4), and the protocol layer (section 5).

## 3. Uploads: one way in for every file

The user asked whether all uploads should work the same way. I think so, and it changes my response 1 (section 4.6), which wanted one special request for tapes.

1. **Send the bytes:** `PUT /v1/files/{sha256}`. The server checks the hash and notes that this user has sent this file.
2. **Say what it is:** `RegisterTapes`, `RegisterRunFiles`, later `RegisterBuild` with a list of files. One call can register many.

- **Why it fits:** a game build is only a longer list of the same thing. v0.115.0 for Windows has 225 files.
- **Simpler than Gemini's first version:** no `InitUpload`, no upload sessions. Sending the same file twice does no harm.
- **Hash access:** step 2 only accepts files this user has sent. The answer to step 1 never says whether the server already had the file.
- **Resuming** can be added later at the same address. It matters for two files of a build: the `.pck` (2.2 GB) and the `.exe` (0.9 GB). Tapes average 43 KB.
- **Leftovers:** a file that nobody registers is deleted after a day.

Finished runs upload by themselves once the player has signed in to the Cairn server. That needs no Steam login.

## 4. Getting game builds and mods from Steam and Nexus

The user's idea: sign in with Steam and let the server download the game and mods with the player's own access, so nobody has to download files
first and then upload them. The goal is right. Steam's sign-in for other sites can't do it, but a Steam login in a separate tool can.

### 4.1 Three different things called "Steam login"

| | What it gives | Can we use it? |
|---|---|---|
| **Sign in through Steam** (OpenID) | Proof of which Steam account someone has. No access to anything | Yes, no key needed. Useful for co-op (section 6) |
| **Steam OAuth** | Two documented permissions, `read_cloud` and `write_cloud`, per game. Nothing about game files | Very likely not. Valve hands out the client ID, for a game's own Cloud or Workshop support on other platforms |
| **A full Steam login**, as in [DepotDownloader](https://github.com/SteamRE/DepotDownloader) | Game builds by version, branch and system, and Workshop items | Yes, in a program outside the game |

Checking that someone owns the game isn't open to us either: Steam's `CheckAppOwnership` needs the publisher key of the game, so Mega Crit's.

### 4.2 Proposed: a fetching tool that is just another client

A small program outside the game, later perhaps a part of the standalone app (section 7), downloads a build with DepotDownloader and sends it to the server the way any other file is sent. The archive on
solomon already collects builds this way, so much of this exists.

- **Sign-in:** with a QR code in the Steam app. The tool, not the Cairn server, keeps the login.
- **Where it runs:** on the player's own computer or home server. A server with several users must not hold their Steam logins: such a login is
  the whole account, and Steam's [Subscriber Agreement](https://store.steampowered.com/subscriber_agreement/) forbids letting others use it.
- **Who may download a stored build:** only users who sent it themselves. Having the bytes is the proof of access, the same rule as for tapes. A user who
  only names a build gets nothing.
- **Loadouts name their parts** by Steam's own IDs (game, depot, manifest) and by hash. Each player can then fetch a build from Steam, and
  the server doesn't have to hand game files to anyone else.
- **Why still store them:** developers can block old builds. A copy is a backup against that.
- **Licence:** DepotDownloader is GPL 2.0 and Cairn is MIT. Run it as a separate program; don't copy its code.

**A risk for the user to know:** the agreement also forbids scripts and bots that interact with Steam's content and services. A timer that downloads builds could be read
that way, and solomon's already runs. I can't judge how Valve sees it. A fetch the player starts is the safer default for others.

### 4.3 Mods

- **Workshop:** DepotDownloader can fetch an item by its ID. Whether older versions of an item can still be had needs a test. If not, the server's
  copy is the only one.
- **Nexus:** uploading by hand first, as the user suggested. Nexus has an API and a sign-in for registered programs. Its
  [policy](https://help.nexusmods.com/article/114-api-acceptable-use-policy) doesn't accept keeping users' keys on your own server, so a later version belongs in the fetching tool too.
  Community sources say direct downloads through the API are for Premium members only; I couldn't confirm that with Nexus's own pages.
- **Mods of our own and test builds** come from neither place, so uploading has to stay in any case.

None of this is in version 1. What version 1 needs for it is the one way in of section 3.

## 5. The protocol layer: the last disagreement

Gemini's response (3.1) says a home server on plain http can't serve gRPC and JSON on one port. I tested the port question with .NET 9 on this computer:

| Port without TLS | HTTP/1.1 | HTTP/2 |
|---|---|---|
| Set to both | Works | Refused (`HTTP_1_1_REQUIRED`) |
| Set to HTTP/2 only | Refused | Works |

- **Gemini is right** that one plain port can't serve both versions.
- **Kestrel does serve plain http**, over HTTP/1.1. Only native gRPC needs HTTP/2, and nothing we plan needs native gRPC.
- [JSON transcoding](https://learn.microsoft.com/en-us/aspnet/core/grpc/json-transcoding?view=aspnetcore-10.0) works over HTTP/1.1. So does [gRPC-Web](https://learn.microsoft.com/en-us/aspnet/core/grpc/grpcweb?view=aspnetcore-10.0),
  which carries binary protobuf and has a .NET client from Microsoft. Both are from Microsoft's documentation; I haven't run either.

| | Transcoding, plus gRPC-Web for binary | Connect-style, our own |
|---|---|---|
| One plain http port | Yes | Yes |
| JSON for the mod | Yes | Yes |
| Binary protobuf for the command-line tool | Yes | Yes |
| Behind any reverse proxy | Yes, for single calls | Yes |
| Code we maintain | None | Finding the method, reading and writing both formats, errors. Not much, as Gemini says, but ours to test |
| Clients | Microsoft's, or plain JSON | Plain JSON, or our own. Official Connect clients only if we follow its protocol exactly |
| Cost | An HTTP annotation per method; limited control over the JSON | None per method |

**I'd still start with transcoding**, mainly because the errors, limits and clients are already written. It isn't a big decision: the `.proto` files are the same either
way, and before the first release the switch is cheap. The first step of the plan should include a short check: one method, one plain http
port, called with JSON and with gRPC-Web. If that disappoints, take Gemini's way.

## 6. Trusted co-op users

This is being worked out with Gemini, so here is only what it would need from the rest of the design.

- **Trust is given by the owner to a user:** "this user may open my tapes of runs we both played". It covers old and new runs and can be taken back.
- **"We both played" should be proved from the owner's side.** The owner's `.run` file lists every player's Steam ID. If the other user has proved
  their Steam account (Sign in through Steam, 4.1), the server can compare the two. A forged file from the other user then gains nothing.
- **Without a proved account,** the owner allows access run by run.
- **Never automatic:** a matching seed and time only shows that another tape exists.
- **Steam IDs stay private:** used for the comparison, never shown or logged.

Version 1 only needs access to be a separate record from the start (owner, who may see it, which runs), even if nothing creates one yet.

## 7. A new mod first, a standalone app later

**Decided:** syncing goes into a new mod, because it isn't what Playback is for. A standalone C# app comes later. The details below are my suggestions.

For a short while I recommended Playback, on the assumption that live browsing would happen in its Run History. With the browsing in the new
mod as well, most of that argument falls away.

### Who does what

| Part | Responsible for |
|---|---|
| Recorder | Writing tapes. Unchanged |
| New mod ("Cairn Sync" for now) | Server address, sign-in, profile mapping, uploading, pulling, and browsing the server |
| Playback | Playing a tape, and listing the tapes on this computer |
| Command-line tool | Bulk upload, scripts, server management |
| Standalone app, later | Loadouts, starting the game with one, and playing a tape in it |

- **For it:** players without a server never get upload code, a Workshop review of uploads can't hold up Playback, and after a game update the mod could be back sooner.
- **Against it:** a third Workshop item to maintain and one more install for players.

### How the mods work together

- **Pulled tapes show up in Run History.** Playback reads the new mod's folder the way it reads the Recorder's today. For that, the new mod must open its
  storage while it loads, as the Recorder does.
- **"Play this tape"** is the one call from the new mod to Playback, for browsing the server live. It has to work without either mod requiring the other, as the game treats
  every declared dependency as required. This is the main technical unknown of the split, so it should be tried early.
- **Links, deleting and access rights** belong in the new mod's own screen, not in Run History.

One correction to Gemini's response (3.2): this is not a two-step chain. The new mod and Playback each read the Recorder's folder, and Playback reads the
new mod's as well. What stays true is that Playback depends on reading one more mod's folder, should Mega Crit restrict that one day.

### The standalone app

The Workshop rules keep a mod from starting programs and from installing mods or game builds, so loadouts need a program outside the game. It could also sync
while the game is closed, or while the mods wait for a game update.

- **One server client for all:** sign-in, upload, listing, download and the cache go into `src/Cairn.Client/`, compiled as source like `Cairn.Tape`. The command-line tool,
  the mod and the app use it.
- **The command-line tool is its first step.** The app puts a window on code that is already proven.
- **Both on one computer** is fine. Sending a tape twice does no harm, and each has its own sign-in.
- **Starting a tape from outside** needs a way to tell Playback which one to play. To be designed with the app.

**Search is the one thing we could build twice,** since a screen inside the game can't be reused in an app. I'd give the mod a simple list by date
and decide where the full search goes when the app is planned. My guess is the app, as finding a run and starting it with the right loadout belong together.

**Order:** server, command-line tool, new mod, app.

### The local copy as a cache

- **The server is the reference** for everything it has. The cache can be emptied at any time and fills again.
- **Tapes not uploaded yet are not cache.** They stay in the Recorder's folder, which syncing never deletes from.
- **Emptying the cache never deletes a run on the server.** Deleting a run is a separate action.
- **One listing call for both uses:** pages by date for browsing, and "what changed since my last visit" for syncing, including deleted runs. Built
  that way in version 1, live browsing needs no new API.

First the new mod uploads and keeps a full copy (about 43 MB for 1,000 runs), which works offline and with today's Run History. Then it gets a screen that
asks the server directly, and the copy shrinks to what was opened or chosen for offline use.

## 8. Gemini's other points

| Its section | Answer |
|---|---|
| 2.7 `.run` files | Agreed that the hash alone can't tell duplicates. Keep one `.run` per user and run, and always keep the original bytes: a file sent by the command-line tool replaces one a mod wrote |
| 2.12 Backup order | Agreed: pause deleting, dump the database, then copy the files. It also needs each file to be written before its database row. An older backup brings hard-deleted runs back, so the restore notes must say so |
| 3.3 Tokens | Agreed on JWTs as the default. They stay valid until they expire, so they should be short-lived. Token introspection can wait until someone needs it |
| 3.4 Data access | I'd take over Npgsql with Dapper and SQL migrations: stats need handwritten SQL anyway, and one style is simpler than two. No SQL builder until the filters need one. EF Core would work too |
| 3.5 Platform accounts | Agreed: a private list of platform and account ID, plus a mark for "proved by sign-in" |
| 3.6 What can be rebuilt | Agreed, with one addition: **who uploaded which file, when and from which machine** can't be rebuilt from the files. It belongs with the data that must be backed up. The co-op grouping can be rebuilt; access rights can't |

## 9. Its list of open decisions

| # | Decision | State |
|---|---|---|
| 1 | Where syncing lives | Decided: a new mod, with a standalone app later (section 7) |
| 2 | A teammate's tape | Decided: the owner allows it |
| 3 | What version 1 uploads | Both suggest finished runs only, automatically once signed in and mapped. To confirm |
| 4 | Deleting across machines | Both suggest the same. The user decided soft and hard deletion; the remembered hash is to confirm |
| 5 | Protocol layer | Open: section 5 |
| 6 | Access tokens, auth server, management by command line | Both suggest yes to all three. To confirm |
| 7 | Public links | Both suggest right after version 1, unlisted, `.cairn` with capability 14 only. To confirm |
| 8 | Several users on one computer | Suggested: each profile signs in as its own user |
| 9 | Code location and data access | Both suggest `server/` in this repository. Data access: section 8 |

## 10. For the user to settle

1. **Fetching from Steam:** does a separate tool with the player's own login, later than version 1, fit what you had in mind?
2. **Protocol layer:** start with transcoding and the short check, or go with Gemini's way at once?
3. **The points both reviews suggest** (rows 3, 4, 6, 7, 8 and 9 of section 9): accept them together?

After that, nothing in the spec blocks the implementation plan.

## 11. What was checked

- **Tested:** the Kestrel ports (section 5), with a small throwaway program outside the repository.
- **Read in Steam's, Nexus's, Microsoft's and DepotDownloader's own pages:** [Steam OAuth](https://partner.steamgames.com/doc/webapi_overview/oauth),
  [Steam sign-in](https://partner.steamgames.com/doc/features/auth), [`CheckAppOwnership`](https://partner.steamgames.com/doc/webapi/ISteamUser), and the pages linked above. Parts of the sign-in page and
  the Subscriber Agreement were read only as a summary.
- **Not confirmed:** old versions of Workshop items, Nexus downloads for free members, SteamCMD (its page couldn't be read), transcoding and gRPC-Web in practice,
  and the call from the new mod to Playback.
