# Cairn Server: implementation plan (draft 1)

Written by Claude on 2026-12-28. It covers version 1 and the public links of 1.1 from [`gemini-server-design-3.md`](gemini-server-design-3.md) ("the design"). Numbers like
"design 6.1" point there. Later versions get their own plans.

No code is written before the user says so.

## 1. How the work is cut

- **Each step is one branch** that passes its checks and is merged into `main` on its own. Nothing half-finished reaches players: the server isn't released, and the mod isn't on the Workshop, until their last steps.
- **The command-line tool grows with the server,** not after it. The design lists it second, but this way almost every server step ends in a command you can try.
- **The riskiest things come first,** in phase 0, as throwaway tests.
- **The API spec comes between this plan and phase 1.** It is written: [`claude-server-api-1.md`](claude-server-api-1.md) with its `.proto` files, and the proposed database in [`claude-server-database-1.md`](claude-server-database-1.md).

| Phase | At its end |
|---|---|
| 0. Try the risky parts | We know that sign-in and the hand-over between the mods work |
| 1. Foundation | A server that starts, knows users by token and stores files |
| 2. Runs | Import a folder of tapes with the tool, list, delete and restore them |
| 3. Sign-in and hosting | You can run it at home with Authelia, for several users |
| 4. CairnSync | Runs upload by themselves and show up on your other computer |
| 5. Public links | You can send someone a link to one tape |

## 2. What goes where

| Place | Contents |
|---|---|
| `server/proto/` | The API. The files are in [`server/proto/`](../../../server/proto/) |
| `server/src/Cairn.Api/` | C# generated from the API, for the server and the tool |
| `server/src/Cairn.Server/` | The server, with its two sign-in pages |
| `server/src/Cairn.Cli/` | `cairn-cli` |
| `server/tests/` | Fast tests, and tests that need Postgres or a sign-in provider |
| `server/deploy/` | Compose example, Authelia example, host instructions |
| `src/Cairn.Client/` | Uploading and syncing, compiled into the mod and the tool |
| `sync/` | The CairnSync mod, built like `recorder/` and `playback/` |

**Website:** version 1 needs only the two sign-in pages, and 1.1 adds none. Search and statistics in a browser would come with version 2 or 3.

## 3. Where checks run

