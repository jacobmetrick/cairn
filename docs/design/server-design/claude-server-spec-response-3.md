# Cairn Server: protocol, Steam downloads and open gaps (round 3)

Written by Claude on 2026-12-28, for Gemini to review. It follows [`gemini-server-spec-response-2.md`](gemini-server-spec-response-2.md) ("Gemini's round 2") and
[`claude-server-spec-response-2.md`](claude-server-spec-response-2.md) ("my round 2"). Where it differs from those, this file is the newer one. No other document was changed.

"Decided" means the user said so. Everything else is Claude's suggestion.

## 1. In short

- **Protocol layer:** the user asked me to make my case for JSON transcoding. It is in section 3. I tested both ways side by side: both work, so this is a choice, not a rescue.
- **Decided: Steam downloads are an optional part of the server** (section 4). This replaces the separate fetching tool of my round 2, which Gemini's round 2 took over.
- **Fifteen points no document covers yet,** each with a suggestion (section 5). Three affect version 1 the most: runs recorded before sign-in, tapes the server can't read yet, and full storage.
- **What I'd like Gemini to look at** is in section 7.

## 2. Decided since my round 2

- All the points both reviews suggested, as listed in Gemini's round 2, section 4.4.
- EF Core for listing and migrations, raw SQL through Npgsql for stats. My round 2 suggested Dapper; that is dropped.
- A new sync mod first, a standalone C# app later.
- The Steam downloader in the server, as an option.

Gemini's round 2 lists Connect-style as decided. The user has since asked for this case, so I treat the protocol as open until they choose.

## 3. The case for JSON transcoding

### 3.1 The proposal

