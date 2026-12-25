# Watching shared tapes: downloads from a plain file server

**Built in Playback 0.55.0 (2026-12-24, the user's yes), not yet on the Workshop.** Studied the day before as a simpler alternative
to the share codes of [`reports-and-sharing.md`](reports-and-sharing.md) (4.4, phase 6). Bug reports are out of scope and stay as
designed there. Read: Playback 0.54.0, game v0.115.0 (decompiled), Mega Crit's and Steam's pages on 2026-12-23 (Mega Crit's again on
2026-12-24: the same).

**What the user settled:** this is a convenience around opening a link in a browser, downloading the file and importing it. So a downloaded
tape is an imported tape: the same checks, the same kind of entry in Run History, no trust gained or lost. (Since 0.58.0 it is kept in a
folder of its own, `shared/DATE/`: the user's ask, 2026-12-24.) Dropped from the study for that reason: a
question before each new site, a "Shared run" mark, storage limits of its own, Delete, and a setting to turn it off.

## 1. Recommendation

**"Open from link…" in Playback: the player pastes an https link to a tape, from any host.** Playback says which site it will contact,
downloads the file, checks it as Import does, and opens its page in Run History.

- **Sharing:** a player finds their tape with "Show tape file", puts it on any file host they like, and posts the link.
- **Host, uploads, moderation:** none of ours. It costs nothing and there is nothing to keep up.
- **Format:** no change (stays 0.1). **Recorder:** no change, and still no network code.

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
| "Shared with you" mark, Delete | Yes | Dropped, as Import has neither |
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
Which common hosts give a direct link has not been tried; the box says only that the link must lead to the file itself.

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
| **Multiplayer** | A co-op replay sends nothing: its net service drops every message (`Replay/CoopReplay.cs:32`) | Nothing: a download changes nothing in a run. (The pause menu's Compendium leads to Run History too, so a player can press Download in a run) |
| **Messages to other mods** | Only to mods the tape was recorded with, at the same version (`Mods/MatchedMods.cs:26`) | Nothing new. As in co-op with a stranger, the mod must cope with what it gets |
| **Text on screen** | Control, direction and invisible characters removed, lengths cut (`Core/TapeText.cs:45`), markup neutralised (`:19`) | The link and the site's name get the same treatment. Look-alike letters in a site's name are shown in their plain `xn--` form |
| **Pictures** | A tape carries none. Map drawings can hold rude words or pictures | Nothing: the player chose the link |
| **A tape posing as the player's own run** | Run History joins a tape to a run by start time and seed (`Core/RunHistoryShelf.cs:78`), with Import as here | Nothing: joining is what lets a teammate's tape of the same run show as another seat |
| **Overwriting a file** | Import replaces an earlier import of the same file name | A download never does: a name already taken by another tape gets part of its hash added (`Core/TapeLink.cs`) |
| **Plain http, redirects** | No network code exists | https only, certificates checked. Up to five redirects (file hosts use them), each held to the same rules |
| **Addresses on the local network** | — | Refused: a bare IP address, `localhost`, a name without a dot, or a name that resolves to a private address; the address checked is the one connected to. With a proxy set in the system (common in China) the proxy looks the name up, so that last check is the proxy's |
| **The player's IP address** | — | The site sees it, as in a browser (section 3). The box names the site beside Download, before anything is sent. The request carries no player, version or mod details, and no cookies; it calls itself `CairnPlayback`, as some hosts refuse a request that names no program |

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
| Consent, privacy, telemetry | **Not mentioned** | The box says what is contacted, and nothing is sent before Download is pressed (section 6) |
| Money, affiliation | [Content policy](https://megacrit.com/content-policy/): no paid mods, no suggestion of being official | Free; the Workshop page already says it is unofficial |
| Steam | The parts of the [Subscriber Agreement](https://store.steampowered.com/subscriber_agreement/) and [conduct rules](https://store.steampowered.com/online_conduct/) read say nothing on a mod's downloads | Not a clear yes. The Workshop section (6.B) could be read only in summary |

The rules page says it will likely change; read it again before the upload.

**Questions for Mega Crit** (not asked; only with the user's yes):

1. Does the scanner accept `HttpClient` used to fetch a data file from an https link the player pastes?
2. Are "data" files that the mod then replays through the game's own systems covered by rule 3?
3. Is a consent text expected before a mod's first request?

A rejection carries no penalty, but it would hold up the update it is in. So the feature ships in a release of its own.

**Our own check** (`playback/t0.ps1`) refuses network code everywhere in the mod but `Core/TapeDownload.cs`, and there allows only .NET's
`HttpClient`, its handler and `Socket`.

## 6. What the player sees

1. **"Open from link…"** sits beside "Import tape…" in Run History. It opens a small box with a field, **Paste**, **Download** and **Cancel**.
   With a controller: copy the link outside the game, then press Paste, which has the focus. Nothing is read from the clipboard until Paste is pressed.
2. **Once the field holds a link,** the box says: "Contacts *site name*, as opening the link in a browser does. Nothing about you or your
   game is sent." Pressing Download is the consent.
3. **Progress** in KB. Cancel, Escape or leaving the screen stops it and leaves nothing behind. Limits: 10 s to connect, 60 s in all.
4. **Then** the Import checks; only a tape that passes is written, into the day's folder of Playback's storage (`shared/2026-12-24/`; before
   0.58.0 among the imported tapes, where those stay), under the link's own file name (or `shared-<hash>.cairn`). A tape already here under
   that name, imported or downloaded on any day, is not written again, and another tape of that name gets a hash added. "Show tape file" opens that folder.
5. Its Run History page opens, and the status line says "Downloaded … from …". Nothing plays by itself. A tape of another version or with
   missing mods still shows its page, and why it can't be replayed, as an imported one does.
6. **Errors**, one plain line each in the box, which stays open: not a link; not https; this computer or its network; no secure connection; too slow;
   the file is gone or the link expired; it leads to a web page or another file (use the browser and Import); too big; the tape was refused, with the reason.

## 7. Privacy of a shared tape

Sharing is the player's own act, on a host they choose. Our part is that they know what the file holds.

- **Steam IDs:** tapes from Recorder 1.24.0 on hold stand-ins (1, 2, 3…), checked before each write (format spec 5.14). Older ones may hold
  real IDs; no Workshop player has one.
- **Names:** no Steam names. A tape has a name only if the player typed one in the Recorder's settings (1.29.0,
  [`player-name.md`](player-name.md)); else viewers see "Player 2".
- **Still in it:** every teammate's play, dates and times to the millisecond, pauses, the full mod list (private mods too), some mod
  settings, map drawings, typed console commands, the system (`reports-and-sharing.md` 5.1).
- The Workshop page says this already, and asks players to ask their teammates before they post a co-op run.
- Once a link is public, copies can't be called back. Deleting the file on the host stops new downloads only.

## 8. How it is built

**In Playback only.** The Recorder's "no network" promise stays true. Playback's Workshop text changed with it, in both languages.

| Part | Where |
|---|---|
| The rules for a link and each redirect, private addresses, the file's name | `Core/TapeLink.cs` |
| The one file with network code: byte limit, time limits, cancel, up to five redirects; no cookies, nothing unpacked on the way | `Core/TapeDownload.cs` |
| The box | `Ui/LinkBox.cs` |
| Keeping the tape after Import's checks | `Ui/PlaybackStorage.cs`, `Keep` |

**Tests**

- **T0** (`playback/tools/Playback.Check/LinkTest.cs`), against made-up answers: refused links and addresses; too much, a broken-off or stalled answer, a web page, errors,
  redirects to a refused address or in a loop; cancel; what a request says; file names.
- **Real links, by hand:** `Playback.Check fetch URL`. Run 2026-12-24: tapes from GitHub, with and without a redirect; a missing file; a
  web page; expired and self-signed certificates; a public name that leads to this machine; an unknown host. Each ended as it should.
- **In the game** (`--cairn-ui` actions `link:`, `linkrefused:`, `linkcancel:`, which need the internet). Run 2026-12-24, headless, on v0.111.1,
  v0.114.0 and v0.115.0: clean. The tapes there are the repository's small test files; a full run has not been downloaded, since none of ours is public.
- **By a person, not done yet:** `playback/docs/UI-MANUAL-TESTS.md` AC.

## 9. Still open

- Ask Mega Crit the questions of section 5 before the upload, or upload and see. A rejection carries no penalty but holds up the update.
- **Later, only if wanted:** a list to browse (section 3, C); turning the share links of common hosts into direct ones; uploading from the
  game, which needs the earlier server.
