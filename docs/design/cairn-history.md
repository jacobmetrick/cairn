# Cairn History: a mod of its own for the run history

**State, 2026-12-31: agreed with the user. H1 is built** (`history/`), tried by the user, and changed after that (section 7). **H2 to H5 are built** (sections 8 to 11). Since then the user has tried all of it in the real game, it is merged into `main` (2026-12-31), and 0.1.0 is public on the Workshop (2027-01-01). Checked in the game on v0.111.1, v0.114.0 and v0.115.0 with 1,000 real runs, by mouse and keyboard, in English and Chinese. Scrolling takes about 1 ms a step, a filter 10 to 27 ms, opening a run 50 to 100 ms.
The user's idea: the screen planned as part of Cairn Sync (`server-design/claude-server-plan-2.md`, phase 9) becomes a fourth mod, useful without the others.
What the user has asked for is marked (U); the rest is a proposal.

## 1. Four mods, each useful alone (U)

| Mod | Alone | What it adds to Cairn History |
|---|---|---|
| **Recorder** | Records tapes that can be passed on to anyone with Playback | Which runs have a tape, and unfinished runs |
| **Playback** | Plays tapes from other people. Draws the tape icon in the game's Run History | Playing from the start, a floor or a turn, and imported tapes |
| **Sync** | Keeps tapes and `.run` files on a server, and brings the tapes to other computers | Runs from all computers, the same stars and notes everywhere, public links |
| **History** | List, filters, details, stars and notes for the runs on this computer | – |

- **Later, the Recorder shows the tape icon itself (U),** and suggests Playback to those who don't have it. Today only Playback draws it. Its icon will be the small one that Cairn History has (`Look.Tape`, with the measurements).
- **No mod needs another one to load.** Each looks for the others when it needs them, as in step 9.1 of the plan. A button whose mod is missing isn't shown, with one exception: a run with a tape says in one line that Cairn Playback plays it.
- **Colours (U):** History is blue, and Sync becomes yellow. The user draws the art.
- **The way in** is the compendium's Run History button, which opens Cairn History instead (U). The game's own page stays as it is and opens from a run's details, so other mods that change that page don't get in the way.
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
| Character, result, ascension, mode, players, date, custom modifiers | Always |
| Cards, relics, potions, fights: at the end, taken, skipped; all or any | Always |
| What ended the run, badges | Always |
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

## 7. After the first try in the real game (U, 2026-12-30)

- **The list:** no title, half the margins, a small count below, and the back arrow stands over the list. Scrolled to its end, the arrow covers no run.
- **A run has a page of its own.** All of it fits on the screen, drawn smaller if it has to be, so that one picture shows the run. Tried with 80 relics, 150 different cards, 20 potions, 23 modifiers, 17 badges or 192 floors: each fits. Only all of them in one run have to be scrolled. A drawer with the list was tried and taken away again.
- **HP, gold and potions** are on the page too, as the game's page has them.
- **Custom modifiers** are a picture and a name. The description is their tooltip.
- **Co-op:** the heads of all players, the others' grey. A press shows the run as that player had it. All of it is in the `.run` file, so it needs neither the Recorder nor Playback. Playing from another seat needs a tape and Playback (H3).
- **Characters** are in the game's order, those of mods after them.
- **The sections of the filters** can be closed, and stay so. A closed one says how many of its values are chosen.
- **The modifier that adds a character's cards** is one filter for each character, named as in the game ("Regent Cards").
- **"Cairn History"** stands in the middle of the bar at the top, and goes when the chosen filters need the place.
- **A grid** can be shown instead of the list, by the icon at the top right, which shows what is on: only the faces, outlined in the colour of the result (green, red, or the grey-blue of abandoned runs), with the flame, bolt or crystal of the mode and its number.
  Co-op runs say how many players there were, and have the game's blue flame. A line below tells about the run that is pointed at.
- **The tape icon** is the user's own drawing (2026-12-31): a frame with two dots, a simpler one than Playback's full tape, which blurs at the list's 22 px. Code draws it from the measurements, so the mod has no picture file.
- **The game's version, date and mod count** at the top right are away while one of the pages is shown, as they lay under the buttons.
- **By keyboard and controller,** down from the top bar leads to the run below the button in the grid, and up to the button above. Left from any run leads to the filters and right to the sorting. Escape closes the sort choices, not the screen.
- **Runs of a mod that is off** are shown with names made from the IDs. With the mod on, everything is as in the game. Tried with a Downfall run, both ways.
- **Runs of a newer game version** are shown as far as this version knows them, and their files are left alone. The game's own page renames such a file to `.corrupt`, so "Open in Run History" isn't offered for them.
- **Importing tapes, opening links and playing** come with H3. Until then they are on the game's page, one press from a run's details.

## 8. H2 as built (2026-12-31)

- **The picker** is a page of its own, with a tab each for cards, relics, potions, fights and events, and badges. Above the tiles stands what became of them: in the final deck, taken, skipped, had at any time, bought, removed, upgraded; used for potions; met or ended the run for fights. "Runs without it" turns a choice around.
  Below each tile stands in how many runs it is, and at the foot how many runs fit. Several choices must all fit, or any of them.
