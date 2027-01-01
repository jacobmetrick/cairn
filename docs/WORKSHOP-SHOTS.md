# Workshop screenshots and video: the shot list

For step 5 of `docs/WORKSHOP-READINESS.md`, before the two items go public. Written 2026-12-18.

**The eight screenshots are taken** (retaken 2026-12-20 for the author's own tape glyph and Play and Take over keeping their icons: Playback 0.53.6, Recorder 1.28.0, 1920x1080,
envs `cn-shots-111` and `cn-shots-115`; shot 8 with Recorder 1.28.1, both copies made with `-Spirebird none`): the main checkout's git-ignored
`tapes\shots\final\`, named by the numbers below, with `all-eight.png` as an overview. The sets before it are in `tapes\shots\final-0.53.1\` (and `chinese-0.53.1\`) and `tapes\shots\final-0.50.10\`.
**The video is recorded again too** (2026-12-20, Playback 0.53.6; the user approved the cut): `tapes\shots\video\cairn-video-3.mp4`, 75 seconds, on YouTube: https://youtu.be/C88gYxpmRag (2026-12-20). Its clips and
scripts are in `tapes\shots\video\raw-0.53.6\` (`CLIPS.txt` says which is which; `make.ps1` renders it, about 7 minutes). The co-op copy gets the tape alone: with the Steam run's `.run` file,
Run History stops with an error in a copy that runs without Steam. It and the new screenshots are on both item pages since 2026-12-21 (Playback 0.53.6, Recorder 1.28.1; the files as uploaded: `tapes\shots\steam-0.53.6\again\`), in place of the video named next. The user went through them the same day and left out two repeats: Take over (the same fight as shot 1; the video shows it) and Show tape file (the same page as shot 2). **The video is recorded and cut** (2026-12-19): `tapes\shots\video\cairn-video-2.mp4`, 73 seconds, recorded again the same day with the new VHS display; the user approved it. It is on YouTube, unlisted until the items go public (2026-12-19): https://youtu.be/yXJHNveBl3I. The one before it (`cairn-video.mp4`, 66 seconds, the display without the turn counter) is kept beside it: don't upload that one.

## Set-up

- **The build that goes public.** Retake a shot if what it shows changes; shot 8 shows the Recorder's version, so take it again for the upload.
- **Test copies of the game**, one per game version (a tape only replays on its own), with Cairn's two mods and no others, never the real game.
- **Window:** 1920x1080 (`window_size` in the copy's `settings.save`; a new copy has 960x600), the game in English, the mouse away from the
  middle: a character under it shows its tooltip.
- **Pictures without hands:** `sts2env.ps1 check ENV -NoSim -Windowed -PlaybackArgs "--cairn-ui=open,pick:SEED,start:FLOOR:TurnN,wait:3,picture,quit"`
  saves the game's own picture, with nothing else of the screen in it, to Playback's `checks\ui-picture-*.png`. The other look:
  `"overlay_skin": "sts2"` in Playback's `config.json`.
- **Nothing private in frame:** no Steam names or pictures, overlays, notifications, desktop or file paths. The Steam co-op tape shows "Player 1" and
  "Player 2" only.
- **PNG** for screenshots. Crop only whole edges, and don't retouch: the pictures must show the mod as it is.

**The scripts of the set of 0.53.1** (each step's landing checked; `mousemode` leaves no button lit):
- Played solo, shots 2, 3, 1, 5, 4, 8 and `zh-1`: `open,pick:4D01K392AJNX,wait:2,picture,select:17,wait:1,picture,start:17:Turn3,mousemode,wait:4,picture,quit,start:5:Turn2,attention,mousemode,wait:3,picture,attention,quit,menu,menu,mods:CairnPlayback,focus:CairnSkinSts2,press,menu,open,pick:4D01K392AJNX,start:17:Turn3,mousemode,wait:4,picture,quit,menu,menu,mods:CairnPlayback,focus:CairnSkinVhs,press,menu,mods:CairnRecorder,mousemode,wait:2,picture,menu,language:zhs,open,pick:4D01K392AJNX,start:17:Turn3,mousemode,wait:4,picture,quit,menu,menu,language:eng`
- Steam co-op, shot 6: `open,pick:ZA1D8XB8TS64,start:16:Turn2,wait:2,watch:1,wait:2,nextturn,mousemode,wait:4,picture,quit` (`floor:16:Turn3` would leave the turn chooser open).
- Shot 7, and `zh-2` the same after `language:zhs`: `open,pick:ZA1D8XB8TS64,start:16:Turn2,wait:2,floor:14,wait:3,attention,mousemode,wait:3,picture,attention,quit` (the tape opens as player 2).

## Tapes

All are in the git-ignored `tapes\` folder of the main checkout.

| Name here | Tape | Game | What it is |
|---|---|---|---|
| **Played solo** | `hand-v0111-2026-12-18\3-final\4D01K392AJNX…1797652012` | v0.111.1 | Regent, 20 floors, played by hand: Attention, decision times, a true run timer |
| **Steam co-op** | `steam-coop-2026-12-18\mac\ZA1D8XB8TS64…1797649667` | v0.115.0 | Ironclad and Silent, 19 floors, played by hand over Steam: Attention of both, a true run timer |

**Only tapes with the player's own times** (the user, 2026-12-19). The first choice, two 48-floor wins of `rra22` (ER0ZY92QYFGU, F93W0Y8BBTWQ),
was recorded again from older tapes: its clock starts at 0:00 and showed a second act's boss at 6 seconds. The longest timed solo tape,
L865GRZWSP5A (52 floors, 42 minutes), is a console test with 63 relics and a four-card deck. Tapes of Recorders before 1.22.0 are refused by Playback.

## Screenshots

In the order they should appear on the page. **P** is Playback's item, **R** the Recorder's.

| # | Item | Shot | Tape and place | Must be visible |
|---|---|---|---|---|
| 1 | P | **The overlay in a boss fight**, VHS look | Played solo, floor 17 (Vantom), turn 3 | Boss, hand, the overlay with the Floors strip open |
| 2 | P, R | **Run History with the tape icon** | Played solo's page | The whole page, the icon under the portrait |
| 3 | P | **Choosing a turn** | Played solo's page, click floor 17 (Vantom) | The small panel with its 12 turns and End |
| 4 | P | **The Slay the Spire 2 look** | As shot 1, with Slay the Spire 2 picked first: main menu, Mods, Cairn Playback | The same moment as shot 1, so the two compare |
| 5 | P | **Attention** | Played solo, floor 5 (Shrinker Beetle), turn 2 | The Attention section open with several lines |
| 6 | P | **Co-op, Watch as** | Steam co-op, floor 16 (Vantom), watched as player 1, turn 3 | Both characters, the boss, the Watch as row |
| 7 | P | **Attention at a shop, in co-op** | Steam co-op, floor 14 (the merchant), watched as player 2, before the first purchase | The shop, its "Shop: …" line, what each player looked at |
| 8 | R | **The Recorder's settings** | Main menu, Mods, Cairn Recorder | Its check boxes |

Two shots of the Chinese interface (retaken with Playback 0.53.1, 2026-12-19; main checkout, `tapes\shots\chinese\`), for the user to choose from: `zh-1-boss-fight.png` (as shot 1) and
`zh-2-coop-shop.png` (as shot 7, watched as player 2). Steam has one set of pictures for all languages, so one goes at its end, with a caption such as "Simplified Chinese interface".

The Recorder has nothing on screen during a run, so its page gets shots 2 and 8, and shot 1 with a caption saying
that Cairn Playback is showing a run the Recorder taped.

## Video: one clip, about a minute

Cut on 2026-12-19 from seven clips the user recorded by hand (Playback 0.53.1, Recorder 1.28.0). No voice; a short caption for each
part; the game's music off, its sound effects on. It goes on YouTube (Steam takes a YouTube link on the item page) and needs the user's own account.

| Time | Shows | Tape and place | Caption |
|---|---|---|---|
| 0–6 s | Run History, the tape icon clicked, the replay opens | Played solo | Every run you play, on tape |
| 6–14 s | Cards played at 2 a second, then at 5.66 | Played solo, floor 17, turns 3 and 4 | Watch it again, at any speed |
| 14–25 s | Step three times, then Back three times | The same fight, turn 3 | Step forward, step back |
| 25–36 s | Next turn twice, Previous turn twice | The same fight, turns 1 to 3 | Jump to any turn |
| 36–48 s | Floor 20 on the strip, then floor 5 | Played solo | Or to any floor |
| 48–58 s | Watch as: the Silent, then the Ironclad again | Steam co-op, floor 16, turn 1 | Co-op, from any seat |
| 58–73 s | Two Steps, two Backs, Take over, another card | Played solo, floor 17, turn 11 | Take over, and try another line |

Short cross-fades join the parts. Seeks and Backs run at their real speed, with no cuts inside them: the descriptions give times for both.

**Languages** (the user, 2026-12-19): the English captions are in the picture, as YouTube can't switch subtitles on for every viewer; Chinese is a
subtitle file for YouTube, `cairn-video-2.zh-Hans.srt` beside the video (Studio: the video, Subtitles, Add language, Chinese (Simplified), Upload file, With timing).
Its words are those of `workshop/description.schinese.txt`. `cut.ps1` also writes an English `.srt`: don't upload it, it would show each caption twice.

**To record or cut it again.** The clips are in `tapes\shots\video\raw-0.53.1\` (git-ignored; `raw\` is the old video's) with `cut.ps1`, which holds the cut points and the captions in
both languages and renders with Windows' own `Windows.Media.Editing` (no ffmpeg). Once with `-Sound`; `to-wav.ps1` and `louder.js` make `loud.wav` of that, about
ten times louder (the game at half volume is very quiet) and soft at the cuts; then without it, with `-Loud`. OBS recorded the game window alone: Game
Capture with its audio, 1920x1080 at 60 frames a second, hybrid MP4, F9 to start and stop, the cursor shown.
On Playback 0.53.1, wait 3 seconds after opening floor 17, turn 11 before the first Step (0.53.2 fixed what a quicker one broke).

**GIFs, optional.** Two parts work without sound as 5-second loops: the Backs (14–25 s) and the floor jump (36–48 s). We
found no official word on whether Steam's item pages play GIFs or how large they may be; try one while the item is still
private. They also suit the GitHub README and Discord.

## When done

- [ ] Every claim a caption makes matches the description.
- [ ] No names, pictures or paths of real people in any image or frame.
- [ ] Uploaded with "Add/edit images & videos" on each item page, in the order above.
- [ ] The box in `docs/WORKSHOP-READINESS.md` section 5 ticked.

## Cairn History (2026-12-31)

Six pictures, 1920x1080, taken in the env `cn-sync-115` with the UI script: `tapes\shots\history-0.1.0\` in the main checkout (the list, the grid and the filters are in `history-0.1.1\`, with the author's tape icon). In this order (the user: the list first): the list, the grid, a run's page with what was searched for, the filters, the card picker (two picked cards that belong together, not a starter card: Afterlife and Flatten), playing from a turn.
Wait 3 s after `mousemode`, until the game's "Mouse Detected" is gone, and use `key:Escape`, not `nav:ui_cancel`, to close what lies over a page. Retake them when the look changes.
