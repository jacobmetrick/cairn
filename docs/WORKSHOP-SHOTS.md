# Workshop screenshots and video: the shot list

For step 5 of `docs/WORKSHOP-READINESS.md`, before the two items go public. Written 2026-12-18.

**The ten screenshots are taken** (2026-12-19, Playback 0.50.10, Recorder 1.27.3, 1920x1080): the main checkout's git-ignored
`tapes\shots\final\`, named by the numbers below, with `all-ten.png` as an overview. The user has not judged them yet. The video is still to be made.

## Set-up

- **The build that goes public.** Retake a shot if what it shows changes; shot 9 shows the Recorder's version, so take it again for the upload.
- **Test copies of the game**, one per game version (a tape only replays on its own), with Cairn's two mods and no others, never the real game.
- **Window:** 1920x1080 (`window_size` in the copy's `settings.save`; a new copy has 960x600), the game in English, the mouse away from the
  middle: a character under it shows its tooltip.
- **Pictures without hands:** `sts2env.ps1 check ENV -NoSim -Windowed -PlaybackArgs "--cairn-ui=open,pick:SEED,start:FLOOR:TurnN,wait:3,picture,quit"`
  saves the game's own picture, with nothing else of the screen in it, to Playback's `checks\ui-picture-*.png`. The other look:
  `"overlay_skin": "sts2"` in Playback's `config.json`.
- **Nothing private in frame:** no Steam names or pictures, overlays, notifications, desktop or file paths. The Steam co-op tape shows "Player 1" and
  "Player 2" only.
- **PNG** for screenshots. Crop only whole edges, and don't retouch: the pictures must show the mod as it is.

## Tapes

All are in the git-ignored `tapes\` folder of the main checkout.

| Name here | Tape | Game | What it is |
|---|---|---|---|
| **Silent win** | `rra22\ER0ZY92QYFGU…1797428252` | v0.114.0 | Silent, 48 floors, won. A custom Sealed Deck run |
| **Defect win** | `rra22\F93W0Y8BBTWQ…1797428383` | v0.114.0 | Defect, 48 floors, won, with close fights. Also Sealed Deck |
| **Played solo** | `hand-v0111-2026-12-18\3-final\4D01K392AJNX…1797652012` | v0.111.1 | Regent, 20 floors, played by hand: Attention, decision times, a true run timer |
| **Steam co-op** | `steam-coop-2026-12-18\mac\ZA1D8XB8TS64…1797649667` | v0.115.0 | Ironclad and Silent, 19 floors, played by hand over Steam: Attention of both, a true run timer |

The two wins were recorded again from older tapes. They hold almost nothing for Attention, "As played" is dimmed on
them, and their run timer starts at 0:00. The first list's hand-played tapes (177V1Z0CN13T, 9DW7SEPGPVPS) are from Recorders before
1.22.0, which Playback refuses.

## Screenshots

In the order they should appear on the page. **P** is Playback's item, **R** the Recorder's.

| # | Item | Shot | Tape and place | Must be visible |
|---|---|---|---|---|
| 1 | P | **The overlay in a boss fight**, VHS look | Silent win, floor 33 (The Insatiable), turn 3 | Boss, hand, the overlay with the Floors strip open |
| 2 | P, R | **Run History with the tape icon** | Silent win's page | The whole page, the icon under the portrait |
| 3 | P | **Choosing a turn** | Silent win's page, click floor 7 (Phantasmal Gardeners) | The small panel with the turns and End |
| 4 | P | **The Slay the Spire 2 look** | As shot 1, with Slay the Spire 2 picked first: main menu, Mods, Cairn Playback | The same moment as shot 1, so the two compare |
| 5 | P | **Attention** | Played solo, floor 5 (Shrinker Beetle), turn 2 | The Attention section open with several lines |
| 6 | P | **Co-op, Watch as** | Steam co-op, floor 16 (Vantom), watched as player 1, turn 3 | Both characters, the boss, the Watch as row |
| 7 | P | **Attention at a shop, in co-op** | Steam co-op, floor 14 (the merchant), watched as player 2, before the first purchase | The shop, its "Shop: …" line, what each player looked at |
| 8 | P | **Take over** | Defect win, floor 33 (Knowledge Demon), turn 2, where the player is at 20 of 75 HP | The Take over button, lit |
| 9 | R | **The Recorder's settings** | Main menu, Mods, Cairn Recorder | Its check boxes |
| 10 | R | **Show tape file** | Played solo's page | The button only. Don't photograph the file window: it shows the Windows user name |

The Recorder has nothing on screen during a run, so its page gets shots 2, 9 and 10, and shot 1 with a caption saying
that Cairn Playback is showing a run the Recorder taped.

## Video: one clip, 45 to 60 seconds

No voice; a short caption for each part. Record at 1920x1080 and 60 frames a second, with the game's music off and its
sound effects on. Steam co-op is another game version, so its part is recorded in another test copy. It goes on YouTube (Steam takes a YouTube link on the item page) and needs the user's own account.

| Time | Show | Tape and place | Caption |
|---|---|---|---|
| 0–6 s | Run History, click the tape icon, the replay opens | Silent win | Every run you play, on tape |
| 6–16 s | Play a few cards at 2 a second, then faster | Silent win, floor 33 | Watch it again in the game |
| 16–26 s | Back four or five times, then Step forward | The same fight | Step back, one decision at a time |
| 26–34 s | Next turn, next turn, previous turn | The same fight | Jump to any turn |
| 34–42 s | Click floor 48 on the strip, then floor 7 | Silent win | Or any floor, in about a second |
| 42–50 s | Watch as: switch to each player | Steam co-op, floor 16 | Co-op, from any seat |
| 50–58 s | Take over, play a card of your own | Defect win, floor 33 | Take over and try another line |

Show the seeks and Backs at their real speed, with no cuts inside them: the descriptions give times for both.

**GIFs, optional.** Two parts work without sound as 5-second loops: the Backs (16–26 s) and the floor jump (34–42 s). We
found no official word on whether Steam's item pages play GIFs or how large they may be; try one while the item is still
private. They also suit the GitHub README and Discord.

## When done

- [ ] Every claim a caption makes matches the description.
- [ ] No names, pictures or paths of real people in any image or frame.
- [ ] Uploaded with "Add/edit images & videos" on each item page, in the order above.
- [ ] The box in `docs/WORKSHOP-READINESS.md` section 5 ticked.
