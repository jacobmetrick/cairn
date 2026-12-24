# Watching shared tapes: downloads from a plain file server

**Design study, 2026-12-23. Nothing is built, hosted or decided; the user says whether and when.** A simpler alternative
to the share codes of [`reports-and-sharing.md`](reports-and-sharing.md) (4.4, phase 6). Bug reports are out of scope and stay as
designed there. Read: Playback 0.54.0, game v0.115.0 (decompiled), Mega Crit's and Steam's pages on 2026-12-23.

## 1. Recommendation

**A small, hand-picked list of tapes on one fixed address, shown in Playback as "Shared runs".** The player opens the list,
picks a run, Playback downloads it, checks it as Import does, and opens its page in Run History. No link is typed or pasted.

- **Host:** GitHub Pages, from a repository of its own. No server code, no cost, no database.
- **Uploads:** none from the mod. The user adds a tape by hand. The first version holds only the user's own runs.
- **Sending one run to one friend** stays as it is today: the file, through Discord or anything else, then Import.
- **Format:** no change (stays 0.1). **Recorder:** no change, and still no network code.
- **Size:** medium, about 1,000 lines with tests (an estimate), nearly all in Playback.

Two things to weigh before saying yes:

1. **Every game update empties the list.** A tape replays only on the game's own major.minor version (`Core/ModBuildCheck.cs:109`), so a tape
   from v0.115 stops playing on v0.116. Someone must record new tapes after each update, or the list shows runs nobody can play.
2. **It is not needed to share tapes.** A "shared tapes" channel on the Cairn Discord does the same job today with no code. What the
   list adds is one click, and no file to find. With about four subscribers, trying the channel first is a fair choice.

## 2. Against the earlier server

| | Share codes (`reports-and-sharing.md`) | This design |
|---|---|---|
| Upload | From the game, anonymous | Dropped. By hand, by the user |
| Server | Worker, database, storage, admin pages, rate limits, status and delete links | Dropped. Static files |
| Cost | Up to $5 a month | $0 |
| Moderation | Strangers' files appear by themselves; report, remove and block needed | Nothing appears that the user didn't add |
| Download into Playback, check, own page | Yes | **Kept**, the same steps |
| "Shared with you" mark, Delete | Yes | **Kept** |
| Mismatch shown before the download | Yes | **Kept** (from the list) |
| Any player shares with any other | Yes, by code | **Not covered.** File and Import |
| Public list | Turned down (decision 11: "little to moderate") | **Reopened.** The reason falls away when only the user adds tapes |

**Is it enough on its own?** Yes for "watch a good run someone picked". No for "send my friend this run", where a file and Import
remain. If that ever needs a button, it needs uploads, so the earlier server; the download half built here is reused as it is.

## 3. The ways compared

| | **A. Paste a link, any host** | **B. Paste a link, allowed hosts** | **C. Fixed list (recommended)** | **D. Discord + Import (today)** |
|---|---|---|---|---|
| Who uploads, how | Anyone, anywhere | Anyone with an account there | The user, a commit | Anyone, a post |
| Hosting, cost | None of ours, $0 | None of ours, $0 | GitHub Pages, $0 | None, $0 |
| Moderation | Impossible, and none expected | The host's | By choosing | The Discord's |
| Takedown | Ask that host | Ask that host | Delete the file (see below) | Delete the post |
| Who learns the player's IP address | **Whoever made the link** | The allowed host | GitHub | Discord |
| Address risks (section 4.2) | All of them | Few | **None: the player and the list give no address** | None |
| Controller | Needs typing or a clipboard | The same | **Works** | Needs a file dialog |
| Upkeep | Support for every odd host | Hosts change their links | New tapes after game updates | None |

