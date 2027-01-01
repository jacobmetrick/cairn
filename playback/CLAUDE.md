# playback/: Cairn Playback for `.cairn` tapes

The new Playback (design `../docs/design/next-format.md` 11.1 and 11.3 step 3). Mod ID `CairnPlayback`, as the old one
(one env never holds both). **Built so far (design 11.3 step 3): open a tape, its index, seek to any room by loading its
checkpoint save, and replay the meaning-level records after it with checks (state checksums, boundary state), co-op
seats included (0.4.0), console commands too (0.5.0), resumes too (0.6.0), mod state and mod-screen picks too
(0.7.0), and Back (0.8.0, design 11.4); the
tape browser, the overlay and the floor strip, so a person replays from the game's main menu (0.9.0, design 11.3
step 5, "The UI" below).** A fight-end checkpoint's own key 6 is
used from Recorder 1.6.0 on (0.10.1). The player's own moves are refused during a replay from the overlay (0.11.0,
`Ui/ReplayInputGuard`). 0.12.0 takes the user's windowed feedback: a loading screen, the overlay hidden and shown (F2, a
top-bar charm) without taking the focus, seeks to a fight's start or rewards, Back to a map choice with the map open,
and Back by copy on a tape whose mod state is not live there (0.13.3: the overlay's key is F8, settable; 0.13.4: the loading screen and the charm
draw the same white tape, `TapeArt`: a rectangle and two turning reels). 0.13.0: `PlaybackStatus.DrivesRun`, public, read by the
Recorder (1.7.0) by reflection, so it records nothing Playback drives. 0.13.1: a room entry recorded fast checks clean
at the player's speed (below, "Boundary timing"). 0.14.0: its files are in the game's mod storage folder, through
`ModStorage` on v0.115 ("Storage" below). 0.15.0: a faster fast-forward (`docs/REPLAY-SPEED.md`). A card claim written
before its pick (Recorder 1.9.0) is an input that opens that reward by its set ID and position (0.16.0, "Card claims"
below); the raw feed of 0.10.0 is gone again with the raw layer (design 6). 0.17.0: the game is not drawn under a
Back's or a seek's cover (`Ui/DrawingOff`, the root viewport's canvas cull mask; `docs/REPLAY-SPEED.md` section 7,
with how to measure it in a window). 0.18.0: the browser lists no other mod's storage but the Recorder's, and every
read outside its storage goes through `Cairn.Mods.OutsideFiles` (an import reads only the file the player picked;
`../src/CLAUDE.md` "Outside reads"). 0.18.2: the charm pressed as the game's top-bar buttons are (turned and darkened while held, back as it
is let go), both reels at one speed, and `debug_capture` in `config.json` (a test setting: the charm's layout in the
log and pictures of the window in `data/checks/charm-*.png`, `Ui/CharmCapture`; the charm was not seen in a window). 0.18.3: the panel sits under the top bar's row (it had been placed under the
whole-screen `NTopBar` node, off the screen, or at its foot when the pause menu slid the bar up), hides under the whole
loading screen, and goes under the game's capstone screens (pause menu, settings, deck) out of reach of mouse and focus. 0.18.4: the panel
stays where the bar rests while the game slides it, the charm shows its key in keyboard-only mode (a copy of the map
button's own key chiclet, shown when the map's is), and a click inside the panel that its controls did not get is logged
with what got it. 0.18.5: the combined build of the two changes both shipped as 0.18.4 (this UI work and the co-op fight-copy and
choice-ID fixes, "Back" below). 0.18.6: Playback's buttons act on the mouse's press, not its release (in
a run the game's input handlers can take the release first: the overlay's buttons lit on hover and never fired), and the
charm's key chiclet is drawn at the map's scale. 0.18.7: the browser's point chooser stays up after a pick, the picked
point in gold, until another floor is selected. 0.18.8: a treasure pick waits for the last round's award animation
("Back" below). 0.18.9, the user's windowed look: the panel drawn as the game's
tooltips (`hover_tip.png`, `UiKit.TipStyle`) and under the game's own tooltips while one shows; buttons fire on the
release again, a release the game took read from the mouse button's state (`UiKit.WatchRelease`); the speed row above
the strip while playing; the refused-move line under the strip; "Replay tape…" closes the open browser; the loading
screen's reels at random angles, a Back's reel bigger and in the middle; the game's sound effects silent under a cover
(`Ui/SoundOff`); Stop in the pause menu in place of Give Up and Save and Quit while the replay holds the run (0.31.0: through the whole replay)
(`Ui/PauseMenuStop`); a seek to a fight room lifts its loading screen as the fight is set up, so its opening effects are
seen; a Back never loads the end of a fight inside an event (its save lands on a reward screen the event never shows:
ER0ZY92QYFGU floor 38, from floor 39, diverged after 30 s; a wrong reading, undone in 0.20.0). 0.18.10: a copy on a rewards screen is written back only on
that screen ("Back" below). 0.18.11: the panel lives in the game's tree under its tooltips
(its own layer only under a cover), more room inside its right and bottom border, the sound effects held silent each
frame under a cover (a run's load set them back), a Back's load shows the tape with its two reels, and the overlay's
strip underlines a floor while its chooser is open (Back, Play and Step close it). 0.19.0: an event fight's start (Checkpoint point 4, Cairn Recorder 1.10.0) is loaded for a seek to an event's Fight or Rewards and for a Back into that fight, instead of the event's room entry and a replay of the event ("Back" below, `EventFightLoad`). 0.19.1: the headless 0xC0000005
crash about once per sweep is a use-after-free in Godot's C# bindings (a temporary handed to a native call can be
freed by the finalizer thread during it); `AssetLoadKeepAlive` holds the temporaries of the game's asset loader and
of `Tween.TweenProperty` until their calls return (`docs/HEADLESS-CRASH.md`). 0.19.2: turn seeks (`docs/TURN-SEEKS.md`):
the overlay's previous-turn and next-turn buttons and a fight floor's chooser offering its turns (Fight, 1 … N, Rewards;
`Core/FightTurns`: a turn is a TurnStart Boundary with a decision before the next), each a write-back of the turn's
fight copy, a fast-forward in the room, or a load and the replay to it (`StepBack.TurnAsync`, case `overlay-turn`); fight
copies are kept for every decision of the fight inside a 256 MB budget, turn starts kept longest (`FightCopies.Trim`;
the cap was 80, measured with `--cairn-measure-copies`). 0.20.0: an event fight's end (point 2) is loaded inside the
event for a Rewards seek and a Back near the fight's end ("Event fight ends" below). 0.20.1: the floor strip collapses under a
header (a triangle down while shown, up while collapsed; the row's Floors button before), the game's sound effects are
silent through any fast-forward (a turn seek's, a seek's replay to its point), and the panel's shadow is its sibling (a
top-level child was drawn over the game's tooltips). 0.20.2: the sound effects are silenced on Godot's own SFX bus
too (`NDebugAudioManager`: card deals, attack hits, exhausts), as the game's settings slider sets both. 0.20.3, the
user's look at turn seeks (`docs/TURN-SEEKS.md` section 7): a card transform's shine the fast-forward left frozen (a
blank white card) is taken off when a fast-forward ends (`Replay/LeftoverCardVfx`); turn 1 replaces the chooser's Fight
(a combat room's start, an event's Fight point); the browser's chooser offers the turns too; next turn at the last turn
goes past the fight (its rewards, or the event going on), previous turn from there back to the last turn. 0.20.4: the
choosers' Rewards is called End (the fight's end: its rewards, or the event going on), and the top bar's charm has a
dark outline and an outlined shadow down and to the right, as the game's top-bar icons (a `CanvasGroup` blends the
shadow as one picture). 0.21.0: a combat-layout event's fight start (point 4 from Cairn Recorder 1.11.0: Punch
Off, The Lantern Key) is entered over the combat state the event made, and such a fight's end (point 2) no longer
rolls the monsters' HP twice ("Event fight starts" below). 0.21.1: what
Playback waits on is logged (`Replay/WaitWatch.cs`), for a stall seen once and not reproduced (0.20.0, 9LJM56441HVB:
28 s after floor 45's Rewards seek under a parallel replay, then the next Back hung; about 60 seek-and-Back cycles on
9LJM and ER0ZY92QYFGU under CPU load and a parallel replay, frames 600-850 ms, were clean): a replay's wait
(`WaitUntilAsync`, with its caller's file and line) or a seek's wait for the room that holds only after 3 s or times out
is logged with the game's state; a replay from the overlay busy for 10 s, 30 s, 60 s and then each minute logs a
"Stall watch" line (the session, the replay's step and wait, the Back target, the wait under way, the game's room stack,
room change, executor, queue, overlay, map); `--cairn-ui` writes each action's time, and its 120 s timeout says the
same. And from the overlay a replay that passes its Back's or seek's target without stopping there gives the target up
and waits at the next decision (it ran on, covered, with Back refused; the check still says `back-incomplete`). 0.21.2: the charm has no shadow (the game's icons have
none, only the outline) and a bluish-black body inside its white tape, and the reels on the charm and the loading
screens are a cassette's hub, a ring with six teeth pointing in. 0.21.3: the tape's frame lines are half as thick
(chosen from renders made outside the game). 0.22.0: the tape browser and "Replay tape…" are gone; tapes are in the
compendium's Run History, a run with a `.run` and a tape shown once, the tape charm by its date, a floor glyph's click
opening the seeks (`Ui/RunHistoryTapes.cs`, `docs/RUN-HISTORY.md`). 0.23.0: a tape-only run is drawn from the run's final
save when the tape has one (the RunEnd record, kind 23, Cairn Recorder 1.12.0, format spec 5.9), exactly as the game drew
its `.run`; killed-by for an abandoned run and the dread streak as the game sets them; `--cairn-ui` gains `autoslay:SEED`
and `historyvs:TEXT` (`docs/RUN-HISTORY.md` section 7). 0.24.0: the RunEnd holds the game's own entry (Cairn Recorder 1.13.0),
which is the page, read through the viewing game's migrations (`SaveMigrations`); `--cairn-ui` gains `migratevs:PATH`
(`docs/RUN-HISTORY.md` section 7.2). 0.24.1: the charm sits left of the date's drawn text, not its box (the text is
wider and drawn out past it: `docs/RUN-HISTORY.md` section 8); `--cairn-ui` gains `picture`. 0.24.2, the user's
windowed look: the charm left of the run's summary line, a co-op run's re-recorded seats one entry, and leaving a
replay comes back to its run in Run History (`docs/RUN-HISTORY.md` section 7.3). 0.24.3: the charm right under the
character portraits, centred. 0.25.0: the mod build check (`ModBuildCheck`, "Mods" below): a tape from another game
major.minor or with other gameplay mods doesn't start, and Run History says why on its page.
0.25.1: nothing leaves the machine while Playback drives a run, the check included (`DrivenRunGuards`, under
`ReplayProgress` below). 0.25.2: patches are applied class by class (`ModEntry.PatchEach`): a class whose game method
is missing (a private method renamed in a patch release) is logged and left out, and the rest still apply; before,
`PatchAll` stopped at it and every later class went unpatched. Each guard on a private method is a class of its own.
0.25.3: the check waits (at most 10 s) for the game to finish a tape's last steps before it goes back to the main menu
(`CheckRun.SettleBeforeLeavingAsync`: no action running or queued, no room change). A tape ending on a map vote
(188_CHARACTER_REGENT_1_1797080244) left its map move running; its `EnterRoom` raised `RoomEntered` while the next
tape's checkpoint loaded, and that replay took it for its own next room entry: 5GA605Z88E8V_…_1797080073 right after
it had 6 divergences at floor 2's room entry ("floor 1, recorded 2", every checksum the same). Since 0.11.0 at least,
seen only with those two tapes next to each other (the route-A sample of 2026-12-13); not a replay bug, and a
replay from Run History waits at the tape's end, so only the check was hit.
0.26.0: an `end_turn` Aux (Cairn Recorder 1.14.0, format spec 5.7: a turn ended by a direct `PlayerCmd.EndTurn` with
no game action running, as the game's AutoSlay and tools that drive the game end turns) is an input decision: once the
player can act in the recorded turn, Playback makes the same call (`ReplayController.DirectEndTurnAsync`); a turn
already ended is left as it is, and another turn number than the recorded one is a divergence. Tapes recorded before
1.14.0 under such a tool have nothing there and wait at their first turn's end (5VXK7DT52H1H under STS2PGN's script
mode: floor 2, 6 of 195 decisions).
0.27.0: **Take over** (`docs/TAKE-OVER.md`): the overlay's Take over (single player) arms a hand-off, and the player's
first own move (through the input guard) ends the replay before it runs and raises `PlaybackStatus.HandedOff` (tape
name, its bytes and tail, the copy end, a reason), which Cairn Recorder 1.15.0 records as a branched tape (format spec
5.11). The copy end is the lowest record of the steps not yet performed (`ReplayScript.CopyEnd`); Take over waits where a
purchase was made ahead of its record, an input was started early or the replay's selector holds a choice
(`ReplayController.CannotTakeOver`). After it the run does not save, the overlay goes, the driven-run guards and the
profile guard hold to the main menu (`PlaybackStatus.TakenOver`), and the pause menu has Give Up and Quit (0.31.0: Give Up only). Run History
lists a branch as its own run (`RunHistoryShelf`, `HistoryRun.Branch`). `--cairn-check-takeover=RECORD` hands off in a
check and replays the rest as the player.
0.27.1: `--cairn-ui` gains `mods:MODID` (the game's Mods screen, that mod's row selected, the info panel's children
and where they sit written to the check file), `tick:NODE` (a check box pressed) and `menu` (back to the main menu),
for Cairn Recorder 1.16.0's settings panel there. 0.27.2: Take over's tooltip and the line after a hand-off no longer
say the run is recorded: Cairn Recorder 1.17.0 records a taken-over run only with "Record a taken-over run" on (off by
default, the user's choice).
0.28.0: the overlay's **Attention** section (format spec 5.12, Cairn Recorder 1.18.0): a header under the strip, closed by
default, that lists what the recording player looked at and was offered before the decision the replay waits at (record
keys 33 and 34 of the records after the previous decision, up to that decision's record), with the game's names
(`Core/AttentionLines.cs`, game-free, selftest on the format's `attention` vector; `Ui/ReplayOverlay.cs`). A tape without
the keys has no header at all. Never a step: the replay is the same either way. `--cairn-ui` gains `attention` (the
header pressed) and the panel state's `attention none|hidden|shown [lines]`. Manual cases: `docs/UI-MANUAL-TESTS.md` J.
0.29.0: **decision timing** (`docs/DECISION-TIMING.md`, format spec 5.13, Cairn Recorder 1.19.0): while Playback drives a
timed tape the run timer reads the recorded run's time at the last performed record (`Replay/RunTimer.cs`, a postfix on
`RunManager.RunTime`; `Cairn.Tape.RunClock`), after seeks, Backs and turn seeks too, and Take over sets the game's timer
there. The overlay's "As played" button beside the speed slider (`CairnTempo`) paces Play as the player played
(`ReplaySession.RecordedTempo`: pauses and unfocused time skipped, a wait over 15 s shortened, each said on the line
under the row, `CairnTempoNote`); moving the slider leaves it; dimmed on an untimed tape, which keeps the game's own
clock. `PlaybackStatus.ReplayedStartTime` and `ReplayedTape` (public, the Recorder's contract) give a re-record the
original run's start (header key 146), and Run History matches tapes on it (`TapeShelf`). `--cairn-ui` gains `tempo` and
`timer[:recorded|:N]`.
0.30.0: **choose the seat to watch** (`docs/SEAT-CHOICE.md`, no format change): a co-op tape replays as any player, not
only the seat that recorded it, since a seat's tape holds every player's decisions (the old world's `CoopView`, ported:
`Replay/CoopView.cs`; `ReplayScript.Build(…, view)`, `LocalPlayerId`, `ViewsAnotherPlayer`). The seat is a player
number (`SeatChoice.Player`, never a net ID), read wherever the script is built and the checkpoint loads, so seeks,
Backs and turn seeks keep it. Run History: a player's icon with no tape of their own replays another seat's tape
watched as that player (the charm's tooltip says so). The overlay's **Watch as** row (co-op only, `CairnSeatN`)
switches the seat during a replay by a load at the current decision (`ReplaySession.WatchAs`; the game builds its
screens around the local player, so not in place). Attention watched as another seat names every entry by its player.
`--cairn-check-seat=N` watches every co-op tape of a check as player N; `--cairn-ui` gains `seat:N` (Run History's
player icon) and `watch:N` (the overlay's button). Manual cases: `docs/UI-MANUAL-TESTS.md` L.
0.30.1: back from a replay, Run History picks the shown run's own player icon (`RunHistoryTapes.IconOf`: live and of the
shown page). Since 0.24.2 the lookup could take the page before's icon, queued for deletion in the same frame and with
the same ID in single player: that run's deck, relics and quote were drawn on the replayed run's page, and every later
page showed "Out of date run history" (the game's `DisplayRun` threw on the freed icon). `DisplayRun`'s prefix now lets
go of a freed selected icon too. `--cairn-ui`: `quit` checks the page it comes back to; new `page` and `entry:prev|next`
(`docs/RUN-HISTORY.md` section 7.4; manual cases A28–A29).
0.31.0, the user's ask: the overlay has no Stop (■, "Quit") button; a replay is left from the game's pause menu, its
Stop (`Ui/PauseMenuStop`), which now stands in for Give Up and Save and Quit at a stuck step and at the tape's end too
(before, the game's own buttons came back there, and Save and Quit would have left without the way back to Run
History). After Take over the pause menu offers the game's Give Up only (Save and Quit hidden, no Quit of ours): the
run ends abandoned, the Recorder closes the branch with its RunEnd, the game over screen leads to the main menu
(`docs/TAKE-OVER.md` section 2). `--cairn-ui`: `quit` goes through the pause menu's Stop and checks its buttons; new
`pause` (the pause menu opened, its buttons written) and `giveup` (a taken-over run given up through the pause menu,
its confirmation and the game over screen); `leave` is gone. Manual cases: `docs/UI-MANUAL-TESTS.md` M.
0.31.1: the game-over screen of a run Playback drove (a replay to its end, a taken-over run given up or lost) shows the
game's own quote, not its debug line ("… probably trying to debug the game …", and "How did the game end??" in the log):
the game builds the history entry only for a run it saves (`RunManager.OnEnded`, `if (ShouldSave)`), so the screen took
a blank one (`NGameOverScreen._Ready`: `History ?? new RunHistory`). A prefix there has the game build it with its own
`CreateRunHistoryEntry` from the screen's final save, the `.run` write skipped (`DrivenRunGuards`, also while
`GameOverHistory.Building`), always fresh (the game never clears `History`: an earlier saved run's entry would show);
no dependence on Cairn Recorder (`Ui/GameOverHistory.cs`). `--cairn-ui`: `giveup` checks the game over screen's entry
and quote too (abandoned); new `gameover[:abandon|combat|event|win]` (the screen up, its run's end as expected, not the
debug quote). Manual cases: `docs/UI-MANUAL-TESTS.md` N.
0.31.2: a resume back to a fight-end checkpoint (point 2) that undid the fight's CombatEnd (written after that save, so
superseded and left out by the reader) takes the CombatEnd the replay raised itself, uncompared, at the Session
(`ReplayScript.FightEndUndoneBy`, `ReplayController.TakeUndoneCombatEndAsync`; "Resumes" below). Before, it was left
over and the next fight's end was compared with it: 177V1Z0CN13T (k12, a Save and Quit on floor 5's rewards) diverged 7
times at floor 7's CombatEnd, every live value floor 5's. An old bug (0.28.0 had it too). Proof (env `cn-k12-fix`): the
tape clean from the start (99/99, 130 checksums), from floors 5, 6 and 7, and with Backs across the resume (`216:2,219:3`).
0.31.3, the user's windowed look at `docs/UI-MANUAL-TESTS.md` N: after a replay the game over screen's last button says
**Run History** (the game's own name for the screen, `main_menu_ui` `RUN_HISTORY.title`) and leads back to the run there,
as it did; after a taken-over run it is the game's Main Menu and leads to the main menu (the run is the player's;
`Ui/GameOverButton.cs`, `MainMenuHook`). And a tape-only run drawn from its last checkpoint (a tape without a RunEnd,
from a Recorder before 1.12.0, such as the route-A re-records 5GA605Z88E8V) that was lost or given up showed full HP and
no death quote: the floor added from the records had no `model_id` (the strip kept only a boss's encounter) and the floor
before's HP. Now it is named by its fight's encounter (`RoomGlyph.Encounter`, CombatStart key 8) and every player ends at
0 HP there, as the game's run end writes it (`TapeHistory.Complete`). `--cairn-ui` gains `endscreen:history|menu` (the
game over screen left through Continue and its last button, its label checked) and `pagetext:TEXT` (a label on Run
History's page); `giveup` now checks the button says Main Menu and that Run History does not open.
0.31.4: a continue into a fight resets the ID counters as the fight is set up again. `ResumeReload` stopped its scan at
the reload's own checkpoint (point 0, after the Session, before the echoed CombatStart), so it never saw that the reload
is into a fight, and the reset waited for the step loop to reach that checkpoint. 0.13.1 happened to get there first;
from 0.15.0 on (0.13.1 clean, 0.15.0, 0.18.5, 0.22.0, 0.28.0 and 0.31.2 not) the game passed the fight's first turn
start before it. KPFVKNM6DRN8 (the hand-played resume tape) then diverged at #545, the floor 13 continue's turn-start
checksum (2 of 333 differ). Proof (envs `kpf-fix`, `kpf-fix-ra`, v0.114.0): KPFVKNM6DRN8 clean from the start (269/269,
333 checksums) and from floors 8, 13, 16 and 20; a route-A sample (0HMKWXD21573, 25_11_2026_1P, 29NTCMDF6R1Q,
4G3Q4R4AM4TA, ER0ZY92QYFGU, N01X283TK851, resume tapes among them) and 177V1Z0CN13T clean from the start.
0.31.5, the user's windowed look at `docs/UI-MANUAL-TESTS.md` L: the overlay's Watch as row shows each player's character
portrait (Run History's icon, greyed by the game's own HSV shader as there; "Player N" until the run is up); a seat switch
is covered by a Back's still (`ScreenCover`; it showed only the small reel, which keeps drawing, so its fast-forward was
seen); watched as another seat, the recording player's rest option goes before their choice inside it
(`CoopView.RestOptionBeforeChoiceAsync`: its record comes only when the option is done, so the watched player always
forged first; UKZK8EKNGQ67 floor 7); a tape-only page whose last floor's stats are still empty (a tape that stops inside
a floor, a run's end after the final boss) takes each player's HP, max HP and gold from the save (it read 0/0;
`RunHistoryShelf.Complete`), and picking another player keeps the tape's quote ("This run's tape goes on past here …";
the game's own quote for such a run is empty).
0.31.6, the user's windowed look at a co-op chest (`docs/TREASURE-HANDS.md`): the game hides the mouse cursor on the shared
relic screen and makes the local hand the pointer, which in a replay sat under the overlay, froze through the awards
and went away with the keyboard's focus. While a replay holds the run the cursor stays shown and the hands are the
run's (the user's choice A): no hand follows the viewer's mouse or focus, each is sent away while the players pick, and
the game brings them in for the awards and the contest (`Ui/TreasureHands.cs`, patches on `NHandImageCollection`; the
same in v0.115). `--cairn-ui` gains `hands`. Manual cases: `docs/UI-MANUAL-TESTS.md` P.

0.32.0, the user's windowed look of 2026-12-14: a card reward's pick waits with its cards on screen. A pick whose claim
comes after it (every tape before Recorder 1.9.0; a co-op seat watched that did not record the tape; a reward opened and
closed, or skipped) had its step open the reward and answer it at once, so the cards offered were never seen. Before the
overlay waits at such a pick the replay opens the reward itself, as the pick's step would
(`ReplayController.OpenCardRewardBeforeWaitAsync`: the look-ahead of `StartInputThatAsksForChoiceAsync` limited to a
card reward on a rewards screen on top; a Smith, a shop removal and the rest are still started by their step), as a map
vote waits with the map open; a claim before its pick (1.9.0 on) opened it at its own step already. Only at a wait: a
Back on its way, a load's or a seek's replay and the unattended check never open it early. The Back gate's copy is taken
before, on the rewards screen, and a Back from the open card screen closes it over that copy. A Back from a map vote to
a rewards decision closes the map (`NMapScreen.Close`, as its back button) before the copy is written back: it stayed
open over the rewards, and over a pick's card screen. `--cairn-ui`'s `try:`, `tryok:` and `handoff:` take `cardpick`
(the first card on an open card reward's screen). `docs/UI-MANUAL-TESTS.md` P.
0.32.1, two bugs of the user's windowed look of 2026-12-14 (env `cn-seat-win`, UKZK8EKNGQ67 watched as player 2). **Back
in a Blitz merchant** ran picks together and then stopped going back. A Blitz purchase's record is written after its
effects (its card choice, its card reward's claims and picks), and the script moves it before them
(`ReplayScript.MovePurchasesBeforeTheirEffects`), but Back asked "before" by record number: from #319 the previous
decision was #317, the load's replay met the purchase #318 first, took the target for passed and gave it up there (the
fast-forward's last steps then ran as one Step), and from #318 the previous decision was #317 again, for ever. Now
"before" is the script's order (`ReplayScript.Position`, `Precedes`) in `StepBack.PreviousDecision`, the passed-target
test and `InsideOptionAsync`, so a purchase's card choice is inside its option, one decision with it, as an event's or
a Smith's (it was a decision of its own whose room copy waited out 5 s with the choice screen open: the Step that did
nothing for a while); a joined choice still arrives when a load aims at it (a seat switch while the other seat's
purchase waits for its choice). And a co-op fight copy written back watched as another seat matched the recording
player's hand to the screen (`FightCopies.RestoreAsync` took `Players[0]`; "hand-remove" in its line): now the local
player's. **A hand card missing after a turn seek** (floor 3's turn 6, the second card): a teammate's card waiting for
their choice is moved into their intent and shrunk by a tween bound to its node (`NMultiplayerPlayerIntentHandler`);
in a fast-forward the node went back to the game's node pool before the tween ended, and the paused tween went on when
the pool gave the node to a card drawn into the watched player's hand: scale 0.25, at (-23231, 13587) in its holder.
When a fast-forward ends (and 1.5 s later) a hand card not at rest, with no card effect on it, is put back at scale 1 at
its holder's origin (`LeftoverCardVfx.HandCardsAtRest`); `--cairn-ui`'s `cards` fails on a hand card not at rest.
Proof (envs `cn-blitz-back`, `cn-blitz-sp`, `cn-blitz-j342`, `cn-blitz-misc`, v0.114.0, on main's 0.32.0): headless
`--cairn-check-back=rooms:4,319:6,325:4,328:3` on UKZK8EKNGQ67 as each seat, clean (350/350 and 342/342, 48 Backs
each; 0.31.5 had `back-incomplete` at #322); BHZSEBQ0SHYG (single player, Blitz merchants on floors 4, 12, 20)
`rooms:4,110:4,370:6,700:6,693:2`, clean (112 Backs); J342LPTVTCR2 (`rooms:4,86:5,427:5`): no Back passes its target
(0.31.5: 11 did), its divergence at #545 is the tape's own (0.31.5 without Backs too); 743C77T9VBXN `rooms:4` the same as
0.31.5 (no Blitz purchase: the script's order is the records'). `--cairn-ui` as player 2 from floor 4: 14 Steps through
both players' purchases, 16 Backs one decision each back into floor 3's rewards, Steps again, Watch as switches inside
the shop landing on the decision left, clean, no copy wait; BHZSEBQ0SHYG floors 20 and 12 the same; `floor:3:Turn6,cards`
clean with "a hand card left at scale (0.25, 0.25) … put back (CARD.SURVIVOR)" (0.31.5: Survivor at 0.25). Only replays
with Back on are touched (a plain check is unchanged). `docs/UI-MANUAL-TESTS.md` Q.
0.32.2, the user's windowed look at 0.31.6's co-op chest (`docs/TREASURE-HANDS.md` section 5): in keyboard mode the
game's focus grabs for the local player's relic (as the chest opens and as a Blitz chest's second round starts, both
`NodeUtil.TryGrabFocus`) took the focus from the overlay; while a replay holds the run and the overlay has the focus,
a grab for a control inside the treasure room is left out (`Ui/TreasureFocus.cs`, since 0.33.4 `Ui/GameFocus.cs` for every screen). And
the hands stayed on the screen, frozen where the last award left them: the game sends away only hands it holds shown,
and in a replay none is; the relic screen's close (`NTreasureRoomRelicCollection.AnimOut`) now sends every hand away.
`--cairn-ui` gains `kbmode` (the game's keyboard-only mode), `overlayfocus` and `handsgone`. Manual cases O3–O5.
0.33.0: **the run timer on a tape without timing reads its checkpoints' saves** (`Core/SaveClock.cs`, since 0.36.1 `Cairn.Tape`'s `RecordedTime`,
`Replay/RunTimer.cs`; `docs/DECISION-TIMING.md` sections 1 "Route A" and 2): each live checkpoint's `run_time` at its
record, run on evenly by record to the next, so seeks, Backs, turn seeks and Take over land on their record's time. The
route-A re-records of a timed `.spgn` already hold the original player's time in their saves (the old Playback drove
the timer from the `.spgn` while the new Recorder recorded), so their replay now shows it, as their Run History page
did; a tape whose saves all hold 0 (a re-record of an untimed `.spgn`) keeps the game's own clock. A seek's log says
where the time comes from; `--cairn-ui`'s `timer` writes it; `Playback.Check clock <tapes or folders>` lists it per tape.

0.33.1, the user's windowed look of 2026-12-14 (co-op, env `cn-seat-win`): the charm's F8 chiclet had gone. It copied and
followed the map button's chiclet, and in co-op the game hides the map button (the act's floors are in its place), so
it never showed. It now follows whichever top-bar button beside the charm shows its chiclet (the map's, else the
gear's), takes the game's key cap height (the copy was laid out only as tall as its label: a squat cap) and is drawn
1.35 times the game's size (`KeyHintBoost`; the user found it "a little small"). `--cairn-ui`'s `layout` fails when a
game chiclet shows and the charm's is hidden, smaller or off the screen (`ReplayOverlay.KeyHintProblem`). Proof (env
`cn-keyhint`, v0.114.0, `-Windowed`): UKZK8EKNGQ67 as each seat and 0QMW9DE588F4, `key:Down,layout,picture`, clean.
`docs/UI-MANUAL-TESTS.md` D11, D18.

0.33.2, two card screens of the user's windowed look of 2026-12-14 (env `cn-seat-win`). **A deck selection never
showed** (UKZK8EKNGQ67 floor 4's Blitz merchant watched as player 2: the transform): the replay answers the watched
player's card selections through its local selector (`ReplaySelector`), which the game asks in place of its screen, so
the overlay waited at the pick over the shop. Now Harmony prefixes on `CardSelectCmd.FromDeckForTransformation`,
`FromDeckForUpgrade`, `FromDeckForEnchantment` (the list overload the others call) and `FromDeckGeneric` note the
screen the game would have shown, the selector's request carries it, and the overlay's wait at a Choice shows it,
read-only (`Replay/DeckSelectView.cs`): the game's own `NDeckTransformSelectScreen` (or upgrade, enchant, deck pick)
with the cards offered. Its card clicks are refused by the input guard (`OnCardClicked` of the four screens); it comes
down before the pick, a Back, a turn seek or the replay's end, and `ScreenAnswer` never takes it for a screen to answer.
Shown only where the replay waits with the selection already asked: a choice inside its option (a Blitz purchase's
transform or upgrade, an event's deck pick), as the seat that chooses; a teammate's selection stays off screen (the
game waits for their message, no screen), as do combat selections and a Smith or a shop removal whose choice the tape
records before its option (the option starts after the wait, as before). Take over there is still refused ("Step once
more"). **A Blitz merchant's card rewards showed one screen twice** (BHZSEBQ0SHYG `…1797000466` floor 20: Skip, then
Quick Shot, then Epic Retrieval, from two rewards): the tape does not say which reward a skip was on, and
`CardRewardPlan` opened the one holding the next card taken, so the skip and the pick after it showed the same cards.
Now a first choice that closes the screen (Skip, in every offer) opens the reward taken last or never: Epic Retrieval's,
then Quick Shot's, then Epic Retrieval's again (UKZK floor 4 as player 1 the same: Tank's, Taunt's, Tank's).
`Playback.Check selftest` covers it. Proof in `docs/UI-MANUAL-TESTS.md` P12–P16.

0.33.3, the Blitz merchant's room, Back and exit side of the user's windowed look at 0.32.1 (env `cn-seat-win`;
UKZK8EKNGQ67 as player 2 floor 4, BHZSEBQ0SHYG floor 20). **Leaving the shop hung 15 s per vote** (UKZK #320 and
#329, BHZSEBQ0SHYG #700): the user had opened the merchant's table (a click on the merchant) to look at the stock, which
disables the room's proceed button until it closes (`NBlitzMerchantRoom.OpenInventory`), and the Blitz leave-wait
(`UiDriver.AdvanceToMapAsync`) waited for a usable proceed. A merchant room with its table open now counts as done once
settled. **Steps pressed during a wait piled up** and then ran that many decisions at once: `ReplaySession.Step` now
counts a press only while the replay waits at a decision; a press while a step still runs only stops Play.
**A Back inside the merchant drew the table as after its last purchase** (the bought items' icons hidden, the rest
greyed, "You can't choose any more items", the room table empty; the user's "nothing is ever shown" and "an empty
table"): a shop copy's write-back restored the stock and each slot's own fields, but `NBlitzMerchantSlot.UpdateVisual`
hides an icon and greys a slot once and never undoes it. The copy now notes each Blitz slot's tint and parts'
visibility and the table's finished (green) look, and `RoomScreens.RebuildBlitz` puts them back, redraws the table's
tokens from the restored stock and the "choices left" line. A load into the room (Back from after it, a seek) was
right already. **The merchant's hand slid to the upper left** as the cover came off after a seek or a Back's load into a
merchant (the hand eases from where the scene put it to its place, `NMerchantHand._Process`; a player entering sees that
under the map's transition): `LeftoverCardVfx` puts it at its place when a fast-forward ends; and during a replay the
hand no longer points at a bought slot while the table is closed (`MerchantHandGuard`; the slots are parked off
screen). New `--cairn-ui` actions: `rug[:close]` (the table opened or closed as a click on the merchant does, its slots,
tokens and the hand in the log; it fails on an item on offer drawn as used or greyed) and `steps:N` (Step, then N-1
presses while that step runs; fails on more than one decision). The #687→#686 Back past its target on BHZSEBQ0SHYG was
0.32.1's (script order) and is not seen: no "passed record" in the runs below.

Proof (envs `cn-blitz-back`, `cn-blitz-sp`, `cn-blitz-misc`, v0.114.0): repro on 0.32.1 with `rug` before the Steps:
UKZK `seat:2,start:4` Steps at #319 and #327 took 15.1 s and 15.2 s ("not done after the wait … proceed enabled False …
screen NMerchantInventory"); a window picture after Backs to BHZSEBQ0SHYG #695 showed the finished table. On 0.33.3
(rebased on main's 0.33.2): the same Steps 0.1 s with the table open, `steps:4`/`steps:5` one decision each, Backs
through UKZK's shop to #316 with `rug` checks, `watch:1`/`watch:2` there; BHZSEBQ0SHYG `start:20`, Steps, `steps:5`
out of the room, 9 Backs into floor 19's fight with `rug` checks at #695 and #691, Steps back in; window pictures of the
table at #695 after Backs (five items, "You may choose 2 more items", the room table's tokens back) and at #700 forward
and after a Back's load (the same); "the merchant's hand … was put at its place" after each load. Headless Back
sweeps clean: UKZK seat 2 (350/350, 48 Backs) and seat 1 (342/342, 48 Backs) `rooms:4,319:6,325:4,328:3`,
BHZSEBQ0SHYG `rooms:4,110:4,370:6,700:6,693:2` (273/273, 112 Backs), 743C77T9VBXN `rooms:4` (52 Backs).

0.33.4: **the game no longer takes the keyboard's or a controller's focus from the overlay anywhere in a replay**
(`docs/FOCUS.md`; 0.32.2 did it for the treasure room alone). The hand at turn starts and after plays, an event's
options, rewards, card and deck screens, rest sites, shops and the map all grab the focus through
`NodeUtil.TryGrabFocus`: while a replay holds the run and the overlay holds the focus, the grab is left out, and a focus
only dropped (a deck screen's preview, a Back's cover) comes back to the overlay's control the next frame
(`Ui/GameFocus.cs`, in place of `TreasureFocus`). The viewer's own game keys (potions, deck), the pause menu and popups
take the focus as before, and nothing changes at the tape's end, after Take over or when the overlay lacks the focus.
F8 hiding a focused overlay now really gives the focus to the game's screen (hiding dropped it first, so nothing had
it), and so does Take over by a game key. `--cairn-ui` gains `focuswatch` and `gamefocus`. Manual cases:
`docs/UI-MANUAL-TESTS.md` S.

0.33.5, the user's windowed look at 0.33.1's F8 chiclet: its size and place are 0.32.1's again (the game's chiclet
scale, the copy's own shorter cap, centred where the game's chiclet is on its button: the charm's lower left; no
`KeyHintBoost`). What stays of 0.33.1 is that it shows in co-op too (the gear's chiclet followed when the map's is
hidden). `--cairn-ui`'s `layout` fails when it is hidden while a game chiclet shows, at another scale than the game's,
not at the charm's lower left, or off the screen. Proof (env `cn-keyhint`, v0.114.0,
`-Windowed`): UKZK8EKNGQ67 as each seat and 0QMW9DE588F4, `key:Down,layout,picture`, clean.
`docs/UI-MANUAL-TESTS.md` D11, D18.

0.34.0: **every card choice waits on screen: in a fight, at a Smith and at a shop's card removal** (the two gaps 0.33.2
left; the user's rule: the choice on screen, then Step picks).
*In a fight* (a card's, potion's or turn start's choice from the hand, a pile or up to three cards) the asking action is
paused and the game has asked `ReplaySelector`, as for 0.33.2's deck picks. So the same prefixes now cover
`FromChooseACardScreen`, `FromSimpleGrid`, `FromSimpleGridForRewards`, `FromCombatPile`, `FromHand` and
`FromHandForUpgrade`, and the wait shows the game's own overlay screen, or the hand in its own selection mode
(`NPlayerHand.SelectCards`, its result the view's alone, taken down by completing it with no card). The wait comes before
the card has asked (its animation, a hook's action still to start), so in a fight it waits for the request first (10 s at
most), and the screen is noted in an `AsyncLocal`, which follows the game's call over that wait. The action is as paused as
without the view, so Back and turn seeks are unchanged: from the choice a load (`load-in-fight`; a copy is never written
back over a paused action) or forward, into it the fight copy and the game.
*A Smith's, a Cook's and a shop removal's pick* is recorded before its option, so the option is not started at the wait.
`Replay/SelectionAhead.cs` makes only the option's `CardSelectCmd` call, with a selector of the player's own that answers
"none": the game works out the cards, prompt and order, but reserves no choice ID, pauses and reports nothing, and no
option or purchase runs. The view is of those cards; Step takes it down, starts the option as before, and compares what
the game then offers (a difference is logged: "the wait showed"). Chosen over starting the option early: that leaves the
option waiting in the game, so the room's copy could not be written back (every Back from there a load) and Take over
would be refused. The price: the options are known by ID, with their prompt and count repeated here; another option's
pick (a mod's) still waits over the room. Take over there puts the view away, so the room is the player's; Resume replay
brings it back. Not shown, still: the pick of a relic bought in a shop (Gnarled Hammer, Punch Dagger, Dolly's Mirror,
Kifuda), recorded before the purchase: the relic asks only once it is bought and paid for.
A view's back arrow, Skip and confirm are refused too (0.33.2's arrow closed the view); peek and a card's details work.
A teammate's pick never shows the watched player's own open selection. `--cairn-ui` gains `to:RECORD[:back]` (or
`to:end`), `screen:NAME`, `handoff:rest`; `try:deckpick` takes every view. Proof and manual cases:
`docs/UI-MANUAL-TESTS.md` P17–P30.

0.34.1, **Back stops at each pick inside a shop purchase**, as Step does (the user's choice of 2026-12-14; 0.32.1 had
made a purchase's choices one decision with it). `StepBack.PreviousDecision` returns a decision reached inside a
purchase (`InsideOption` with `shop`, the room's kind at the decision) itself, not the purchase; a claim that only opens
a pick's cards (Recorder 1.9.0 on) is passed on the way back from that pick. Events' options and a Smith stay one
decision with their choices. A pick with its screen open still takes no room copy (the room is never idle there: the 5 s
waits of before 0.32.1); a Back to one from outside its screen writes back the copy from before the purchase, or of the
pick's claim while its rewards screen is up, and the game makes the purchase again up to the pick (paths
`room-copy-shop+game`, `room-copy-rewards+game`, about 20 to 450 ms); with no such copy, or a teammate's choice in
between, it loads. Back from a lone pick to its purchase loads, as before. A teammate's purchase has no screen for the
watched seat: Back stops where Step does, at each of their messages, in the shop's room (unchanged).
Proof (v0.114.0, envs `cn-blitz-back`, `cn-blitz-sp`, `cn-blitz-j342`, `cn-blitz-misc`): `--cairn-check-back` on
UKZK8EKNGQ67 as seat 2 (`rooms:4,319:6,325:4,328:3,329:16,322:3,327:5`) and seat 1 (`…,329:15,310:2,315:3,317:4`),
BHZSEBQ0SHYG (`rooms:8,110:4,370:6,700:9,693:2,697:5,689:4,687:3,686:2`) and 743C77T9VBXN (`rooms:4`), clean;
J342LPTVTCR2 (`rooms:4,86:5,427:5,113:3`) only its tape's own #545; no Back passed its target. `--cairn-ui`: Steps
through the merchant and as many Backs as each seat and on BHZSEBQ0SHYG floor 20, the same stops and screens both ways;
window pictures of #686, #687 and #689 show the same cards and deck size by Step and by Back. `docs/UI-MANUAL-TESTS.md`
Q1, Q2, Q5, P14.

0.34.2, the user's rule: **a shown overlay has the keys' or a controller's focus until F8 dismisses it** (`docs/FOCUS.md`
section 2, `Ui/GameFocus.cs`). It takes it with the first arrow key and again after the mouse was used. The deck and
other capstone screens, the pause menu, popups and inspected cards, the potions and relics (W) and the map (Tab) borrow
the focus while the viewer uses them, and it comes back by itself when they close or the viewer leaves them (0.33.4
needed F8). The game's again when the panel is hidden, while Take over is armed and after it, and at the tape's end. This
replaces 0.12.0's "the overlay never takes the focus by itself" ("The UI" below). `--cairn-ui` gains `mousemode`.

0.34.3, the user's windowed look at 0.33.3 (UKZK8EKNGQ67 floor 6): **a chest is open, its relics on offer, while the
replay waits at a relic pick** (`docs/TREASURE-HANDS.md` section 6). The watched player's own pick opened it and picked at
once, after a teammate's earlier pick. Now, before the overlay waits at any relic pick, the chest is opened and the last
round's awards finish (`ReplayController.OfferTreasureBeforeWaitAsync`; never on the way to a Back's or a seek's target,
nor in the unattended check). A player's click on a relic within 1.5 s of a step is refused whole (its vote showed before,
though the pick was never queued). `--cairn-ui` gains `chest` and the move `relicpick`. Manual cases O6, O7.

0.34.4, **Back during Play, and Back with Workshop mods tested**. Back and the turn buttons were off while a step ran, so
during Play nearly every press was lost and the replay played on (0.33.5: 20 of 20 Back presses during a step did nothing;
the few that hit a wait worked). Now a press at any time stops Play and is made at the next wait, the game idle
(`ReplaySession.Back`, `CanBack`, `CanTurn`), so it undoes the step that ran; the session is busy until then, so no other
command gets between and further presses are not kept. The rest of the step runs fast under a Back's still (`HurryStep`;
2 to 5 s in an enemies' turn before, 0.1 to 0.3 s now by a copy); a floor seek hurries the step too. The next wait does
not open its map, card reward or card selection first when it is left at once (`OpenForWaitAsync`, `LeavesNextWait`).
While a step runs, previous turn goes to the start of the turn under way. New `--cairn-ui` action
`duringplay:COUNT[:SEED[:BUTTONS]]` (`Ui/UiCheckDuringPlay.cs`): Play at 0.5 to 16/s or as played, a press at a random
moment, and the landing checked (paused, the right decision, no divergence, stays there).
Proof (envs `cn-bwm-*`, v0.114.0, since removed): the same 60 presses on TSTR0QMW9DE5 (a timed test copy
of 0QMW9DE588F4) that lost their Backs on 0.33.5, clean; then 320 presses, 25 to 40 a run, on TSTR0QMW9DE5 (floors 20 and
44 on), ER0ZY92QYFGU (37 on), BHZSEBQ0SHYG (12 on), UKZK8EKNGQ67 (3 and 6 on, co-op) and, with their mods, VW1VLVVB5EQU,
H6X4CRBL4B9A, D666EULNXUTP and 17LQB799MZ2F: about nine in ten while a step ran, no press lost, none hung, no divergence.
Back with Workshop mods, `--cairn-check-back=every:1` on the modded route-A tapes (`rra20`, each at its recorded mod set):
1,079 Backs, all clean, no checksum differing: Downfall 441 (5 tapes, 2 of them co-op), ActsFromThePast with ActToggler2
316 (2), Hextech Runes with its sponsor pack 206 (2), Watcher (Boninall) 77, AutoAnthony 21, Watcher (lamali) 18. On all
but Watcher (Boninall) the tape keeps mod state throughout, so every Back loads (medians 0.6 to 1.3 s in a fight, 0.3 to
0.6 s in a room) and no fight copy is written back; only Watcher (Boninall) tested copies with a mod loaded (59 of its 77).
`docs/UI-MANUAL-TESTS.md` T.

0.34.5: a Back or a seek pressed while the overlay's wait at a fight's pick still waits for the card to ask (up to 10 s,
`SelectionForWaitAsync`) ends that wait, and the selection is not shown for it. Proof (env `cn-bwm-play`, v0.114.0):
`duringplay` with Back alone, 80 presses in ER0ZY92QYFGU's floors 2 and 9 on, clean; `--cairn-check-back=every:1` with
0.34.1's stops inside shop purchases: BHZSEBQ0SHYG 284 Backs and UKZK8EKNGQ67 345, clean.

0.34.6, the overlay's keys after the user's walkthrough of 2026-12-15 (`docs/FOCUS.md` section 2.1): a focused button that
greys out or goes away hands the focus to the nearest usable one (it stayed on Next turn at a fight's end, and left and
right did not move it), never while a Back, a seek or a load has everything greyed; up and down follow the rows as drawn
(while playing the speed slider comes before the strip), left and right skip greyed buttons; F8 off and on puts the focus
back where it was. The charm's F8 chiclet has the game's cap height (its copy was laid out as tall as its text, 39 for
64), its width and place as before; `--cairn-ui`'s `layout` fails when the room above and below the text differs from the
game's. `docs/UI-MANUAL-TESTS.md` D3, D5, D11, S16–S21.

0.35.0, the user's walkthrough of 2026-12-15 (U2, U3, U4, U9): **a choice that opens over a screen with options waits at
that screen first** (`Replay/OptionsStop.cs`), and Back stops at a pick inside an event. The tape has no record for the
first wait (a Smith's pick comes before its option, a skipped card reward has no claim, a co-op seat watched that did not
record the tape has its claims after its picks, nobody records opening their own chest), so it is a wait of the overlay's
alone: one decision, one number, two waits (`ReplayController.AtOptions`, then `OptionsOpened`). One rule: whatever
`OpenForWaitAsync` would open itself for the wait has an options stop: a card reward (over the rewards), a Smith's or Cook's
cards (over the rest site), **a shop's card removal** (over the shop: the same case, the pick recorded before its
purchase), a chest. Not the map (a vote still waits with it open), not a choice the game asks for after a Step of its own
(a claim before its pick, an event's option, a purchase, a fight's card), and not a chest with a decision in the room
before its first pick (co-op: the teammate's opened chest is that stop already).
Step or Play opens the choice, the next one makes it. Back mirrors it: from the open choice to its options (a Smith's or
removal's view put away, nothing was started; a card reward closed over the copy its gate took, `room-copy-rewards` with
from and target the same record; a chest closed by a load of the room), then to the decision before; a Back from later
arrives at the open choice (`ReplaySession.TakeLandOpened`), a seek, a turn seek and Step at the options; a seat switch
keeps which of the two it was at. Take over at the options leaves the player the screen as it is. As played shows the
options for half the recorded wait, 1.5 s at most. The unattended check knows none of this (it never waits).
*Back in events:* an event option's decisions are stops as a purchase's are since 0.34.1 (`StepBack.OptionWithStops`): from outside
the option by its copy and the game's replay of it up to the pick (`room-copy-event+game`), else a load. All of them, so a
reward claimed or a Crystal Sphere cell clicked inside an event is one Back each, as it is one Step each. A Back from the
map into an event, a rest site or a shop closes the map (only a Back to rewards did: it stayed open over the event's pick).
As in a purchase, a claim that only opens a pick's cards is passed on the way back. `--cairn-ui` gains `options[:off]`;
`to:` writes the options stops and with `:back` goes back through them. Manual cases: `docs/UI-MANUAL-TESTS.md` O7, P5, P9, P10,
P24–P34, Q5.
The viewer's click at an options stop is refused from the first moment (`IsOwnMove`: elsewhere a click within 1.5 s of a
step still counts as the replay's own).
Proof (envs `cn-opt-a` to `-e` v0.114.0, `cn-opt-115`): `--cairn-ui` `to:end:back` (a Back from and into every pick and
every options stop, the same screens and no divergence after): 0QMW9DE588F4 71 picks and 17 options stops, 7X40QM2N7HKV
52 and 18, BHZSEBQ0SHYG 31 and 7, J342LPTVTCR2 19 and 7, UKZK8EKNGQ67 17 and 2 as player 1, 10 and 5 as player 2,
743C77T9VBXN as player 2 7 and 3 (753HAH1CM4TA stepped through, 114 and 10); `duringplay` 100 presses on three tapes; Take over at the rest site's, the rewards' and
the chest's options. Headless check of the seven `rra20` tapes clean; `--cairn-check-back=every:1` on them 3,422 Backs, clean, no checksum
differing, no Back incomplete. v0.115.0 (the three `v115-r17` tapes): the check, `every:1,rooms:4` (79 Backs) and
`to:end:back` clean; none of those tapes has a decision with an options stop, so the stop itself is not seen there.

0.35.1: **a replay's first load no longer waits for ever on the game's own preload** (`docs/ASSET-LOADER-STALL.md`). The
game loads up to 128 assets at once, and two scenes with C# scripts can deadlock on Godot's loader threads; the main
menu's background preload then never ends and every later one, a replay's `LoadRun` included, queues behind it. Playback
has the loader take scenes, materials and shaders one at a time, as the game does its VFX scenes, and several steps a
frame (`AssetLoadInTurn`, always on).
The "Stall watch" line gains the loader's state (`Replay/AssetLoaderState.cs`).

0.35.2, the user's second look at the overlay (2026-12-15): the focused control's line is the panel's bottom row, above the
details (under the buttons it moved the rows below it), and the speed row (slider, As played, its note) is the details'
first row and only there: Play brings nothing up, and nothing moves as it starts and stops. From the slider as the details
close, the focus goes to Details. `--cairn-ui` gains `rows:keep` and `rows:same` (the panel's rows where they were, the
focused control's line under them); its `speed` and `tempo` need the details open. `docs/UI-MANUAL-TESTS.md` C4, C6, D5,
S19.

0.35.3, the same look: **the window's vsync mode is left alone** during a load or a fast-forward (`SeekSpeed`). It went off
at the start and back on at the end, and each change rebuilds the window's picture: the desktop showed through for a moment
near the end of a loading screen (U12). Times in a window: `docs/REPLAY-SPEED.md` section 8. The focused control's line
shows its text in full, on more lines if need be (it was cut off at the panel's edge); over the open details it keeps the
height of three lines, so they don't move. The texts the overlay shortens end in "…" again (garbled since 0.31.5).

0.35.4, the user's third look: the panel's frame is always as high as its content (`ReplayOverlay.FitFrame`, each frame).
With the keys, F8 twice left the focused control's line drawn over the frame's edge: Godot sizes a control as it is shown
again, the line came back right after, and the content's least height then equalled the one from before the panel was
hidden, so the frame was not sized again. `--cairn-ui`'s `rows:keep`, `rows:same` and the new `rows:inside` fail when a row
is outside the frame.

0.35.5 (U17): **a Back that leaves a rewards screen an option offered no longer waits 3 s and loads.** Playback leaves the
screen through its own proceed button, which the input guard refused once the replay had waited there over 1.5 s (the
grace after a step), or at once at an options stop (0.35.0). Not new: a claimed reward's stop did it too, unseen by the
scripts, which go back at once, and by the headless check, which has no guard. The one call now counts as the replay's own
(`ReplayController.AsOwnMove`), so the player's clicks stay refused while a Back runs. Proof (`cn-opt-a` to `-c`,
v0.114.0): BHZSEBQ0SHYG floor 20, waits of 2 s before each Back: #686 and #693 to their purchases in 26 to 51 ms by
`room-copy-shop` (3.4 to 3.5 s before), `try:reward` refused; Backs after 1.7 s at every stop of every Blitz merchant of
BHZSEBQ0SHYG, UKZK8EKNGQ67 (each seat's) and J342LPTVTCR2, an event's rewards (0QMW9DE588F4 floor 40), a skipped reward,
a co-op seat that did not record: no timeout. `--cairn-check-back=every:1` on those three tapes (838 Backs), and
`every:1,rooms:4` on two v0.115.0 tapes (55), clean. A `--cairn-ui` script that tests a guard or a Back needs `wait:2` first.

0.35.6 (U19, the user's look with a controller): **the panel hides and shows with a controller**, two ways
(`docs/FOCUS.md` section 2.2). The tape charm is in the ring of the top bar's controls (`Ui/CharmNavigation.cs`, a postfix on
`NTopBar.GetAllNavigableElements`, from which the game makes every link): X (W on the keyboard), left to the charm, A, which
acts as it is let go. And the right stick pressed in does what F8 does; under Steam Input the game gets only its own actions,
none on that press, so there it may do nothing (not tried). `--cairn-ui` gains `padmode`, `pad:BUTTON`,
`along:ACTION:NAME` and `barfocus`. `docs/UI-MANUAL-TESTS.md` D3, D7, S22, S23.

0.36.0, the user's walkthrough (U10, U11). **A co-op map move after a load in act 2 no longer waits 8 s.** The game counts
the maps it generates from the run's start or load (`MapSelectionSynchronizer.MapGenerationCount`) and moves the party only
when every vote has exactly its count. The watched player's recorded vote was given the live count, a teammate's was sent
as recorded (2 in act 2, the game at 1 after a load), so the move never came by itself: `ReplayController.OnLiveMap` now does
both, and keeps a vote for a map replaced before the move behind the live one. The watched seat and the floor had no part
in it; only UKZK8EKNGQ67 has a map move in act 2 among the co-op tapes of `rra20`, so it was only seen there.
**At the tape's end the player's first own move takes the run over** without the button, co-op too (`docs/TAKE-OVER.md`
sections 2, 3 and 6): `ReplayController.EndSettled` (the game done with the last step), the guard, `HandOff`. The copy stops
before the source's own RunEnd, and a branch's replay passes over what the game did unrecorded between the source's end and
the first own move (`BranchGaps`, `CloseBranchGapAsync`); an abandoned run's end waits up to 5 s for the state of the move
before it. `--cairn-ui`: `handoff:` works at the tape's end without `takeover`, its new moves `map` and `event`, and
`pause:stop`, `pause:giveup` (that way out alone, then the menu closed).
Proof (v0.114.0 and v0.115.0, envs `cn-end-*`): on 0.35.3 the co-op tapes of `rra20` sought to every floor logged the timeout on
all four UKZK tapes, now none; UKZK, XR89EH8MLT1J and 4G3Q4R4AM4TA whole, watched as each seat, and from floors 8 to 10,
clean; seven single-player tapes and the three v0.115 tapes whole, clean. `docs/TAKE-OVER.md` section 8, `docs/UI-MANUAL-TESTS.md` M5, M9–M11.

0.36.1: **a re-record of a timed tape shows the original run's time, never the replay's** (`docs/DECISION-TIMING.md` section
1 "Two clocks"). Its saves hold the original's `run_time` and its timing keys the replay's pace, so the replay's timer and
Run History differed and "As played" offered the replay's pace as the player's. Now the run timer follows the saves on every
tape (`src/Cairn.Tape/RecordedTime.cs`), the keys between them where both agree, and "As played" is dimmed, its tooltip
saying why, on a recording of a replay: header key 146, or saves and keys that disagree (the old Playback's re-records have
no key 146). Fixed at reading, so no format change and no change in the Recorder or the old world. `Playback.Check clock
--each` writes both clocks at each save; `Cairn.Tape.Check timing-stretch` copies made before this read as re-records.
Proof (v0.114.0, envs `cn-rrt-*`): N01X283TK851 re-recorded by the old Playback and by 0.35.5 with Recorder 1.19.0,
`--cairn-ui` with steps, Play, a Back, a floor seek and the tape's end: the timer ends at 0:11:01 and 0:08:51 as their Run
History pages say (0:00:16 and 0:00:08 on 0.35.5). `docs/UI-MANUAL-TESTS.md` K14.

0.36.2: **a split map vote in co-op goes where the recorded party went, after a seek or a Back by load too.** Players who
vote for different rooms are sent to one of them by an RNG of the host's game alone (`MapSelectionSynchronizer`,
`map_point_selection`), which starts again at a load and is in no save and no counter of a tape. So from a load before such a vote
the pick could be the other room: GF3JAA623YPV from floors 2, 3 and 4 entered a fight at floor 7 for the event
(first seen as the state checksum of that fight's first turn start). `RecordedMapPick` (`Replay/CoopReplay.cs`) has the game
pick from the recorded move's room alone, its RNG read as ever. No format change; which floors went wrong was chance.
A shared event's split vote had the same flaw: 0.37.0. A chest's relic contest is safe: its RNG is the run's, in the save.
Proof (env `cn-gf-a`, v0.114.0): the four GF3JAA623YPV tapes of `rra20` from each of their 10 floors clean (12 of 40 not
before), watched as each seat and with Backs; every other co-op tape there from every floor, and KPFVKNM6DRN8, clean.

0.37.0: **a shared event whose players vote for different options takes the recorded one after a load too**, the event half of
0.36.2 (`EventSynchronizer`, RNG `event_synchronizer`). `RecordedSharedEventPick` (`Replay/CoopReplay.cs`) has the game pick from
the recorded option alone: the host's `SharedEventOptionChosenMessage`, on a joiner's tape always and on a host's from Cairn
Recorder 1.20.0 on, which writes the host's own pick as that same record (an older Playback passes over it). On an older
host's tape with a split vote the game still picks, and the log says so.
Proof (v0.114.0, envs `cn-sv-old` and `cn-sv-new`): 780RCDWGJ94Z, played by the user for this in two windows (host and joiner,
`tapes/shared-votes` in the main checkout; three shared events by the console's `event`, each a split vote; picks 1, 1, 0):
from floors 4 and 6 both tapes parted on 0.36.2 (HP 91 for 73 at floor 7) and are clean now, as each player too. Floors 3, 5
and 7 are the console's rooms, which have no checkpoint of their own: a seek there lands a floor early, before and after.
The same tape showed a gap in the seat choice: a player who leaves a rest site with options unused. Watched as that player the
replay stopped at their `RestSiteSkippedMessage` (their game sends it on leaving, and so does this one: passed over now);
the recording player's own skip is on no record, and the game would have waited for it for ever: it is sent as the room is
left (`CoopView.SkipRecordingPlayersRestAsync`).

0.37.1: **the first three-player run** (9DW7SEPGPVPS, v0.114.0, played by the user in three windows, every player's tape in
`tapes/three-players` of the main checkout; sts2-envs `coop NAME -Players 3`): fights with choices and early ends of the turn, a
shop, a chest with a contested relic, a rest site used, smithed at and skipped, two split shared events. Nothing in the
fights needed a change; three things outside them did, none of them about the number of players:
- **A shop's card removal the recording player opened and closed without a card** has only an empty choice on the tape. Watched as
  another player the purchase that asks was never sent, so each later choice of theirs was one ID off (parted at floor 4's
  exit, then 10 s waits in every fight): `CoopView.OpenRecordingPlayersRemovalAsync`. A Smith closed the same way is the same
  gap, not handled: no tape has one (`docs/SEAT-CHOICE.md` section 6).
- **A teammate's skip of a rest site** waited 10 s for the action under way, which was the one that leaves the room and
  waits for that skip. It is delivered at once.
- **A rest-site option is waited for at its record** (a tape writes it once it is done; `AwaitRestOptionsDoneAsync`): the room
  could be left with a Smith's card not upgraded yet.
Proof (env `cn-three-chk`): each of the three tapes watched as each of the three players clean from the start, and from
floors 2 to 8, 10 and 12 (81 seeks); Backs as players 1 and 3; the two-player and single-player samples as before. Four
players, and v0.115 in the game, are not tested.

0.37.2, the user's look in the real game through Steam (v0.115.0): **Run History has one import area.** The check for the one
already there compared the button's parent (its box) with the screen, so each refill of the list, an import's too, put another
box on top: two Import buttons over each other, the message through them. Its line now grows up and the button stays.
`--cairn-ui` gains `importarea`. The same look: the right stick's press does nothing through Steam (`docs/FOCUS.md` 2.2).

0.38.0 (Recorder 1.21.0): **a Blitz merchant's choice closed without a card replays, and every one of his items has a tape.**
His upgrade, transform, removal and enchantments (Glam too) open a card selection that can be closed. The tape then had an
empty choice and nothing that said what was opened; Playback took it for the normal shop's card removal, which a Blitz shop
has not got. Recorder 1.21.0 writes an Aux `shop_cancelled` naming the entry right after the empty choice (registry 3.5).
`ReplayScript` treats it as it treats a Blitz `shop_purchase`: an input moved in front of its choice, which stays empty, so the
game's own screen opens and is closed; watched as another player, `CoopView` sends the purchase message for it as for a
purchase. A tape from an older Recorder with such a choice still stops there: which item it was is not on it. A normal shop's
closed card removal gets the Aux too, as information: older tapes need the inference (`IsCancelledShopRemoval`,
`OpenRecordingPlayersRemovalAsync`) anyway.
A Back over a won potion slot (the merchant's potions) takes the slot out of the top bar again: the game only ever adds them.
`--cairn-ui` gains `blitztour[:TYPE+TYPE][:SHOPS]` (`Ui/UiCheckShops.cs`: a taken-over Blitz run goes from merchant to
merchant by the console's `room Shop`, buys each entry type the game has once and closes each closable choice once; the
game's AutoSlay handlers answer the screens; with `check -TakeOver 0` the Recorder writes the branch) and `potionslots`.
Proof (v0.114.0, 2026-12-16): a run of that tour off BHZSEBQ0SHYG (14 merchants, all 20 entry types bought, all five closable
ones closed) is clean, 94/94, with a Back at every decision; in the overlay every pick shows its screen, the closed ones too.
Co-op: UKZK8EKNGQ67 with a closed transform put in before the recording player's own (floor 4) stopped at that choice without
the Aux ("the tape has a choice … but the game is not asking for one"; 8 divergences watched as the other player) and goes
through with it; its re-record by Recorder 1.21.0 is clean from both seats, Backs included. Both tapes are in sts2-envs'
`cairn-manifest.json`. Not run on v0.115 (no Blitz tape of it), where both mods build.

0.39.0 (Recorder 1.21.1): **a co-op Mend replays, and four things a scripted co-op run found.** The tapes are made by real
games that a test mod plays (sts2-envs `tools/run-driver`, `sts2env.ps1 drive`), so each player has a recorded tape.
- **Mend** (a rest site's option that heals a teammate) asks with the game's targeting arrow (`NTargetManager`), no card
  selector and no screen; the tape has a choice of type Player. The replay stopped there ("the game is not asking for one").
  `Replay/PlayerTarget.cs` answers it as a hover and a click do, or calls it off; from the overlay the arrow rests on the
  target 0.8 s, with the game's reticle and "Heal Player 2 for â€¦". It waits as a Smith does (0.34.0, 0.35.0): at the options,
  then with the arrow up, aimed at nobody, the option not started. The viewer's click, cancel key or change of input device
  does not end the replay's targeting. Logs name the target by player number, never the net ID; so do a load's counters.
- **Back in a co-op fight where one player acts while another's card waits for its choice**: no fight copy is taken there
  (`AnyAwaitingChoice`). The answer completes a task a copy can't hold, so after a write-back the choice was asked of nobody or
  a teammate's was completed twice.
- **Two players choosing at once**: a teammate's resume waits for the resumes before it. Each resumed action gets the next
  action ID, which the state checksum reads, and they came in the other order.
- **A load after several rooms at one map point** (the console's `room`, `event`, `fight`) goes on from the recorded room number
  (`CheckpointLoad.ApplyRoomNumber`): a co-op message names its room by it, and a teammate's later messages were held for ever.
- **Rewards after the console left a rewards screen**: the screen on top is taken, not the old one under it.
Proof (v0.114.0, 2026-12-16, env `cn-gap-chk`): a two-player run with a Mend by each player and one called off by each, from each
player's own tape, whole and with a Back at every decision (69 and 67), clean; `--cairn-ui` `to:134:back` through the three
Mends; window pictures of the arrow. Watched as the other player it parts where a Mend was called off: that option is on no
record of its own (`docs/SEAT-CHOICE.md` section 6). `docs/UI-MANUAL-TESTS.md` V.

0.39.1 (Recorder 1.21.2): **the first co-op run through all three acts** (two players, Ascension 10, 46 floors, saved and quit at a
rest site, a shop, an event and a reward screen; a scripted recording, sts2-envs `docs/TAPE-COVERAGE.md`) replays from each
player's tape as each player. What it needed, all of it ordinary co-op play that the short tapes did not have:
- **The order of what players queue at once** (`Replay/ResumeOrder.cs`): a resumed action and the watched player's hook actions
  take the next action ID, and the game runs the lowest ID first. A card queued while a teammate's action resolves is on
  the tape where it ran, after the resume, with the lower ID. While the next ID belongs to an action that comes later on the
  tape, the resume or hook is held, then given to the game right after that action is queued.
- **A hook action's resume is counted** as any other: after the first one every later action of a teammate waited 5 s (the run's
  replay took 7 minutes, now 40 s). A resume that never comes is waited for once.
- **A host who votes last on a shared event** sends the vote with the next page's number (the game's own slip; the joiner's game
  logs "This is a bug!" and drops it). On a joiner's tape that vote is taken for the page being voted on
  (`RecordedSharedEventPick.OnLivePage`).
- **A resume from a host who is ahead** reaches the joiner before the action ran there: Recorders before 1.21.2 wrote it first
  and as the joiner's own. Playback sends it with its action (`IsEarlyResume`); 1.21.2 writes it after, with its player.
- **A loaded fight's room entry between two of its first rolls** (a Back or a seek; a Dread run's floor 11) is no divergence: each run
  counter may lie between the fight's set-up and the entry (`StateSnapshot.Between`, 0.50.3); the turn start's checksum follows.
Proof (v0.114.0, 2026-12-16): the host's tape 858 of 858, the joiner's 846 of 846, every one of 586 checksums equal, and each
watched as the other player, and with three Backs at every room's way out; 12 older co-op tapes as before; in single player a
Daily Climb (48 floors) and a tour of the 17 events no tape had, with a Back at every decision (377 and 101), and a Dread run
(45 floors, three resumes) with 136 Backs, clean.

0.40.0 (Recorder 1.22.0): **the tape says what a player opened before the choice it leads to**, and the code that worked it out
is gone ("Openings" below). Gone: the look-ahead that started an input early, the Blitz purchases' reordering, `CardRewardPlan`,
`SelectionAhead`, `OptionsStop`, the claims before their picks, `shop_cancelled`, and most of `CoopView`'s workarounds:
about 1,240 lines out net, 890 of them code.
New for the viewer: which of several card rewards was opened and skipped is known, not guessed; the pick of a relic
bought in a shop shows its cards; a chest opens at its own step; Back from an open Smith or removal to its options makes a
real Back (0.1 to 0.2 s; a view was put away before); Take over at such a pick goes back to the options first, so the room is
the player's, and calling it off leaves the replay there. "As played" shows the options for the recorded time, no longer a share
of the pick's. Two gaps closed: a co-op Smith (Cook, Mend) closed without a pick and watched as another player, and the
card-removal reward, taken and closed. `--cairn-ui` gains `openings` (`Ui/UiCheckOpenings.cs`: a taken-over run opens, closes and
takes a removal reward, a card reward, a Smith and a shop's removal); `to:RECORD` stops at an opening.
A claim of a reward that asked for a pick now waits until the reward is taken, the watched player's too (a room left right after the
pick had the card not in the deck yet).
Proof (2026-12-16, v0.114.0, envs `cn-op-*`): the 91 tapes of route A, re-recorded by Recorder 1.22.0 (`tapes/rra22`), clean from the
start and from floors 19, 30 and 46; every tape of sts2-envs' `cairn-manifest.json` (converted copies, the resume tape among them)
from each seat; the scripted long runs of 0.39.1, converted (three acts in co-op from both seats of both tapes, the Dread run, the
Daily, the events and rest-site tours), clean on the merge; a Back at every decision on LHDBKP9JATAT, 2Q8ER2S6B9XM, 29NTCMDF6R1Q
and J342LPTVTCR2, clean. New tapes: `openings` (v0.114 and v0.115), clean with a Back at every decision; a co-op Smith closed
(UKZK8EKNGQ67), clean from both seats with about 350 Backs each; two players' real game by the run driver (`coop-rest.txt`: each
closes and uses Mend, Smith, Cook, the removal reward, the shop's removal), clean from both seats of both tapes, and with a Back
at every decision in three of the four: on the joiner's own tape a stop between two players'
choices open at once lets the local card resume before the teammate's, which the tape has first (checksum #213; `ResumeOrder`'s
matter, not the openings'). `--cairn-ui` `to:end:back`: LHDBKP9JATAT 58 picks and 48 stops at
the options, BHZSEBQ0SHYG 28 and 35, UKZK8EKNGQ67 17 and 12 as player 1, 10 and 9 as player 2; Take over at a Smith's open cards;
`duringplay` 25 presses. v0.115.0: the three converted tapes and `openings`, Backs included. Not seen in a window:
`docs/UI-MANUAL-TESTS.md` W.

0.40.1: no fight copy between a co-op turn's end and the enemies' turn, while the players' ready signals come in: the game queues the
watched player's own, and a copy written back there lost it (9DW7SEPGPVPS as player 2, three players: 6 false divergences and 10 s waits
with a Back at every decision, none now). A Back there loads.
**Two players' choices open at once, the replay stopped between them**: the watched player's card resumed at once, though the
tape has the teammate's first. A resume is now held while another player's comes before it on the tape (`ResumeOrder`), and goes
right after that one. A held resume is dropped when a fight copy is written back (it took an action ID of the state put back).
Proof (v0.114.0, 2026-12-16): the joiner's tape of `coop-rest` with a Back at every decision (140), which 0.40.0 parted at #213, and
9DW7SEPGPVPS as player 2 (190), clean.

0.40.2 (Recorder 1.22.1): the watched player's resume comes a frame or more after its choice, when the replay can be past its record:
that record is its own, not the next one (0.40.1 held it then, and the teammate's went first: a second recording of `coop-acts`, #1328).

0.40.3: no fight copy while a hook action is made but not started, or held for its place: a copy can't hold it (two spots of `coop-acts`
with a Back at every decision). Known and left: a Back between the players' last clicks of a won co-op run (The Architect's Proceed),
while the victory already plays, leaves the run without its end.

0.40.4: after a card choice outside a fight the game gets two frames before the next step: a relic given by the console enchanted its
card after the next command had left the room (the deck differed at that one exit). **Extra turns, cards and potions at another
player, four players** (2026-12-16, v0.114.0, sts2-envs `docs/TAPE-COVERAGE.md`): Ambergris, The Hanged Man and Pael's Eye, where in
co-op one player has the turn alone, cards and potions aimed at the other by each player, and a four-player run from each of the
four tapes needed no change. With a Back at every decision the extra turns are clean (single player whole; co-op up to a
console-given relic's card choice, which a Back between two console commands can't ask again).

0.40.5, the user's look at a co-op Mend: **the mouse cursor stays while the targeting arrow is up.** The game's arrow follows the
mouse and hides the cursor; the replay took it off the mouse only at the wait for the target, and a teammate's decision in
between (MENDTAPE01 #105) is a stop too. Now it lets go as the replay opens the option (`PlayerTargetStarted`). With keys or a
controller the panel lost the focus to the other player there (`GameFocus.Targeting` is the viewer's own targeting only), and the
viewer's hover no longer lights a player. Mend is the only arrow a replay puts up: a card's or potion's target is in its recorded
action. `--cairn-ui` gains `target`. Proof (v0.114.0, env `cn-mend-cur`, in a window): `to:105,target` failed on 0.40.4 ("mouse mode
Hidden"), clean now at every Mend as both players, after Backs and with keys; a Back at every decision (142 and 140), clean.
`docs/UI-MANUAL-TESTS.md` V.

0.40.6, the user's look: **Run History's page no longer moves off the screen's left** after a run with more floors in an act than
fit in a row (seen with the console's rooms: OPENTAPE1, about 28 in one act; a mod's long act would do it too). The game's own
layout: the page grows to both sides for such a row and shrinks with the left edge where it was, 376 px further left each visit,
on every later page. `RunHistoryTapes.KeepPageLeft` has it grow to the right alone; the row's end was still off the screen until 0.40.7. `--cairn-ui`'s
`page` and `entry` fail when the left edge moved. `docs/UI-MANUAL-TESTS.md` A30.

0.40.7, the user's ask: **an act too long for one row in Run History goes on in further rows** (`RunHistoryTapes.ActReadyPostfix`, a
postfix on `NActHistoryEntry._Ready`): 19 floors a row beside the act's name, as many as the page has room for; an act that fits is
the game's own row, untouched. The glyphs are moved, not made again (the game finds them by `Entries`); the keys go along the floors
in order, and up and down between the rows. Seen in window pictures: OPENTAPE1 (31 floors, two rows), ER0ZY92QYFGU (three acts,
untouched), and nine rows forced in a throwaway build (the page scrolls). `docs/UI-MANUAL-TESTS.md` A30, A31.


0.40.8 (Recorder 1.22.3): no 5 s stop at an event where another player's option asks for cards or offers rewards (co-op, watched as someone else):
the copy for Back waited for an event that only a later record of the tape can settle (`CoopQueues.AnyOtherPlayersChoiceOpen`). Seen at
Neow on `coop-chest` (the host's transform) and `coop-events` (the host's Lost Coffer), where the joiner picks meanwhile: a Back there took
5.7 s, now 0.5 s. Nothing else changes: no copy was made there before either.

0.40.9, from the user's co-op run played by hand (CRUQVJX51EPJ, two players, a called-off Mend and Smith, a Save and Quit at the
rest site that undid them; sts2-envs `opened/played/`): two pauses, no divergence. **A player who leaves two or more rewards behind**
has one skipped RewardClaim for each on the tape, but leaving is one message: watched as another player, each after the first waited
10 s for rewards that had closed (`CoopView.RewardClaimAsync`). The sets already left are held by object, no longer by ID, which a
resume starts at 0 again. **An option opened right after a Back rebuilt the rest site's buttons** was clicked on an old button, gone at
the frame's end; called off, it never enabled the options again, and the next step waited 8 s (`UiDriver.Usable`: no control queued
for deletion). Proof (v0.114.0, env `cn-mend-cur`): both tapes and MENDTAPE01 as each player, whole and with a Back at every decision,
clean with no wait timed out (35 to 38 s before, 3 to 5 s now); 24 co-op and other tapes as players 1 and 2, clean.

0.41.0: **a replay that stood still is not clean.** A wait that times out (`WaitUntilAsync`, 3 s and up) means the replay waited for
something that never came, and then went on: right in every state, and a pause for the viewer. Until now only the log said so (both
pauses of 0.40.9 were in "clean" replays). `WaitWatch.TimedOut` collects them, a check's result is `N-waits` in place of `clean`, its
detail naming the first, and a `--cairn-ui` action fails on one. `mayTimeOut: true` marks a wait whose running out is an answer (a
resume's echo that may not come). The waits of a replay that has ended don't count.
It found one more: **a Blitz merchant left with a card reward's rewards still up** (J342LPTVTCR2 floor 4) waited 15 s for the purchase to
end; the tape's next claim, skipped, says the rewards were left behind (`LeavesRewardsBehindNext`).
Proof (v0.114.0, env `cn-waits`): 87 tapes (the route-A set without other mods, and sts2-envs' manifest) watched as players 1 and 2, no
other wait; 10 of them with a Back at every decision as each, clean. The server runs Back and the panel's scripts now too (sts2-envs
`regression/cairn-panel.json`, `tools/Panel-Check.ps1`).

0.42.0: **the running game decides which console commands of a tape run** (`docs/SAFE-TO-OPEN.md` section 1): a fixed list of the
game's networked commands and the live command's own `IsNetworked`, never the tape's word, for console records, co-op actions and
actions inside network messages (`Core/RunCommands`, `Replay/ConsoleGate`). A mod's command never runs. `Playback.Check hostile`
makes the test tapes.

0.43.0 (Recorder 1.22.4): **a stranger's tape can be opened** (`docs/SAFE-TO-OPEN.md`, phase 0 of `../docs/design/reports-and-sharing.md`).
The reader refuses a tape past the limits of format spec 6.4. Import looks at the whole tape before it copies (`Core/TapeVet`), and a
stored one that can't be read or drawn is set aside (`Core/SetAside`, `data/aside.json`). Every save is checked before the game's
loader sees it (`Core/SaveCheck`, `SaveModels`): the game loops as often as a save's numbers say and unpacks its map drawings without a limit. A load
that fails or takes over 120 s leads back to Run History, which says why. A tape's text is plain wherever it shows (`Core/TapeText`).
Messages, actions and settings reach only mods the tape was recorded with at this version (`Mods/MatchedMods`). The driven-run guards
also keep `replays/latest.mcr`, the player's last fight, which each replayed fight wrote over, and the check leaves the progress
file alone. **New code that reads a tape's text, count or save goes through these.** `--cairn-ui` gains `importrefused:PATH`, `loadfails`
and `nomarkup:TEXT`; the game test is `tools\Hostile-Check.ps1`.

0.43.1: a console command outside a fight waits until the event's option before it is done (3 s at most): the card an event gives was on
its way into the deck when the next `event` counted the floor up, and was noted a floor late (a tour of every event, sts2-envs
`tools/Drive-All.ps1`). The tours (2026-12-16, v0.114.0): every card of the game played (but for the unplayable), every relic, potion,
enchantment, encounter and event, each item once, replay as recorded, with nothing else to change.

0.43.2, the user's look in the real game: **after a Back over a kill the enemy stands where it stood, with its intent** (it was in the
middle of the screen, without one). The game places a fight's enemies once, as the room is made; `NCombatRoom.AddCreature`, which a
write-back calls, places only a creature with a slot and shows no intent. A fight copy now notes each enemy node's place, order, size, hue and
intent (`Back/EnemyNodes`), and a write-back puts them back, on enemies that stayed too (some change their size in a fight). Also: an
enemy the Back undid is taken off the screen (a summon's node stayed drawn), dying nodes and fades go at once, an enemy that
died or came back to life without leaving the fight (an illusion, a segment) gets a new node, and the game's state tracker
follows an enemy that is back. A monster that picks its skin by chance (a rat, a tough egg) may come back in another one.
**The checks compare the enemies on the screen** with the note after every Back by a fight copy: a difference is a `Back screen`
divergence, and fails a `--cairn-ui` action.
Proof (2026-12-16, envs `cn-bkill-*`): the user's tape (v0.115.0) and a scripted run of 13 such fights (sts2-envs
`synthetic-tapes/drive/solo-kills.txt`, v0.114.0: kills in a row and at once, slots, summons, illusions, segments) with a Back at every
decision, clean, the second with three Backs at each too (435); the old write-back fails 47 times there. Nine route-A tapes
(v0.114.0, two-player ones among them) with a Back at every decision, over 3,400 Backs: no enemy wrong, every checksum equal, a fight copy's Back
as fast as before; 9LJM56441HVB has 8 waits of 5 s in its shops (floors 37 and 46), with the old write-back too. Window pictures of
a Back over one kill and over two at once (v0.114.0).

0.43.3, from the first real Steam co-op run (1H9XWQB2V0BH, v0.115.0, a PC that joined a Mac host): **leaving a shop in co-op on v0.115**.
That version adds one message, `ExitingMerchantRoomMessage`, and the move out of a shop waits until every player has sent theirs. A
teammate's was held 10 s for that very move (now delivered at once, `GameBuild.IsLeavingRoom`, as a rest site's skip is); watched as
the teammate, the replay stopped at it (their game sends it itself: passed over); and the recording player's own is on no record, so
it goes out as the watched player leaves (`RecordingPlayersShopExit`). v0.114 has no such message and is unchanged.

0.44.0 (Recorder 1.23.0): **tapes with player stand-ins** (format spec 5.14, capability 14: no Steam ID in a tape; net IDs 1, 2,
3… in the real IDs' order). A replay runs with the stand-ins as net IDs; nothing else in the replay depends on what they are.
Names: in a co-op replay of one's own run the run's `.run` (start time and seed, as Run History matches) gives each stand-in's
real ID, checked seat by seat, and the game's `PlatformUtil` its name (`Replay/PlayerNames.cs`; a stranger's name is asked of
Steam with `SteamFriends.RequestUserInformation`, untested), else "Player N" as before; names are made plain and never
written or logged. Run History: a `.run` page names its players by real IDs and a stand-in tape by stand-ins, so the seat
of a picked icon, the seat watched and the way back from a replay convert between them (`HistoryRun.TapeIdOf`, `PageIdOf`);
a page drawn from a stand-in tape names players "Player N"; co-op runs are joined only when their acts match too (stand-ins
tell two groups of one seed apart less than IDs did). A mod's message the Recorder left out (kind 13 key 9, no payload) is
information. Older tapes with real IDs play as before.

0.44.1: `PlayerNames` no longer caches a missing `.run` (a run finished in the same launch shows real names on its next replay);
`ReplayOverlay` shows `PlayerNames.DisplayName` on the Watch as buttons/tooltips and Attention header; `HistoryRun.SeatForPage`
and `IsSeatFor` match stand-in and pre-1.23.0 seats per seat so mixed co-op runs resolve both; `--cairn-ui` gains `names:A/B/C`
to check display names on Run History and in a replay (game labels and overlay seat tooltips). Proved in `cn-standin-3p`
(v0.115.0, 3 players, out-of-order long joiner IDs, `mp_names.json`, with/without `.run`, mismatched `.run`, mid-replay Watch as,
seek-all 9/9, Back `rooms:3` 3/3) and `cn-standin-mod` (v0.114.0, Downfall `PrismaticConfigMessage`).

0.45.0 (Recorder 1.24.0): **local player name cache** (`src/Cairn.Mods/PlayerNameCache.cs`). `PlayerNames` falls back to
the Recorder's local-only `data/names.json` (read via `ModFiles.SiblingStorage`) when `.run` is absent (in-progress co-op
runs, branched tapes, deleted `.run`s) or offline/unfetched, and `RunHistoryTapes.TapePageName` checks it on tape-only
Run History pages. Strangers' tapes (neither `.run` nor local cache) and mismatched `.run`s still show "Player N".

0.46.0: **"Show tape file" on Run History & Workshop readiness** (`docs/design/reports-and-sharing.md` §4.3, `docs/WORKSHOP-READINESS.md`).
A "Show tape file" button (`CairnShowTapeFile`) sits beside "Import tape…" on taped Run History pages (`Ui/RunHistoryTapes.cs`,
`Ui/PlaybackStorage.LocationOf`): on v0.115+ it calls the game's `ModStorage.ShowFolder()` (`ModFiles.TryShowFolder`) and names
the file; on v0.114 it copies the folder path to the clipboard without logging any OS path; for in-progress runs it notes that
`<file>.tail` belongs with it. `Back/CopyMeasure.cs` replaces `Process.GetCurrentProcess().WorkingSet64` with
`Environment.WorkingSet` (Workshop rule R2). `build.ps1` stamps `<Version>` from `.csproj` into the packaged manifest, and
`t0.ps1` checks manifest version parity and scans mod source for Workshop-disallowed APIs. `--cairn-ui` gains `showfile`.

0.46.2, the user's windowed look at the skins: **a button held down by the mouse looks held, in every skin.** On VHS the press put
the focus box (green, filled) on the key, the same look as a key focused at rest, over its sunk keycap; the Slay the Spire 2
skin had no held look. Now every skinned button (the main row, Floors, Attention, the strip, As played, Skin, Watch as) is
drawn darker and a little smaller while the mouse holds it, with no focus box (`OverlaySkins.HeldLook`, one row per skin,
`ApplyFocus`; VHS keys still sink); keys and a controller keep the focus box, a greyed-out button never changes.
`--cairn-ui` gains `hold:NAME[:picture]` (the mouse held on a button through the game's input: its drawn style, tint, scale
and focus box). `docs/UI-MANUAL-TESTS.md` X.

0.46.3, the user's look at 0.46.2 in a window: the held look was there but too faint to see on a small window (the
pressed keycap a shade darker than the hover look, a 1-3% shrink). It is now about half brightness and 4-10% smaller in both
skins, and `hold:` fails a held look brighter than 60% or shrunk less than 5%. A real mouse held on Back (logged in a window)
sets the same look as the script's press.

0.46.4, the user's ask after 0.46.3 ("I either can't see it or it isn't working"): **a held button looks like a latched one**,
Play while playing. One pushed-in look per skin (`OverlaySkins.PushedLook`) for both: VHS, the sunk keycap, its scale and the
latched key's lit icon (0.46.3's darkening is gone); Slay the Spire 2, dimmed and smaller, which its latched keys (Play while
playing, Details open, Take over armed) now show too (they had no look of their own). `hold:` fails a held look other than the
skin's pushed-in one. Each press and release of a skinned button is logged ("Overlay: CairnStep held down", "let go"), so a
window test can tell a look not seen from a press not read.

0.46.5, **why the user never saw it** (a touchpad pressed and held, the window's log of 0.46.4: "held down", then "let go after
0 ms (button up)"): with the mouse as the input the overlay gives the focus back to the game the frame after a click
(`ReplayOverlay`'s frame, and the key's own deferred release), and a Godot button that loses the focus while pressed ends its
press (`button_up`), so the held look came off at once and the press itself was cancelled (the button fired only through
`UiKit.WatchRelease`'s fallback). The focus is now let go only once no key is held; a `button_up` with the mouse button still down
is no release. My scripts and real-mouse tries never saw it: the UI check holds the focus (`FocusKeeper.ForceFocus`), and those
windows had the keys' focus. `hold:` now runs as a mouse player (mouse mode, the focus not forced): on 0.46.4 it fails
("held is not the skin's pushed-in look … Hover"). The log lines say how long a key was held and why it was let go. `hold:NAME:fire` lets go over the key: Step must move exactly one decision (it does).

0.46.6: the debugging of 0.46.2 to 0.46.5 taken out again: no log line for each press and release of a skinned button (0.46.4's), and `hold:` no longer checks 0.46.3's least darkening and shrink (its check that the held look is the skin's pushed-in look covers them). No change to what the player sees.
0.47.0: a tape that promises a must-understand capability flag this Playback does not know (format spec 5.10: header key 141 flags 1-99 that `Cairn.Tape`'s `TapeCapabilities.Known` lacks) is refused before it starts: Run History's page and chooser, Import (nothing copied) and `--cairn-check` (a `refused` line, even with `--cairn-check-any-build`) say "This tape was made by a newer Cairn Recorder. Update Cairn Playback to watch it.", and the log names the flags (`ModBuildCheck.NewerTape`, `UnknownFlags`). An unknown may-ignore flag (100 up) plays as before, the flags in the replay log's notes. So features added to the format after launch are never replayed wrongly by a launch Playback.

0.49.1: **two kinds of Back that stood still for 5 s, or parted.** *A relic that asks for a card as it is gained*, with no opening
of its own on the tape: a relic claimed from Neow's Bones' rewards (New Leaf, Pomander, Scroll Boxes …), or one from the console. The gate took the
choice for a decision a room copy can hold. On a rewards screen the copy waited 5 s for the claimed reward; in an event or a
shop it was taken, and a Back written back there left the choice asked of nobody (10 s, then stuck). Now such a choice has no copy
and the decision before it counts as what asked for it (`StepBack.AskedByPrevious`): a Back to it starts from that one's copy. A Back
away from a relic's card bundles over a rewards screen loads at once (3 s before), and so does one from rewards a relic offers over a
fight's own (console only; 5 s before). *A teammate's word that they leave a rest site or, on v0.115, a shop*: the
party's move runs until it comes, so a Back there waited out 5 s for the game to settle. Once this game has said that it
leaves and its move waits (`RoomLeaving`), that is as settled as it gets. Proof: every Back below by
`--cairn-check-back=every:1`. The third relic tour (468 decisions, stuck at step 8 before) and the host's `coop-rest` (two waits
before), v0.115.0; a run that takes Neow's Bones and New Leaf (four 5 s waits before; 20 to 90 ms now), in the overlay too
(`to:end:back`); the real Steam co-op tapes FG83NH7JTA66 and 1H9XWQB2V0BH (its shop exit waited before); 9DW7SEPGPVPS as player 1
from each of the three tapes (v0.114.0, rest sites skipped): clean, no checksum differing, but for the wait
0.49.2 takes away.

0.49.2: **a Back inside an event whose other player still has rewards or a choice open** loads at once. The room's copy would have
needed the event idle: the watched player's rewards were skipped and 6 s waited out first (1H9XWQB2V0BH floor 6, a shared event; an
old bug). And another player watched: their own word that they leave a rest site or shop is no decision in a room, so the gate no
longer waits 5 s to copy one. Proof (Backs at every decision, as players 1 and 2, clean): 1H9XWQB2V0BH from both tapes and the
tapes of 0.49.1; new v0.114.0 tapes of these cases, which run on solomon (sts2-envs `solo-bones`, `coop-back`): BONES11 has 5
waits on 0.49.0, BACKTAPE1 4 and 2.

0.49.2: **a card clicked behind one that asks for a choice** (Survivor, then a Strike before the choice opens). The game
queues the second card, gives it an action ID, and cancels it as the choice opens; Survivor's resume takes the next ID. The
tape says so (`action_cancelled`, key 8 the ID), but only an input action moved the replay's counter on (`SkipSpentActionIds`,
kept for tapes without the record), so the resume ran with the cancelled card's ID and every checksum up to the next input
differed (`lastExecutedActionId`, nothing else in the state). Now the counter goes past a cancelled player action's ID before
the game gives any ID out, to a resume or a hook too (`CancelledIds`, `ReplayScript.SkipCancelledIds`); cancelled actions the
game queues by itself (hooks, the ready signal, the host's map move) are left out, as the replay's game cancels its own.
Any player can do this, alone or in co-op, at normal speed: the Recorder was right, old tapes replay clean.
Proof (v0.115.0, 2026-12-18): FOURTAPE01's four tapes as each of the four players, 16 of 16 clean (each differed before);
sts2-envs' `solo-quick` and `coop-quick` (cards clicked behind Survivor and behind the fight's last card), recorded in real
time, clean as each player with a Back at every decision; the old build differs on their first recordings, single player too.
v0.114.0: 16 tapes of `rra22` (four long solo, all co-op of three runs) clean from the start.
The same fast co-op runs found three older bugs: two are 0.49.3 below, the third is a Back that differs after Dualcast
(FOURTAPE01 #41, #296).

0.49.3, two replays that stood still, both with the tape right. **A teammate's choice on the tape before the card that asks for
it**, watched as that teammate: the recording machine was behind (a slower machine or connection), got the choice and only
then ran the card. The replay waited 10 s for a question the game had not asked. As anybody else it was sent early and
the game kept it. Now such a choice goes right behind its action in the script of that view
(`ReplayScript.MoveEarlyChoicesBehindTheirActions`: the player's next `action_resumed` names the action; only in a fight, and only
when no choice of theirs stands between the two). **A save and quit on a rewards screen whose save holds a mod's state**: the
Recorder writes that state (kind 14) between the resume's checkpoint and the room entry the load raises, and the search for
that entry stopped there, so the replay waited 20 s for a room entry of its own. `MarkResumeEchoes` and `ResumeReload` pass
over it now, whatever mod it is from.
Proof (2026-12-18): v0.115.0, `coop-acts` and `coop-four` driven at fast pace (the 6 tapes as each of their players: all 20 clean, 5 were
not before); a Back at every decision as player 3 over the early choice (281) and on the older `coop-four` tape (280): no checksum
differs, two 5 s waits each at the merchant's exit (older, not looked into). v0.114.0: the 16 tapes of `rra22` as each of two
players, clean.

0.49.4: **a Back in a co-op fight, then a teammate evokes an orb** (Dualcast). A fight copy written back rebuilt the orb nodes of
the watched player only; the game finds a teammate's orb by its node too (`NOrbManager.EvokeOrbAnim`), threw, and the card
stopped halfway: the state differed from there (FOURTAPE01 #41, #296, watched as anybody but the Defect). `CombatLoadOrbNodes.Sync`
runs for every player of the run now. Any player's Back could meet it, with a Defect as a teammate. Proof: a Back at every
decision on two four-player tapes as players 1, 2 and 3 (v0.115.0; about 1,690 Backs) and on N5WQALPVD6BR and UKZK8EKNGQ67
(v0.114.0; about 2,020): no checksum differs; only the merchant's exit waits 5 s as before (three of those six runs, two waits each).
A card queued behind Headbutt and its like, found by the same runs, is 0.50.2.

0.50.0: **game v0.111 (Steam's `public` branch) in the same build.** What that game lacks or does its own way is in
`src/CairnPlayback/Game/` and `../src/Cairn.Mods/Game/` (`../src/CLAUDE.md`, "What differs between game versions"; why and how:
`../docs/design/game-versions.md` section 9). What playing it showed, beyond the calls:
- **Act 1 of a run with Neow has no act entry on a v0.111 tape** (the game raises `ActEntered` only for acts that begin on the
  map), so the load's skipped hooks (`ReplayScript.LoadSkipsActEntry`) are told by Neow's room being the run's first: a
  Cursed Run had no curse in its replay.
- **A shop purchase is the buyer's own there.** Others' games hear only what it cost and gave. Watched from another seat, the
  recording player's purchases are sent as those messages, and the watched player's own, which are on the tape as messages,
  are bought (`BuyersMessages`); Lord's Parasol's too, which the game makes itself.
- Found there, true on every version: an option's rewards at a rest site (a Heal with Dream Catcher) all skipped made the
  replay wait 10 s for their screen; a room entry is also compared with the state at combat set-up when the replay's fight
  began first (Tea of Discourtesy).
- **Gone:** the pick round for tapes before v0.114 (`UnrecordedTreasureRound`) and the shop buys by price or entry number, all
  for old formats no `.cairn` tape has.

0.50.1: a co-op joiner's tape that went on after a save and quit has its own clock's start time in the header and the host's, which
names the `.run`, in the index's claims (key 5; Recorder 1.27.1, format spec 4 and 5.6): Run History, the players' names and a
re-record's header key 146 go by the claims' (`ReplayedRun.OriginalStartTime(header, claims)`).

0.50.2: **a card clicked behind one whose choice does not cancel it** (Headbutt, Hologram, Dredge …: `PlayerChoiceOptions.None`; Survivor's
kind cancels them, 0.49.2). The clicked card has the lower action ID, the choosing card's resume the next; the tape has the card after
the resume. Single player gave the resume the card's ID; co-op held the resume for a card that waited for it. Now actions get the IDs the tape gives them:
- A resume passes over the IDs of actions that run after it on the tape: its player's own later ones, and another player's when the tape
  has the resumed action going on before them (`ReplayScript.ResumeId`, `GoesOnAt`: its finish checksum, or what its player's queue ran next).
- An action the replay queues for its step gets its recorded ID, as the game hands it over (`RecordedIdAtEnqueue`, `QueuedId`).
- In co-op a resume still waits for a card that ran before it went on, also one whose ID another resume passed over (`PassedButFirst`).
Any player who clicks on quickly met it, single player too. Proof (2026-12-18, v0.115.0): Headbutt recorded in single player at normal speed, and `coop-acts`' Dredge
(0.49.4 differed on both), clean; sts2-envs' `solo-quick` and `coop-quick`, now with Headbutt alone and by both players at once, clean as each player
with a Back at every decision. v0.114.0: 30 tapes of `rra22`, the co-op ones as both players, clean.
All co-op scripts at fast pace: no difference in an action's order left; what is left is below, and a joiner's run in two tapes (the Recorder's
matter: its start time is each machine's own until the first load; fixed in Recorder 1.27.1).

0.50.3: **a loaded fight's room entry between its monsters' first moves and a combat-start relic** is no divergence. A Dread run with
Delicate Frond (fills the empty potion slots as a combat starts, two NonCombatGeneration draws each; sts2-envs' `solo-dread`, floor 44)
said "NonCombatGeneration counter 9, recorded 7" after a Back by load: the recording raised the room entry before the relic drew, the load
after it. Nothing is drawn twice: the tape itself is at 9, with that one potion more, at the fight's end, and the first turn start's
state checksum (RNG counters, HP and potions in it) is the same. 0.39.1's rule for the run's counters now holds for each player's counters, HP and
potions too (`StateSnapshot.Between`); gold, deck, max HP and relics must still match.
Proof (2026-12-18, envs `cn-dread-114`, `cn-dread-115`): `Drive-All.ps1 -Only solo-dread -Back` on v0.114.0 and v0.115.0, 464 decisions with 489
Backs each, no checksum of 1,620 differing, plain replays clean; 0.50.0 had 2 divergences on the same v0.115.0 tape (the counter, the potion).

0.50.4: **a second vote in a shared event that crosses with the outcome** (a player clicks again as the vote is decided). The game ignores it, as its
page is over. Watched as that player, the replay looked for the option on the page now up: not there, it stopped after 20 s; an option
at the same place would have been clicked. Now such a vote is passed over (`ReplayScript.IsLateVote`, `CoopView.IsLateVote`): its page is
over in the live event, and the tape has an earlier vote of that player on it. A player's only vote always counts, also when the tape has the outcome
first (messages from two machines can cross). Proof (v0.115.0, 2026-12-18): the eight tapes of two fast
`coop-four` and `coop-acts` runs as each of four players, 32 of 32 clean (12 late votes passed over; they stopped there before); a Back at
every decision over one (274): no checksum differs, only the merchant's exit waits as before. v0.114.0: 16 tapes of `rra22` as each of two players and
780RCDWGJ94Z (shared votes, converted), clean.

0.50.5: **rewards a teammate left open as the party leaves the room** (`coop-back`: the host's console `room` with an event's rewards open). Their game
skips them as it leaves (`RewardSetSkippedMessage`), the room change here waited for that word, and the replay waited for the room change before sending
it: 10 s, no difference. Once the rooms are changing it is sent. Proof: four `coop-back` tapes as each player, and 24 other co-op and solo tapes (v0.114.0, v0.115.0) as two players, clean. Left: a Back at that very step still waits 5 s.

0.50.6: **the random crashes of long runs** (0xC0000005, signal 11; `docs/HEADLESS-CRASH.md`, "The second cause"). .NET's finalizer thread
destroyed engine objects while the main thread used them: Spine track entries nobody disposes, temporaries freed in the middle of their call, and a
null written over an object the collector had moved. Finalized Godot wrappers are now released on the main thread between two frames, pinned
(`ReleasedOnMainThread`; the mod's one `unsafe` line, the only one `t0.ps1` lets through), but only while Playback drives a run: the player's own
games keep the game's finalizers, and its faults (the user's choice). Proof under the GC stress probe, with the
fix always on (v0.114.0): 0 crashes in 120 replays of six long tapes, 7 in 120 before, no checksum differing; a Back at every decision on seven tapes
(v0.114.0 and v0.115.0, about 1,500 Backs), clean. Replay-only: 120 of 120 clean too, and clean in a window.
On solomon (Linux) this version still crashed at `RefCounted::unreference`, four times in two runs (0.50.7 goes further). It costs about 4% of a fast-forwarded replay's time.

0.50.7: the release on the main thread (0.50.6) holds through a whole test launch (`--cairn-check`, `--cairn-ui`), its start and main menus too, where Linux still
crashed; a player's launch is unchanged. `t0.ps1` allows exactly the four lines of `ReleasePinned` and refuses `Unsafe.` and `MemoryMarshal.` elsewhere (all three T0s). Proof: the
stress test again, 120 of 120 clean. On solomon (Linux): no crash in its first two full runs, about 1.8 a run before (`docs/HEADLESS-CRASH.md`).

0.50.8: four bugs the scripts for the old tapes' situations found (sts2-envs `docs/OLD-TAPE-COVERAGE.md`).
**A co-op run continued on a rewards screen, where a teammate acted first.** The players' machines load side by side, so a teammate's reward or a mod's
message can be on the tape before this machine's `room-enter`, the reload's echo. The search for that echo stopped there, and the replay waited 20 s for a
room entry of its own. `MarkResumeEchoes` passes over other players' records up to the room entry now, and `ResumeReload` looks on to the same echoes.
**A teammate's hook action behind Headbutt's open choice**, with a card clicked behind Headbutt already: on the tape the card is 21, the hook action 22, the
resume 23. The replay queues the card only at its step, so it held the hook action for it and the resume took 22. Such a hook action now gets its
recorded ID as the game queues it (`ReplayScript.HookActionId`) and is not held; where the tape does not explain every ID between, it keeps the game's.
(A take-over's branch differed behind Headbutt for another reason, in the Recorder: 1.27.2.)
**A Back to a first run's starting map** (no Neow: floor 0 is the map). A checkpoint at a run's start (point 0) holds the game's empty placeholder map, as it
is saved before the act's map is made; a load leaves it out, so the game makes the map from the seed (`CheckpointLoad.DropPlaceholderMap`).
**No 3 s wait in an event where only other players' options are still open**, watched as another player than the one who recorded: the game keeps all players'
option tasks in one list, so a teammate's counted as the watched player's (`RoomScreens.OnlyOthersOptionsWait`).
Proof (2026-12-18, v0.114.0 and v0.115.0): each bug's own tapes, as the players it concerned, clean; a mod's message released before the run (net message
key 8) replayed for the first time, clean. A take-over right behind Headbutt
whose source tape still has cards queued there differed at Headbutt's checksum: Recorder 1.27.3 (`docs/TAKE-OVER.md` section 3).

0.50.9: **two players with a card's choice open at once go on in the order the tape shows they finished in** (Survivor by both, `coop-quick` on v0.111.1). The
host decides whose card goes on first, and its word can reach a joiner before the host's card has run there; the joiner's tape then has that resume behind
the card (Recorder 1.21.2), after the joiner's own, though it was the first. The replay let the joiner's go first: one checksum differed
(`lastExecutedActionId` 48 for 49, the joiner's hand), and all after it matched. The lower ID runs first, so the finishes' checksums tell the order: a resume now waits for
another player's whose action finished before its own (`ReplayScript.FinishedAt`, `ResumeOrder.FinishedFirst`); where the tape has no such finish, the records' order holds as before.
Proof (2026-12-18): QUICKTAPE2 1797647211's joiner tape as each player, clean (it differed every time, before 0.50.8 too); ten other co-op tapes of `coop-quick`,
`coop-turns` and `coop-acts` (v0.111.1 and v0.115.0) as each player, clean.

0.50.10: four faults of the round by hand (`docs/UI-MANUAL-TESTS.md` section Y).
**A Back left the player's character at the wrong size or place** (Shrinker Beetle, The Insatiable): `EnemyNodes` noted enemies only. It notes the players
too now and puts their place and scale back, their pets moved along; the Back check compares them.
**A jump into the middle of The Insatiable's fight left the player off the screen**: the fast-forward's screen shake had moved the scene when the game stored where
the player stands. No shake while `FastSwitches.On` (`NoScreenShakeWhileSeeking`).
**The floor strip opened at the last floors**, not at the one replayed: it scrolls once it is laid out (`FloorStrip.ShowOnceLaidOut`).
**5 s waits in co-op** for a potion a player clicked with a full belt, watched as the other player: the potion stays on offer, so nothing is waited for (`CoopView`).
Proof (2026-12-18): pictures of the first three; `--cairn-check-back=every:1` on eleven tapes (v0.111.1, v0.114.0, v0.115.0; one of them as both players), 7,125 Backs, and 279 seeks.
All clean but two older faults, the same on 0.50.9, fixed in 0.50.12.

0.50.11, the user's ask: **no Skin button in the overlay.** The look (VHS, Slay the Spire 2) is chosen on the game's Mods screen only (`Ui/ModsScreenSettings.cs`);
`overlay_skin` in `config.json` and the default, VHS, are as before. The choice there ignored the game's confirm (a controller, the keyboard) and took only the
mouse: it is wired as the overlay's buttons now (`UiKit.Wire`). `--cairn-ui`'s panel state names the look as drawn (`expect:look+VHS`, `expect:look+Slay+the+Spire+2`);
a script changes it with `mods:CairnPlayback,focus:CairnSkinSts2,press,menu` (or `CairnSkinVhs`) from the main menu, and sets VHS again at its end, as it is saved.
Proof (2026-12-19, envs `cn-noskin-114`, `cn-noskin-111`): the Details open in both looks and the Mods screen seen in a window's pictures; with the keys, down from the
slider to As played and no further, up again, and Details as it closes; panel scripts `held-buttons`, `mend-keys`, `hand-coop` (v0.114.0), `held-buttons`, `overlay-solo` (v0.111.1) clean.

0.50.12: the two faults 0.50.10's checks left (`docs/UI-MANUAL-TESTS.md`, end of section Y).
**A Back on a co-op rewards screen lost what a teammate had claimed early** (11 gold, ZA1D8XB8TS64 floor 18). A teammate whose game is ahead claims
before this game has saved the fight's end; the game holds their message until it offers the rewards, so the save has neither the reward nor the message. A
replay from that checkpoint (point 2: a Back, or the overlay's seek to End) left out everything before it. Now a teammate's reward messages, and their picks
after the first, that came between the fight's start and that save are done again after the load (`ReplayScript.RewardInputsAheadOf`).
**A seek or a Back's load into a fight whose first turn start had a console command typed in it** (188…8728 floors 14 and 15): the hold for it
(`TurnStartConsole`) was armed at the replay's first step, when the load had run that turn start already. `TurnStartConsole.Arm` runs before the room loads
now (`ReplayController.AfterSetUp`), and the room entry's check does not wait 30 s for a turn start that is held. A Back from such a fight and into its
rewards differed too: the held turn start took its checksum as the replay stopped, and the fight's end was saved before that turn start went on, so its load
waits for no such checksum and takes the last fight's leftovers from the next checkpoint (`Seek.LeftoversAfterFightEnd`, a player's phase not 0).
Proof (2026-12-19): the tape of each as it failed before, clean: ZA1D8XB8TS64's host with a Back at every decision (571 decisions, 578 Backs), 188…8728 from all 20 floors and with a Back
at every decision (127). `every:1` clean too on ZA1D8XB8TS64's joiner, both FIRSTCOOP1 tapes (v0.115.0), BACKTAPE1's host, CRUQVJX51EPJ's joiner and 9DW7SEPGPVPS
(v0.114.0). Of all co-op tapes here only ZA1D8XB8TS64's host has such an early claim. COOPACTS01's joiner waits for its won run's end as on 0.50.10 (0.40.3). A Back at the teammate's
skip message (#1490) as the party leaves for the next act differed once on COOPACTS01's host: fixed in 0.50.13.

0.50.13: **a Back or a jump while the party is on its way to the next act.** The game's act change is a task nobody waits for (`ActChangeSynchronizer`), and it reads the run
anew from `RunManager` after each of its waits (the fade, the act's assets). A Back's load tore the run down in between, and the old act change went on in the run just loaded: that
run entered the next act's map with the save's gold and decks, and the replay took its room and act entry for its own. An input waits for the act's entry (`ActEntry`), but
the Back gate comes before that wait. Every load in place now lets an act change (20 s at most) and a room move (5 s) end first (`StepBack.MovesOverAsync`), and so does
the check before the main menu; the way to the last act's closing event is tracked too. Not waited for: a move held for a teammate's message the stopped replay won't deliver.
Proof (2026-12-19), with a throwaway delay of 2.5 s on the act's assets: 0.50.12 differed at once with `--cairn-check-back=1490:1`, the same 8 values as the one time it was seen, the act change
logged as going on in another run; 0.50.13 is clean. From the overlay under that delay, a floor jump at #1490 landed on the next act's map in 0.50.12, on the rewards now. `every:1`: that tape with
act and room loads slowed (885 Backs), and at normal speed COOPACTS01's host, BACKTAPE1's, BLITZTAPE2's and FOURTAPE01's hosts, CRUQVJX51EPJ's joiner, THREETAPE1's joiner2 (v0.114.0), MENDTAPE01's and UNDOTAPE1's
hosts (v0.111.1), ZA1D8XB8TS64's host (v0.115.0), clean; COOPACTS01's joiner but for its won run's end, as before (0.40.3). A jump during a room move was not caught in the act: covered by the same wait, not proven.
In a v0.111.1 shop, open there: fixed in 0.50.16.

0.50.14: **what a fight leaves on the screen goes back with a Back.** Found by the user while recording the Workshop video: a jump from turn 3 back to turn 2 left Vantom's tail as on turn 3,
and the Regent's forged sword stayed beside them (and a second one came as it was forged again). The game changes such things as moves and cards are played and never looks back. The fight
copy notes them with each creature's node (`EnemyNodes`), puts them back, and `Differences` compares them, so `--cairn-check-back` fails on them: the standing animations, the animator's own and
those on the tracks above it (`CreaturePose`; a state nothing leads back to, as the Slumbering Beetle's sleep, is kept itself); forged swords (`ForgedBlades`); pets, with Osty's size and place by its
health and a fallen player's or pet's getting up (`EnemyNodes.Grow`, `Wake`); the Fool's arrow row and the arrows stuck in an enemy (`FoolArrows`, not in the v0.111 game); the exhaust pile and the star counter, which come
up with their first card and star (`CombatScreen.Show`). Two new facts in `GameHas`: `Fool`, `OstyPlacing`.
Proof (2026-12-19): `every:1`, clean: 4D01K392AJNX (v0.111.1, 374 Backs), 0VSKKWZQY9D2 (Fool), 9LJM56441HVB and U8212Q653QEF (Necrobinder; v0.114.0, 2,188 Backs), ZA1D8XB8TS64's host (v0.115.0, 578). With the putting back
switched off the same check found 12 faults on the first (Vantom, swords, the Fuzzy Wurm Crawler's puffed stand), and with that of Osty and the arrows off 34, 74 and 39 on the next three.
Left for a session of its own: the sleeping Zzz, Thieving Hopper's stolen card, Test Subject's colour, and a survey for more.

0.50.15: two co-op faults the user saw while recording the Workshop video, both older (the same on 0.50.10). **The energy counter stayed at 0/3** at a fight's turn 1 after a load in a replay (Watch as, a
floor jump): the game tells the screen of a change a frame later through the run's node and drops that when the node just left the tree, and nothing changes while the replay waits. The wait asks for a
dropped update again (`CombatScreen.RepeatLostUpdate`), and `--cairn-ui` fails after any action that leaves the counter wrong (`WrongEnergy`). **Turn 3 from the strip was turn 2** watching as player 1: a teammate's
hook action at their turn's start (Tools of the Trade), written before the player's turn start, counted as a turn (`FightTurns`). Also the Take over tooltip is three lines, not one as wide as the screen.
Proof (2026-12-19): ZA1D8XB8TS64 floor 16 on v0.115.0 in a window: turn 1, Watch as both ways, turn 3, Next and Previous turn, 3/3 and the right turn each time; two self-tests for the turns.

0.50.16: **a Back over another player's purchase in a v0.111 shop.** The purchase is their message with the bought card in it, and the game puts that very card into their deck.
The replay decodes a message once and handed the same one over again after a Back (one is enough): "Card SIC_EM already has an owner", and it stopped. A message handed over before is decoded
anew now, a mod's too (`ReplayController.MessageToSend`). Two resets of the fifth review (`../docs/design/game-versions-review-5.md` 2.1) are done another way, as a Back can land in the middle of a
purchase: which of two like items the watched player bought is told by the price on the tape (`ReplayScript.PaymentFor`), not by a remembered one that a Back clears; and what Lord's Parasol
bought ahead of the tape goes back with the copy instead of being emptied.
**A jump or a Back's load to the floor after a shop that Lord's Parasol emptied** gave its owner the gold of the run's first room (99 for 1609, COOPACTS01 1797662526 floor 38): the gold put right at the next room entry
(`GoldAfterParasol`) was looked up from the tape's first step while the checkpoint loaded (`ReplayScript.NextRoomEntry`). Hidden until now, as that tape stopped at the purchase.
**Tests for this and for 0.50.13**, which had needed a throwaway build: `--cairn-check-slow-loads=MS` (`SlowLoads`, a test launch only) makes an act's or a room's assets load that much later during a
replay, so what a Back or a jump does while the party is on its way happens every time. In sts2-envs: `scripted-coop-acts-host-back-act-change` and `scripted-coop-acts-v0111-back-shop`
(`regression/cairn-manifest.json`), `act-change-jump` and `act-change-during-play` (`cairn-panel.json`); all but the shop's run on solomon. The self-test has the prices.
Proof (2026-12-19): COOPACTS01 1797662526's host (v0.111.1), which stopped at #565 and #1675, with a Back at every decision: as its own player (859 Backs) only the won run's end is waited for (0.40.3), as
player 2 from floor 36 (852) only the gold line v0.111 is known for (`../docs/design/game-versions.md` section 9). `every:1` clean on BACKTAPE1's and BLITZTAPE2's hosts, CRUQVJX51EPJ's joiner and THREETAPE1's joiner2
(v0.114.0). With 0.50.13's wait switched off the three act-change tests fail (gold 612 for 687 at #1492; the map for the rewards screen); with it they are clean. A room move under way at a stop was never met: the
replay waits for it before the next decision. Seen and left: a jump to a fight's start made while a card choice is open in it takes 13 s for 3 (the loaded room counts as ready 10 s late), no difference.

0.50.17: **the fight's screen after a load, the rest of 0.50.15's fault.** A part of the screen of a run that is gone can stay on the game's list of those told of a change (v0.114.0: the Fool's arrows and
melodies, `NFoolCombatUi`). It throws as it is told, and every part listed after it, the energy counter too, was told of nothing more in that fight and the next. When an update threw, `CombatScreen.RepeatLostUpdate`
takes freed parts off the list and asks again; it is looked for each frame of a replay from the overlay (`ReplaySession.WatchFrame`), so also at the tape's end. Found by 0.50.15's own check in the panel script
`hand-coop-back`. Proof (2026-12-19, v0.114.0): that script clean, its `ObjectDisposedException`s down from 69 to the first.

0.50.18, the user's ask: **the VHS skin's VFD glass panel shows the active fight's current and total turns** (`Ui/OverlaySkins.cs`, `Ui/ReplayOverlay.cs`): `T 01/02` in classic VFD cyan beside the green decision counter (`VhsBezel`, `VfdRenderer`, widened from `196×28` to `276×28` within the 470 px panel), and completely empty when not in an active fight (`ReplaySession.CurrentTurn`). `ReplayOverlay.Describe` reports `vfd turn X/Y` or `vfd turn empty` in VHS mode. Proof (2026-12-19, v0.114.0, env `cn-vhs-turns`): windowed `--cairn-ui` screenshots of Neow (empty), floor 2 turn 1 (`T 01/02`), turn 2 (`T 02/02`) and floor 2 rewards (empty), plus `held-buttons` and `during-play` panel checks clean.

0.52.0 (Recorder 1.28.0): **the interface in Simplified Chinese**, machine-translated, when the game is in it (`../src/CLAUDE.md`, "Texts"; `../docs/research/LOCALIZATION.md`). Every text a
player reads is a key in `Texts/eng.json` and `Texts/zhs.json`; a notice or a reason is a `UiText`, shown in the player's language and logged in English. The panels take the game's own Chinese font.
Settings on the Mods screen: that the translation is a machine's, and "Keep this mod in English" (`keep_english`). English stays as it was, but for a refused move the guard knows no word for (it named a game class)
and the Run History chooser's Close tooltip (it named a node). New `--cairn-ui` actions (`Ui/UiCheckLanguage.cs`): `language:CODE` (the switch from the main menu), `fits` (Cairn's texts on the screen: no character their font lacks,
nothing off the screen or narrower than its text), `tooltip:NAME` and `loading`. Test copies are in English (`"language": "eng"` in sts2-envs' seed); `expect:` reads the state line, whose own words are English in any language.
Proof (2026-12-19, envs `cn-zh-111`, `cn-zh-114`, `cn-zh-115`): in Chinese, both looks, 1920x1080 and 960x600, a switch each way in one launch, Take over, refusals, co-op from both seats, the pause menu and both settings panels, clean;
panel scripts `held-buttons` and (but for its end) `hand-coop` clean in English, the second in Chinese too; the same script on 0.50.17 and this build in English: the same state line by line, and no pixel of Cairn's panels differs in eight pictures.

0.53.0: **everything that lasts of a fight's look goes back with a Back, by one mechanism, or the Back loads** (the user's choice of 2026-12-19, over a rule per monster). `Back/LastingLook.cs` notes with
each fight copy every node of the creatures and the background (shown, colours, places and sizes the game's code sets, particles, what each animation comes to rest in, the simple values its script keeps),
the nodes the game added, where a creature can be pointed at, the order of power icons and hand cards, the monsters' listeners on their creature, looping sounds and the music's settings
(`SoundNotes`, noted as the game sends them). A Back puts each back, takes off what was added since and makes again what is gone. It names no monster. `Make` knows three things to make: a card on a
creature, the sleeping Zzz, an effect that puts itself on its creature (the forms). **What cannot be put back, or differs right after, makes the Back load** (path `load-screen`, the reason in the log): the game then draws it
itself. So content nobody has looked at costs time, not a wrong picture; a new line in `Make` only makes it faster. A note taken in the middle of a move takes what animations switch from the nearest
copy where that creature was at rest (`Settle`), and a Back ends moves still playing (`EndMoves`). An arrow stuck in an enemy is left to `FoolArrows`.
Fixed by it: the Zzz of Lagavulin Matriarch and Slumbering Beetle, Thieving Hopper's stolen card and its hover sound, Test Subject's colour, click area and music across its phases, Kaiser Crab's arms and the player turned
round, the Ceremonial Beast's background, Sewer Clam's coral, Waterfall Giant's steam, the five forms, boss music. Found by the check and fixed beside it (`RewardScreen.RefreshTopBar`): a potion back in its slot was drawn far from it, a relic's
counter kept its later number, a relic won, undone and won again stood twice in the bar; in co-op, back to where the player had ended their turn and a teammate still played, the hand and the end turn button looked as if they had not (`CombatScreen`); on v0.111 a fallen enemy that stays in the fight had a health bar again.
**`--cairn-check-scene`** (with `--cairn-check-back`; `SceneLook`, `SceneCheck`): the whole fight scene and the relic and potion bars, every node, noted at each decision at rest and compared after a Back there; a
difference is a `Back scene` divergence, the rows in `checks/scene-TIME.tsv`. Run it over scripts that play every encounter for several turns after each game update. `=now` only reports, from one look at once.
`--cairn-check-makes-nothing` (a test launch only): `Make` makes nothing, so such Backs load.
Not covered: a size that still grows by itself as the copy is taken (the clam's, when a fast-forward passes its turn) is put back as it was then; shader settings other than a power icon's pulse.
Proof (2026-12-19), a Back at every decision. With `--cairn-check-scene`: scripts of some 30 fights (sts2-envs `synthetic-tapes/drive/solo-looks-*.txt`) on v0.115.0, v0.114.0 and v0.111.1, 4D01K392AJNX (v0.111.1), 29NTCMDF6R1Q and 9LJM56441HVB (v0.114.0)
and ZA1D8XB8TS64's host (v0.115.0, co-op): no Back by a fight copy (about 2,000) differs; the comparison alone, on 0.50.14, found 153 of 1,444 wrong. The same without it, so with copies taken in the middle of moves: clean. None of them had to load; with
`--cairn-check-makes-nothing` 21 did, clean. A Back by a fight copy takes about 3 to 4 ms more (median 24.4 to 28.6 and 25.0 to 27.8 ms). Where the game itself plays to the target (a load, or on from an earlier copy) small
things can still differ, as it plays fast (the clam one size smaller, an owl flying or not): the check only reports those. All 14 panel scripts clean. Seen, not from this (0.50.17 too): on v0.111.1 two of the scripts, with Backs, enter the
room after their second boss with another count of the Rewards RNG.

0.53.1, the user's look at 0.50.18's turn counter in a window: **the VHS display reads as one real display.** The turn counter is the decision counter's green, not cyan; outside a fight its `T 88/88` stays, unlit, as the digits' unlit
segments do (`vfd turn empty` in the panel state still means that). Play and pause lie partly over each other at fixed places, the one that is not on unlit (a stuck replay's `!` over both). From 100 turns on the counter has three narrower digits a
side; it stops at 999. Proof (2026-12-19, v0.115.0, env `cn-vhs-look`): pictures of a window in a fight, on its rewards, paused, playing, stuck, and at 102/103 (a throwaway build that adds 100), approved by the user.

0.53.2: **a Step soon after a seek no longer cuts a card's transform short.** 0.20.3's pass for frozen card shines (`Replay/LeftoverCardVfx`), run when a fast-forward ends and 1.5 s later, took a shine whose overlay shows and whose
tween is over for a frozen one, but a live shine is the same for a moment before its card's update. Freed there, it cancels the game's wait, and the rest of the transform, of what asked for it and of the turn's start never
runs (4D01K392AJNX, floor 17, turn 11, v0.111.1: a Step 1.1 s after the seek; Pillar of Creation's 5 block missing and the turn's phase left at Start, so #1174's checksum was never made and #1176's and later ones differed; with both put right, #1176's is the
recorded one). The recording was right. Now a shine is left alone while the game waits for it (`ShineWait`: the task of `PlayUntilCardUpdate`). Check: the `--cairn-ui` action `shines` runs the pass at every frame, so the fault does not
depend on timing (`tapes\hand-v0111-2026-12-18\3-final`, `open,pick:4D01K392AJNX,start:17:Turn11,wait:1,shines,step,wait:2,step,wait:2,expect:divergences+0`; sts2-envs `cairn-panel-v0111.json`, `step-after-seek`). Note that a replay reports only its
first differing checksum as a divergence; "1 divergence" does not mean that the later ones match (the log's count does).

0.53.3: **the tape glyph is the author's own drawing** (the charm, Run History, the loading screens; `TapeArt`, `UiKit`'s `TapeFrame` and
`Reel`), in place of the one drawn with Claude: a frame with rounded corners, thicker than 0.21.3's, and bigger reels nearer the middle with
three teeth each (six before, 0.21.2). Drawn in Inkscape at 2.5 times the charm's size (a 154 x 94 tape); the code takes its measurements.

0.53.4, the user's ask: **the loading screens' reels start at the same angle** and turn together, as the charm's press turns them (`LoadingScreen.Tape`; each from a random angle since 0.18.9).

0.53.5, the user's ask: **Play keeps its ▶ while playing**, in both looks. The key pushed in (VHS) or dimmed (Slay the Spire 2) is the state, as a tape deck's latched Play key; the pause icon it showed while playing said the opposite. Pressed again it pops up and pauses; its tooltip and accessible name still say Pause while playing (`ReplayOverlay`).

0.53.6, the user's ask: **Take over keeps its own icon while armed** (it showed ▶ then), for the same reason: the key pushed in is the state. Pressed again it calls the hand-off off; its tooltip and accessible name still say Resume while armed.

0.54.0, the user's ask: **shortcut mode** (`docs/SHORTCUTS.md`; off by default, on the Mods screen and in Details): Left and Right a step back and on, Up and Down a turn on and back, Space plays or pauses, with the overlay
shown or hidden, while the mouse is the input; on a controller the right stick and the left stick's press. The game gets none of them (`Ui/ReplayShortcuts.cs`, a prefix on `NControllerManager._Input`; each is a press of the overlay's button,
`ReplayOverlay.Press`). With "Never show the overlay" they are the only controls: no panel, charm or loading tape, one fading line at the end, on a problem or a refused move (`Ui/ReplayLine.cs`), and Show overlay in the pause menu.
New `--cairn-ui` actions (`Ui/UiCheckShortcuts.cs`): `shortcut:INPUT[+INPUT…]:taken|passed[:hold][:typing]`, `inputorder`, `pausepress:NAME`; under never show, `step` and `to:` press Step as the shortcut does.
Proof (2026-12-22, envs `cn-short-111`, `-114`, `-115`): sts2-envs' panel scripts `shortcuts`, `never-shown` and `shortcut-edges` clean on v0.111.1, v0.114.0 and v0.115.0; pictures of a window in English and Chinese, both looks. Not tried: a person's keys, a real controller, Steam Input (`docs/UI-MANUAL-TESTS.md` AB).

0.55.0, the user's ask: **Open from link…** beside Import in Run History (`../docs/design/tape-downloads.md`): the player pastes an https link, Playback downloads the tape and treats it as an imported one. `Core/TapeLink` (which links and
addresses, the file's name), `Core/TapeDownload` (**the mod's only network code**; T0 refuses it anywhere else), `Ui/LinkBox`. T0: `LinkTest` against made-up answers; `Playback.Check fetch URL` tries a real link.
New `--cairn-ui` actions, which need the internet: `link:URL`, `linkrefused:URL`, `linkcancel:URL`. Proof (2026-12-24, envs `cn-link-111`, `-114`, `-115`): clean on v0.111.1, v0.114.0 and v0.115.0; pictures of a window in English and Chinese. Not tried: a person's keys, a real controller, a full run's tape from a link (`docs/UI-MANUAL-TESTS.md` AC).

0.55.1, from a review before the release: a redirect to a bare `/path` works off Windows (.NET takes it for a file there: `TapeLink.Next`); a download's added name is itself checked before it is used; a download never carries trace headers
of the process; a shortcut whose let-go never came (the window left with the key down) no longer takes the let-go of the next press, which was the game's.

0.56.0, the user's ask after the hand test: **the shortcuts are always on in a replay** (`docs/SHORTCUTS.md`; 0.54.0 had them as a mode, off by default), until Take over's first own move or the replay's end. Gone: the "Shortcut mode" setting and
button, `shortcut_mode` in `config.json`. "Never show the overlay" stands alone on the Mods screen. The tooltips of Back, Step, Play and the turn buttons, and the focused control's line, end with their shortcuts in parentheses
(`ReplayShortcuts.Tip`): key and stick with the mouse, the stick alone with a controller, none in keyboard-only mode, where the arrows move the focus.
Proof (2026-12-24, envs `cn-rel-111`, `-114`, `-115`): panel scripts `shortcuts`, `never-shown`, `shortcut-edges` clean on v0.111.1, v0.114.0 and v0.115.0, and `overlay-solo` (v0.111.1), `held-buttons`, `mend-keys`, `take-over`, `chinese`, `shortcut-chinese` (v0.114.0).

0.57.0, the user's ask: **with "Never show the overlay" on, F8 (and a controller's right stick pressed in) shows the overlay all the same**, the tape charm with it; dismissed again by its key or the charm, both go
(`ReplayOverlay.TogglePanel`, `TakeCharmOut`; before, the key did nothing there and only the pause menu brought it back). Each replay starts without them.
Proof (2026-12-24, envs `cn-rel-111`, `-114`, `-115`): panel scripts `never-shown` (F8, the charm and the keys there) and `shortcuts` clean on v0.111.1, v0.114.0 and v0.115.0; `overlay-solo` (v0.111.1), `held-buttons`, `shortcut-chinese` (v0.114.0) clean. Not tried there: the right stick's press.

0.57.1, two of the user's from the hand test. **A controller did nothing in Open from link and in Import, and the mouse's cursor stayed hidden** (only Escape on the keyboard closed the box; Import since it exists): a box of ours is a Godot window of its own, all
input goes to it, and the game turns a controller's buttons into its actions, and sees that the mouse is used again, in its own window alone. `Ui/BoxInput.cs` hands the box's input to the game's own turning (bindings and Steam Input's actions included) and tells the
game of the mouse. **A new window of ours needs `BoxInput.Follow`.** The old checks pushed the game's actions (`nav:`), not a controller's buttons, so they passed; the new `--cairn-ui` action `boxpad` (`Ui/UiCheckBoxes.cs`) presses the buttons. And the setting "Never show the
overlay" is called **"Start with the overlay hidden"** (`never_show_overlay` in `config.json` as before).
Proof (2026-12-24, envs `cn-rel-111`, `-114`, `-115`): `boxpad` (panel script `boxes`) fails without `BoxInput` ("A on Paste put nothing in the field") and is clean on v0.111.1, v0.114.0 and v0.115.0. Two real Discord attachment links opened in the user's window (v0.115.0). Not tried: Steam Input, Import's file list with a controller.

0.58.0, two of the user's from the hand test. **A tape downloaded from a link is kept in `data/shared/DATE/`** (`TapeLink.FolderOf`), no longer among the imports; those downloaded before stay in `tapes/`. A file name is taken across `tapes/` and every day's folder
(`PlaybackStorage.Keep`), since the working copies share one folder: the same tape again is the file already there. The name may fill the storage's 72 characters, so no `.tail` name fits beside it (`TapeFiles.ReadTail`). **And no replay starts during a run** (`RunHistoryTapes.InRun`,
and `ReplaySession.Start` refuses): Run History opened from the pause menu shows its pages, the charm dimmed, the reason in its tooltip, on the status line and in the floor's box; before, a click there started the replay over the live run. New `--cairn-ui` actions: `liverun:TAPE`
(`Ui/UiCheckLiveRun.cs`), `linkagain:URL`, `keep:TEXT` (a listed tape kept as if downloaded, then to be replayed).
Proof (2026-12-24, envs `cn-rel-111`, `-114`, `-115`): panel scripts `live-run` and `kept-download` clean on v0.111.1, v0.114.0 and v0.115.0, `link` with the internet on v0.115.0. Not tried: a person in a run of their own (`docs/UI-MANUAL-TESTS.md` AD).

0.59.0 (Recorder 1.29.0): **the name a player typed for their tapes is shown** (format spec 5.16, `../docs/design/player-name.md`), as a claim ("the name they typed"): a line under the run's quote in Run History, one in the overlay, each naming
who played on after a take-over. `Core/PlayedBy.cs` makes the sentences (game-free, self-tested), `Cairn.Tape.PlayedParts` reads who played which part. In co-op the seats take the typed name where neither the `.run` nor the Recorder's cache has one
(`PlayerNames.Typed`), with the player's number beside it when two could be mixed up. A tape without a name looks as before. New `--cairn-ui` actions (`Ui/UiCheckTyping.cs`): `typein:NODE:TEXT[:cancel]` (a text box on a screen, typed in as a player does) and `labelled:NODE:TEXT`.

0.60.0: **the runs of the player's other computers are listed** when Cairn Sync brought them (`PlaybackStorage.Sources`, the source "synced"; `../src/Cairn.Mods/SyncedTapes.cs`): only those of the user the game's open profile is connected as,
asked at every listing, as the profile can change in the main menu. Without Cairn Sync nothing changes. **And a tape can't make the reader set aside memory for items it only claims to hold** (`Cbor.Room`). New `--cairn-ui` actions (`Ui/UiCheckProfile.cs`):
`profile:N` (switches the game's profile), `click:NODE` (a real click) and `unlisted:TEXT` (no such tape in Run History). Working copies are listed for every profile, so a synced
tape's goes to `scratch/sync/`, which is not listed: before, a synced run that was replayed showed for the other profiles until the next launch. Known: a tape of a newer game version can't be opened on an older one's Run History page, which computers of different versions now meet more easily.
Proof (2026-12-29): tapes synced for one profile listed and replayed there and not on the other, on v0.111.1, v0.114.0 and v0.115.0; a co-op run through the real server fetched and replayed on a second computer's copy (v0.115.0).

0.61.1, co-op replays that solomon's nightly scripted runs met by chance, each when one player's game was behind the other's; every tape was right (sts2-envs' scripts `coop-slow-turn` and `coop-early-shop` now make them happen every time).
**An enemy's question moved into the next turn.** `MoveEarlyChoicesBehindTheirActions` (0.49.3) took the oldest choice no resume had taken. What an enemy's move asks every player (Knowledge Demon) never gets a resume, so it was still open when a card's early
choice came in the next turn, and went behind that card: the enemies' turn waited for it for ever (watched as the other player). Now, at "After enemy turn end", as many of that player's open choices as the recording player made in the enemies' turn are taken as such.
**A teammate's hook action before a resume that came first**: their question at a turn's start reached the host only after the host's Armaments had asked and gone on (card 23, resume 24, hook 25). The hook was held for *actions* before it, not for a resume, and took 24;
one checksum differed. `ReplayScript.ResumeBeforeHook`.
**What a teammate did in a room before the recording player was there**: an event's option (every version), a purchase (v0.111, where it is two messages). The game holds the message and lets it go just before its own room entry (`Deferred`, key 6). The replay waited for the running
action first, which is the move itself, so it came after the entry and the state differed there. Held messages are now sent at once; the replay's game holds them the same way. Watched as that teammate, they go behind the entry, a pick behind the option that asked for it
(`MoveHeldBehindTheEntry`; the replay stood still at the pick before). A replay that pauses at such a message, or a Back to it, is in the room before it is sent, so where only these players' states differ at the entry they are compared at the next boundary (`AheadAt`).
Proof (2026-12-31): `coop-slow-turn` on v0.111.1 and v0.115.0, each 1 of 4 replays clean with 0.61.0 and 4 of 4 now; a `coop-acts` recorded here with solomon's very checksums of 2026-12-29 (0 of 4, now 4 of 4); `coop-early-shop` on both versions, clean from the start and with a Back at every decision (0.61.0: 2 of 4 on v0.111.1, with the very messages of solomon's `coop-four`). `coop-quick`, `coop-turns`, `coop-rest`, `coop-events` on v0.115.0 clean. Not tried: three or more players with two of them ahead.

0.59.5: **Play gives the game a frame between two decisions** (`ReplaySession.Next`, `_lastGoFrame`). At 16/s a decision is due every 62 ms; a purchase in a shop with thousands of them takes the game about 200 ms, so each next
one was due at once, nothing in between waited, and the whole shop ran in one frame: the window did not answer and the sounds and freed nodes piled up as in 0.59.3 (12 GB and 14,711 handles at the exit; that time it did not
crash). 0.59.3 had fixed only the fast-forward, which goes past `Next`. The frame is in the pacing, so it holds for every kind of decision, at any speed and in recorded tempo.

0.59.4: **the lines that said who played a run are gone** from Run History and the overlay (the user, 2026-12-27: for now the name is only recorded in the tape). A co-op seat is still called by the name typed for its tape
where this computer knows none (`Core/SeatLabels.cs`, was `PlayedBy`). The format, the Recorder and `Cairn.Tape.PlayedParts` are unchanged.

0.59.3: **a fast-forward gives the game a frame after each purchase** (`UiDriver.BuyAsync`). A purchase ends at once in a fast-forward, so nothing between two of them waited for a frame, and a
shop with thousands of them ran in one: the merchant's sounds and the freed card nodes piled up (1 GB to 10 GB), then went off together as the room was left. The game froze for a minute, had about 17,000 handles
open, could not open its own `.pck` for a sound and crashed (0xC0000005 at `SlayTheSpire2.exe+0xa6f581` on FMOD's thread, v0.115.0: `FileAccessPack` uses the file it failed to open). Found with
a recreated run of 2,291 purchases on one floor (6GZD7XRM1MAU floor 22, Dread, The Courier and Membership Card): 9 of 9 launches crashed there. With the frame: flat at about 1.1 GB and 2,700 handles, the whole tape clean from the start,
and through the shop in less time. Play was not fixed by this (0.59.5); a teammate's purchases come as messages and are left as they were.

0.59.2: 0.59.1's check of a shop the game buys out asked for the players' stocks at any room entry that differs from the tape, and outside a
shop v0.114+ throws ArgumentOutOfRangeException there: a fight loaded by a seek, whose entry may differ until `StateSnapshot.Between` settles it,
ended with a replayer error (FGCFM6SHQG8P from floor 46, on solomon every time). `Shops.InventoryFor` now answers null.

0.59.1, from the user's co-op run KL6JNYCGHY8H (v0.115.0; every state checksum equal before too). **A shop the game itself buys out as it is entered** (Lord's Parasol, both players): from v0.114 every machine buys for every player inside the room's entry
hooks, another player's first item before the room-entered event and the local one's only once the shop has opened, so the state at that event depends on the seat and the speed (7 false differences from the recorder's seat, 12 from the other). Now the entry
is compared with each player's state after as many of these purchases as the tape has before it (`ReplayScript.BoughtBeforeEntry`, `Game/AutomaticPurchases.cs`): a player's gold, HP, deck, potions, relics and counters must still all match.
**A teammate's reward that asks for a pick** (Scroll Boxes from Neow's Bones) was waited for at its claim, 5 s for nothing, as the pick is a later record: now after the pick (`ReplayScript.PickFollows`, `AwaitTeammatesRewardAsync`).
**"Show tape file" also copies the path of the tape's own folder** on v0.115, and says where to paste it: `ModStorage.ShowFolder` opens only the mod's top folder, and the Workshop rules let a mod start no program, a file manager included.

- `src/CairnPlayback/Core/`: game-free (no Godot or game types): `PlaybackTape` (open a copy and its `.tail` sidecar
  through `src/Cairn.Tape`, the room checkpoints, `FindRoom(floor)`: the checkpoint the floor's room entry names
  (Boundary key 41), not the floor written in a map move's checkpoint, which the new Recorder writes as the floor being
  left; decode a Checkpoint: save, counters, schema),
  `SeekTargets`, `SaveFacts` (the facts a landed seek is checked against), `CheckLine` (the check file's layout);
  for the replay: `Records` and `CborMap` (the meaning-level records, registry 3, as typed classes over Cairn.Tape's
  values), `ReplayScript` (each live record's role: input, choice, expected, check, info; `StartingAfter(record)` for a
  seek), `NetIdTable` (header key 110), `DeckCrc`. Ported from cairn-old-spgn `playback/src/Spgn`.
- `src/CairnPlayback/Replay/`: the replay (design 11.1 "ported"), from cairn-old-spgn `playback/src/CairnPlayback`
  (c32aeabb): `ReplayController` (the old step loop, trimmed to the unattended check: no overlay, pause, take over,
  attention; watching as another seat came back in 0.30.0 with `CoopView`), `ConsoleReplay` and `TurnStartConsole` (kinds 15
  and 17: a run-changing command without a co-op action is issued through `DevConsole.ProcessNetCommand` once the
  action executor is idle, with the recorded encounter seed; a refusal goes on when the tape's kind 17 says it was
  refused then too; a command typed during a fight's first turn start runs inside it; other commands are logged and
  skipped), `ChecksumCheck`, `StateCheck`, `UiDriver`, `ScreenAnswer`,
  `ReplayChoices`, `TapeDecoding` (actions, choices and teammates' messages), `CoopReplay` (co-op, below),
  `ActEntry`, `CombatEndOrder`, `FastSwitches` (the old check's speed switches:
  non-interactive mode, no hit stop, no combat replay files or preload), `GameCalls` (the old `GameBuild`
  calls; what differs between game versions is in `Game/`). At the first differing checksum it writes the live `NetFullCombatState` and, when the tape has a full dump
  there (a Recorder with `dump_combat_states`), the recorded one, as JSON in `checks/state-RECORD-*.json` (the
  packet form lists the relic grab bag in enum order, the live JSON in the dictionary's: not a difference).
- `src/CairnPlayback/*.cs`: the game side. `CheckpointLoad` loads a checkpoint as the game's Continue does, with
  `SavedRun` in place of `SetUpSavedSingleplayer` (no write to the player's run save) and the checkpoint's counters
  (registry 3.9 key 5); `Seek` times it and checks where it landed; `CheckRun` is `--cairn-check`; `CoverUps.cs` holds
  `SeekSpeed` (fast mode Instant, x25, uncapped while loading; the player's settings come back, `PrefsGuard`),
  `TutorialPopups` (FTUE popups count as seen while Playback drives the run) and `MenuSettle`. Ported from
  cairn-old-spgn `playback/src/CairnPlayback` at c32aeabb (`SavedRun`, `RunSetup.StartFromSave`, `FastSeek`,
  `TutorialPopups`, `BulkCheck`); read it there, never change it.
- `Cairn.Tape` is compiled in as source (`src\Cairn.Tape\Cairn.Tape.Sources.props`), never copied.
- Storage (0.14.0; design 3.3, rule R5, Mega Crit's rule 5: `../recorder/CLAUDE.md` "Storage"): the folder the game's
  `ModStorage` gives this mod, `mod_data/cairnplayback-8a6aec4b9f503a61/` in the account folder, through
  `src/Cairn.Mods` (the game's `ModStorage` on v0.115 and later, plain files in the same folder on v0.111 and v0.114):
  `data/tapes/` (imported tapes), `data/shared/DATE/` (downloaded ones), `data/config.json` (`PlaybackConfig`), `data/checks/` (results: `check-`, `seek-`, `replay-`, `back-`, `ui-TIME`, state
  dumps), `data/logs/` (each replay's log), and `scratch/tapes/` (the working copy of each tape a replay reads, `scratch/sync/` for one of Cairn Sync's; the
  game empties `scratch/` at each start). `Ui/PlaybackStorage.cs` (the folders, the browser's sources, imports and the
  move of 0.9.0-0.13.3's imports and `config.json` from `mod_data/CairnPlayback/` at start, copy-verify-delete as the Recorder's),
  `WorkDir.cs` (`TapeFiles`: a tape's location is `mod_data/<folder>/data/<name>` for a file in a mod's storage, else an
  OS path that is only read to copy it, a picked import or a `--cairn-check` argument, and only once picked: `Cairn.Mods.OutsideFiles`; `WorkDir`: the results). A tape by its OS path (`PlaybackTape.Open(path)`, `FolderTapeSource`) is the tool's only (`tools/Playback.Check/TapeFilesOnDisk.cs`).
  `user://cairn-playback/`, where 0.11.0 and earlier wrote copies and results, is left alone: the old world's Playback
  uses it too. sts2-envs `sts2env.ps1 check` reads results from both (`Get-CheckDirs`), as do
  `tools\migration-measures\parse_new_*.py` (`checks_dirs.py`).

**Co-op (0.4.0, design 8).** Each seat's `.cairn` replays that seat's view, ported from cairn-old-spgn's co-op replay
(`docs/COOP-PLAN.md` there, "replay as the host of an empty lobby"). The checkpoint is the full multiplayer save; it
loads as the host of a lobby whose other players are the tape (`ReplayHostService`, a `NetGameType.Host` service that
sends nothing; combat state sync off), the seat of header key 142 its local player. `ReplayScript.Build(records,
players, seat)` (`ClassifyCoop`): the seat's own records keep their single-player roles; a teammate's actions, choices,
resumes, hook actions and kind-13 messages are inputs handed to the game as the messages the seat received
(`RequestEnqueueActionMessage`, `PlayerChoiceMessage`, `RequestResumeActionAfterPlayerChoiceMessage`,
`RequestEnqueueHookActionMessage`, the decoded message itself, delivered to the handlers the game registered); their
claims, purchases and rest options are information; the map move and a shared event's outcome are the host's own (a split
map vote's pick is the recorded one, 0.36.2).
Teammate choices use the recorded ID (the checkpoint's counters make it the live one up to a resume; the game holds a
choice that comes before its reservation), else the latest reserved one. Boundary checks compare every player's state,
labelled "player N" by slot (never a net ID: Steam IDs). Watching a tape as another seat (the old `CoopView`) came in
0.30.0: the seat of `SeatChoice.Player` is local instead, the recording player's own out-of-combat decisions are sent
as their messages and the watched player's own messages are done on the screens (`docs/SEAT-CHOICE.md`). Results:
`docs/NEW-WORLD-GAPS.md`.

**Resumes (0.6.0, format spec 5.6).** `Replay/ResumeReload.cs`, ported from cairn-old-spgn: at a continue or
rollback (Session key 42 = 0 or 1) and at a Session in place (42 = 3: a dual run's old Playback reset the counters
there, Cairn Recorder 1.3.0 on) the replay resets what the game's reload resets (next action, hook and choice IDs,
the reward sets, the players' combat state out of a fight), when the resume's fight is set up for a resume into a
fight, else before the record after it. The room entry a reload echoes (`StepRole.ResumeEcho`) is taken as the
boundary the replay itself raised (the room entry it performed before the resume, or the load of a seek's point-0
checkpoint) and not compared. A reload back to a fight-end checkpoint whose CombatEnd came after it (so was undone)
takes the CombatEnd the replay raised for that fight the same way (0.31.2; before, the next fight's end was compared
with it). Before 0.6.0 the echo was passed over, so after a seek to a point-0 checkpoint every later
boundary was compared with the previous room's snapshot (the "run RNG drift past a resume" of KPFVKNM6DRN8). A gap
(42 = 2) ends the replay (`ReplayController.GapCheckpoint`); `CheckRun` loads the gap's point-0 checkpoint (seek
target `#RECORD`; a fight-end save loads pre-finished and counts as ready) and goes on, one check line for the whole
tape ("went on after N gap(s)"). The hand-played KPFVKNM6DRN8 (continues, a rollback, two gaps; sts2-envs
`regression\cairn-manifest.json`) replays clean from the start and from floors 8, 13, 16 and 20 (0.6.0, and again
0.31.4). A reload's own checkpoint (point 0) comes after its Session and before the echoes; the scan for a resume into
a fight goes on past it to the echoed CombatStart (0.31.4). Before, it stopped there, so the reset waited for the step
loop to reach that checkpoint; from 0.15.0 (0.13.1 is clean; most likely 0.15.0's faster fast-forward) the game passes
the fight's first turn start first, and KPFVKNM6DRN8's floor 13 continue had its turn-start checksum (#545) taken with
the counters not yet reset (2 of 333 differ). A seek compares the
run with the save as set up, before its room is entered (a room's entry hooks, such as Lord's Parasol buying a
shop's stock, are noted, not a wrong landing).

**Mods (0.7.0).** Ported from cairn-old-spgn, generic (no mod named): `Mods/ModStateReplay.cs`, `ModStateCore.cs`,
`ModSaveWalker.cs`, `DeclaredConfigReplay.cs` and `Replay/ModChoiceReplay.cs`. Before the checkpoint loads, a tape that
keeps state of a mod this game has not loaded is refused, and the first recorded mod config (ModState key 4, declared
or BaseLib-scanned) is set in memory (the player's values come back after). Each ModState record (kind 14) puts the
recorded saved properties back on the live models; a change record (occasion 3) is applied at the replay's save point
of the checkpoint it was written with (the game's saves come in the tape's checkpoint order, matched by floor), not
when the step loop reaches it: the Recorder writes it with the save it saw the change at, and a dual run's replayer
can put mod state back between two saves (VW1VLVVB5EQU floor 2's room loaded with the mod's earlier state before).
Each room entry's mod-state digest (Boundary key 30) is compared with the replay's save there; a difference names the
first differing saved property and both values. A mod-screen pick (kind 16) waits for a screen of the recorded type
on the overlay stack, puts back the RNG streams that moved while it was open and completes its task with the recorded
result (a pick whose screen a later input opens is held until then; one the mod opens on the way to the map leaves the
room for it). VW1VLVVB5EQU (3 picks) and BMK3VTXB1KD8 replay clean.

**Mod build check (0.25.0, the user's rules of 2026-12-13).** A tape recorded on another game version or with a
different set of gameplay mods is refused before it starts (`Core/ModBuildCheck.cs`, game-free; `Mods/ModBuildGate.cs`
in the game). The rules, as the user chose them:
- **Game version** (header key 2): the running game's major.minor, as the mod builds themselves refuse (`GameGate`, `../src/CLAUDE.md`);
  a patch difference (v0.114.0 on v0.114.1) is a note in the replay log. Older versions are refused like newer ones: a
  v0.111 or v0.114 tape doesn't start on v0.115, and a game goes back to its own version's tapes through Steam's branches.
- **Mods** (header key 3, key 130's builds): a mod that affects gameplay must be loaded on both sides at the same
  version; one missing, one added or one at another version refuses, by name and version. A mod whose manifest says
  `affects_gameplay: false` on the side that has it (key 130 key 3 on the tape; the manifest now) is left out:
  recorders, replayers, libraries and UI mods, Cairn's own and BaseLib among them, with no mod named in the code.
  Without one key 130 entry per key 3 mod, every recorded mod counts as gameplay. A same-version mod with another dll
  or pck hash (taken through `OutsideFiles.HashModFile` as the Recorder takes them) is a note, not a refusal.
- **No override in the game** (no "Replay anyway"). Run History: the shown tape's charm is dimmed with the reason in
  its tooltip and the status line (bottom left, over Import), and a floor's chooser shows the reason with its buttons
  disabled (a one-point floor opens the chooser too, instead of starting); a click starts nothing. The check is from
  the header only, once per tape and size. `ReplaySession.Start` and `ReplayController` (each replay's log gets the
  notes: "Mod build check: …") refuse as well, behind the page.
- **The headless check**: a refused tape is a `refused` line with the reason. `--cairn-check-any-build` replays it
  anyway, the reason first among the log's notes: a re-record onto a new game build (v0.114 tapes replayed on v0.115
  to record them there, 2026-12-12) needs it.
The older refusal of a tape that keeps state of a mod not loaded (`ModStateReplay.CheckMods`) stays, behind it.

**Back (0.8.0, design 11.4).** `src/CairnPlayback/Back/`: Back goes to the previous decision (`StepBack.PreviousDecision`,
ported: a choice inside a rest site's option is one decision with it (an event's and a purchase's are stops: 0.35.0, 0.34.1), an input started early for its choice
is that choice). Within the current room it writes back an in-memory copy, ported from cairn-old-spgn (c32aeabb,
BACK-ROOM-LOADS.md steps 1–4): `FightCopies` (a `Memento` of the run before each fight action, and outside a fight
before each decision on a won fight's reward screen, in a rest site, shop or event), with `ReplayController.Mark` (the
replay's own bookkeeping at the copy: actions and boundaries seen, checksums matched, inputs started early, resumes still
to reset) written back with it, then the screen made to follow (`CombatScreen`, `RoomScreens`, `RewardScreen`); an
event's copy over the event's fight; inside a fight with no copy of the target (a choice), the latest fight copy before it
(not the earliest, as the old Playback: ER0ZY92QYFGU #1795) and the game replays to it. Everything else is a load (`StepBack.ReloadAsync`): the latest live checkpoint before the
target (point 0, 1 or 2: a target on a won fight's reward screen loads the fight-end save, point 2, which lands there;
`ReplayScript.StartingAfter` then leaves out the fight's CombatEnd, recorded after that save), the run torn down in place
(no main menu) and loaded as a seek loads it, with the game's asset preloads skipped (`BackLoadNoPreloads`, ported:
about half the `LoadRun`), then a new replay to the target, with the screen covered. That covers every Back into an earlier
room and the mid-room cases a copy cannot take (into a fight from its reward screen, at a choice paused inside an
action, a mini-game's screen, a treasure room). A fight-end checkpoint's key 6 from Cairn Recorder before 1.6.0 can predate the game's last change (a
fight won in the enemies' turn counts the turn up after the save: 29NTCMDF6R1Q #1265), so its load takes the leftovers
of the room's next checkpoint (`Seek.LeftoversAfterFightEnd`); 1.6.0 on reads it once the fight's end settles, and the
load uses the checkpoint's own (0.10.1, `PlaybackTape.FightEndLeftoversSettled`, header key 6). Co-op: a Back to a teammate's choice loads (writing a
copy back and delivering their choice again completed a game task twice, 0HMKWXD21573 #157). Mods: on a tape that keeps mod state
(kind 14) a Back loads where that state is live between the target and the Back (a copy holds the game's models, not a
mod's own state; the checkpoint's save and the mod-state replay put it back); elsewhere it takes a copy as on any tape
(0.12.0, `ModStateSpans`: the records where the built-up ModState holds a save entry; 0QMW9DE588F4 kept a pre-finished
room's extra rewards for a few records on floor 4, and every Back of the run loaded, 1–4.6 s, where the user felt a
hitch); the mod-state replay's progress and a held mod-screen pick go back with a copy too
(`ModStateReplay.SaveForBack`), and a fight-end load drops the room entry it raised from the digests' count.
VW1VLVVB5EQU (HextechRunes, mod-screen picks) replays clean through 70 Backs (`rooms:4`, by hand: the sweep has no
Workshop mods yet). Fight copies: one before every decision of the current fight inside a 256 MB budget (0.19.2, `docs/TURN-SEEKS.md`). Copies are made only
while Back is possible (`StepBack.Enabled`). The replay loop calls in at four places (`Back/ReplayControllerBack.cs`).

`--cairn-check-back=SPEC` (with `--cairn-check`, a replay from the start): `RECORD:COUNT` (at the first decision at or
after RECORD, COUNT Backs in a row, then the replay plays on to the end with every check on), `rooms:COUNT` (at every
room's way out), `first:COUNT` (at every room's first decision: into the room before), `every:COUNT` (at every decision that has one before it, 0.34.4); comma-separated. Each Back is
timed from its request to the game idle at the target: `checks\back-TIME.tsv` (tape, case, from, target, path, ms,
detail), and the check line adds "N Back(s): path n (median)"; `back-incomplete` when a Back never reached its target.
Paths: `fight-copy`, `room-copy-rewards|event|rest|shop`, `room-copy-shop|event|rewards+game` (0.34.1, 0.35.0), `event-over-fight`, `fight-copy+game`,
`load-previous-room`, `load-rewards-into-fight`, `load-in-fight`, `load-in-room`. The sweep:
`tools\migration-measures\measures.ps1 -Measure newback` (`new-back-cases.tsv`, env `cn-mm-back`, co-op in
`cn-mm-back-coop`) writes `docs/measures/new-back.tsv`, MIGRATION-MEASURES "Back time". By hand:
`sts2env.ps1 check NAME -PlaybackArgs '--cairn-check-back=191:5'`.

Co-op Back (0.10.0): at a teammate's decision the gate takes a room copy only if the room is idle now and never waits
for the local room (their option is under way until their next messages, the very next steps): it waited 3 s + 5 s per
teammate message (0HMKWXD21573's `rooms:4` case 82 s, now 17 s, still clean); a Back there loads.
0.18.4: a fight copy is written back only where the fight's turn loop waits as it did at the copy
(`FightCopies.TurnStage`: for the turn's end, or between end-turn phase one and two for every player's ready to begin
the enemies' turn); else the Back loads. The loop is a running task and its signals are completion sources, which a
copy can't put back. In co-op a teammate's ready is a decision of its own, so a gate waits in that window: 743C77T9VBXN
`113:2` wrote the copy of #112 (before the turn's end) back there, the end turn replayed again ran no phase one, and
the replay parted from the tape at #116 (an old bug, not of 0.10.0's co-op gate). That Back then loads floor 2's room
entry, which showed a second old bug, of every load: the checkpoint's choice IDs were set for every slot ([1, 0]), while
the game's list ends at the last slot that reserved one ([1]), so every checksum of that fight differed after a seek or
Back there; a load now leaves out trailing zeros (`CheckpointLoad`). 0.18.8: a treasure pick (the player's or a
teammate's) waits until the room's last award animation has finished (`Replay/TreasureAwards`, on
`NTreasureRoomRelicCollection.AnimateRelicAwards`). The game obtains a round's relics at that animation's end, and only
then drops their holders and numbers the rest for a Blitz chest's second round; a Back's fast-forward after a load fed
the second round's picks while the first round's animation ran, the second award looked its relics up in the first
round's holders, hit one already freed and threw before obtaining anything (UKZK8EKNGQ67 `481:1`, and `rooms:4`,
parted at #484: HP 64 for 78, no Mango; an old bug, a race the plain replay won). A pick is also cast for its recorded
round (`GameBuild.WithTreasureRound`), the live round only for a tape from before v0.114, which records none.
0.18.10: a room copy taken on a rewards screen notes that screen's node and is written back only while that node is the
rewards screen up (`FightCopies.OnItsScreen`); else the Back loads. A room's options can offer one rewards screen after
another (a Blitz merchant's card-rewards purchases, floor 20 of BHZSEBQ0SHYG): the copy of a claim on the first screen
was written back with the second still up, its buttons rebuilt from a set the copy's run had not made yet, and the next
claim threw ("BOW_SMACK must be added to a RunState") and parted at #689 (`rooms:4`; smallest `693:2`). An old bug: the
plain replay and the treasure fix of 0.18.8 never touched it. 0.32.1: what comes before a decision is the script's
order, not the record numbers: `ReplayScript.Precedes`.

**Openings (0.40.0, format spec 5.7, `../docs/design/opened-record.md`).** What a player opens (a shop entry, a rest option, a
card, removal or upgrade reward, a chest) is an Opened record (kind 19) written before anything it asks or does, and the input
the replay performs (`UiDriver.OpenAsync`; as the recording player's message when another seat is watched,
`CoopView.OpenAsync`). What came of it (ShopBuy, `shop_purchase`, RestOption, `rest_option`, a claim) is information or
expected. Nothing looks ahead and nothing is started early. `ReplayScript.Openers`: each of the watched player's choices and the
opening that asked for it. A card reward and its first pick are one number in the count; every other opening has its own. The
replay waits at the opening (the options on screen: `ReplayController.AtOptions`) and at the choice (its screen open), and Back
stops at both (`StepBack.PreviousDecision` is the decision before in the script). The Back gate takes a copy at the opening and
none at the choice (the room is never idle there); a Back to the choice starts from the opening's copy and the game opens it
again (`room-copy-…+game`), and a Back from an open selection closes it as the player's back arrow does
(`ReplayController.CloseAsked`, only where `CardSelectorPrefs.Cancelable`), then writes the copy back. A ShopBuy with no Opened is
the game's own (Lord's Parasol). A tape without capability 13 (before Cairn Recorder 1.22.0) is refused
(`ModBuildCheck.OldTape`); `Cairn.Tape.Check opened` converts copies. A room copy's wait that times out is logged ("the copy's
wait timed out"); a normal replay has none.

**Event fight starts (0.19.0, format spec 5.4 point 4).** Cairn Recorder 1.10.0 writes a checkpoint as a fight
inside an event is entered: the run's save with the fight, unfinished, as its pre-finished room. The game's load
enters such a room alone (it rebuilds the event under a fight only when the fight is finished), so `EventFightLoad`
(a prefix on `RunManager.EnterRoom`, armed by `CheckpointLoad` for point 4 only) enters the event again as the room
stack's base (`isRestoringRoomStackBase`: no screen, no room hooks; the `RoomEntered` it raises is not compared,
`ReplayController.OnRoomEntered`) and then the fight on top of it with its hooks, as the recording did; the fight's end
then goes on into the event. A combat-layout event's fight (0.21.0, Cairn Recorder 1.11.0: Punch Off, The Lantern
Key): the event entered again makes the fight's combat state with its monsters (`EventCombatSynchronizer`'s
`CombatStateForLayout`, HP from the checkpoint's RNG, which the Recorder put back to before those rolls), so the fight
is entered as the game entered it, a `CombatRoom` over that state with `ShouldCreateCombat` false and the save's
room's extra rewards, not the save's room (which would make and roll a second set); its combat screen is made as an
active fight's before it is entered and the game's switch from the event's screen skipped (`LayoutFightScreen`). A
Playback before 0.21.0 loads such a checkpoint wrongly (monsters made twice: the replay diverges at the fight). Such a
fight's end (point 2, the game's own load) entered the event again too, whose entry rolled the monsters' HP again from
a save that stands after the fight; 0.21.0 puts the run's RNG back to the save's after that (`FightEndLayoutRolls`),
on old tapes too (TP82NXS6L4Y2 floor 15, Back from floor 16 to the rewards: Niche 2 ahead at floor 16 before).
Proof (2026-12-12, envs `cn-mev-seek`, `cn-mev-back2`, `cn-mev-old`, `cn-mev-evf`): the Recorder 1.11.0 re-record of
TP82NXS6L4Y2 (`tapes\rra21-mev`) seeked to its point 4 (#505) replays clean to the end; Backs from the fight
(`510:1`), from its rewards into it (`516:1`, loads #505) and from floor 16 (`530:3`, loads #511) all clean; the old
tape (`rra20`, no point 4) with the same Backs and ER0ZY92QYFGU's Battleworn Dummy point 4 (`rra19-evfe`, #2703) clean.
`StepBack.CheckpointFor` takes point 4, so a Back into that fight and the overlay's seek
to its Fight load it. Tapes without point 4 go on as before (the event's room entry). The combat leftovers go back
after the load only for a finished fight (a fight-end save), not for a fight under way.

**Event fight ends (0.20.0, no format change).** An event fight's end already had its checkpoint (point 2, the fight
pre-finished with the event as `parent_event_id`), and the game's own load rebuilds the event under it
(`RunManager.EnterMapPointInternal`: the event entered as the room stack's base, then the finished fight). 0.18.9 to
0.19.2 never loaded it, taking ER0ZY92QYFGU floor 38's divergence for "a reward screen the event never shows"; the real
cause was that a fight with no rewards (Battleworn Dummy: `ShouldGiveRewards` false) goes back into the event inside the
load (`StartPreFinishedCombat`, `ProceedWithoutRewards`, the event's `Resume`), so the combat room's exit into the event
(a RoomExit whose key 7 is `EventRoom`) happened before the replay started, which then waited 20 s for it.
`ReplayScript.StartingAfter` now leaves that exit out after a fight-end checkpoint (before the first decision), and the
event's `RoomEntered` the load raises is not compared (`EventFightLoad.LoadingFightEnd`, `EnteringBase`). A fight with
rewards (Punch Off) lands on its reward screen with the event under it, and proceeding resumes the event as the game's
continue does. So `CheckpointFor` takes every point 2 again: a Back from the next floor or from the event's last decisions
loads the fight's end instead of point 4 and the whole fight, on old tapes too (every Recorder writes point 2). The
floor strip offers an event fight's Rewards always (`RoomGlyph.RewardsDecided`): the event going on from the fight's
end, its page after the fight or its reward screen; the target is the first decision after the fight (on these
Battleworn Dummy floors the map vote, so the seek lands with the map open).

Not handled yet, each refused or noted rather than guessed: in-progress tails (replayed to their last record), key 7 (mod state per checkpoint: a seek loads the save, which holds it), fight-end checkpoints as seek targets (a seek lands on room entries, point 1, or a recording
start or resume, point 0; a fight end, point 2, is loaded only by Back and the overlay's Rewards seek), ancient event ends (point 3) as a Back's load.

## Build

`powershell -ExecutionPolicy Bypass -File playback\build.ps1 [-GamePath <a copy in sts2-envs\builds>] [-OutDir DIR]`
writes `DIR\CairnPlayback\` (dll, manifest, LICENSE): one build for game v0.114 and v0.115 (since 0.49.0; `../src/CLAUDE.md`, "What
differs between game versions"), compiled against the newest copy beside the one given. It never installs anything; sts2-envs `tools\Build-CairnMods.ps1` calls exactly this.
It does not start on any other game version (0.48.0: the gate both mods share, `GameGate` in `../src/CLAUDE.md`, with a test
override in `config.json`).

## Check, replay and seek (headless, in a `-World cairn` env)

`--cairn-check <tape or folder[;…]>`: from the main menu, each `.cairn` is copied into Playback's `scratch\tapes\` and
handled, back to the main menu between runs, then the game quits.

- Alone: each tape is **replayed from the start** (its first room's checkpoint) to its end, every check on, as the old
  Playback's check did. One line per tape in `checks\check-TIME.txt`: `clean`, `N-divergences` (the first in the detail),
  `stuck` (a step it could not perform), with steps done/total (the whole tape's decisions) and label `TAPE at floor
  1`; the details also say how many decisions and recorded checksums were replayed. `checks\replay-TIME.tsv` has the
  same per run (parsed by `tools\migration-measures\parse_new_replay.py`); each replay's log is `logs\TAPE_TIME.log`.
- With `--cairn-check-seek=SPEC` (floors, `last`, `start`, `all`; comma-separated): **seeked** to each target and
  checked where it landed; with `--cairn-check-replay` also replayed from there to the end (one line per seek, as
  above, label `TAPE at floor N`). A seek alone writes `clean`, `N-divergences` when it landed on another floor, deck,
  relics or max HP than the checkpoint's save, `stuck` when the room never became ready, `refused`.

The replay runs with fast mode Instant, x25, uncapped frames and `FastSwitches` from before the load to the
tape's end. **Replay speed (0.15.0, `docs/REPLAY-SPEED.md`):** what the old world did, what was measured and what was
left. A tween the game awaits is run to its end at once (`AwaitedTweensAtOnce`, the game's own
`FastForwardToCompletion`): a fight's fast-forward took about 70 frames, now about 9, and about 22% less time. `SeekSpeed`
turned vsync off until 0.35.3 (the old `FastSeek` did). A Back's load and a seek during a replay reuse the
opened tape while its bytes are the same (`PlaybackTape.OpenCached`, through `TapeFiles.Open`). The log has each replay's step timings (wall time
and frames per kind of step, `Replay/StepTimings.cs`), and each Back by load its load's phases and its fast-forward's
step timings.
Counters: the checkpoint's key 5, and before an input action whose recorded game action ID (Action key 6) is ahead
of the game's next one with nothing queued, the counter moves on to it (`SkipSpentActionIds`, at most 8: IDs the recording's
game spent on actions the tape has no record of) (choice IDs only once one was reserved: a run that has reserved none keeps an empty
list, which is in the state checksum). Combat leftovers: the checkpoint's key 6 (Cairn Recorder 1.1.0 on: the
last fight's turn, phase, energy and stars, put back before the room loads), else the save's own `cairn_player_combat`
key, else `CombatLeftovers` settles them by a search at the first differing checksum out of a fight (older tapes).
The replay's log says which. Act entry (0.6.1): the first room of a run that starts with Neow is saved inside
`EnterAct`, before `Hook.AfterActEntered`, which a load never runs; when the tape's act entry comes after the
checkpoint and before the first decision (`ReplayScript.LoadSkipsActEntry`), the replay runs that hook before its first
step (daily 25_11_2026_1P: Cursed Run's curse). Boundary timing: a boundary snapshot may carry several alternatives
(`StateSnapshot.Alternatives`), and it passes when it or any of them matches; a loaded combat room's entry has both the
state at combat set-up and the state when the combat began (2Q8ER2S6B9XM floor 46: Ocarina's turn-1 card had drawn
CombatCardGeneration before the room-entered event). A combat room entered before its first turn started (the replay at the
player's speed waits after the combat-start banner) also gets the state at that turn start, and its check waits for it:
a tape recorded with the waits instant (fast mode Instant or non-interactive mode) has the first turn's hooks before
the room entry (0.13.1; ER0ZY92QYFGU floor 38, Funerary Mask's three Shuffle draws; shared notes `speed-divergence.md`).
The seek measure is in `checks\seek-TIME.tsv` (seconds and
phases: open, save, set-up, `LoadRun`, ready). With sts2-envs: `sts2env.ps1 check NAME -PlaybackArgs
'--cairn-check-seek=19'`. The seek's time runs from opening the tape to the room ready for its first decision; the first seek of a launch
starts after a 6 s settle at the main menu (`--cairn-check-settle=SECONDS`), so the game's own start-up loads are not
timed with it.

Test tapes: copies of the new Recorder's tapes (`recorder/CLAUDE.md`, "Game checks") in the git-ignored
`tapes\playback\` (the measure used its N5WQALPVD6BR and 7X40QM2N7HKV re-records). Most of the re-records there are by Cairn Recorder 1.1.0,
which wrote no Session in place (key 42 = 3) where the old Playback reset the ID counters: action, hook, choice and
reward IDs restart at 0 with no Session, and from before that point every later checksum differs (the old
`0QMW9DE588F4_…_1797000338` at floor 46 and `ER0ZY92QYFGU_…_1797000504` at floor 16; shared notes
`speed-divergence.md`). Those two were replaced on 2026-12-12 by the raw-free re-records from `tapes\rra17\` (Recorder 1.9.0's change, built before the merge numbered it: their header says 1.7.0)
(`0QMW9DE588F4_…_1797079657`, `ER0ZY92QYFGU_…_1797079908`, clean from floor 1; `rerecord-map.tsv` updated); the old
ones are in `tapes\playback\superseded-1.1.0\`. For another tape that diverges for good from some floor on, take its
`tapes\rra17\` re-record. Tapes built by `src\Cairn.Tape.Check
size` from copies of an old tape and its kept room-entry saves (`src/CLAUDE.md`) seek the same. Never commit tapes or
saves.

The seek measure of `docs/MIGRATION-MEASURES.md`: `tools\migration-measures\measures.ps1 -Measure newseek` (one launch
per tape and floor, env `cn-mm-seek`), then the tables regenerate. Replay coverage: `-Measure newreplay` (env
`cn-mm-replay`: one launch replaying every tape from the start, one replaying each from floors 19, 30 and 46) writes
`docs/measures/new-replay.tsv`.

**The UI (0.9.0, design 11.3 step 5).** `src/CairnPlayback/Ui/` and `Replay/ReplayControllerUi.cs`; the user's
choices are in the shared notes' `overlay-proposal.md` (2026-12-12). Plain Godot controls, no script subclasses, every
control focusable and pressed by the game's confirm (`ui_select`) or `ui_accept` as well as the mouse (`UiKit.Wire`), so
a controller or the keyboard alone reaches everything. The browser holds a controller's focus while open
(`FocusKeeper`); the overlay kept out of it until 0.34.2 (0.12.0: it snapped focus back from the game's own keys, W for
the potions): its key (0.13.3: `overlay_key` in Playback's `config.json`, F8 by default; the game binds F2 to its
feedback screen and its rebinding lists only its own actions; 0.13.4 reads the key's state each frame, as the window's input
signal never saw it in a window) or the top bar's tape charm (0.13.4: `TapeCharm`, a plain control drawn and moving as the
game's top-bar buttons, taking the mouse press itself; a `Button` there took the focus and never reported a click; in the
top bar a click's release never came through) shows and hides it, and with keys or a controller the key first gives it the
focus. When the mouse is the input again the overlay lets go of the focus, so hover and tooltips work. Glyphs are drawn
into textures (`UiKit.Texture`), not taken from a font. The user's windowed feedback of 2026-12-12 and what 0.12.0 did
about it: the shared notes' `overlay-handover.md`; the test lists for a windowed look: `docs/UI-MANUAL-TESTS.md` and `docs/BACK-MANUAL-TESTS.md`.
- `RunHistoryTapes` (0.22.0, `docs/RUN-HISTORY.md`; it replaces 0.9.0-0.21.x's `TapeBrowser` and its "Replay tape…"
  button): the compendium's **Run History** lists the tapes too. Its sources are the browser's
  (`PlaybackStorage.Sources()`: imports, the Recorder's `tapes/` while it is loaded, read only, and the working copies),
  each tape described from its header and index (`Core/TapeShelf`), and matched with the game's history
  (`Core/RunHistoryShelf`): a tape whose run params key 9 (the game's start time) names an existing `<start>.run` of the
  same seed is attached to that entry (one entry per run, drawn from the game's `.run`); the rest are listed under
  `cairn:` names merged in by start time, drawn from the tape in memory (`TapeRunHistory`: the game's own entry in a RunEnd record (0.24.0), read through the game's migrations, else the run's final save (0.23.0) or the last checkpoint's save,
  its `map_point_history` completed from the tape's records, `Core/TapeHistory`, copied field by field as the game's
  `CreateRunHistoryEntry`; nothing is written to the game's history). A co-op run's seats are one entry; a player's
  icon picks that seat's tape (seats re-recorded apart too: same seed, characters and players). While a run with a tape shows, the tape charm (`TapeCharm`) sits under its character portraits
  (a click replays from the start) and a floor glyph's click opens a chooser by the glyph (the room's start, an event's
  Fight, the turns, End, as the overlay's; one point starts at once); Import tape… is at the screen's bottom left. Eight
  Harmony patches (the history names and load in `SaveManager`; `NRunHistory`'s open, `CanBeShown`, `DisplayRun`,
  `SelectPlayer`, hide; the glyph's `_Ready`), each applied on its own: one the game lacks leaves that part of Run
  History the game's own. The screen's files are the same in v0.114 and v0.115.
- `ReplaySession`: one replay from Run History. It seeks, runs the replay with `Session` set, and on its way: a Back by
  load (`StepBack.ReloadAsync`), a seek to a floor (`StepBack.LoadInPlaceAsync`, the run torn down in place) and a gap
  start a new replay, as `CheckRun`'s loop does. The replay asks it what to do at each decision (`Next`): wait, go (Step,
  or Play at `Speed` decisions a second), or Back (`StepBack.UserBackAsync`, the check's own paths). A stuck step waits
  for Skip (which goes past it) instead of ending the replay, and the tape's end waits for a Back, a seek or Stop (the pause menu). Loads
  and a Back on its way run fast (`SeekSpeed`, `FastSwitches`); once the replay waits for the player the game runs at
  the player's settings. A seek asked for while the replay runs happens at its next wait, with the game idle. A seek to
  a point inside a room (0.12.0, `Point`: a fight's start inside an event, a fight's rewards when the tape decides
  something there, `RoomGlyph.RewardsDecided`) loads the latest checkpoint before that point's first decision (a fight
  end's checkpoint lands on the rewards) and replays to it, as a Back's load does (`StepBack.GoTo`, case
  `overlay-seek` in `back-*.tsv`). A map vote waits with the map open (`UiDriver.AdvanceToMapAsync` before the wait):
  a Back from a fight's first decision showed the room before and Step chose at once. A card reward's pick waits with
  its cards open (0.32.0, `OpenCardRewardBeforeWaitAsync` before the wait; since 0.35.0 at its options first), and any other card choice of the watched player with the game's own selection
  shown read-only (0.33.2, 0.34.0: `DeckSelectView`, `SelectionForWaitAsync`).
- `LoadingScreen` (0.12.0): a seek (from the main menu or in a run) shows an opaque screen with a turning reel, what
  loads and the tape's name until the replay waits at its first decision (the main menu sped up by fast mode and the
  map's marker flicking to its X are not seen); a Back that loads keeps the screen's still (`ScreenCover`) with a small
  reel in the corner. While either is up the game's scene is not drawn, only Playback's layers (0.17.0, `DrawingOff`;
  `draw_under_cover` in `config.json` keeps drawing on); headless a Back's cover is an empty layer.
- `ReplayOverlay`: top right, under the game's top bar; Back, Play/Pause, Step, Skip (only when stuck), Floors (hide or
  show the strip), Details (0.31.0: no Quit; Stop is in the pause menu); the focused control's line at the bottom, above the details (0.35.2); a line for a load, a Back or a stuck step; the
  divergence line only when there is one; the speed slider in the details (0.35.2); the floor strip
  (`FloorStrip`: the run's floors with the game's run-history icons, `ImageHelper.GetRoomIconPath`, an unknown room
  drawn as what it became, `unknown_monster` and so on, from the latest room checkpoint's `map_point_history` plus the
  tape's own boundaries for the floor that save lacks, `Core/RoomStrip`; current floor marked; select one to seek, and
  a floor with more than one point opens a chooser under the strip: Event or Fight, Fight, Rewards); Details (hidden
  by default): seed, floor, decision k/N, record, status. The tape charm (`Glyph.Tape`) sits in the top bar's container
  left of the map, put back when a load builds a new top bar.
- `ReplayInputGuard` (ported, 0.11.0; its Take over in 0.27.0): while the replay runs or waits at a decision, the
  player's own moves are refused where the game starts them (a card play, a potion, End Turn, the map, rewards, a card
  reward's pick, events, rest sites, the shop, the chest; last, any action of the local player queued outside a step
  and not by the game itself), and the overlay says why. The replay's own moves through the same entry points pass
  inside a step, 1.5 s after it, and during a Back or a load. Moves go through while it is stuck (do the step by hand,
  then Skip) and at the tape's end. No session, no guard: the unattended check is unchanged. After Take over the
  first own move hands the run over and goes through (`ReplaySession.HandOff`), wherever the guard catches it.
- `ReplayProgress` (ported): while a session lasts the player's progress is kept and put back, the progress file is
  not written, and there are no achievements or seen marks. The unattended check has no session and is unchanged.
- `DrivenRunGuards` (0.25.1): while Playback drives a run (`PlaybackStatus.Driving`, the check included; 0.27.0: and a taken-over run to the main menu, `PlaybackStatus.Guarded`), these game
  methods do nothing: `DailyRunUtility.UploadScore`, `MetricUtilities.UploadRunMetrics`, `UploadSettingsMetric`,
  `UploadAchievementMetric`, `UploadEpochMetric`, `StatsManager` and `SteamStatsManager.IncrementArchitectDamage`, and
  `SaveManager.SaveRunHistory`. Each skip is logged ("Playback drives the run: … skipped."). The run loads with saving
  off, which already keeps `RunManager.OnEnded` from the rest, but its daily score upload stands outside that guard,
  and a daily tape recorded live keeps the save's `dailyTime`. Proof (2026-12-13, env `cn-drg-daily`): a copy of
  `25_11_2026_1P` with `dailyTime` put into its checkpoint saves (the route-A re-records have none, since they were made
  by a replay) replayed clean to its death, and the log shows `DailyRunUtility.UploadScore skipped`. Each method is
  patched on its own and only if the game has it (`DrivenRunGuards.Install`).

`--cairn-ui=SCRIPT` (headless, in a `-World cairn` env; `sts2env.ps1 check ENV -PlaybackArgs '--cairn-ui=…'`: the
check's own tapes are then ignored) drives Run History and the overlay through their buttons' `pressed` signals and
input actions pushed into the viewport (`nav:ui_left`, `press` = `ui_select`), and writes each action's panel state to
`checks\ui-TIME.txt` (with the screen shown: `map`, the overlay screen on top, `combat`, else the room), ending `UI
check: clean` or `N failure(s)`. Actions: `open` (the compendium, then its Run History button), `import:PATH` (Run History's Import), `pick:TEXT` (show the run whose tape's file name holds TEXT), `start:FLOOR[:POINT]` (click the floor's glyph and pick the chooser's point: the replay starts and is waited for), `select:FLOOR` (the glyph alone, the chooser left open; in a replay the overlay's strip), `glyph:FLOOR` (focus the glyph, for `nav:ui_select`), `replay` (the charm: from the start; after a `start:` it waits), `refused` (0.25.0: the charm clicked on a tape the mod build check refuses: no replay may start and the page must show the reason),
`step`, `to:RECORD[:back]` (or `to:end`: Steps to that record, writing at each of the watched player's picks which screen shows it; with `:back` a Back from and one into each, the screen and the divergences the same after; 0.34.0; the stops at a choice's options too, 0.35.0), `options[:off]` (the replay must, or must not, wait at a decision's options; 0.35.0), `screen:NAME` (the screen must be NAME, 0.34.0), `play:SECONDS` (Play, then Pause), `back`, `skip`, `stuck`, `details`, `speed:X`, `tempo` (the "As played"
button, 0.29.0), `timer[:recorded|:N]` (the run timer as the game reads it, written to the check file; `recorded`: it must
read the tape's time at the last performed record, N: N seconds, within a second), `seat:N` (Run History's icon of player N, 0.30.0), `watch:N` (the overlay's Watch as button of player N, 0.30.0), `page` (Run History's page whole: its selected player icon live and of the shown run, no "Out of date run history"; `quit` checks it when it comes back to Run History, 0.30.1), `entry:prev|next` (the newer or older page, as the screen's arrows, then `page`, 0.30.1), `floor:FLOOR[:POINT]`
(`POINT` `Room`, `Fight`, `Rewards`, `TurnK`: the chooser's button; without one the room's start), `point:POINT`, `floors`, `prevturn`, `nextturn`, `shines[:off]` (the pass that takes frozen card shines off runs at every frame: it must leave the game's own alone; 0.53.2), `cards` (each hand card node's state and effects, in the game's log), `hands` (a co-op chest's relic screen, waited for: the cursor shown, each hand's state written, a mouse motion the local hand must not follow; 0.31.6), `chest[:N|:closed]` (the treasure room as the replay waits: open, its relics on offer, the last awards over, N of the round's picks made; alone: as many as the tape has before the pick waited at; 0.34.3), `handsgone` (after a co-op chest's last award: every hand off the screen; 0.32.2), `kbmode` (the game's keyboard-only mode, as an arrow key sets it in a window; 0.32.2), `overlayfocus` (the overlay must hold the focus; 0.32.2), `focuswatch[:off]` (from there on any action fails when the focus leaves the overlay during it, even for a moment, or is gone at its end; 0.33.4), `gamefocus` (the focus must be on a control of the game's; 0.33.4), `mousemode` (the mouse is the input again; 0.34.2),
`key:KEY` (through the game's input: `key:F8`), `charm`, `quit` (the pause menu's Stop, 0.31.0), `pause`, `takeover` and `resume` (the Take over button, armed or called off), `handoff:MOVE` (`card`, `endturn`, `cardpick` or `rest` (a rest site's Smith, 0.34.0) after Take over: the run must be handed over and the overlay gone), `giveup` (a taken-over run given up through the pause menu, its confirmation and the game over screen, its quote the game's own, 0.31.0 and 0.31.1), `gameover[:abandon|combat|event|win]` (the game over screen's entry and quote, 0.31.1), `endscreen:history|menu` (the game over screen left through Continue and its last button, its label checked, 0.31.3), `pagetext:TEXT` (a label on Run History's page shows TEXT, 0.31.3), `try:MOVE` and `tryok:MOVE` (a move of the player's
own, `card`, `endturn`, `relicpick` (0.34.3: the first relic a chest offers), `chestclick` and `reward` (0.35.0: a closed chest; the last reward on the screen), `cardpick` (0.32.0: the first card on an open card reward's screen) or `deckpick` (0.33.2: the first card of a card selection on screen; 0.34.0: the hand's and a choice of up to three too), that the guard must refuse or let through), `nav:ACTION`, `press`, `focus:NAME`,
`expect:TEXT` (`+` for a space), `wait:SECONDS`, `picture` (with `-Windowed`: a picture of the window in `checks/ui-picture-TIME.png`), `autoslay:SEED` (the game's own AutoSlay, compiled into release builds with its command line off, plays a saved run from the main menu to its end and quits: a run the game writes a `.run` for, for Run History tests), `historyvs:TEXT` (after `open`: the run whose tape holds TEXT and has a `.run`, its tape-only page and the game's `.run` written as the game's JSON to `checks/history-SEED-tape.json` and `-run.json` and compared field by field; any difference fails) `migratevs:PATH` (a `.run` file outside, perhaps from an older game, read by `SaveMigrations` against the game's own load of its copy in the history folder, field by field) (`Ui/UiCheck.cs`). Run 2026-12-12 in `cn-ui-1` on 0QMW9DE588F4, the
daily 25_11_2026_1P and ER0ZY92QYFGU (floor 38's Battleworn Dummy, an event's fight): browser focus list → strip →
Replay, Step, Play, Back in a fight and into the previous room's map choice (map open), seeks by the strip both ways and
to a fight's rewards, to an event's fight and back into the event, F2 and the charm, the stuck line and Skip, the
tape's end and Back from it, Quit; clean. Before Recorder 1.7.0 and Playback 0.13.0, in an env with the Recorder's `record_unsaved_runs` on (`sts2env.ps1` sets
it at each launch), the Recorder records these replays under the tape's name: pick the tape by its source
(`pick:0QMW@imported`).

`Playback.Check script <tape> [record]` prints the replay script (each step's role), `save <tape> <record>` a
checkpoint's save JSON, `records <tape> FROM TO` the records in CBOR diagnostic notation (saves and dumps by size;
headers and payloads can hold net IDs: write it to a file in `tapes\`, never into a commit), `leftovers <tape>` each
fight-end checkpoint's key 6 beside the next checkpoint's (players by slot; from Recorder 1.6.0 on they agree except
across a resume, which resets them). `strip <tape>` prints the
overlay's floor strip, `builds <tapes or folders> [--game=vX.Y.Z] [--mod=ID@VERSION[@nogameplay]]…` each tape's game version and mods (header keys 2, 3, 130) and, with `--game`, the mod build check against that game (0.25.0), `shelf <folder>` the tapes' rows, `history <folder> [history folder]` the runs Run History lists (each with its `.run` or not), `history <tape>` a tape-only run's floors and end as the converter makes them, `fights <tapes or folders>` each fight's decisions and turns (one tape: each turn's first decision; several: the distribution, `docs/TURN-SEEKS.md` section 2).

## T0

`powershell -ExecutionPolicy Bypass -File playback\t0.ps1` (about 10 s): builds `tools\Playback.Check` and runs its
`selftest` (synthetic tapes written through `Cairn.Tape`: index, floors, room vs fight-end checkpoints, a rollback's
superseded checkpoint, a tape in progress read with its tail, counters, refused encodings, save facts, check lines,
a co-op seat's script (and watched as another seat), Sessions' echoes, a replay from a fight-end checkpoint, the tapes' rows, Run History's runs and a tape-only run's history, the floor strip,
openings and the choices they asked for, an older tape refused, a newer one (an unknown must-understand capability flag) refused and an unknown may-ignore one played, the mod build check's comparison, the console commands that may run,
saves and whole tapes that must be refused, 25,000 records of each kind in little time),
then `build.ps1` (warnings are errors) and `../tools/binding-check` on every game version the build is for. `Playback.Check info
<tape>` lists a tape's room checkpoints as a seek sees them.