| Checks | Where |
|---|---|
| Build, fast tests, hostile tapes, calls over JSON and gRPC-Web | `server/t0.ps1`, before each merge, like the other folders |
| Postgres, Authelia, a second provider, backup and restore, the images | **GitHub Actions,** which is [free for public repositories](https://docs.github.com/billing/managing-billing-for-github-actions/about-billing-for-github-actions) and has Docker. A test server and made-up users only, never real tapes |
| The mods in the game | `sts2-envs` on this computer, at most four games at once, and solomon's regular run |

- The design first said solomon for the second row. GitHub is simpler: solomon's test user has 4 GB of memory and doesn't use Docker.
- **A change in `src/` already runs every folder's check,** so the server is checked when `Cairn.Tape` changes. It also means that every computer and session that changes `src/` needs the .NET 10 SDK.
- `src/t0.ps1` forbids network code in the shared folders. `Cairn.Client` gets a rule like Playback's: network code in one named file only. The check also makes sure that the Recorder never uses `Cairn.Client`.

## 4. Phase 0: try the risky parts

Done on 2026-12-28. Results: [`claude-server-phase0-results.md`](claude-server-phase0-results.md).

| Step | Work | Proof |
|---|---|---|
| 0.1 | Install the .NET 10 SDK beside .NET 9. Pin versions: `global.json` in the root for .NET 9, another in `server/` for .NET 10, both allowing newer updates of the same version | All existing checks pass and still build with the .NET 9 SDK |
| 0.2 | Throwaway server that signs in through a real Authelia, and through a second provider such as Keycloak | A scripted sign-in on GitHub Actions gives the right user and their groups from both, with the same code and other settings only. "Use another account" really asks for a new login at both |
| 0.3 | Throwaway CairnSync that opens its storage, reads the current profile, opens a web page and calls an HTTPS server | In the game: Playback reads its folder, whichever mod loads first. Switching profiles in the menu is noticed without a restart |

**If 0.2 fails,** the sign-in design changes before anything is built on it. **If 0.3 fails,** only phase 4 changes.

## 5. Phase 1: foundation

Built on 2026-12-28.

| Step | Work | Proof |
|---|---|---|
| 1.1 | New `server/` with server, tool and tests, its `t0.ps1`, `CLAUDE.md` and the GitHub workflow. A line in the README. (The old server was removed on 2026-12-28.) | An empty server starts, and both kinds of checks run |
| 1.2 | The protocol: `/v1/info`, health address, JSON and gRPC-Web, one form for errors, size limits, clean logs | `cairn-cli info <address>` works. Too large and broken calls get the right errors |
| 1.3 | The database: users, counters, changes at start | Two servers starting at once change it only once. A server older than its database refuses to start |
| 1.4 | Tokens and their rights (design 6.3) | Each right is tested both ways: allowed with it, refused without it. Blocking a user stops all their tokens at the next call. No token appears in the database or logs |
| 1.5 | Files: upload, download, clean-up after a day (design 8.1) | Same file twice, wrong hash, broken-off upload, two users with the same file, and asking for someone else's file |

Until phase 3, test users get their token from a command on the server that only exists in development builds.

## 6. Phase 2: runs

Built on 2026-12-28. `cairn-cli` reads its token from `CAIRN_TOKEN` until step 3.2.

| Step | Work | Proof |
|---|---|---|
| 2.1 | `Cairn.Client`: uploading, asking what is already there | It compiles for the game and for the tool |
| 2.2 | Register tapes: read them safely, keep the facts, compressed-again copies, tapes from newer Recorders | All hostile tapes from `format/vectors/` are refused or kept as the design says, and one bad tape doesn't stop the others. `cairn-cli import <folder>` |
| 2.3 | Register `.run` files. Original bytes win over the mod's | Both orders give the same result. No Steam ID in answers to other users or in logs |
| 2.4 | Group runs: solo, co-op, branches, "not mine" | Two seats of one run join. Two groups on the same seed don't. The time allowed between co-op starts is a setting. Working everything out again gives the same groups |
| 2.5 | List by date, show one run, download | `cairn-cli list` and `get`. Pages stay correct while new runs arrive |
| 2.6 | `ListChanges` with a counter per user (design 9.1) | Many uploads at once, while a client keeps reading: it misses nothing |
| 2.7 | Soft delete, restore, hard delete, empty the trash (design 9.3, 9.4) | Another computer can't bring back a hard-deleted run, and learns that it was deleted. `import --again` can bring it back. A teammate's files are untouched |
| 2.8 | Storage limits | At the limit: a clear error, nothing lost, and uploads work again once there is space |

**Try it yourself:** import a copy of your own tapes into a server on this computer. This needs Postgres here, or can wait for 3.5.

## 7. Phase 3: sign-in and hosting

Built on 2026-12-28, with the hosting example in [`server/deploy/`](../../../server/deploy/README.md). GitHub tests it as a host would use it, with a real Authelia. A security review followed, and its findings are fixed.
It also runs on solomon since 2026-12-29, built from the repository, behind a Caddy and an Authelia with LLDAP that were there already. The same test passed there with a real sign-in: 813 files imported, an export of 77 seconds, backup, emptying and restore, each with the same files afterwards. Still open: no image is published.

| Step | Work | Proof |
|---|---|---|
| 3.1 | Sign-in through the server, with its two pages (design 6.1, 6.2) | The scripted sign-in from 0.2, now for real. Wrong, used and expired codes are refused. Opening the link alone approves nothing. The page names the right user and the rights |
| 3.2 | `cairn-cli` sign-in, managing tokens and computers | Revoking a computer stops it at its next call |
| 3.3 | Admin commands (design 7). Export: users their own data over the API, admins anyone's with a command on the server | Only users with the claim can use them. Admins can't open other users' runs |
| 3.4 | Backup, restore, new server ID (design 9.2, 11.2) | A backup during uploads, restored elsewhere, has no missing files, and clients catch up by themselves |
| 3.5 | Compose example, images for `amd64` and `arm64`, host instructions, a setting for database changes by hand, a security review of the whole server | A fresh machine reaches a working sign-in by following only the instructions |

**Try it yourself:** run it at home with your Authelia and LLDAP. From then on real data is in it, so database changes that were released are never edited, only added to.

## 8. Phase 4: CairnSync

**State, 2026-12-29:** 4.1 to 4.7 are built (`sync/`, and one more tape source in Playback). Tried on game v0.111.1, v0.114.0 and v0.115.0 against a stand-in server: two profiles as two users, a run played while the server was away that arrived with the other profile open, a run sent while the game stayed open, the question about earlier runs, the notices, and a tape of another computer that Run History lists and replays for the right profile only. On v0.115.0 against the real server's code: a co-op run of two users, and a second computer that fetched and replayed it. The user signed in from the game with their own server and tried sending, earlier runs and the notices. Frame times after a run's end are the same with and without the mod (two runs each, 45 s: mean 16.67 ms, none above 25 ms with it).

**Phase 4 is done, 2026-12-30:** Cairn Sync 0.1.0 is public on the Workshop, with Playback 0.60.0. The user tried the mod from the Workshop with their own server. Not yet seen in the real game: a run of another computer in Run History. Runs are sent as the game's own `.run` bytes, not written again as the design expected.

| Step | Work | Proof |
|---|---|---|
| 4.1 | The mod's skeleton, build and checks. Add it to the release scripts and to the `sts2-envs` test environments | It loads beside the other two mods on every supported game version, and changes nothing |
| 4.2 | Settings: server address, sign-in, connecting a profile, disconnecting. Before v0.115 the player types the address and code, as the game can't open a link | Two profiles connected to two users on one computer |
| 4.3 | Upload new runs, solo and co-op, by the profile that played them | A played run arrives under the user of the profile that played it, **also when another profile is open by the time it is sent.** Offline, it arrives later. The game doesn't stutter or wait |
| 4.4 | Earlier runs: match them to profiles, ask once, show what was left out | Correct counts for a folder with runs of two profiles, and tapes without a `.run` |
| 4.5 | Download other computers' tapes into one folder per user, with the file that maps profiles | A soft-deleted run disappears here. Clearing the copies deletes nothing on the server. The Recorder's folder never changes |
| 4.6 | Playback lists these tapes for the current profile only | Each profile sees its own synced runs, once. Without CairnSync, Playback behaves as before |
| 4.7 | Messages and texts, in English and Chinese: server away, token ended, storage full, version too old | Each shown once, in plain words |
| 4.8 | Whole test, Workshop page, release | Two computers, or two test environments, with two users and a co-op run |

- **4.3 and 4.4 read the Recorder's local file of profiles** (`tape-profiles.json`, a separate change to the Recorder that comes first). Without an entry, a matching `.run` decides.
- **Playback's change (4.6)** can be released before CairnSync, as it does nothing without it.

## 9. Phase 5: public links (1.1)

| Step | Work | Proof |
|---|---|---|
| 5.1 | Make, list and withdraw a link. Tapes without account IDs only. Limited requests | A withdrawn or ended link fails at once. A `.run` can't be linked |
| 5.2 | Try it with Playback's "Open from link…" on a server reachable from the internet | The tape opens and plays |

Making a link inside the game waits for version 2. Until then, `cairn-cli share` does it.

**State, 2026-12-30:** 5.1 is built, with `cairn-cli share`, `links` and `unshare`. Decided while building: a link also stops while its user is blocked; the host can switch links off (`Cairn__PublicLinks`); restoring a backup ends all links, as withdrawn ones could come back; 60 requests a minute from one address, and 1000 links per user; a sign-in from before has to be made again, as it lacks the right. **5.2 is done too:** on the user's own server, a link to a real run opened and played in the game with Playback's "Open from link…", gave a stranger the same bytes, and answered 404 right after it was withdrawn.

## 10. What can run side by side

- 0.1, 0.2 and 0.3.
- Phase 3 and steps 2.6 to 2.8, once 2.5 is done.
- 4.1 at any time after 0.3. 4.6 too, once 0.3 has settled how CairnSync lays out its folder.

Everything else builds on the step before it. Steps that run side by side need separate worktrees and may not touch the same files.

## 11. What only the user can do or allow

| When | What |
|---|---|
| Before phase 0 | Agree to this plan. Commit the design documents and bring them to `main`, as each step works from there |
| 0.1 | Allow installing the .NET 10 SDK on this computer |
| 3.5 | Allow publishing the server's images. Provide a domain with HTTPS, and add Cairn to your own Authelia |
| 4.6, 4.8 | Allow each Workshop upload |
| 5.2 | Allow a server that can be reached from the internet, even if only for the test |

## 12. Not in this plan

Search, statistics, browsing in the game, sharing with teammates, the standalone app, loadouts, game versions, Steam downloads, unfinished runs, mid-run saves, meta progress, sts2env, MCP and local accounts.
Nothing above may make them harder: files keep their two-step upload, and everything read from tapes can be worked out again with more detail later.
