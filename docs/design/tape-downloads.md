# Watching shared tapes: downloads from a plain file server

**Design study, 2026-12-23. Nothing is built, hosted or decided; the user says whether and when.** A simpler alternative
to the share codes of [`reports-and-sharing.md`](reports-and-sharing.md) (4.4, phase 6). Bug reports are out of scope and stay as
designed there. Read: Playback 0.54.0, game v0.115.0 (decompiled), Mega Crit's and Steam's pages on 2026-12-23.

## 1. Recommendation

**"Open from link…" in Playback: the player pastes an https link to a tape, from any host.** Playback says which site it will contact,
downloads the file, checks it as Import does, and opens its page in Run History.

- **Sharing:** a player finds their tape with "Show tape file", puts it on any file host they like, and posts the link.
- **Host, uploads, moderation:** none of ours. It costs nothing and there is nothing to keep up.
- **Format:** no change (stays 0.1). **Recorder:** no change, and still no network code.
- **Size:** small to medium, about 600 lines with tests (an estimate), all in Playback.

**What it adds over today:** the same link can already be opened in a browser and the file brought in with Import. This saves
saving the file and finding it again. That is the whole gain, so it should stay small.

**Changed the same day, after the user's questions.** The first version of this study recommended a hand-picked list on one fixed address
and turned pasted links down, mostly for the player's IP address. That was overstated (section 3), and a list is not needed for safety:
the checks on the content have to hold for any tape, listed or not.

## 2. Against the earlier server

| | Share codes (`reports-and-sharing.md`) | This design |
|---|---|---|
| Upload | From the game, anonymous | Dropped. The player uses a host of their choice |
| Server | Worker, database, storage, admin pages, rate limits, delete links | Dropped |
| Cost | Up to $5 a month | $0 |
| Moderation, takedown | Ours: report, remove, block | The host's. We host nothing |
| Download into Playback, check, own page | Yes | **Kept**, the same steps |
| "Shared with you" mark, Delete | Yes | **Kept** |
| Mismatch shown before the download | Yes | Dropped: known only once the tape is here (it is small) |
| Any player shares with any other | Yes, by code | **Yes, by link** |
| No public list (decision 11) | Yes | Unchanged |

**Is it enough on its own?** Yes for sharing runs. What it leaves out is uploading from inside the game: the sharer needs a file host.

## 3. The ways compared

| | **A. Paste a link, any host (recommended)** | **B. Paste a link, allowed hosts** | **C. A list to browse** | **D. Browser + Import (today)** |
|---|---|---|---|---|
| Who uploads, how | Anyone, anywhere | Anyone with an account there | Whoever keeps the list | Anyone, anywhere |
| Hosting, cost | None of ours, $0 | None of ours, $0 | GitHub Pages, $0 | None, $0 |
| Moderation, takedown | The host's | The host's | **Ours** | The host's |
| Upkeep | None | A list of hosts | Choosing tapes; new ones after game updates | None |
| Finding runs without a link | No | No | **Yes** | No |
| Controller | Copy the link first, then a Paste button | The same | **Works fully** | Needs a file dialog |

- **The IP address, put right.** Any site a file comes from sees the downloader's address, as with every link opened in a browser. With a normal
  host, the person sharing learns nothing about who downloads, and the downloader learns nothing about them. The one exception
  is someone who runs the server behind the link themselves and reads its log. Showing the site's name first is enough for that.
- **B** adds a list to maintain and blocks good hosts, for little gain.
- **C** solves another problem: browsing runs when nobody sent you a link. It could be added later on the same download code. It would reopen decision 11, and
  every game update empties it, since a tape replays only on its own major.minor version (`Core/ModBuildCheck.cs:109`).

**Which links work.** The link must lead to the file itself. Many hosts' share links open a web page with a download button instead; Playback
then says so. Discord's attachment links work but expire ([Discord](https://docs.discord.com/developers/reference)), so an old one fails.
Which common hosts give a direct link is to be tried before building, for a short help text.

## 4. What "safe" means

### 4.1 Two separate questions

- **Can this file harm the player?** Answered by checks on the content, whoever made it. This is what protects the player.
- **Did it come from who it says?** Not answered, and the screen doesn't pretend to: it shows the site, never a person. The tape's own
  checksums catch a damaged or half-finished download, not a dishonest one.

**No hashes or signatures.** Anyone may record and share a run, so there is no one list of trusted signers. **The content checks must hold
on their own.** Import is in the same position, and its checks were written for it.

### 4.2 The threats

Paths (section 1 too) are under `playback/src/CairnPlayback/` unless they start with `src/`. "Checked" means by the code today, for Import; a download
goes through the same code.

