# Bug reports and shared runs

**Designed with the user 2026-12-16. Built so far: phase 0, "Safe to open" (section 6.1), phase 1, "No Steam IDs" (section 5.2, format spec 5.14), and phase 2, "Server" (built and tested locally 2026-12-17, never deployed; removed from the repository on 2026-12-28, last in commit a498912 as `old-server/`). Nothing else is built, bought or set up; the
user says when to start each phase.**

**After launch (the user, 2026-12-17):** the server and reporting from the game (phases 2, 3 and 5) don't hold up
launch. At launch, players report on the Cairn Discord server (https://discord.gg/7YFtcpJ8Bk, forum channel #bug-reports) and on the Workshop page, attaching the tape that "Show tape
file" finds; the Workshop page says what a tape holds (section 4.1, step 4). The server was built and
tested, never deployed, and is out of the repository since 2026-12-28: bug reports wait for a public Cairn Server (`server-design/`). A stranger's tape still replays only in the sealed VM
(phase 4), however it reached us.

How a player sends us a bug report with a tape, and how players later share runs, without anyone being able to harm
our machines or another player's. Versions read: Recorder 1.22.3, Playback 0.41.0, game v0.115.0 (decompiled).

**A simpler way to share runs (built 2026-12-24, Playback 0.55.0):** [`tape-downloads.md`](tape-downloads.md) has Playback
download a tape from a link the player pastes, on any file host, without uploads or this server.

## 1. In short

- **Reports at launch, two ways into one server:** Send inside the game (Playback only), and a web page for crashes and
  broken tapes. Anonymous. Each report gets a private link with its status and a Delete button.
- **Tapes stop holding Steam IDs.** The Recorder writes stand-ins (1, 2, 3…) from the start, so a tape can be passed on
  as it is. Real names on your own runs come from the game's `.run` file.
- **Cloudflare** receives and stores, at up to $5 a month. It never opens a tape.
- **Strangers' tapes are replayed only in a sealed virtual machine** on solomon: no network, no Steam, no passwords,
  reset after every tape.
- **Sharing at launch** is a "Show tape file" button plus today's Import. Share codes (no public list) come later, on
  the same server.
- **Before any launch, with or without reports:** the fixes of section 6.1. Import exists today, and a crafted tape
  can make Playback run any console command, `cloud delete` (Steam Cloud saves) included.

## 2. Decisions (the user, 2026-12-16)

| # | Decision | Why | Turned down |
|---|---|---|---|
| 1 | Reports are sent from the game and from a web page, both at launch | Easiest for players, and a way that still works when the game or the tape is broken | Web page only (recommended for less launch work); in game only |
| 2 | Cloudflare hosts it | No server to patch, downloads cost nothing extra, away from home | A rented server; a Tally form; solomon on the internet |
| 3 | Up to $5 a month | Gives a spending limit on the server code and more time per request | Free plan only; $25 |
| 4 | Anonymous | The least personal data to look after | Steam sign-in; GitHub issues |
| 5 | Tapes never hold Steam IDs; names come from the player's own `.run` | Teammates never agreed to be in someone's report. A Steam ID leads to a person's profile. No cleaning step is then needed | Cleaning on sending; keeping IDs; no names at all |
| 6 | No Export. A "Show tape file" button | With decision 5 the file is already safe to pass on | An Export that writes a cleaned copy |
| 7 | Reports are deleted 90 days after closing, 12 months after arrival at the latest | Long enough for a bug that comes back | 30 days; until asked |
| 8 | A status page, plus an optional contact field | Players can see it was read; we can ask a question | Status page only (recommended); no reply |
| 9 | AI sorts every report; it sees the text and our check results, never the contact | Saves reading time | AI only when asked (recommended); no AI |
| 10 | Strangers' tapes are replayed in a sealed VM on solomon | The game itself loads the saves in a tape | A rented machine; never replaying |
| 11 | Later sharing is by code only, with no public list | Little to moderate | A list to browse |

## 3. What the Workshop rules allow

Source: https://megacrit.com/sts2-mod-rules/, read 2026-12-16 (page built 2026-12-14, no version or date of its own;
it says the rules will likely change).

