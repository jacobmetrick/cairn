# Cairn Server: plan for version 2 (draft 6)

Written by Claude on 2026-12-30. It covers search, statistics and browsing in the game, from section 12.2 of
[`gemini-server-design-3.md`](gemini-server-design-3.md) ("the design"). Version 1 and the public links are in [`claude-server-plan-1.md`](claude-server-plan-1.md), whose phases this plan continues.
It takes in Gemini's [first](gemini-server-plan-2-response.md) and [second](gemini-server-plan-2-response-2.md) review; [my answer](claude-server-plan-2-response.md) to the first says why some points were solved differently.

No code is written before the user says so. Section 9 lists what the user decided on 2026-12-30.

## 1. How the work is cut

| Phase | At its end | Released as (suggested) |
|---|---|---|
| 6. Read more | The server knows the cards, relics and floors of every run it stores | with phase 8 |
| 7. Search | `cairn-cli list "char:ironclad relic:burning_blood result:win"` | with phase 8 |
| 8. Statistics | Win rates, card picks, deadliest fights, from `cairn-cli` | Server 1.2 |
| 9. In the game | A Cairn Sync screen to search the server and play a run from it | Cairn Sync 0.2, a new Playback |
| 10. Web pages | Search and statistics in a browser, also on a phone | Server 1.3 |

- **The version stays 1.x.** Hosts follow the image tag `:1`. A server called 2.0 would stop their updates, and nothing here breaks what exists.
- **The API stays `v1`.** Things are only added, so Cairn Sync 0.1.0 keeps working with every server below.
- **Released database changes are never edited,** only added to. 1.1.0 is the first release that counts.
- **Branch:** `server-v2`, in its own worktree. Fixes for 1.1.0 are made on `server-spec` and brought over. `server-v2` reaches `main` only after 1.1.0 is published.

## 2. What was found out first

Looked at on 2026-12-30: about 670 `.run` files in the test folders, game v0.103 to v0.115, and the tape format.

| Found | Follows |
|---|---|
| A tape made by Recorder 1.13.0 or newer holds the same run entry that the game writes as `.run` (format spec 5.9) | One reader for both. Runs without a `.run` can be searched just as well |
| Older tapes don't hold it | Without a `.run`, they are found by character, seed, date and result, but not by cards |
| A run has about 31 cards and 18 relics at its end, and about 90 cards, 24 relics and 22 potions offered on the way (medians, co-op players together) | About 200 small rows per run. 20,000 runs are 4 million rows, which is little for Postgres |
| Co-op `.run` files name players by Steam ID only, and not always in ID order (28 of 39 were) | The position in the file doesn't say which player is you: step 6.2 |
| Each floor has damage taken, gold, the choices made, and which fight or event it was | Statistics by fight and by event are possible without reading the recording itself |
| Runs are listed with `GET`, whose address can't carry a nested filter | Search becomes a call of its own, with `POST` |

## 3. Phase 6: read more

**State, 2026-12-30: built** (`RunEntry.cs`, `RunDetails.cs`). The reader took 4,000 real `.run` files of game v0.103 to v0.115. On GitHub's computer, 20,710 runs were worked out in 202 s, 10 ms each, while uploads went on at a median of 29 ms; the tables then take about 750 MB with their indexes.
It became a worker beside the calls instead of a part of registering, so none of it can give a run a new change number. That search says how many runs are read comes with phase 7.

| Step | Work | Proof |
|---|---|---|
| 6.1 | One reader for the run entry, from a `.run` or from a tape: deck, relics, potions, badges, floors, choices, what ended the run. Limits on every list, as the file comes from anybody | Files of every game version from v0.103 on. A run with both gives the same facts from either. Made-up files with huge lists are cut or refused |
| 6.2 | **Which player is you** in co-op. A tape says it: its player number is the place among the Steam IDs, sorted as numbers. From such a run the server learns which ID is yours and finds it in the others. Rules below | A co-op `.run` without a tape gets the right player once another run has shown it. Until then it is found by its run facts only, and counts in no card statistics |
| 6.3 | New tables for your own seat: end of run, offers and choices, floors. Teammates' cards aren't stored | Reading everything again gives the same rows. Nothing doubled or left over when a `.run` arrives after its tape, an original `.run` replaces one from the mod, two entries turn out to be one run, or a run is deleted |
| 6.4 | Stored files are read again after the update, in the background, beside the calls | Measured with 20,000 made-up runs and on a copy of real ones. Uploads meanwhile don't wait noticeably. Search says when it isn't complete yet: "812 of 1,340 runs read" |

