# Undo and redo in a live run

**A design, 2026-12-22. Nothing here is built, and no game was run for it.** Undo is for a run you are playing; Back is
the same idea in a replay. Read for it: our source at Recorder 1.28.1 and Playback 0.53.6, the decompiled game (v0.115.0
and v0.111.1; v0.114 not read), the source of other undo mods, and their GitHub issues. What is only believed is marked
**(unproven)**.

## 1. In short

**Recommendation: put undo in Cairn Playback, behind a setting that is off by default. The first version works inside
the current fight only, in single player: undo one move, undo to the start of the turn or the fight, and redo.**

- Inside a fight the game writes neither the run save nor the profile's progress file, so an undo there has nothing on
  disk to damage. Quit or crash in the middle, and Continue starts the fight again, as today.
- Playback already has the hard part. Its Back writes a copy of the fight back in about 35 ms. Undo would use the same code.
- What Back has and a live run lacks is a safety net: when a copy can't be used, Back loads a save and replays the tape
  up to that point. Undo has to refuse, or put the present back. That is the main new work.
- If the Recorder is running, the tape has to say that an undo happened. Without that the tape no longer replays. It
  needs one small addition to the format, whose version stays 0.1.

**Build it first in a run you took over from a replay.** Such a run is played by you, and never saves or counts. It
tests nearly everything, with nothing at stake.

### Decisions for you

| # | Question | Recommendation | The other way |
|---|---|---|---|
| 1 | Where does undo live? | In Playback, off by default (section 2) | A third mod: easier to find on the Workshop, more upkeep |
| 2 | How far back in the first version? | The current fight (section 3) | Rooms and floors too: these replace the run save, so they come later |
| 3 | May a player undo after seeing something new, such as a drawn card? | Yes. The same move gives the same result, and the tape says it was undone (section 5) | A "fair" setting that locks undo once something new is shown |
| 4 | Does a run with undos count? | Yes, as a normal run, marked in Run History (section 6) | Not counted: this means blocking the game's own saving, which is riskier |
| 5 | Which runs never get undo? | Co-op, Daily and Dread (section 6) | Allow Dread, which has only a win streak at stake |
| 6 | Which keys? | Ctrl+Z and Ctrl+Y, plus on-screen buttons (section 3) | Single keys: faster, but they clash with the game's own |

Questions 1 and 3 shape the most work. The others can change late.

## 2. Where it lives

| | In Playback | In the Recorder | A third mod |
|---|---|---|---|
| Code to share | None: the copy code is there (`playback/src/CairnPlayback/Back/`, about 4,200 lines) | All of it must move into shared source | All of it must move into shared source |
| With only that mod | Works. Playback loads without the Recorder today | Works | Works |
| What its page promises | "Step back", "take over", "a replay never writes your run save". Undo fits; the page needs a new line | "It has no controls of its own during a run." Undo breaks this | A clean page of its own |
| Trust | A setting that is off changes nothing | A recorder that changes the run it records is harder to trust | Best: no undo unless you install it |
| Beside our other mods | One copy of the code and of its game patches | Two copies when both are installed | Two copies when both are installed; the patches must not act twice |
| Each game version | One fix, one upload | One fix, two uploads | One fix, two uploads, and a third set of checks, texts and Workshop page |
| In one sentence | "Go back: in a replay, or in your own fight" | "Records your runs, and changes them" | "Undo for Slay the Spire 2" |

**Why not the Recorder:** its value is that it only listens.

**Why not a third mod now:** its real advantage is being found. Undo and restart mods have far more players than
recording mods (section 9). But it would mean moving the code that changes most with each game version into shared
source before we know that undo works live. Splitting undo out later is ordinary work. Merging two published mods is
not, as people are subscribed to both. So start in Playback, and look again once it is proven and liked.

To keep that door open, the new code asks for what it needs through a small interface instead of using Playback's replay
controller directly. It is needed anyway (section 4).