| Threat | Today | Missing |
|---|---|---|
| **Malformed file** | One reader; anything wrong ends in its own exceptions. `Core/TapeVet.cs:19` reads the whole tape before a byte is kept. Fuzzed (`tools/tape-fuzz`) | Nothing |
| **Huge file** | 8 MiB, checked before the reader works (`src/Cairn.Tape/TapeReader.cs:94`, `TapeLimits.cs`) | **The download must stop by itself** at 8 MiB, counting bytes as they arrive, whatever the server says |
| **Decompression bomb** | Body 128 MiB, stopped while unpacking (`TapeReader.cs:193`); header 2 MiB (`TapeFormat.cs:59`); a save's drawings 16 MB (`Core/SaveCheck.cs:98`) | Web-level compression stays off, so nothing unpacks before the reader's limits |
| **Console commands in a tape** | A fixed list of 25 names, the game's own class, networked by the game (`Core/RunCommands.cs:15`), enforced on the game's method itself (`Replay/ConsoleGate.cs:44`) | Nothing. A new command in a game update stays off until read |
| **Saves that hang or crash the game** | Bounds on every number the game loops over (`Core/SaveCheck.cs`), known models only (`SaveModels.cs:18`), 120 s for the load (`CheckpointLoad.cs:112`) | **Known gap, the same with Import:** a mod's own number in a save can still hang the game until it is closed (`playback/docs/SAFE-TO-OPEN.md` 4). Only for players with that mod loaded; nothing is written to the profile |
| **Real saves, progress, achievements** | Game methods that upload, save, delete or revoke are skipped while Playback drives (`DrivenRunGuards.cs:18`); a game test compares the profile before and after | It is a list of methods, so each game update can add one. Rerun `Hostile-Check.ps1` before release |
| **Multiplayer** | A co-op replay sends nothing: its net service drops every message (`Replay/CoopReplay.cs:32`) | Downloads only from the main menu's Run History, never during a run |
| **Messages to other mods** | Only to mods the tape was recorded with, at the same version (`Mods/MatchedMods.cs:26`) | Nothing new. As in co-op with a stranger, the mod must cope with what it gets |
| **Text on screen** | Control, direction and invisible characters removed, lengths cut (`Core/TapeText.cs:45`), markup neutralised (`:19`) | The link and the site's name get the same treatment. Look-alike letters in a site's name are shown in their plain `xn--` form |
| **Pictures** | A tape carries none. Map drawings can hold rude words or pictures | Nothing: the player chose the link, and Delete is on the page |
| **A tape posing as the player's own run** | Run History joins a tape to a `.run` by start time and seed, and shows the biggest tape first (`Core/RunHistoryShelf.cs:78) | **New rule:** a downloaded tape is never joined to the player's own runs; it is an entry of its own, marked "Shared run" |
| **Overwriting a file** | Import replaces an earlier import of the same file name (`WorkDir.cs:65`) | Downloads go to a folder of their own, named by the file's hash, never by the link or the server |
| **Plain http, redirects** | No network code exists | https only, certificates checked. Up to five redirects (file hosts use them), each held to the same rules |
| **Addresses on the local network** | — | Refused: a bare IP address, `localhost`, or a name that resolves to a private address. What could still slip by is a plain read whose answer nobody but the player sees |
| **The player's IP address** | — | The site sees it, as in a browser (section 3). Playback names the site and asks first. The request carries no player, version or mod details, and no cookies |

**The existing checks are strong, and they are not proof.** They were written for this case and tested with hostile tapes. A download opens no
door that Import doesn't have; it makes using it easier.

## 5. The rules