- **Reading again is silent.** Today it gives each run a new change number, so every computer would fetch the whole list again. From now on the run as the API shows it is compared before and after, and only one that differs gets a new number. The same goes for teammates' runs.
- **One bad file doesn't stop the rest.** Today an unexpected error ends the reading until the next start, which then fails at the same file. It is logged and left out instead.
- **Rules for 6.2:** a run teaches an ID only through its own tape. It must not be a Take over branch or in the trash, and neither its tape nor its `.run` marked "not mine". A run without a tape never teaches one, so the order of uploads doesn't matter.
  The hash of the ID is stored with each tape or `.run` when it is read, so nothing has to be read from disk again. Tapes from before capability 14 name the ID themselves. Somebody may play on more than one Steam account, so a user can have several IDs. If none or more than one of them is in a run, it stays undecided.
  When a run arrives, goes into the trash or is deleted, or a mark changes, the known IDs are worked out again, and the user's undecided runs are looked at again.
- **If a run has both files,** the game's own `.run` counts, then the tape.
- **Your Steam IDs** are kept only as keyed hashes, and never shown or logged. The key lies in the database, so that a restored backup still knows them. The `.run` files on the server's disk hold the IDs anyway.
- **IDs are kept as the game writes them,** mods' ones included. No list of known cards is built in. **Renamed ones become today's,** by the version of the file: the game does the same when it loads an old `.run`, and had renamed three cards and one fight up to v0.115. Each new game version has to be looked at for more. `NONE.…`, which the game writes when no fight or event ended the run, counts as nothing.

## 4. Phase 7: search