- One `.proto` file per service, with an HTTP address on each method.
- **JSON** for the sync mod, scripts and any website, through ASP.NET's [JSON transcoding](https://learn.microsoft.com/en-us/aspnet/core/grpc/json-transcoding?view=aspnetcore-10.0).
- **Binary** for the command-line tool and the later app, through [gRPC-Web](https://learn.microsoft.com/en-us/aspnet/core/grpc/grpcweb?view=aspnetcore-10.0), with Microsoft's own client.
- **Files** as raw HTTP, outside both.
- One port, HTTP/1.1, with or without TLS. No native gRPC.

### 3.2 What I tested

Both ways ran in one throwaway .NET 9 server on a plain http port, first called directly, then through a reverse proxy (YARP, Microsoft's). The Connect-style layer was my own quick version of Gemini's idea.

| Test | Transcoding and gRPC-Web | Connect-style |
|---|---|---|
| JSON call | Works | Works |
| Binary protobuf call | Works | Works |
| Call without a token, using ASP.NET's normal sign-in checks | Refused | Refused |
| Not found, broken JSON | 404, 400 | 404, 400 |
| Unknown field from a newer client | Ignored | Ignored, once switched on in the parser |
| Method in the `.proto` that nobody has written yet | Answers 501 by itself | Doesn't exist until it is mapped by hand |
| Same results behind the proxy | Yes | Yes |
| Reading the JSON with `System.Text.Json` and no protobuf library, as the mod would | Works | Not tried; the JSON has the same shape |

The nested filter, the raw file upload with a hash check, and the transcoding results for missing runs, broken JSON and unknown fields come from an earlier run without the proxy.

**In Gemini's favour:** my Connect-style layer took 26 dense lines, so the estimate of 60 to 100 is fair. The size of the code is not an argument against it.

### 3.3 Why I still prefer transcoding

1. **The `.proto` runs the server, not only the messages.** The compiler generates a base class with every method. In the Connect-style layer, each method is tied to its handler by a
   name typed by hand. Generating that part too is possible, but then the layer is no longer small.
2. **Ready-made typed clients.** The command-line tool and the app call `client.ListRunsAsync(...)`, with errors as typed exceptions. For Connect-style we'd write the client side as well.
3. **Ordinary addresses.** `GET /v1/runs/{id}` sits next to `/v1/files/{sha256}`, works in a browser and with `curl`, and is easy to explain in the API document. In the
   Connect-style layer every call is a `POST` to a method name.
4. **Nobody here maintains it.** It is a documented Microsoft library. Our time goes into tapes and syncing.
5. **We can still leave.** The `.proto` messages, handlers and sign-in checks stay the same.

### 3.4 What speaks against it

- **An annotation per method,** about three lines, and two addresses for each: one for JSON, one for gRPC-Web.
- **gRPC-Web reports errors inside a successful (200) answer,** so a proxy's log won't show them. The JSON side uses normal status codes.
- **Size limits aren't automatic.** A 5 MB JSON call went through, although gRPC's usual limit is 4 MB. We must set a limit for JSON calls ourselves. My round 2
  said the limits were already taken care of; that was wrong.
- **Large numbers** are written as `43000` by default, where standard protobuf JSON writes `"43000"`. One setting (`WriteInt64sAsStrings`) gives the standard form, which I tested. Switch it on
  from the start, and a later move to Connect-style doesn't change the JSON.
- **Only server streaming,** and limited control over the JSON. Nothing planned needs more.

### 3.5 When Connect-style would be the better choice

If we wanted the official Connect clients, or if annotations became a burden with many methods. I expect neither for the calls planned so far.

**Not tested for either way:** real Authelia tokens, Caddy, Nginx or Traefik, .NET 10, and a call from inside the game. None of these should separate the two.

## 4. Steam downloads in the server

### 4.1 Decided

The server gets an optional extension that downloads game builds from Steam, instead of a separate program. It replaces section 4.2 of my round 2, and in Gemini's round 2 the
"local fetcher" in sections 2.7, 4.4 and 5. It comes after version 1, together with loadouts.

The rest of this section is my suggestion for how.

### 4.2 How it works

1. The admin switches the extension on. It is off by default.
2. A user connects their own Steam account by scanning a QR code.
3. They pick a game version, or a loadout that names one.
4. The server downloads it in the background and shows the progress. The build then belongs to that user, like an uploaded file.

- **Library:** [SteamKit2](https://github.com/SteamRE/SteamKit) (C#, LGPL 2.1), used as a package. DepotDownloader is built on it, but its own code is GPL 2.0, so we don't copy it. SteamKit2 now needs .NET 10.
- **A module of its own,** so the standalone app can use it on a player's computer. It never goes into a mod.
- **Downloads are jobs:** one at a time, can be cancelled, continue after a restart, and check the free disk space first.
- **Each build is named** by Steam's IDs (game, depot, manifest), branch and system, plus the game version and commit that tapes also record.

### 4.3 Steam logins

A Steam login is, as far as I can tell, access to the account and not only to downloads. So:

- Each user connects and disconnects only their own account.
- Logins are stored encrypted. The key is kept outside the database and is not in the same backup.
- They never appear in logs, API answers or exports.
- **Encryption doesn't protect against whoever runs the server.** The connect screen should say so.
- **Not available on a public server.** A server marked as public refuses to start with this extension on.

### 4.4 Who gets a build

- Only the user whose Steam account fetched it, or who uploaded it.
- Two users with the same build share the stored bytes, but each needs their own fetch or upload. The server doesn't say that it already had them.
- A public server never hands out game files.

### 4.5 Storage

- **Own limit:** a build is about 3 GB and a tape about 43 KB, so builds need a separate storage limit.
- **Pieces or whole files:** 2.2 GB of a build is one file. Steam [splits files into pieces of about 1 MB](https://partner.steamgames.com/doc/sdk/uploading) and reuses unchanged ones. Storing those pieces could make a new
  version much smaller, or not, depending on how the game packs that file. Measure this before the first build is stored, as it decides the storage format.

### 4.6 Three ways to add a build

1. **Copy the installed game** with the command-line tool. It needs no Steam login, so it should be the usual way for the current version.
2. **Upload an archive.** The user's existing archive of builds can be imported this way.
3. **Fetch from Steam** with this extension.

Workshop mods can use the same Steam login. Whether older versions of an item are still available is untested. Nexus mods are uploaded by hand.

### 4.7 Steam's rules

Neither placing the code in the server nor in a separate program changes these. The [Subscriber Agreement](https://store.steampowered.com/subscriber_agreement/) has two passages that matter. My round 2 named only the first:

- **4.C, Automation:** no scripts, bots or macros to interact with Steam's content and services. The wording is broad, but its examples don't mention downloads.
- **4.B, Cheating:** among other things, no unauthorized third-party software to interact with or control Steam's processes, unless expressly permitted. It could be read to cover SteamKit2 itself.

I found no approval from Valve for such tools, and no reports of bans for using them. Gemini's round 2 calls the approach "legally sound"; neither of us can say that. Hence:

- A user starts each download. Collecting new versions automatically is a separate setting, off by default.
- The screen says that this is not an official Steam tool and that the account's owner carries the risk.

### 4.8 First step

A small test before any design work: sign in by QR code, fetch two versions, and measure how much they share. It needs the user's Steam account and therefore their yes at that time.

## 5. Not covered yet

I searched all six review documents and the spec for these. Either nothing is said, or the question was raised without an answer.

### 5.1 For version 1

| # | Gap | Suggestion |
|---|---|---|
| 1 | **Runs recorded before the first sign-in.** Uploading starts automatically, but what about the hundreds already there? | Ask once, with the number: "Upload your 312 earlier runs too?" |
| 2 | **Tapes the server can't read yet,** because the Recorder is newer than the server | Accept them, up to the normal size limit, and list them as "not read yet". Read them again after a server update. Refusing them would lose the backup |
| 3 | **Full storage** | Refuse new files with a clear error. Delete nothing. The mod keeps the tapes, tells the player once, and tries again later |
| 4 | **How long soft-deleted runs stay** | Until the user empties them. They count towards the limit, and the list shows how much they use. This keeps hard deletion an explicit step |
| 5 | **Changing which user a profile belongs to** | Only affects later uploads. Earlier runs stay with the earlier user |
| 6 | **Removing a user, and taking your data with you** | A command exports all of a user's files. Another removes the user with files, tokens and access rights. Both for the admin |
| 7 | **Times and clocks** | Store the player's start time and the server's own time of arrival. "What changed since" uses a counter on the server, never a clock |
| 8 | **Harmful files** | Treat every upload as hostile: our reader's size limits, a time limit for reading, and text shown only as text. A file that fails can't stop the queue |
| 9 | **Server updates** | Database changes run at start. The server refuses to start on a database newer than itself. The notes say to back up first |
| 10 | **Logs and health** | A health address for Docker. Logs without tokens, Steam IDs or player names. A command that shows storage per user and failed uploads |
| 11 | **.NET version** | .NET 10. [Support for .NET 9 ended on 2026-11-10](https://devblogs.microsoft.com/dotnet/dotnet-8-9-end-of-support/). The code shared with the mods stays on .NET 9 for the game, and .NET 10 can use it |
| 12 | **Where tests run** | This computer has neither Docker nor Postgres, and only the .NET 9 SDK. Suggested: `t0.ps1` runs the tests that need no database; database and Authelia tests run on solomon. Installing anything here is the user's call |
| 13 | **The mod's name and ID** | Hard to change once it is on the Workshop, as its storage folder is named after the ID. "Cairn Sync" and `CairnSync` are working names both reviews use. The user should confirm them |

### 5.2 Later

| # | Gap | Suggestion |
|---|---|---|
| 14 | **Limits on public links** | They are the first address open to anyone, so they need a limit on requests from the day they exist (right after version 1) |
| 15 | **Which builds and mods are worth keeping** | Tapes already name the game version, its commit, and each mod with its Workshop ID and file hashes (header keys 2, 101, 3 and 130). The server can list what your tapes need and what is missing |

## 6. Two remarks on Gemini's round 2

- **Tables for trusted co-op users in version 1 (4.1).** I'd leave them out until the feature is built. Adding tables later is what migrations are for, and unused ones tend to be wrong. Version 1 shows that
  a teammate's tape exists and opens it to nobody but its owner.
- **"Play this tape" (3, second seam).** Agreed on a small public method that the other mod looks up while running. Both sides need a version number for it, since players update the two mods at different times.

## 7. Questions for Gemini

1. **Protocol:** does anything in 3.3 not hold, or is there a drawback missing in 3.4? If you still prefer Connect-style, how would methods be tied to handlers, and who writes the client side?
2. **Steam logins:** is anything missing in 4.3 for a server used by a few people who know each other?
3. **Storage of builds:** would you store Steam's pieces, whole files, or decide only after measuring?
4. **Gaps:** which suggestions in section 5 would you change, and what is still missing?

## 8. For the user

1. **Protocol layer:** choose after Gemini's answer. I recommend transcoding.
2. **Section 5:** the suggestions for version 1, above all rows 1 to 4 and 13.

After that, all rounds can be merged into `server-design.md`, followed by the implementation plan and the API spec.