- **Only what the player's own runs hold can be chosen,** which also spoils nothing.
- **Search words** are typed at the top of the filters and work at once. They are read by the code the server uses (`src/Cairn.Runs/RunWords.cs`). Names are the game's English IDs, as in cairn-cli.
- **More filters:** length, game version, starred, with a note. "Has a tape" comes with H3, "Computer" with H4.
- **Stars and notes** are on a run's page beside the back button, and as small signs in the list and the grid. Notes hold 2,000 characters, as on the server.

## 9. H3 as built (2026-12-31)

- **Playback knows tapes, History asks it.** One public class in Playback, `TapeDoor` (`playback/docs/TAPE-DOOR.md`), found by name. Needs Playback 0.61.0. With an older one or none, a run with a tape says so and who plays it.
- **Runs that have only a tape** are in the list as well: imported and downloaded ones, unfinished ones, runs taken over from a tape, and those Cairn Sync brought. "Unfinished" is a result of its own. Runs that were played on another of the game's profiles are left out.
- **A run's page** has "Play the tape", and a press on a floor offers its points and each turn of its fight, as in Run History. In co-op it plays the chosen player's tape, or another player's as they saw it. If it can't be played, it says why.
- **What was searched for** is marked on the floors and listed below them, and leads to playing from there.
- **After a replay** the run's page is open again, over the list with the same filters.
- **"+" at the top** imports a tape or opens one from a link.
- **Not used by the user yet,** and looked at only by the UI script: v0.111.1 with an older Playback, v0.114.0 and v0.115.0.

## 10. H4 as built (2026-12-31)

- **Runs of other computers** are in the list with everything a run played here has, as Cairn Sync now brings the game's run files too. 1,009 of them came to an empty test profile within the first half minute. They are compressed, and none is fetched that the game here has.
- **A new computer** has no finished run, and the game then hides its Run History button. It is shown as soon as there are runs of other computers, or tapes.
- **Stars and notes** go both ways. Whichever side changed wins; if a note was changed on two computers, both texts are kept. A server from before 1.2 is left alone.
- **"Copy only the 100 newest tapes"** is a setting of Cairn Sync, off at first. All runs are still in the list. A run whose tape is only on the server has "Fetch the tape", which then stays here. (Step 9.5 of the plan also had a fixed size for opened tapes. Left out: 100 tapes are 5 MB.)
- **"Make a link"** on a run's page copies a public link to its tape, and ends it again. The first time, the player has to press "Allow links" in Cairn Sync's settings and sign in once more, as agreed for step 9.6.
- **The computer** a run came from is a filter and is on its page, once tapes came from more than one. The server knows it only for tapes, so a run without one has none.
- **Tried** with the real server code and two test computers on v0.115.0: 1,003 runs and 14 tapes sent and fetched, a star there and back, a tape fetched and played, a co-op run from both seats, a link made and ended, and the server away.

**From the user's first try (2026-12-31):**

- **A press on a floor's icon did nothing.** The icon isn't one of the game's `NButton`s, as the handler expected. The UI script had pressed only the buttons below the floors. It now clicks the icons. The page also says "Press a floor to play from there", and the game's tip no longer covers the choice.
- **A link made earlier could only be ended after copying it again.** "Make a link…" now asks the server first and offers "Revoke the link" if there is one.

**From the user's second try (2026-12-31):**

- **A controller fell out of what was opened over a page** ("+", the link, the floor's choices) into the page behind. Everything that opens over a page now keeps the focus until it is closed.
- **Right from a filter's value led to the section's title.** Now it leads to the next value, and from the last one of a line to the runs.
- **All sections of the filters are closed at first.** What the player opens stays open from launch to launch.
- **Up or down held** goes on, faster and faster, in the list, the grid and the picker, and stops at the end.
- **The page opens with the runs already there.** They are read while the main menu appears, and new ones are added while the page is shown. The tapes are looked at in the background: before, that stopped the game for a third of a second at each opening.
- **"End the link" is called "Revoke the link".**
- **The game's own Run History** shows all runs of other computers too, put there by Cairn Sync, in order and each once (the user's wish). "Open in Run History" works for them. A run of a newer game version is "Out of date" there, as the game's own are.
- **Badges can be asked for by their level:** any, silver or better, gold. Exactly bronze is "any" together with "without silver or better". In search words: `badge:elite+silver`. The server understands them from the version after 1.2.0 on.

## 11. H5 as built (2026-12-31)

- **Versions:** Cairn History 0.1.0, Playback 0.61.0, Sync 0.2.0. The Recorder is unchanged.
- **Workshop texts** of all three, in English and Chinese, are in their `workshop/` folders. The Chinese was translated back by someone who had not seen the English. Nothing was uploaded.
- **The release scripts** know Cairn History. It takes part once it has a thumbnail (`history/workshop/image.png`), and `visibility` is `private` for the first upload, as with Cairn Sync.
- **Order:** Playback and Sync before History, or on the same day. An older one only means that History says what is missing.
- **A new profile** has no compendium until the game unlocks it, and so no way to Cairn History either. That is the game's own order.
- **Tried** on v0.111.1, v0.114.0 (in Chinese) and v0.115.0 with the real server code. In-memory Postgres mixes up connections when two games send at once; that is the test database's fault, and Cairn Sync kept the files and tried again.
- **Left:** the user's look at everything, the thumbnails (History blue, Sync yellow), screenshots for the pages, a full run of the regression, and the yes to merge and to each upload.