**Other mods.** Undo names no other mod. `affects_gameplay: false` stays right: the game uses that flag to match players
in co-op, where undo is off. Two undo mods at once would each keep their own copies and can't know of each other: our
page should say to use one.

## 3. What a step back is

| Step | First version? | Why |
|---|---|---|
| One move (a card, a potion, End Turn) | Yes | The main wish: a misclick or a misplay |
| Start of the turn | Yes | The same copies; one press instead of six |
| Start of the fight | Yes, if its copy is still kept | The copy at the start of turn 1. Beyond that, Save and Quit does it today |
| Redo | Yes | Without it, one press too many costs the turn |
| A decision in a room (reward, shop, rest site, event) | Later | Playback has copies for these, but some choices save the run |
| A won fight, from its rewards | Later | The run is saved and the win is counted by then |
| A lost fight | Later | Wanted, but it has to act before the game deletes the save |
| A room or a floor | Later | It replaces the run save |

**What counts as one move.** A copy is only right when the game is at rest, with nothing being played or queued. If you
click three cards quickly, the game may never rest between them. One undo then takes back all three. The button's tooltip
should say what it will undo ("Undo: Strike, Defend"). How often this happens in normal play is unknown **(unproven)**;
the prototype measures it.

**When it can't be used**, the button is grey and says why:
- During an animation or the enemies' turn: the press waits, and undo happens once you can act again.
- While a card asks you to choose: finish or cancel the choice first. A copy can't hold a half-played card (Back has the
  same limit). Undo then takes back the whole card.
- Once the fight is over.

**Controls.**
- **Keyboard:** Ctrl+Z undo, Ctrl+Y redo, Ctrl+Shift+Z start of turn, all changeable. The game uses single keys (letters,
  digits, arrows, Space, Tab), so most plain keys are taken. Another mod uses the arrows and got complaints from
  keyboard-only players. We have to check that these keys do nothing else in the game when held with Ctrl or Shift.
  Playback's replay shortcuts (0.54.0, `playback/docs/SHORTCUTS.md`) take the plain arrows and Space, only in a replay and never with
  Ctrl, so the two don't clash.
- **Mouse:** two small buttons near End Turn, movable and hideable, as players of that mod asked for.
- **Controller:** those same buttons, reached by moving the focus. Through Steam Input a mod sees only the game's own
  actions (`playback/docs/FOCUS.md` 2.2), so there is no free button to claim.

Start of the fight is in the undo button's menu only, so nobody hits it by accident.

## 4. How it works

### What can be reused

| Part | Reuse | What must change |
|---|---|---|
| `Memento`: copies the run's and fight's data, and writes it back into the same objects | As it is | Nothing found |
| `FightCopies`: when to copy, how many to keep (256 MB, turn starts longest) | Mostly | It takes the replay's controller, and names copies by tape record. Live, they get a number of their own |
| `CombatScreen`, `EnemyNodes`, `LastingLook` and the rest: make the screen match | Nearly as they are | They have been tested only in replays |
| The state checksum: proves that the write-back is right | As it is | Nothing |
| Checkpoint loads (`CheckpointLoad`, `SavedRun`) | Not in the first version | For floors later |
| Take over | The place to try undo first | It allows one hand-off and no Back after it |

### What Back assumes that is false in a live run

| In a replay | In a live run | What undo does instead |
|---|---|---|
| The tape says what comes next, so a copy is taken just before each move | Nobody knows when you will click | Copy each time the game comes to rest and you can act |
| If a copy fails, load a save and replay to that point | No such way back | Check, and put the present back if it fails (below) |
| After a Back, the later copies are dropped: the replay makes them again (`RestoreAsync`) | They are the only way to redo | Keep them until your next move |
| The run does not save, and the profile is guarded | Both are live | Stay where the game writes neither |
| Your input is blocked | You may click at any moment | Block input for the few frames that the write-back takes |
| Where turns start is read from the tape | No tape | Note it as the turn starts |
| The replay's own bookkeeping goes back too (`Mark`) | No replay, but maybe a Recorder | Tell the Recorder (section 7) |

### An undo, step by step