- **A is turned down.** It carries nearly all the risk and saves little: whoever has a link can open it in a browser and Import the file.
- **B is weak for the likely host.** Discord's attachment links are signed and expire
  ([Discord](https://docs.discord.com/developers/reference)), so a link saved for later fails.
- **Steam Workshop items as tapes** would give free hosting and takedown, but every item enters Mega Crit's mod review, and
  whether an item with only data passes is unknown. Not pursued.

**Where C lives.** [GitHub Pages](https://docs.github.com/en/pages/getting-started-with-github-pages/github-pages-limits) allows a site of 1 GB
and about 100 GB of traffic a month. Our largest tape is 162 KB (format spec 6.4), so 100 tapes are at most 16 MB, and
the traffic limit is some 600,000 downloads. Pages can't be used to run a business, which this isn't. The alternatives: Release assets
have no traffic limit but redirect to another address; Cloudflare R2 has a free tier (10 GB,
[pricing](https://developers.cloudflare.com/r2/pricing/)) and is the place to move to if GitHub fails.

**Takedown on Pages has a gap.** Deleting the file removes it from the site, but git history keeps it until the history is rewritten,
and GitHub may hold old commits longer. This is fine for the user's own tapes and a reason not to publish other people's there
without their clear yes.

## 4. What "safe" means

### 4.1 Two separate questions

- **Can this file harm the player?** Answered by checks on the content, whoever made it. This is what protects the player.
- **Is it the file the list means?** Answered by a SHA-256 in the list, fetched over https from the fixed address. It catches damage, a
  half-finished upload and a stale copy. It does not say the run is honest or the file harmless.

**No signature in the first version.** Whoever could swap a tape on the site could swap its hash too; only a signature made with a key kept
off GitHub would stop that. Even then the attacker's tape still meets every check below. A key to guard and never lose is
too much upkeep for that gain. **So the content checks must hold on their own**, as if every tape came from a stranger.

### 4.2 The threats

Paths (section 1 too) are under `playback/src/CairnPlayback/` unless they start with `src/`. "Checked" means by the code today, for Import; a download
goes through the same code.

| Threat | Today | Missing |
|---|---|---|
| **Malformed file** | One reader; anything wrong ends in its own exceptions. `Core/TapeVet.cs:19` reads the whole tape before a byte is kept. Fuzzed (`tools/tape-fuzz`) | Nothing |
| **Huge file** | 8 MiB, checked before the reader works (`src/Cairn.Tape/TapeReader.cs:94`, `TapeLimits.cs`) | **The download must stop by itself** at the list's size and at 8 MiB, counting bytes as they arrive, whatever the server says |
| **Decompression bomb** | Body 128 MiB, stopped while unpacking (`TapeReader.cs:193`); header 2 MiB (`TapeFormat.cs:59`); a save's drawings 16 MB (`Core/SaveCheck.cs:98`) | Web-level compression stays off, so nothing unpacks before the reader's limits |
| **Console commands in a tape** | A fixed list of 25 names, the game's own class, networked by the game (`Core/RunCommands.cs:15`), enforced on the game's method itself (`Replay/ConsoleGate.cs:44`) | Nothing. A new command in a game update stays off until read |
| **Saves that hang or crash the game** | Bounds on every number the game loops over (`Core/SaveCheck.cs`), known models only (`SaveModels.cs:18`), 120 s for the load (`CheckpointLoad.cs:112`) | **Known gap:** a mod's own number in a save can still hang the game until it is closed (`playback/docs/SAFE-TO-OPEN.md` 4). The first list holds only runs without gameplay mods |
| **Real saves, progress, achievements** | Game methods that upload, save, delete or revoke are skipped while Playback drives (`DrivenRunGuards.cs:18`); a game test compares the profile before and after | It is a list of methods, so each game update can add one. Rerun `Hostile-Check.ps1` before release |
| **Multiplayer** | A co-op replay sends nothing: its net service drops every message (`Replay/CoopReplay.cs:32`) | Downloads only from the main menu's Run History, never during a run |
| **Messages to other mods** | Only to mods the tape was recorded with, at the same version (`Mods/MatchedMods.cs:26`) | Nothing for a list without gameplay mods |
| **Text on screen** | Control, direction and invisible characters removed, lengths cut (`Core/TapeText.cs:45`), markup neutralised (`:19`) | The list's own text needs the same treatment |
| **Pictures** | A tape carries none. Map drawings can hold rude words or pictures | The user looks at each tape before adding it |
| **A tape posing as the player's own run** | Run History joins a tape to a `.run` by start time and seed, and shows the biggest tape first (`Core/RunHistoryShelf.cs:78) | **New rule:** a downloaded tape is never joined to the player's own runs; it is an entry of its own, marked "Shared run" |
| **Overwriting a file** | Import replaces an earlier import of the same file name (`WorkDir.cs:65`) | Downloads go to a folder of their own, named by hash, never by a name from the list |
| **Redirects, plain http, local network addresses** | No network code exists | The address is fixed in the code, https only, redirects refused. The list holds hashes, not links, so it can't point anywhere else |
| **The player's IP address** | — | GitHub sees it ([its privacy statement](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement) lists IP addresses). Said before the first request. The request carries no player, version or mod details |
| **The GitHub account is taken over** | — | The attacker's tape still meets all checks above. Two-factor sign-in on the account. Taking the site down stops all downloads |

**The existing checks are strong, and they are not proof.** They were written for exactly this case and tested with hostile tapes, but
Import has one natural brake: the player chose that file. One click from a list removes it, so the hand-picking is part of
the safety, not just the taste.

## 5. The rules

| Question | What is written | Reading |
|---|---|---|
| May a mod download data? | [Mod rules](https://megacrit.com/sts2-mod-rules/), rule 3: "Downloading data (scores, JSON, images) is fine." | **Yes.** Code never; a tape holds none |
| May a mod make web requests? | No rule of its own | Follows from rule 3. The game itself uses .NET's `HttpClient` (`MetricUtilities`, `TimeServer`), so it works in its runtime; that shows it can be done, not that it's allowed |
| Compressed files | Rule 4 rejects "encrypted data" in a mod | A tape is plain Brotli and isn't in the upload |
| Where files go | Rule 5: `ModStorage`, encouraged, not enforced yet | Playback's own storage, already used |
| Starting programs, native code | Rules 1 and 2 | None needed |
| Consent, privacy, telemetry | **Not mentioned** | We ask anyway (section 6) |
| Money, affiliation | [Content policy](https://megacrit.com/content-policy/): no paid mods, no suggestion of being official | Free; the screen says "Shared by Cairn, not Mega Crit" |
| Steam | The parts of the [Subscriber Agreement](https://store.steampowered.com/subscriber_agreement/) and [conduct rules](https://store.steampowered.com/online_conduct/) read say nothing on a mod's downloads | Not a clear yes. The Workshop section (6.B) could be read only in summary |

The rules page says it will likely change; read it again before building.

**Questions for Mega Crit** (to ask only with the user's yes):

1. Does the scanner accept `HttpClient` used to fetch data files from one fixed https address?
2. Are "data" files that the mod then replays through the game's own systems covered by rule 3?
3. Is a consent text expected before a mod's first request?

A rejection carries no penalty, but it would hold up the update it is in. So the feature ships in a release of its own.

**Our own check forbids it today.** `playback/t0.ps1:12` fails on `HttpClient` and sockets. It would allow `HttpClient` in one named file and
nowhere else, as it does for the one `unsafe` method.

## 6. What the player sees

1. **"Shared runs…"** sits beside "Import tape…" in Run History. Everything is buttons and a list, so mouse, keyboard and controller all
   work, and no text is typed.
2. **The first time, before any request:** "Cairn Playback will download a list of runs from GitHub (*address*). GitHub will see your
   internet address, as any website does. Nothing about you, your game or your runs is sent. Downloads happen only when you press a
   button." **Continue** / **Cancel**. The answer is kept; a setting on the Mods screen turns the feature off.
3. **The list:** title, character, ascension, result, solo or co-op, floors, game version, size. Runs for another game version are
   greyed with the reason and can't be downloaded. A run already downloaded says so. The list is fetched when this screen is
   opened, never in the background.
4. **Download:** progress and **Cancel**; leaving the screen cancels too. Limits: 10 s to connect, 60 s in all.
5. **Then** size, hash and the Import checks; only a tape that passes is written. Its Run History page opens. Nothing plays by itself.
6. **Errors**, one plain line each, nothing left behind: no connection; the list can't be read; this run is no longer
   there; the file is damaged; the tape was refused (with the reason); it needs a newer Playback; no room on the disk.
7. **Another version or missing mods:** the list is only a preview. The tape's own header decides, through the check that exists
   (`Core/ModBuildCheck.cs:109`). No offer to fetch a mod and no "play anyway".
8. **Kept** in Playback's storage as `downloads/<first 32 hex digits of the hash>.cairn` (the game allows names of 72 characters),
   until the player presses **Delete** on its page or **Delete all downloads** in the list. At most 50 files or 100 MB; then the
   player is asked to delete some. Nothing is removed silently, and Delete never touches recorded or imported tapes.

## 7. Privacy of a published tape

- **Steam IDs:** tapes from Recorder 1.24.0 on hold stand-ins (1, 2, 3…), checked before each write (format spec 5.14). Older ones may hold
  real IDs, so **the publishing step refuses** a tape without that mark or with any ID found (`Cairn.Tape.Check ids`).
- **Names:** not in a tape. Viewers see "Player 2". Don't add names to the list either, unless that person asked for it.
- **Still in it:** every teammate's play, dates and times to the millisecond, pauses, the full mod list (private mods too), some mod
  settings, map drawings, typed console commands, the system (`reports-and-sharing.md` 5.1). Seed and time together
  can identify a run to someone who was in it.
- **So:** solo runs first. A co-op run needs each teammate's yes. Publishing is close to permanent, because anyone may keep a copy.
- **Other players' tapes** would need the player's and teammates' written yes, a contact for removal, and the public hosting points of
  `reports-and-sharing.md` 7.4. By the standing rule a stranger's tape is replayed only in the sealed VM, which isn't built, so the
  user couldn't watch one before publishing it. That is why the first version leaves them out.

## 8. Smallest useful version

**In Playback only.** The Recorder's "no network" promise stays true. Playback's Workshop text says "No network access" today and
must change in the same release, in both languages.

**The list**, one JSON file of at most 256 KB: a version number, then for each run the SHA-256, size, title, character, ascension,
result, players, floors, game version and gameplay mods. No links in it. An entry that breaks a rule is skipped; a list with a newer
version number says "update Cairn Playback".

| Part | About |
|---|---|
| Reading the list, limits, names (no game needed, so T0 tests it) | 200 lines |
| The one file with network code: fixed address, no redirects, cookies or decompression, byte limit, cancel | 150 |
| The screen, consent, Delete, setting, texts in English and Chinese | 400 |
| A publishing command in `tools/cairn-tool`: runs the checks, refuses IDs, gameplay mods and unfinished tapes, writes the list | 150 |
| Tests | 200 |

**Tests**

- **T0:** a bad, huge, newer or lying list; wrong hash; wrong size; a server that sends too much, stops halfway, redirects or stalls (a
  small local test server in the check tool, not the mod); cancel at each step leaves no file; Delete touches only downloads;
  a download with the start time and seed of an own run stays separate.
- **In the game, headless:** one download from the local test server to a replay; then `Hostile-Check.ps1` with its tapes coming through
  the download path.
- **By hand:** the screen with mouse and controller; no connection; one real download.

**Later, only if wanted:** gameplay-mod runs, other players' runs (after the VM), a floor to start from in each list entry,
share codes with uploads.

## 9. Decisions for the user

| # | Question | Recommended |
|---|---|---|
| 1 | Build it now, try a Discord channel first, or leave it? | **Channel first**; build the list when there are about five tapes worth showing and someone asks |
| 2 | Is the aim "watch picked runs" or "send any run to a friend"? The second needs uploads | Watch picked runs |
| 3 | Reopen decision 11 (no public list), for a hand-picked list only? | Yes |
| 4 | GitHub Pages as the host, its address showing the GitHub user name? | Yes; a domain of its own only if the user wants the name hidden or the host easy to change |
| 5 | Only the user's own solo runs without gameplay mods at first? | Yes |
| 6 | Will someone record new tapes after each game update? If not, the list goes stale | Needed for a yes to 1 |
| 7 | Ask Mega Crit the three questions of section 5 before building? | Yes, one short message |