| Question | What is written | Reading |
|---|---|---|
| May a mod download data? | [Mod rules](https://megacrit.com/sts2-mod-rules/), rule 3: "Downloading data (scores, JSON, images) is fine." | **Yes.** Code never; a tape holds none |
| May a mod make web requests? | No rule of its own | Follows from rule 3. The game itself uses .NET's `HttpClient` (`MetricUtilities`, `TimeServer`), so it works in its runtime; that shows it can be done, not that it's allowed |
| Compressed files | Rule 4 rejects "encrypted data" in a mod | A tape is plain Brotli and isn't in the upload |
| Where files go | Rule 5: `ModStorage`, encouraged, not enforced yet | Playback's own storage, already used |
| Starting programs, native code | Rules 1 and 2 | None needed |
| Consent, privacy, telemetry | **Not mentioned** | We ask anyway (section 6) |
| Money, affiliation | [Content policy](https://megacrit.com/content-policy/): no paid mods, no suggestion of being official | Free; the Workshop page already says it is unofficial |
| Steam | The parts of the [Subscriber Agreement](https://store.steampowered.com/subscriber_agreement/) and [conduct rules](https://store.steampowered.com/online_conduct/) read say nothing on a mod's downloads | Not a clear yes. The Workshop section (6.B) could be read only in summary |

The rules page says it will likely change; read it again before building.

**Questions for Mega Crit** (to ask only with the user's yes):

1. Does the scanner accept `HttpClient` used to fetch a data file from an https link the player pastes?
2. Are "data" files that the mod then replays through the game's own systems covered by rule 3?
3. Is a consent text expected before a mod's first request?

A rejection carries no penalty, but it would hold up the update it is in. So the feature ships in a release of its own.

**Our own check forbids it today.** `playback/t0.ps1:12` fails on `HttpClient` and sockets. It would allow `HttpClient` in one named file and
nowhere else, as it does for the one `unsafe` method.

## 6. What the player sees

1. **"Open from link…"** sits beside "Import tape…" in Run History, on the main menu only. It opens a small box with a text field, **Paste**
   and **Download**. With a controller: copy the link outside the game, then press Paste. Nothing is read from the clipboard until Paste is pressed.
2. **Before any request:** "Download from *site name*? That site will see your internet address, as when you open a link in a browser. Cairn sends
   nothing about you or your game." **Download** / **Cancel**, with "Don't ask again for this site". A setting on the Mods screen turns the feature off.
3. **Progress** and **Cancel**; leaving the screen cancels too. Limits: 10 s to connect, 60 s in all.
4. **Then** the size and the Import checks; only a tape that passes is written.
5. Its Run History page opens, marked "Shared run, from *site name*". Nothing plays by itself.
6. **Errors**, one plain line each, nothing left behind: not an https link; no connection; the file is gone or the link expired; the link opens a
   web page, not a tape; too big; the tape was refused (with the reason); it needs a newer Playback; no room on the disk.
7. **Another version or missing mods:** the page still opens (floors, deck, relics) and says why it can't be replayed, through the check that exists
   (`Core/ModBuildCheck.cs:109`). No offer to fetch a mod and no "play anyway".
8. **Kept** in Playback's storage as `downloads/<first 32 hex digits of the hash>.cairn` (the game allows names of 72 characters),
   until the player presses **Delete** on its page or **Delete all downloads** in the box. At most 50 files or 100 MB; then the
   player is asked to delete some. Nothing is removed silently, and Delete never touches recorded or imported tapes.

## 7. Privacy of a shared tape

Sharing is the player's own act, on a host they choose. Our part is that they know what the file holds.

- **Steam IDs:** tapes from Recorder 1.24.0 on hold stand-ins (1, 2, 3…), checked before each write (format spec 5.14). Older ones may hold
  real IDs. "Show tape file" should say so for such a tape (`Core/TapeShelf.cs:132` knows).
- **Names:** not in a tape. Viewers see "Player 2".
- **Still in it:** every teammate's play, dates and times to the millisecond, pauses, the full mod list (private mods too), some mod
  settings, map drawings, typed console commands, the system (`reports-and-sharing.md` 5.1).
- **So** the line at "Show tape file" gains: "It holds everyone's play in this run. Ask your teammates before you post it." The Workshop page says this already.
- Once a link is public, copies can't be called back. Deleting the file on the host stops new downloads only.

## 8. Smallest useful version

**In Playback only.** The Recorder's "no network" promise stays true. Playback's Workshop text says "No network access" today and
must change in the same release, in both languages.

| Part | About |
|---|---|
| Checking the link and each redirect, names, limits (no game needed, so T0 tests it) | 120 lines |
| The one file with network code: byte limit, time limits, cancel; no cookies, no decompression | 130 |
| The box, the question, Delete, setting, texts in English and Chinese | 200 |
| Tests | 150 |

**Tests**

- **T0:** links that must be refused (http, IP addresses, `localhost`, private addresses, user names inside a link); a server that sends too much, stops
  halfway, stalls, answers with a web page, or redirects to a refused address or in a loop (a small local test server in the check tool, not the
  mod); cancel at each step leaves no file; Delete touches only downloads; a download with the start time and seed of an own run stays separate.
- **In the game, headless:** one download from the local test server to a replay; then `Hostile-Check.ps1` with its tapes coming through
  the download path. The local server needs an exception that exists only in test builds.
- **By hand:** the box with mouse and controller; no connection; one real link from each host the help text names.

**Later, only if wanted:** a list to browse (section 3, C); uploading from the game, which needs the earlier server.

## 9. Decisions for the user

| # | Question | Recommended |
|---|---|---|
| 1 | Build "Open from link…", or is a browser and Import enough for now? | Build it when wanted: it is small and needs no upkeep |
| 2 | Any https host, or only named ones? | Any |
| 3 | Ask before each new site, or once for the whole feature? | Each new site |
| 4 | Ask Mega Crit the three questions of section 5 before building? | Yes, one short message |