1. Wait until the game is at rest, then block input.
2. Take the present copy, unless it is there already. It is the redo, and the safety net.
3. Write the older copy back and compare the checksum, up to four times, as Back does.
4. **If it matches:** update the screen, tell the Recorder, allow input.
5. **If it doesn't:** write the present back, check that, and say that this move can't be undone.
6. **If that fails too:** the fight can't be trusted. Leave to the main menu without saving. Continue then starts the
   fight again from the game's own save. You lose the fight's progress, never the run.

If the data is right but something on the screen looks wrong, Back loads the room again. Undo can't. It should keep the
right data and accept a small visual fault, and log it. In the last sweeps none of some 2,000 Backs by copy left a wrong
picture (`playback/CLAUDE.md`, 0.53.0), so this should be rare.

### What a copy does not hold

- **The profile.** Cards, relics and potions stay marked as seen, which is harmless.
- **The run timer.** It keeps running, which is right: you did spend that time.
- **What other mods keep outside the game's own objects.** Back loads instead when a tape shows a mod's saved state.
  Undo should be off while any loaded mod keeps such state, found by the generic check the Recorder has
  (`ModStateCapture`), without naming mods. A mod that keeps a plain counter somewhere can't be detected. After an undo
  that counter is wrong. The setting's text should say that undo may misbehave with mods that change gameplay.

### Cost while playing

These were measured in replays (`playback/docs/TURN-SEEKS.md`), not in live play:

| | Measured |
|---|---|
| One copy | 2–5 ms usually, 7–9 ms on average in the longest fights, about 40 ms at worst |
| Memory for one copy | 0.27 MB on floor 2, 1.0–1.6 MB late in a run |
| Memory for the longest fights | 55 to 134 MB |
| Writing a copy back | About 35 ms |

A frame at 60 per second is 17 ms, so most copies fit in one and the worst ones skip two. They fall just after an
animation ends, where it shows least. One other undo mod gets complaints about a stutter at each card.
If ours can be felt too, the fallback is to copy only at turn starts: undo to the start of the turn stays, single moves go.
With the setting off, no copies are taken and it costs nothing.

## 5. Randomness

**The same move gives the same result again.** The copy holds the game's random number counters, and the checksum
includes them. Undo a draw and draw again: the same cards come. Attack a random enemy again: the same one is hit. So undo
can't be used to roll again until you like the result. A different order of moves can give different results, as in the
game itself.

**It does let you peek.** Play a card that draws two, look, undo, and play knowing what comes. Save and Quit already
allows this, more slowly.

**Recommendation: allow it, and be open about it.** Undo is a choice you switch on for your own run, off where it touches
others. A lock would also refuse many honest undos, since most cards that draw show something new. One popular mod has
such a "Fair Mode". It could come later as a setting: undo locked once the random counters have moved or a card was
drawn. New random numbers after an undo are the worst choice: they make undo a way to re-roll, and the tape could not replay.

## 6. The save, the profile and whether the run counts

**The rule: undo never writes, moves or deletes a save.** In the first version that comes by itself, as the game writes
none of these during a fight:

| | When the game writes it | An undo inside a fight |
|---|---|---|
| Run save | On entering a map point; when a fight is won; when an Ancient's event ends | Never touched |
| Profile progress (wins against enemies, unlocks) | When a fight is won, and at the run's end | Never touched |
| Run history | At the run's end | Written as usual |
| Achievements | The unlock call is empty in both builds we have. Other mods' pages say the game turns achievements off with mods | Nothing at stake |
| Mega Crit's own statistics | Not sent with mods loaded | Nothing at stake |
| Daily leaderboard | At the end of a Daily, with no check for mods in what we read | Undo is off in Dailies |

Modded games also use their own save folder (`modded/profileN`), so the unmodded profile is out of reach either way.

**The run counts as normal.** The game has no field for "this run used undo", and it already lets a player restart a
fight by quitting. Refusing to count it would mean blocking the game's saving and history for the rest of the run: far more
dangerous than the thing it prevents.