| Question | Rule | What it says |
|---|---|---|
| Downloading a tape | 3 | "Downloading data (scores, JSON, images) is fine." Code is not, so a tape must never carry any |
| Opening our web page | 2 | `ModHelper.OpenLink(url)`, https only |
| Uploading from a mod | none | **Not mentioned**, neither allowed nor forbidden. Nor are telemetry, consent or privacy |
| Packing what we send | 4 | Encrypted data is rejected, so tapes stay plain Brotli and the link is ordinary https |
| Where files go | 5 | The mod's own `ModStorage` (not enforced yet). Downloads go there |

The content policy (https://megacrit.com/content-policy/) adds: no charging, paywalls in or outside the game included (donations are allowed), so paid features can't cover the hosting, nothing
discriminatory, no suggestion of being official. The web page must say it isn't Mega Crit's.

Precedent, not permission: STS2PGN, Replay2 and RelayTheSpire Companion are on the Workshop and upload runs
(`../research/REPLAY-MODS-SURVEY.md`); some may be older mods with a pass on the new rules.

**Ways to send, compared**

| Way | For | Against |
|---|---|---|
| In the game | One screen, no file to find | Playback gains network code the scanner might question |
| Web page by `OpenLink` | No network code; works after a crash; a robot check is possible | The player finds and picks the file |
| **Both (chosen)** | Each covers the other's gap; one server | The most to build before launch |

**The review can't be tried beforehand:** the uploader holds no scanner, and its `status` only reports on files already
uploaded (`../FEATURE-PARITY.md`, "Workshop readiness pass"). If it rejects the in-game sender, launch with the web page alone: a rejection carries no penalty and
the server is the same. **The Recorder stays without network code**, so its "no uploads, no network" line stays true;
Playback's description must say what it sends and when.

## 4. The player's flow

### 4.1 Reporting in the game

"Report a problem" is on a run's page in Run History, and on the overlay when a replay is stuck or differs. One screen:

1. **What went wrong** (required, up to 4,000 characters), with "Please leave out names and other personal details".
2. **Contact** (optional): "Only to ask you about this report. Deleted with it."
3. **Attach this run** (on by default) and its size.
4. **What will be sent**, always shown: the whole run with every player's actions, teammates' included; the mod list
   with versions; some mod settings; dates and play times; map drawings; the game version, system and how the replay
   ended. Then: "Nothing here names you or your teammates on Steam. Stored by Cairn (not Mega Crit), deleted 90 days
   after the report is closed. An AI service reads the text, not the contact."
5. A tick box, **off**: "You may keep this tape to test future versions."
6. **Send** / **Cancel**.

Then "Sent", with the private link (Copy, Open). Playback keeps the links of sent reports in its storage so they can be
found again. Nothing is ever sent without this screen: no "always send", nothing in the background, no automatic
crash reports. If sending fails, the text stays, with "Open the report page instead".

### 4.2 Reporting on the web

Same fields, a file picker and Cloudflare's robot check (Turnstile). It takes the `.cairn` and, for a run cut short,
its `.tail`. Text alone is fine. The Recorder's Workshop page links here too, for players without Playback.

### 4.3 Show tape file

**Built in Playback 0.46.0** (`src/Cairn.Mods/ModFiles.Game.cs` `ModFiles.TryShowFolder`, `playback/src/CairnPlayback/Ui/RunHistoryTapes.cs` `ShowTapeFile`). On a taped run's page, a "Show tape file" button sits beside "Import tape…": on v0.115+ it opens the tape's mod storage folder via the game's `ModStorage.ShowFolder()` (starting no program ourselves) and shows the tape's filename (from 0.59.1 it also copies the path of the folder holding the tape, since `ShowFolder` opens only the mod's top folder and rule 2 lets a mod open no other); on v0.114 it copies the folder path to the clipboard and names the file. Only a closed tape is whole in one file, so for a run in progress the status line adds `(in progress: include <file>.tail too)`. Whether the Workshop review minds `ShowFolder` (rule 2 is about starting programs) shows only after an upload (`docs/WORKSHOP-READINESS.md`).

### 4.4 Sharing, later

1. **Share run** shows the same "what will be sent" list, with "Anyone with the code can watch this run". A co-op run
   adds "Your teammates' play is in it too. Ask them first."
2. The player gets a **code** (random, unguessable) and a link. The server keeps the run until the sharer deletes it
   or nobody has opened it for 12 months (a proposal).
3. **Open a shared run** sits beside Import. It takes a code, downloads the tape into Playback's storage, checks it
   (6.1) and shows its Run History page, marked "Shared with you". Nothing plays by itself.
4. A shared run's page has **Report this run** and **Delete**.
5. **Backlog idea (the user, 2026-12-17):** when we build uploads (shares) or exports, consider repopulating player
   display names (Steam's; a player's own typed name is in the tape since Recorder 1.29.0) into the uploaded/exported tape file (from the local `.run` or `names.json` cache, still without Steam
   IDs—likely opt-in so teammates' names aren't published without consent) so viewers see names instead of "Player N".

### 4.5 When a tape doesn't match the player's game

The existing build check stays (`../../playback/docs/RUN-HISTORY.md`): another game major.minor or other gameplay mods
means no replay, with the reason shown and no "Replay anyway". The page itself (floors, deck, relics) still opens. For
shares, the server also keeps the game version and mod names the sender's game stated, so the mismatch can be shown
**before** the download. It is display only; the downloaded tape decides. Never offer to fetch or install a mod, or
open a link a tape holds. A tape that asks for a newer Playback says so.

This limits sharing: each game update ends replays of older shared runs, unless the player keeps the old version.

## 5. Privacy

### 5.1 What a tape holds

From `../../format/registry.md`, the code, and copies of five tapes (one 3-player, one 2-player, three single-player).

| In the tape | Where | What we do |
|---|---|---|
| **Steam IDs** of every player, co-op only (1 in single player) | Header 120 and 142, most records, inside packed actions and messages, every save and the RunEnd entry, checksums with full dumps | Never written (5.2) |
| Players' names | Steam names: not stored. The game asks Steam for them by ID. Since Recorder 1.29.0 the name a player typed for their own tapes, if they typed one ([`player-name.md`](player-name.md)) | Stays so. The typed name is the player's own choice and is shown in "what will be sent" |
| Whole game saves (75 in a 48-floor run) | Checkpoints | Needed to replay |
| Every teammate's decks, choices, unlocks | Saves, records, header 120 | Needed; said on the consent screen |
| Map drawings, everyone's | In the saves | Kept; said on the consent screen. Can hold handwriting or rude pictures |
| Mod list, versions, file hashes, private mods too | Header 3, 130 | Kept; said on the consent screen |
| Mod settings and mod state | Header 145, kind 14 | Already drops names like token, password, email, Steam ID, and values with the player's home folder |
| Dates and times to the millisecond, pauses, time away | Header 8, keys 22–28, saves | Kept; "dates and play times" |
| Typed console commands and the game's answers | Kinds 15, 17 | Kept |
| Error texts | Kind 6: the raw exception message | **Can hold a file path with the computer's user name.** Apply the mod-state path rule here too |
| Operating system | Header 122 | Kept |

The player's real run ULVJWWA3VLAL (Steam, three players) shows the scale: its old-format tape holds the three Steam
IDs about 3,400 times; Spire Codex's journal of it holds seat numbers only; the game's own `.run` holds the IDs and no
names. The first `.cairn` tapes of a Steam co-op run (2026-12-16, two players, 10 floors) hold them too: 5.2.

### 5.2 Stand-ins for Steam IDs

- **Numbered in the order of the real IDs, not of the seats.** The game sorts some effects by player ID
  (`DeterministicModelComparer`), so another order could change a fight. Every player's machine gets the same numbers.
  Its random numbers use the seat, not the ID.
- **Replaced as the Recorder writes:** header, record owners, saves and RunEnd (numbers and map keys), and the packed
  actions, choices and messages, which must be packed again because IDs sit at odd bit positions.
- **Where they were in a real Steam tape** (2026-12-16, `Cairn.Tape.Check scan-ids` on `1H9XWQB2V0BH`, 836 hits on PC / 834 on Mac): record owners, senders and buyers; map keys of the header's
  unlocks, Boundaries, Sessions and Checkpoint counters and combat leftovers; every save's JSON and the RunEnd entry;
  the header's own seat; two packed actions at odd bit positions; and two places not foreseen before scanning: **the text
  label of some checksums** (a potion used, a turn's end undone — key 4) and **`map_drawings` inside Checkpoint saves**
  (33–34 hits per tape: `SerializablePlayerMapDrawings.playerId` packed by `PacketWriter`, then gzipped and base64-encoded).
  In that run the seats' order is not the IDs' order, so it tests the numbering rule above.
- **Leak gate:** `Cairn.Tape.Check scan-ids [--from <tape-or-run>]... <tape>...` unpacks a tape and scans its header,
  index, live and superseded records, CBOR text, UTF-8 saves, base64-gzip payloads inside saves, and bit-shifted 64-bit
  LE/BE binary payloads for any SteamID64 or known target ID, exiting 0 only on zero hits. Phase 1 must pass it clean.
- **Checksums need computing again.** The game's checksum covers the ID. The Recorder therefore hashes the same state
  with stand-ins; a replay runs with stand-ins and gets the same value. The original must not be written: with
  everything else known, an ID can be worked back from it.
- **Other mods' messages** are the gap: if a message can't be unpacked and packed again, or a known ID is still found
  in it, it is left out with a note. Mod state is searched for the same IDs. No mod is named (root `CLAUDE.md`).
- **Names:** when the run's `.run` is on this computer (start time and seed match, as Run History does already),
  Playback takes the IDs from it and asks Steam. Friends' names are there at once; for strangers Steam has
  `RequestUserInformation`, which its documentation suggests works, to be tested. For local runs without a `.run` yet
  (in-progress co-op runs, branched tapes, deleted `.run`s, or offline play), Recorder 1.24.0 writes a local-only
  `data/names.json` cache (`src/Cairn.Mods/PlayerNameCache.cs`, outside `tapes/`, keyed by `seed|startTime` and
  stand-in number, never storing Steam IDs or raw account IDs), which Playback 0.45.0 reads via `ModFiles.SiblingStorage`
  for both Run History's tape-only page and replays. Then the name the player typed for their own tape (Recorder 1.29.0,
  [`player-name.md`](player-name.md)). Otherwise "Player 2". Names are strangers' text (6.4); Steam's are never
  written to a tape or log.
- **Knock-on:** Run History joins co-op seats of one run by seed, characters and IDs. Stand-ins weaken that a little:
  two groups playing the same seed and characters could be joined. Add the act list or start time if it matters.
- **Older tapes** with real IDs still play. Report and Share refuse them ("recorded by an older version"), and the
  co-op test tapes get re-recorded over time.

This is a format change (`format/`, `src/Cairn.Tape/`, both mods) and is cheapest before the first release.

**Built 2026-12-16** (Recorder 1.23.0, Playback 0.44.0; format spec 5.14, capability 14). How it came out:
- **One rule, no per-type unpacking.** The game writes every net ID with `PacketWriter.WriteULong` (64 bits, low bit
  first, at any bit position), so a same-length swap at all eight bit offsets replaces it in actions, choices, messages,
  full dumps and the checksum state alike; saves are JSON, replaced as text, and their packed strings (the map drawings:
  gzip and base64, the player's ID inside at an odd bit offset) unpacked, swapped and packed again. One generic pass
  (`Cairn.Tape.PlayerIdMap`) runs on every record and the header as the Recorder queues it.
- **The numbers:** IDs below 2^32 (single player, local test games' 1, 1000, 2000) stay as they are, so every older test
  tape and local game is unchanged; IDs from 2^32 up get the next numbers in their own order. The ENet host is always 1, so
  a local test of the ordering needs joiners with long IDs out of seat order (sts2-envs `-JoinerIds`).
- **Checksums** are the game's XxHash32 over the swapped state bytes, 0.1 to 0.2 ms each (the game's own costs the same).
  With nothing to swap they equal the game's own, which the Recorder checks on every one.
- **The last check** is on the writer thread; the log goes through the same replacement too.
- **What it showed:** the two real Steam tapes of 2026-12-16 re-recorded by the new Recorder hold no ID in any decoded byte
  (`Cairn.Tape.Check ids`, every bit offset, inside gzip) and replay clean as each player, every recomputed checksum equal;
  a three-player game with long joiner IDs out of seat order, saved and quit, continued on every seat. Results in
  `../FEATURE-PARITY.md`, "No Steam IDs in tapes".
- **Not seen without a real Steam run:** the names from the `.run` in a replay (Steam's names for real IDs), a stranger's
  name through `RequestUserInformation`, a real rejoin's resume over Steam with stand-ins, and a single player's own
  account ID in a path on Steam (local games have no Steam ID).

### 5.3 Keeping and deleting

- The private link deletes the report at once: text, contact, tape. It needs a button press, so a link preview can't
  do it. The link is the only key; a lost link means asking us with the report's number.
- Otherwise: 90 days after closing, 12 months after arrival at the latest, enforced by the server's daily job with a
  storage rule behind it. The sealed VM and any working copy keep nothing.
- A tape with the "keep for testing" tick may move to our private test tapes, without text or contact. It can then no
  longer be deleted by link, and the box says so.
- The AI service deletes what it was sent within 30 days by default, longer when flagged for abuse (Anthropic's
  policy, linked in 7.3). The page says deletion there lags ours.
- Internet addresses: only a scrambled form with a key that changes daily, kept a day, for rate limits. Cloudflare
  itself sees the address.
- Teammates may ask for deletion too: the seed and date find the report.

## 6. Threats

### 6.1 A hostile tape opened in Playback (every player)

The largest risk: **it existed through Import until Playback 0.43.0**. Found by reading the code; since then each row was tried with a
hostile tape and closed (2026-12-16, phase 0: `playback/docs/SAFE-TO-OPEN.md`). Below the table: what came out differently.

| # | Found | Can do | Must have |
|---|---|---|---|
| 1 | **Console commands.** A replay runs a command when the **tape** says it is a networked one (kind 15 key 6). The same holds for a command inside a co-op action (`NetConsoleCmdGameAction`). The game's `ProcessNetCommand` checks nothing | Run any command: delete Steam Cloud saves, revoke achievements, post scores, change the profile, crash the game | The running game's own `IsNetworked` decides, never the tape, on **both** paths, plus a fixed list of the game's run-changing commands. Anything else is logged and skipped |
| 2 | **No limit on the unpacked body** (`TapeReader.DecodeBody`), and the header may unpack to 64 MiB | A tiny file fills the memory | Limits on file, header, body, records and one save (6.2) |
| 3 | Import reads a file of any size and copies it without checking | A bad tape in storage could hang Run History at each opening | Check fully, then copy. A tape that fails later is set aside, not tried again |
| 4 | The CBOR reader allows one object per input byte, 512 levels deep | Memory many times the input | A count limit per record and tape, and far fewer levels |
| 5 | The save goes to the game's own loader | The game's JSON reader is typed and builds no types named in the data, so running code this way looks unlikely. But the game trusts its saves: crashes, hangs, huge lists | Check our limits and the save's basic shape first (players, deck sizes, known model IDs), time out, and fail back to the menu |
| 6 | Recorded messages reach other loaded mods | As playing co-op with a stranger who has that mod | Only for the mods the build check matched; errors caught |
| 7 | Text on screen: mod names, seeds, event keys, errors | Markup that breaks or fakes the page | 6.4 |
| 8 | A replay must not touch the profile | `DrivenRunGuards` blocks a list of game methods | Keep the list, and test that a hostile set leaves the profile folder and Steam calls untouched |

**Done, and what came out differently:**

| # | Done | Differently, or left |
|---|---|---|
| 1 | Playback 0.42.0, on every path, tried in the game | There was a third way in, an action inside a recorded network message, so the last gate sits on the game's own method. A mod's networked command never runs, at the cost named in SAFE-TO-OPEN section 1 |
| 2, 4 | Format spec 6.4, the one reader and writer; hostile vectors | File and tail 8 MiB each, not 4 (ten times the largest tail is 4.5 MB); 96 levels, not 32; also limits on items, chunks and segments. Nothing we have is refused |
| 3 | Import looks at the whole tape before it copies; a bad stored tape is set aside | It stays where it is and is tried again after an update |
| 5 | Checked before the load, 120 s for the load, back to Run History when it fails | Worse than thought: the save's own numbers drive loops, its map drawings unpack without limit, and it can set any property of a card. A mod's own number in a save can still hang the game (left, SAFE-TO-OPEN section 4) |
| 6 | Only mods the tape was recorded with at this version; errors caught. The same for recorded mod settings | |
| 7 | Plain text in our labels; the game's own labels on Run History's page read markup, so a tape's page has none | |
| 8 | The list is longer; a game test compares the profile before and after | The test found one: each replayed fight wrote over the player's last-fight file, which the game attaches to its own bug reports |

A checksum or hash in the file proves only that it is undamaged: an attacker computes them too. Signing wouldn't help,
since anyone may record a run.

### 6.2 Limits and fuzzing

Largest of our test tapes: 162 KB, its tail 455 KB, one save 131 KB; a 48-floor run unpacks to about 6.6 MB of saves.
Proposed, to confirm against every tape with at least ten times the largest seen: tape and tail 4 MiB each, header 2
MiB, body 128 MiB, records 500,000, one save 4 MiB, depth 32. **Settled 2026-12-16** over 564 tapes: format spec 6.4.

The limits belong in `src/Cairn.Tape/` (one reader), stated in the format spec, so mods and tools share them.
**Built** (`tools/tape-fuzz`, SAFE-TO-OPEN section 7). As planned: `Cairn.Tape.Check selftest` already tries 3,000 damaged copies and every cut. Add: a coverage-guided fuzzer on the
reader (a tool, not in the mods), built tapes that break each limit, and hostile vectors kept as tests. Pass means: a
clean refusal, bounded memory and time, and no exception but the reader's own.

### 6.3 Our server

- It **never unpacks or reads** a tape: the first bytes say `CAIRN`, the size fits, store under a random name. Every
  deeper check happens elsewhere.
- Uploads go to private storage, are served only as downloads, and from another host name than the pages.
- The admin pages sit behind Cloudflare Access (one account, two-step sign-in) on their own host name.
- The private link is 128 random bits or more, stored hashed, kept out of logs and referrers.
- The mod holds no secret: anyone can read it out. So the in-game way can't prove it is the game.

**Spam and floods.** Per address: a few reports an hour and a day. In total: a daily count and a storage cap (say 500 a
day and 5 GB), then "Reports are paused, try later". The in-game way has its own smaller daily cap and points to the web page,
with its robot check, when it runs out, so a script abusing one can't close the other. A switch turns each way off.

### 6.4 Text from strangers

Report text, contact, mod names, seeds and file names are plain text everywhere: escaped in HTML, no Markdown, no
clickable links, control and text-direction characters removed, lengths cut, a strict content policy on the pages, and
Godot's plain labels or escaped markup in the game.

### 6.5 AI sorting

It is a single call per report: the text marked as data, our own check results, and **no tools, no memory, no other
report's text beyond short titles for spotting duplicates**. It must answer in a fixed form (area, likely duplicate
number, one-line summary, urgency); the server checks the form and drops anything else. Its answer is a suggestion
beside the report, shown as plain text. It never closes, deletes, merges, replies or starts a replay. So text that
tricks it yields a wrong label and nothing more. If it fails or its monthly limit is reached, reports wait unsorted.

**A coding agent must never read raw reports**: it can act. Work for one is written up by the user in their own words,
with our own replay result. The contact field never goes to any AI.

### 6.6 Replaying a stranger's tape

Never on the user's PC, and never as solomon's `cairn-ci` user, which holds GitHub tokens and can read most of the
array. Instead a VM with its own solomon user and:

- **no network card**, no shared folders, no Steam, no accounts, no secrets; the game build, our mods and a curated
  set of Workshop mods already inside;
- the tape goes in on a read-only disk image; a small text result comes out, itself treated as hostile (size, form);
- limits on time, memory and disk, and a return to the clean snapshot after **every** tape.

Solomon accepts no incoming connection. It asks Cloudflare for the next tape with a key that can only read queued
tapes and post results. What remains is a break-out from the VM itself: rare, and the reason to keep solomon patched. Check
first that solomon has the memory and runs KVM.

### 6.7 Illegal or offensive content

Reports take text and a tape, no pictures, which removes most of it. What's left is words and map drawings. Reports are seen by
the user only. For shares: a Report button, removal at once, the same file's hash blocked from returning, and
no titles, names or comments to abuse. Something that looks criminal is kept aside and reported, not just deleted.

### 6.8 Before share codes go public

All must be true: 6.1 rows 1–8 done and tested; the fuzzer clean over a long run; the hostile set replayed in the
sealed VM with nothing outside the mod's storage changed; stand-in IDs in every tape, and the server's sealed check
refusing one that holds a Steam ID; every share first opened in the sealed VM or at least by our reader there;
Report, remove and block working; the legal points of 7.4 settled; a switch that stops all downloads.

## 7. Server and cost

### 7.1 Options

Prices read 2026-12-16 from the vendors' pages; none checked against an account.

| | Cloudflare (chosen) | Rented server (Hetzner) | Ready-made form (Tally) | Solomon exposed |
|---|---|---|---|---|
| Price | Workers $0, or $5 a month. Storage: 10 GB free, then $0.015 per GB-month ($0.0185 from 2027). Downloads free | From about EUR 5.49–5.99 a month in the EU before VAT, 20 TB traffic | Free up to 10 MB a file; automatic deletion only at $74 a month | $0 |
| Upkeep | Our code only | System updates, backups, watching | None | The same as a server, at home |
| A spike | Our caps answer "paused"; the spending limit covers server code, **not** storage | Slow or down, fixed price | Their limits | Home connection and data at risk |
| A break-in | One small service | A whole machine with every report | Theirs to handle | **Our home network** |
| Sharing later | Yes | Yes | No | No |

Sources: developers.cloudflare.com (`workers/platform/pricing`, `workers/platform/limits`,
`workers/platform/spend-management`, `r2/pricing`, `d1/platform/pricing`, `turnstile/plans`),
cloudflare.com/plans/zero-trust-services, hetzner.com/cloud, tally.so/pricing. Also looked at: Supabase (free projects pause
after a quiet week, then $25 a month), Fly.io (no documented hard cap), Backblaze B2 (storage only), GitHub issues
(needs an account; files in a public repository are public) and Sentry (made for error logs). Not confirmed: whether
Tally takes `.cairn`, and Discord's and Google Forms' limits.

**Parts:** Workers (pages and receiving), R2 (tapes), D1 (reports), Turnstile (free), Access (free to 50 users). Host
names under a domain the user already owns; whether its DNS must move to Cloudflare is to check.

### 7.2 Expected cost

Test tapes average 43 KB, up to 162 KB; a run cut short adds a tail of up to 455 KB. Counting 100 KB each:

| Use | Stored | A month |
|---|---|---|
| 100 reports a month | under 0.2 GB after a year | $5 plan (it would fit the free one) |
| 1,000 reports a month | about 1.2 GB after a year | $5 |
| 10,000 shared runs, 1 million downloads a month | 1 GB stored, 100 GB sent | $5 (downloads are free; within the included requests) |
| A flood up to our cap | 5 GB | $5 |

### 7.3 AI sorting cost

Claude Haiku 5.5 is $0.10 per million tokens in and $0.50 out (platform.claude.com pricing, 2026-12-16). At about 2,000 in
and 300 out, a report costs about $0.0004: 1,000 reports, under 50 cents. It is billed apart from Cloudflare's $5; set a
monthly limit of a few dollars on its key. By default inputs are deleted within 30 days and not used for training
(privacy.claude.com, articles 7996866 and 7996868).

### 7.4 Legal points to settle (not legal advice)

- **Reports:** a short privacy page (what, why, how long, who else sees it: Cloudflare, Anthropic), and deletion requests
  answered within a month (GDPR articles 12 and 17). GDPR can reach a free service offered to people in the EU.
- **Shares**, being public hosting, add: a takedown contact (the US DMCA agent costs $6 for three years, and publishes a
  street address, so think about whose), and probably the EU's notice and statement-of-reasons duties (DSA articles 16
  and 17). Not settled: whether an EU representative is needed, the UK Online Safety Act (its page refused to load),
  and children's data rules. These belong to the share-code phase.

## 8. Working through reports

**States:** New → Looking into it → Fixed in version X / Closed (can't reproduce, not ours, duplicate of N, spam). Merging keeps each
reporter's own status page. The reporter sees the state and an optional short note by the user; nobody is emailed. The contact is used by hand.

**The list** (admin page) shows: state, date, the AI's suggestion, game and mod versions, replay result, and how many share its
cause. It can sort, filter, merge, close, queue a replay, or download a tape.

**Spotting duplicates:** the same run by the hash of its records; the same cause by the replay's first divergence (kind of
decision, what differed, versions); the same topic by the AI's suggestion. Only an exact copy is merged by itself.

**What a sealed replay answers:**

| Result | Means |
|---|---|
| Refused by the reader | Damaged or hostile; which check failed |
| Can't replay here | We lack that game version or mod; named |
| Clean | Every checksum matched. The bug is elsewhere (screens, timing, recording) or already fixed |
| Differs at record N | Which decision, what differed, on which floor |
| Stuck, crashed or too slow | Where |

It runs on the reporter's game version with the current Cairn, so "clean" on a report that said it broke suggests a
fix. After a release, open reports run again. It can't judge looks, speed or sound.

## 9. One system or two

| Shared | Separate |
|---|---|
| The tape format, its limits and the one reader | Storage: reports private, shares public, in separate buckets with separate keys |
| Stand-in IDs | Consent text: "to the Cairn developer" against "anyone with the code" |
| The upload code in Playback and on the server | Keeping: 90 days after closing against until deleted or unused |
| Rate limits, caps, delete links, the admin sign-in | Text: reports have it, shares have none |
| The sealed VM | **No path from one to the other:** a report never becomes a share, not even with the "keep" tick |

## 10. Phases

Size: S one change, M a few, L many across folders.

| Phase | What | Size | Launch? |
|---|---|---|---|
| 0 | **Safe to open:** 6.1 rows 1–8, limits, fuzzer | M | **Yes, in any case** |
| 1 | **No Steam IDs:** format, Recorder, Playback, checksums, paths out of error texts; names from the `.run`. **Built 2026-12-16** (Recorder 1.23.0, Playback 0.44.0) | L | Yes |
| 2 | **Server:** receive, store, caps, web form, private link, admin list, deletion, privacy page. **Built locally 2026-12-17, removed 2026-12-28** (last in commit a498912, `old-server/`, TypeScript Worker + D1 + R2, 1 MiB file caps, schema ready for phases 3–5; live deploy pending domain registration) | L | **After launch** (the user, 2026-12-17) |
| 3 | **In the game:** Report a problem, Show tape file. Show tape file **built** (Playback 0.46.0) | M | Show tape file: yes. Report a problem: **after launch**, with the server |
| 4 | **Sealed VM** and the replay results | M | Before the first reported tape is replayed |
| 5 | **AI sorting** | S | After launch, with the server |
| 6 | **Share codes**, after the gate in 6.8 | L | No |

**What launches (the user, 2026-12-17):** phases 0 and 1 and Show tape file, with reports on the Cairn Discord server (https://discord.gg/7YFtcpJ8Bk, forum channel #bug-reports)
and on the Workshop page. Phases 2, 3 and 5 come after launch, when the number of reports calls for them; 6 after them.
(Earlier plan: phases 0 to 2, with the button opening the web page.)

## 11. Open questions

1. **Proving the stand-ins.** Built and proved locally 2026-12-16 (5.2: the real Steam tapes re-recorded, and local co-op
   with long IDs out of seat order). Left for the second, short Steam run: a tape free of IDs from each player (`Cairn.Tape.Check
   ids TAPE --run THE.run`), a rejoin that continues its tape, and the real names in a replay of the run from Run History.
2. Does Steam give a stranger's name by ID alone? Still open: the run had two players. A
   later one with someone who isn't a Steam friend can tell.
3. How the Workshop check treats an upload in Playback, and `ShowFolder`. Nothing is published: learn it from a private
   upload, or ask Mega Crit.
4. Solomon: KVM and spare memory for the VM.
5. The host name, and whether the domain's DNS must move to Cloudflare.
6. The exact limits in 6.2 and caps in 6.3: proposals.
7. Can other mods' packed messages be packed again in general, or will some be left out?
8. The legal points in 7.4, for shares above all.
