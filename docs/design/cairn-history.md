# Cairn History: a mod of its own for the run history

**State, 2026-12-30: agreed with the user, and step H1 is built** (`history/`), to be tried by the user. Checked in the game on v0.111.1, v0.114.0 and v0.115.0 with 1,000 real runs, by mouse and keyboard, in English and Chinese. Scrolling takes about 1 ms a step, a filter 10 to 27 ms, opening a run 50 to 100 ms.
Not tried yet: a real controller, and the screen from the compendium during a run. The user's idea: the screen planned as part of Cairn Sync (`server-design/claude-server-plan-2.md`, phase 9) becomes a fourth mod, useful without the others.
What the user has asked for is marked (U); the rest is a proposal.

## 1. Four mods, each useful alone (U)

| Mod | Alone | What it adds to Cairn History |
|---|---|---|
| **Recorder** | Records tapes that can be passed on to anyone with Playback | Which runs have a tape, and unfinished runs |
| **Playback** | Plays tapes from other people. Draws the tape icon in the game's Run History | Playing from the start, a floor or a turn, and imported tapes |
| **Sync** | Keeps tapes and `.run` files on a server, and brings the tapes to other computers | Runs from all computers, the same stars and notes everywhere, public links |
| **History** | List, filters, details, stars and notes for the runs on this computer | – |

- **Later, the Recorder shows the tape icon itself (U),** and suggests Playback to those who don't have it. Today only Playback draws it.
- **No mod needs another one to load.** Each looks for the others when it needs them, as in step 9.1 of the plan. A button whose mod is missing isn't shown, with one exception: a run with a tape says in one line that Cairn Playback plays it.
- **Colours (U):** History is blue, and Sync becomes yellow. The user draws the art.
- **The way in** is a button beside Run History in the compendium. The game's own page stays as it is, so other mods that change that page don't get in the way.
- **No network code in History.** Links and copies stay in Sync.

## 2. One search, on the computer

History reads the files itself and searches them itself, with or without Sync. Sync only brings the files.

- **Everything a filter needs is in the `.run` file:** cards offered, taken and skipped, relics, potions, fights, floors, badges and modifiers. So History alone loses no filter that is about the run itself.
- **It works offline,** and there is no "server is away" or "server is too old" on this screen.
- **The reading code is shared.** `RunEntry` and the search words move from the server to `src/`, so that `skipped:footwork` means the same in the game and in `cairn-cli`. A test asks both the same questions about the same runs.
- **No index on disk.** 1,000 real `.run` files (74 MB) are read in 1 to 2 s, in the background and once in a launch.

**What Sync has to learn:** today it brings only tapes to other computers, so a run without one is missing there. It should bring the `.run` files too. Compressed they are about 5 KB each, against about 44 KB for a tape. With the setting "only the newest", all `.run` files still come,
so the list is always complete, and a tape is fetched when it is played.

## 3. Filters

What can be done follows from the data that is there (U): most from `.run` files, more with tapes, more again with Sync. Nothing has to be switched on.

| Filter | Shown |
|---|---|
| Character, result, ascension, mode, players, date | Always |
| Cards, relics, potions, fights: at the end, taken, skipped; all or any | Always |
| What ended the run, badges, custom modifiers | Always |
| Starred, words in the note | Always |
| Has a tape | When there is at least one tape |
| Computer | When there are runs from more than one |

- In co-op, cards and relics are those of the player's own seat.
- Only what the profile has discovered can be chosen, so nothing is spoiled.
- Which filters are in the panel and which are behind "More" is settled in the game.

## 4. The list and the details

- **Columns** leave from the least important when the list gets narrower. Widths and order are settled in the game (U). Letting players choose the columns is for later (U).
- **Badges and custom modifiers (U).** Both are in the `.run` file. The game's page shows the badges but not the modifiers. The game has a name, description and picture for each modifier.
- **Playing:** the floors are the game's own icons. Choosing a floor offers what Playback's chooser in Run History offers: the room's start, each turn of the fight, the rewards (U). After a search, the floor that was found is chosen already. The way into Playback therefore takes a turn as well as a floor.
- **The buttons below the note** will change as we try them (U). All of what they do is wanted.
- **"Open in Run History"** (was "Whole page") opens the game's page for the run.
- **"Make a link"** needs Sync and a server that can be reached from the internet.
- **Choosing cards** shows the game's real cards, as its card library does (U). Relics and potions are their icons.

## 5. Notes and comments

Two different things:

| | Note | Comment |
|---|---|---|
| About | The whole run | One moment: a floor, a turn or a decision |
| Stored | In History's storage, by the run's start and seed. Sync keeps it on the server, which can do so since 1.2 | Beside the tape, not in it |
| Seen | In the list and the details | By Playback when the replay gets there, with a way to jump to it |
| For others | Never leaves with a tape or a link | Only if the player asks for it when sharing |

**A finished tape is never changed.** The server and Sync know it by its contents, so a tape with a new comment would be another file. Comments made afterwards go into a small file beside it. For sharing, "with my comments" makes a copy that holds them.
The format allows it: readers must skip records that they don't know (spec 6.3), so an older Playback would still play such a copy.

- **While watching:** needs only Playback.
- **While playing:** needs the Recorder, which would write the comment into the tape at that moment.

Notes come with the first version. Comments get a design of their own afterwards, as they change the format, Playback and maybe the Recorder.

## 6. Steps

These replace 9.3 to 9.7 of the plan.

| Step | Work | Proof |
|---|---|---|
| H1 | The mod, with the list, the details and the basic filters over local `.run` files | 1,000 runs without a stutter, on every supported game version. Mouse and controller. The user looks at it in the game |
| H2 | The window for cards, relics, potions and fights. Search words. Stars and notes | The same answers as the server for the same files |
| H3 | Tapes: the Recorder's, imported and synced ones. Playing from a floor or turn, through a public way into Playback | Each of the other mods missing, too old or loaded in another order: the screen works and says what is missing |
| H4 | Sync: brings `.run` files, keeps stars and notes in step, "only the newest", public links | Two computers. A server that is away or older than 1.2 |
| H5 | English and Chinese texts, whole test, pages and art, release of History with new versions of Playback and Sync | The release checklist |

H1 and H2 already make a mod that could be released alone. **Each Workshop upload needs the user's yes,** and so does the new Workshop page.