**It is marked.** Run History shows "Undos: 3" on the run's page. The number comes from the tape. Without the Recorder,
Playback keeps a small list in its own storage. Nothing is written into the game's files.

**Off in Dailies**, where scores are compared with other people's. **Off in Dread** too, as it keeps a win streak in the
profile. That one is a matter of taste.

## 7. The tape

**An undo that the tape does not mention breaks the tape.** The replay would play the undone card as well. This is true
today with any undo mod.

**What the format has.** When a run is resumed from an earlier save, the records after that save are *superseded*: they
stay in the file, and a replay skips them (spec 5.6). This is what undo needs, except that it always goes back to a
checkpoint, and there is none in the middle of a fight.

**The addition:**
- **A new record, Undo.** It names the last record that still counts. Every live record after that one, up to the Undo,
  is superseded.
- **A state checksum right after it**, so that a replay proves the undo was exact.
- **A new capability flag, number 15, of the "must understand" kind.** A Playback that doesn't know it refuses the tape
  and says to update, as it has since 0.47.0. It goes only on a tape with an undo, so all others still open in older
  versions.
- **The flag is in the header, which is written once, when the tape begins.** So at a run's first undo the Recorder writes
  the tape anew with the flag, its records unchanged, as it does when it starts a branched tape, and moves it over the
  old one. That needs a new exception in the spec, which allows two rewrites today (3.3, 3.4). The simpler way is to
  promise the flag from the start of every run while undo is switched on, but then older Playbacks refuse those tapes
  even when nothing was undone, and switching undo on in the middle of a run would not work.
- **The version stays 0.1.** The spec, registry, schema, test vectors and `src/Cairn.Tape` change together, in one branch.

**Redo writes the redone moves again**, as copies after the Undo. The other way, a Redo record that brings superseded
records back to life, saves a few bytes and makes every reader harder to get right.

**Branches don't fit.** They make a second file for a second run (spec 5.11). This is one run that changed its mind.

**In a replay** nothing special happens: the undone moves are skipped, and the state should be the same. The parked idea
"Show the paths a reload undid" could show them later, for both kinds.

**Time needs a rule.** After a reload the game's timer goes back, so superseded records count no time. After an undo it
doesn't. The time of records undone this way must therefore count, or the tape's clock and its saves disagree, and
Playback takes the tape for a recording of a replay (spec 5.13).

**In the Recorder.** Playback announces an undo before and after, through the link that Take over uses
(`PlaybackStatus`, read by reflection, so neither mod needs the other). The Recorder keeps notes about the fight, such as
choices and requests still open. They must go back too. As undo happens only at rest, most should be empty then
**(unproven)**. If the installed Recorder is too old to know undo, undo is off, and the button says to update the
Recorder. A good tape is worth more than an undo.

## 8. Co-op

**Left out.** Every player's game holds the whole fight and must stay equal. An undo would have to happen in all of them,
at the same moment. It would take:
- Playback on every machine, with the same version and settings.
- A network message of our own, and a vote: whose move may you take back?
- Copies taken at the same point everywhere. The machines run ahead of each other, and today no copy is taken at several
  moments of a co-op fight, for good reasons (`FightCopies.Capture`).
- Every player's Recorder writing the same undo.

That is larger than everything else here together. The one co-op rewind we found is a vote led by the host, after which
everybody goes to the menu and joins again. If co-op ever comes, that is the likelier shape.

## 9. What other mods do

From our surveys, their source and their GitHub issues. **Steam's Workshop comments could not be read** (Steam refused
automated reading), so what most players say is not known.

| Mod | How far | How |
|---|---|---|
| Undo And Restart | Moves; restart the floor; redo | Copies of objects, a history list, movable buttons, a check that puts the present back |
| Undo the Spire 2 | Moves in a fight; redo | Copies; Ctrl+Z and Ctrl+Y |
| sts2-undo-mod | Moves, start of turn | The last 30 copies |
| UndoAndRedo | Moves; redo | Copies checked with the game's checksum; replays the moves when that fails |
| Rewind | Turns, rooms, from the death screen | Loads the room and plays the moves again; optional Fair Mode |
| UnDoFloor, Time Machine, RewardAndMapUndo, Spire Rewind | Rooms, choices, floors | Load earlier copies of the run save |