**State, 2026-12-30: built** (`RunSearch.cs`, `SearchText.cs`; the API document's section 10). GitHub's computer answers from 20,700 runs in 8 to 60 ms. Asked for a fight that every single run met, and sorted by relics, it takes 267 ms, more than planned. The floors a tape can be played from are the same as Playback's own on 435 real tapes, 20 branches among them.
Not tried yet: on the user's own runs, which needs their server to run it.

| Step | Work | Proof |
|---|---|---|
| 7.1 | The filter in the `.proto`, and `SearchRuns`. It takes a filter, a search text, or both, and then both must fit | The API document first, as in version 1. Old clients aren't affected |
| 7.2 | Filters and sorting (below), in pages | Each filter against a slow, simple check over made-up runs. 20,000 runs: an answer within 200 ms on solomon |
| 7.3 | Text search, read by the server, so that every client has the same one | `char:ironclad asc:15-20 relic:burning_blood -card:bash`. A mistake names the word that isn't understood |
| 7.4 | **Which floor.** An answer names the floors that fit: where the card was picked, the fight was met or the run ended. For each it says which of the run's tapes can be played from there, if any | Against Playback's own list of floors, on tapes that start mid-run, have a gap, or are a branch |
| 7.5 | A star and a short note on a run, to find it again: `star:yes`, `note:"comeback"` | They survive the trash, a backup, and reading everything again, and are in the export. If two entries turn out to be one run, it keeps the star and both notes. Nobody else sees them |
| 7.6 | `cairn-cli list` with filters, and output as JSON or CSV | Used on your own runs |

**What can be asked for:**

| Filter | |
|---|---|
| The run | Result, character, mode, custom, number of players, ascension, dates, game version, seed, modifiers, run time, floor reached |
| Your cards, relics, potions | All of these, any of these, none of these. **At the end of the run,** or picked, skipped, removed. Cards also with their upgrade |
| What happened | What ended the run, a fight or event met on the way, badges |
| Files | Has a tape, is a branch, not mine, from which computer |
| **Sorting** | Date, run time, floor, score, number of relics, cards or badges |

[Run History Plus](https://github.com/MaT1g3R/sts2-mods/tree/master/run-history-plus) filters by result, character, mode, number of players and relics, and sorts by date, badges, run time, relics and cards. All of that is in here. What goes beyond it:

| New | Why |
|---|---|
| Cards, also "offered and skipped" | The most common question about old runs, and it has no answer in the game |
| What ended the run, and fights met on the way | "Show me every time I met this boss" |
| **Which floor, and later playing the tape from there (phase 9)** | Only Cairn can do this, as it has the tapes. It turns a search into a list of moments |
| A star and a note | For finding a run again that nothing in its data sets apart |
| Runs from all your computers | Run History only knows the ones of this computer |

Left out on purpose: saved searches, a seed finder, deck archetypes and a chart builder. They can follow if they are missed.

- **Short names:** `relic:burning_blood` means `RELIC.BURNING_BLOOD`, in capitals or not. What holds a dot is taken as it is. Badges and rest-site choices have no such prefix in the game's files. `card:strike*` finds every card that begins so. A star works only at the end, and other signs mean themselves.
- **Upgrades:** `card:bash+` is upgraded at least once, `card:bash+4` at least four times, as a few cards go that far. Enchantments are stored from the start. Filters for them, and for "at least three of this card", can follow.
- **Floors are counted as the game does,** from 1 through all acts. An event's fight is on the event's floor, so playing from there starts with the event. A floor is missing on a tape that starts mid-run, or if it was played on a computer without the Recorder. A branch holds all floors, as Take over copies the tape so far.
- **A flat list.** A branch is an answer of its own, not listed below the run it came from, as it may fit when that one doesn't.
- **Sorting is stable:** runs without a value, such as a score, come last, and equal ones are ordered by their ID, so that no page repeats or skips a run.
- **Only your own seat counts,** as decided. "With this relic" never finds a run in which only your teammate had it. For characters there are two filters: yours, and anyone's in the run.
- **A search is a question about data, never a piece of SQL.** Its size is limited, it is stopped after a few seconds, and each user has one at a time.

## 5. Phase 8: statistics

**State, 2026-12-30: built** (`RunStatistics.cs`; the API document's section 11), and released as server 1.2.0 on the same day. All numbers are the same as a slow and simple count over the same files: 40 random made-up runs, and 200 real ones. After the user's first try on their own runs, custom games are a mode of their own, always shown by mode, and "left" is called "skipped".
GitHub's computer counts 20,800 runs in 60 to 80 ms by character, month and the like, and in 0.4 to 0.7 s by card, relic, potion or fight. The user has tried it on their own 665 runs, on their server.

| Step | Work | Proof |
|---|---|---|
| 8.1 | `GetStatistics`: a filter or search text from phase 7, one grouping, a fixed set of numbers. The same limits on size, time and number at once as a search | Compared with a slow, simple count over the same files. 20,000 runs within a second on solomon |
| 8.2 | `cairn-cli stats`, with JSON and CSV | Used on your own runs |
| 8.3 | Release 1.2 | The server's release checklist |

| Table | Numbers |
|---|---|
| Overview, also by character, ascension, mode, game version or month | Runs, wins, win rate, run time, floor reached, streaks |
| Cards | Offered, picked, win rate when picked, win rate when skipped, in the final deck |
| Relics, potions | Offered, picked, win rate with it; potions also used or thrown away |
| Fights | How often, damage taken, turns, runs ended |
| Events, rest sites | What you chose, and the win rate after it |
| Teammates | Runs, wins and win rate with each user of this server who has uploaded the same runs |

- **Every rate comes with its number of runs** and the range it could really lie in. Three wins out of three isn't "100 %".
- **What counts (suggested):** your own finished runs. Left out unless asked for: branches made by Take over, custom games, runs marked "not mine", the trash. Abandoned runs are counted, but apart from wins and losses.
- **Solo and co-op are shown side by side,** never as one win rate, as they are different games. Standard, Daily, Dread and Blitz count together, and can be split.
- **Only your own numbers.** The table of teammates is counted from your own runs too. Nobody sees another user's numbers.

## 6. Phase 9: in the game

**Proposed on 2026-12-30: the screen becomes a mod of its own, Cairn History,** which also works without Cairn Sync. [`cairn-history.md`](../cairn-history.md) would then replace steps 9.3 to 9.7 below, and its section 2 the search on the server for this screen.

**State, 2026-12-30: step 9.1 is done, and the answer is yes.** Tried in the game on v0.111.1, v0.114.0 and v0.115.0, with either mod loading first: Cairn Sync opened a tape's page in Run History, played it from its start and from floor 3, and got a reason where it couldn't. The code of
the test isn't kept in the repository. What it settles:

- **The way in** is one public class of Playback's, `TapeDoor`, with a version number and calls that take only a location, a floor or a file's bytes. Cairn Sync looks for it when a button is pressed, so the load order doesn't matter. It tells apart a Playback that is missing, too old, or
  switched off on this game version.
- **Run History opens on top of the screen that asked,** so the game's Back leads there again. After a replay, the player is on the run's page in Run History, as after any other.
- **A run with only a `.run`** gets the game's full page, made in memory: nothing is written into the game's history. An older game's file is brought up to date by the game's own steps.
- **A newer game's `.run`** can fail on an older game (a Blitz run of the Fool on v0.111.1: its mode isn't known there). It needs one plain sentence, as with tapes of newer versions.
- **Playback can only play tapes from Recorder 1.22.0 on.** Older ones show their page and say why they don't play. The list should know this before the button is pressed.

| Step | Work | Proof |
|---|---|---|
| 9.1 | **Throwaway test first:** Cairn Sync hands a tape to Playback, which plays it, from a chosen floor too, or opens its page. Through one public method with a version number, found by name, as the Recorder and Playback already work together | Both load orders, on every supported game version. Without Playback, or with an old one, the button says what is missing |
| 9.2 | Pictures of the screen for the user to choose from, before it is built | The user picks one |
| 9.3 | The screen: list, filters, text search, sorting. Mouse and controller | 1,000 runs without a stutter. The server away, slow, or too old for search: one plain sentence |
| 9.4 | A tape is fetched when it is opened. After a search for a card or a fight, "Play from floor 23" | Checked by its hash, as synced ones. Playing one from another computer works |
| 9.5 | Setting: keep copies of all runs, or only of the newest. Then opened tapes are kept up to a fixed size, and the ones not used for longest go first | Opening hundreds of runs doesn't fill the disk. Runs not sent yet, and the Recorder's folder, are never touched |
| 9.6 | Make, copy and withdraw a public link | Needs a new permission. **Only a player who presses "Make a link" signs in once more,** and the page names it. Syncing and searching go on with the old sign-in |
| 9.7 | English and Chinese texts, whole test, Workshop release | As in phase 4 |

- **The screen belongs to Cairn Sync.** Playback stays free of network code apart from its links, and players without a server see nothing new.
- **It shows the game's own names and pictures** for cards and relics. The tool and web pages have only IDs, so they turn `BURNING_BLOOD` into "Burning Blood".
- **Statistics stay out of the game at first.** They need tables and charts, which a browser does better.
- **Runs with only a `.run`** are listed too. Whether they can be shown as a full page, without a tape, is part of 9.1.

## 7. Phase 10: web pages

| Step | Work | Proof |
|---|---|---|
| 10.1 | Sign-in for the browser, with a session of its own that may only read. Apart from the one that connects a computer, so that staying signed in here never makes approving a computer easier | Ends by itself, on sign-out, and at the next page when the user is blocked. A security review, as this is a new way in |
| 10.2 | Search, one run's page, statistics. Made by the server, without scripts, like the sign-in pages | On a computer and a phone. Texts from tapes can't break the page |

It comes last because it adds a new way in, and nothing else needs it.

## 8. What can run side by side

- **9.1 at any time,** also beside phase 6. It is the riskiest unknown, so the earlier the better.
- **8.1 and 9.2** once 7.1 is settled.

Everything else builds on the step before it. Steps side by side need separate worktrees and may not touch the same files.

**Checks run where they did:** fast tests in `server/t0.ps1`, Postgres and hosting on GitHub, the game in `sts2-envs` with at most four games at once.

## 9. Decisions

Decided by the user on 2026-12-30:

| Question | Decided |
|---|---|
| Web pages for search and statistics? | Yes, but last. Until then statistics come from `cairn-cli` only |
| Statistics before the game screen, or after it? | Before |
| What counts in statistics by default (section 5)? | Finished runs of your own, without branches and custom games. Abandoned ones counted apart |
| Copies on each computer | All by default. "Only the newest" as a setting |
| Beyond Run History Plus (section 4)? | Cards, what ended the run and fights met, the floor and playing from it, stars and notes, runs from all computers. Saved searches, a seed finder, archetypes and a chart builder can wait |
| Sharing co-op tapes with teammates? | Later, if it is missed: section 10 |

**Also needs a yes each time,** as before: merging into `main`, a server release, updating solomon, and each Workshop upload.

## 10. Set aside: sharing on the server

The user set this aside on 2026-12-30, as one's own tape shows most of it already, and public links do the rest. What was worked out is kept here.

**A teammate's view needs no sharing.** A co-op tape holds every player's actions, and Playback already plays it from any seat ([`SEAT-CHOICE.md`](../../../playback/docs/SEAT-CHOICE.md)). Whoever recorded the run sees their teammates' views from their own tape.
A teammate's own tape only adds what their computer alone knew: what they looked at and hovered over, and what they were offered on screens such as shops and rewards.

So sharing is mostly for people who **have no tape of the run:** a teammate who played without the Recorder, or a friend who wasn't in it. A public link does that too, but only if the server can be reached from the internet.

| Part | Work | Proof |
|---|---|---|
| 1 | Share one tape with one user of the server, and take it back. A list "shared with me" | The other user can open that tape and nothing else. Taken back: refused at the next call |
| 2 | **Trusted teammate:** "this user may open the tapes of all my co-op runs", old and new ones. Separately: "and see my statistics" | Solo runs stay closed. A new co-op run is open to them without doing anything. Taken back: all of it is refused at once |
| 3 | In `cairn-cli` and in the game's screen | Two users, both directions. Next to a run that a teammate has uploaded too: "Share my tape with them" |
| 4 | A security review, then release | Everything found is fixed first |

- **Shared runs aren't yours.** They don't appear among your runs, in your statistics or in your storage.
- **Only tapes that promise to hold no Steam IDs** (capability 14), like public links. Never a `.run`.
- **It stops** when the owner takes it back, moves the run to the trash or is blocked. A tape already downloaded can't be taken back, and the sharing page says so.
- **Finding a user:** by their exact name, or from a run you both uploaded. There is no list of the server's users.

**From Gemini's review, for when it is built:**

- A permission of its own, as sharing opens the user's runs to somebody else, like public links do. Reading what was shared needs none.
- Names aren't unique, as they come from the sign-in provider. If two users have the same one, the server refuses to guess.
- Shared tapes get an address of their own, as public links have. The address for one's own files stays as strict as it is. At each download everything is checked again.

**No Steam sign-in.** The design (12.2) let a trusted teammate open only runs that both had played, which needed proof of each user's Steam account. Here the owner picks a user and trusts them with all co-op tapes, so there is nothing to prove, and the server needs no connection to Steam.
The price: with several groups of friends, each trusted user can also open the runs with the others.

## 11. Not in this plan

Everything of version 3 (design 12.3): the standalone app, loadouts, game versions, Steam downloads, unfinished runs, mid-run saves, meta progress, sts2env, MCP and local accounts.
MCP can use the filter of phase 7 as it is. Comparing players, rankings and public profiles aren't planned at all.