**What goes wrong for them, and what we take from it:**

| Complaint | For us |
|---|---|
| The fight hangs, or an enemy's counter is off by one, after an undo in particular fights | The largest risk. Back was checked over thousands of steps and many fights. Undo needs the same sweep |
| Card values go back to their base; pets and forged swords are wrong | Back covers these |
| A killed enemy can't be selected after an undo | Back covers this. It has to be checked with a real mouse |
| A stutter at each card | Measure first (section 4) |
| After an undo and a later load, a "?" room became another room | Something undone leaked into the next save. The prototype checks exactly this |
| Buttons in the way; keys that clash or can't be changed | Movable, hideable, changeable from the start |
| A game update breaks it | Playback already switches itself off on an unknown game version |

**How many want it:** in our last survey Quick Restart 2 had about 335,000 subscribers, Quick SL 213,000, Rewind 77,000
and Undo And Restart 10,000. Recording mods had between 8 and 72.

## 10. Phases

| Phase | What | Size |
|---|---|---|
| 0. Prototype | Undo in a taken-over run, by a test command; then in a normal run in a test copy of the game | M |
| 1. Tape | The Undo record, its flag, `Cairn.Tape`, the Recorder's side, replaying it | M |
| 2. **First useful version** | One move, start of turn, start of fight, redo; keys, buttons, setting, both languages, the mark in Run History | L |
| 3. Rooms | Undo at rest sites, shops, events and rewards, where nothing was saved in between | M |
| 4. A lost fight | "Undo the last turn?" before the game processes the loss | M |
| 5. Floors | Back to an earlier room through the game's own load | L |

S is a change in one place, M one new part with its tests, L several parts plus a sweep of fights on every game version.
Phases 0 to 2 make the first release. Phase 1 comes before phase 2, because undo without it ruins tapes.

**Phase 4** looks possible: the game first notes the loss and processes it at the next safe point
(`CombatManager.LoseCombat`, `ProcessPendingLoss`), and only then deletes the save. Holding it there is **(unproven)**.

**Phase 5** is the only one that puts the save at risk, so it needs a design of its own. The game has one run save, and
going back replaces it with an older one. At the least: keep the newest save in our storage first, write only through the
game's own calls, read back what was written, and offer the way forward again. Fights won twice would also count twice in the
profile. The Recorder needs nothing new for it, as it already records a load of an earlier save as a rollback.

### What to prove first

The hard part is not the copy. It is **whether a copy written back in a live run leaves nothing behind.** One test:

1. Play a fight by script, with saving on and the Recorder on. Keep the save the game writes at its end, and at the next room.
2. Play it again with the same moves, but with wrong moves undone in between, and some undos redone.
3. The two saves must be equal, apart from times. So must every checksum.
4. Repeat over the scripts we have that play about 30 kinds of fights, on v0.111, v0.114 and v0.115.

The prototype also answers: how often quick clicks merge into one step, whether a copy can be felt while playing, whether
redo works (writing a *later* copy back has never been done), and whether real mouse input works afterwards. One game at a
time is enough. **If step 3 fails in ways we can't explain, stop there.** Undo that quietly changes a run is worse than none.

### Risks

| Risk | How bad | Answer |
|---|---|---|
| Undo leaves a run subtly wrong | High | The test above; the checksum at every undo; the present put back on failure |
| The checksum misses something | Medium | It covers the fight, not everything. Comparing the saves shows the rest |
| A fight that hangs after an undo | High for that player | Save and Quit still works: the save is from before the fight |
| Gameplay mods with hidden state | Medium | Off where it can be detected; a plain warning otherwise |
| Playback becomes known as a cheat | Low | Off by default; marked; off in Dailies |
| More to test for each game version | Certain | Mostly the tests Back needs anyway |
