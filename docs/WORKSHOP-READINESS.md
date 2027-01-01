# Steam Workshop Readiness (Cairn Recorder & Cairn Playback)

Audit and packaging checklist against [Mega Crit's STS2 Mod Rules](https://megacrit.com/sts2-mod-rules/),
[Mega Crit's Content Policy](https://megacrit.com/content-policy/), and
[`megacrit/sts2-mod-uploader`](https://github.com/megacrit/sts2-mod-uploader) (checked against `0adc9fe`).

## 1. Automated & manual rule audit (R1–R5)

Both mods (`recorder/src/CairnRecorder`, `playback/src/CairnPlayback`) and shared sources (`src/Cairn.Tape`,
`src/Cairn.Mods`) are scanned automatically in `src/t0.ps1`, `recorder/t0.ps1`, and `playback/t0.ps1` on every T0 run.

| Rule | Status | Details |
|---|---|---|
| **R1 — C# or GDScript only** | Pass | Pure C# (`net9.0`). No native DLLs/binaries, no `[DllImport]` / `[LibraryImport]` / `NativeLibrary`, no packaged scripts. |
| **R2 — No launching or stopping programs** | Pass | Zero calls to `System.Diagnostics.Process` or `OS.ShellOpen` (`Back/CopyMeasure.cs` now uses `Environment.WorkingSet`). "Show tape file" on v0.115+ calls the game's own `ModStorage.ShowFolder()` (`src/Cairn.Mods/ModFiles.Game.cs`), which internally invokes the OS file manager; on older games it copies the folder path to the clipboard instead. Mega Crit's scanner accepted it (2026-12-18, section 4). |
| **R3 — No runtime code loading / generation** | Pass (1 note) | Zero `Assembly.Load*`, `LoadResourcePack`, `DynamicMethod`, `AssemblyBuilder`, `TypeBuilder`, MonoMod `DynamicMethodDefinition`, or Roslyn calls. All patches are attribute-based Harmony patches. Note: `playback/src/CairnPlayback/AssetLoadKeepAlive.cs` imports `System.Reflection.Emit` solely for Harmony transpiler `OpCodes` (matching/inserting IL instructions in a Harmony transpiler, which R3 permits). |
| **R4 — No hidden or obfuscated code** | Pass | Plain un-obfuscated C# assemblies built cleanly in Release configuration with MIT `LICENSE.txt`. |
| **R5 — Dedicated mod storage (`ModStorage`)** | Ready | All mod-owned data (`tapes/`, `config.json`, `names.json`, `checks/`, `logs/`, `scratch/`) uses `ModStorage.For(modId)` on v0.115+ via `src/Cairn.Mods/ModFiles.Game.cs` (plain files in the identical `mod_data/<id>-<hash>/` folder on v0.111 and v0.114). Remaining outside reads are isolated behind `Cairn.Mods.IOutsideFiles` (`src/CLAUDE.md` "Outside reads") and can be switched off in one line if R5 enforcement blocks them. |
| **Network / privacy** | Pass, one point to watch | Recorder: no network code. Playback: `HttpClient` in one file (`Core/TapeDownload.cs`, from 0.55.0), used only when the player pastes a link and presses Download (`docs/design/tape-downloads.md`); T0 refuses network code anywhere else. Rule 3 allows downloading data; the rules say nothing on web requests themselves, so a review may ask. Tapes never write Steam IDs (format spec 5.14, capability 14). The Workshop page says when Playback goes online. |
| **Content policy** | Pass | Free, open source (MIT), no monetization/paywalls, no Mega Crit branding, explicit unofficial-mod disclaimer in both descriptions. |

## 2. Manifest & dependency design

- **Single-sourced versions:** `<Version>` in `recorder/src/CairnRecorder/CairnRecorder.csproj` and
  `playback/src/CairnPlayback/CairnPlayback.csproj` is stamped into the packaged manifests by `recorder/build.ps1` and
  `playback/build.ps1`, and asserted equal to the committed `content/<Mod>/<Mod>.json` manifests in `recorder/t0.ps1`
  and `playback/t0.ps1`.
- **`min_game_version`:** Both `recorder/build.ps1` and `playback/build.ps1` stamp the oldest game version the one build is for
  (`CairnGameLines`; `0.111.0` now). The mods themselves refuse a newer one than they are for.
- **Companion relationship (`dependencies: []`):** STS2's loader (`ModManager.TryLoadMod`) treats manifest `dependencies`
  as hard requirements with no optional mode. Keeping `dependencies: []` in `CairnPlayback.json` lets players import and
  watch shared tapes without installing Recorder. Link the two mods in their Workshop descriptions (and optionally via
  Steam Workshop's Required Items once Recorder has a published Workshop ID).
- **`affects_gameplay: false`:** Both manifests declare `affects_gameplay: false`. Recorder observes runs without
  changing gameplay; Playback replays are unsaved, non-profile runs that cannot alter a player's normal progression or
  co-op lobbies. Confirm during private-upload review if Mega Crit has any feedback on Playback's flag.

**Public since 2026-12-20** (both items, made public by the user): Cairn Recorder 1.28.0 and Cairn Playback 0.53.2.

## 3. Packaging & upload workflow (`sts2-mod-uploader`)

`sts2-mod-uploader` (v0.4.0, read at `0adc9fe`) has no local rule scanner: `upload` sends a workspace to the Steam
Workshop, and `status` asks `modstatus.megacrit.com` for the review result (not seen, waiting, approved, or not approved
with rule numbers). The sources are in `recorder/workshop/` and `playback/workshop/`: `workshop.json` (`"visibility":
"public"` since the launch on 2026-12-20; a first upload starts with `"private"`), `description.txt`, `image.png` and, once an item exists, `mod_id.txt`.

| Item | Workshop ID |
|---|---|
| Cairn Recorder | [3858283570](https://steamcommunity.com/sharedfiles/filedetails/?id=3858283570) |
| Cairn Playback | [3858288988](https://steamcommunity.com/sharedfiles/filedetails/?id=3858288988) |
| Cairn Sync | [3866212214](https://steamcommunity.com/sharedfiles/filedetails/?id=3866212214) |
| Cairn History | [3867595097](https://steamcommunity.com/sharedfiles/filedetails/?id=3867595097) |

**The steps of a release are in `docs/RELEASE-CHECKLIST.md`** (`tools\release.ps1` does the scripted ones). An upload needs the
user's yes each time. What is particular to this stage:

- **A new item** (a first upload, not in `release.ps1`, which reads the item's number for the tag before it uploads and stops): stage with `tools\stage-workshop.ps1`, `ModUploader.exe upload -w
  <workspace>`, then copy the new `mod_id.txt` into `<mod>/workshop/` and commit it.
- **Before going public**, delete all GitHub releases but the newest of each mod and tidy the items' old change notes (`docs/RELEASE-CHECKLIST.md`, "Going public").
- **Go public** only after both mods are `approved`, private Workshop subscription testing passes in
  real Steam, and pre-launch items (second real Steam co-op run, current-version regression sweep) are complete. Bug reports at
  launch go through the Cairn Discord server (https://discord.gg/7YFtcpJ8Bk), not a server of ours (the user, 2026-12-17): the description says
  where to report and what a tape holds (every player's actions, teammates' included; mods and versions; map drawings;
  no Steam IDs).

What the uploader does (its source, and the first upload, 2026-12-18):
- Everything in `content\` is uploaded. The game searches an item's folders and takes every `.json` in them for a mod
  manifest, so `content\<ModId>\` works and no other `.json` may be there.
- **Tags** are Steam's own list for the game: "QoL" and "Utility" are on it, "Quality of Life" is not.
- **Branches:** every upload sets `minBranch` / `maxBranch`, empty when the keys are missing, so an upload probably
  clears a range set on the item's web page (not tested). We leave them out. In game v0.115 a branch outside the range
  only adds an error to the mod's entry and it still loads; the manifest's `min_game_version` is what keeps it off an
  older game.
- **Steam must be signed in on this PC, with no game open on the account elsewhere.** The uploader counts as running the
  game: with another computer in a game, Steam logged this one out ("Logged In Elsewhere") and `CreateItem` failed with
  `k_EResultNotLoggedOn` until Steam was restarted.
- **New items are rate limited by Steam:** Playback's `CreateItem`, minutes after the Recorder's, failed with
  `k_EResultRateLimitExceeded`. Neither failure made an item. An error after "Uploading … with item ID" is different: the
  item exists but `mod_id.txt` is not written, so retry with `--id <item ID>` or a second item is made.
- A new item says "awaiting approval by moderators" on its page, besides its own visibility, and for a while that Steam's
  automated content check has yet to look at it.

### The Chinese descriptions (the user, 2026-12-19)

`recorder/workshop/description.schinese.txt` and `playback/workshop/description.schinese.txt` are full Simplified Chinese
translations of `description.txt` (4,701 and 5,351 bytes; English and Chinese together would pass Steam's 8000). They are
machine-translated and were checked by an independent AI back-translation; no native speaker has reviewed them, and each
says so at the top ("auto-translated, the English version takes precedence", and that the mods' Chinese interface is machine-translated too).

Steam keeps a title and description per language. Mega Crit's uploader (v0.4.0) can't set the language, so
`stage-workshop.ps1` leaves these files out and `tools/workshop-text` sends them, with the titles in
`title.schinese.txt` ("Cairn Recorder 对局录制", "Cairn Playback 对局回放"; the user, 2026-12-19):

```powershell
powershell -ExecutionPolicy Bypass -File tools\workshop-text\workshop-text.ps1          # compares, changes nothing
powershell -ExecutionPolicy Bypass -File tools\workshop-text\workshop-text.ps1 -Apply   # sets the Chinese (needs the user's yes each time)
```

By hand instead: "Edit title & description" on the item page, Language: Simplified Chinese, paste both, Save.

**When `description.txt` changes**, T0 fails until `description.schinese.txt` is updated and marked as reviewed
(`workshop-text.ps1 -Reviewed`); `release.ps1 -Upload` sets the Chinese after each upload. Setting it sends the item back to
"Waiting to be checked" even when no mod file changed (2026-12-19).

- [x] Set on Cairn Recorder (2026-12-19): read back as sent, the English unchanged.
- [x] Set on Cairn Playback (2026-12-19), the same.
- [ ] After the first upload that follows: the Chinese text is still there. Steam's docs say an update that sets no language
  counts as English, but not that the other languages are kept.
- [x] A player whose language has no version sees the default text (seen on other mods' pages, 2026-12-19).

What others do (the 60 most-subscribed items, 2026-12-19): 33 have a separate Simplified Chinese description, 28 of them with
a different title there too; 16 more put Chinese and English in one description (13 with Chinese first); 5 are Chinese only.
Next come Traditional Chinese (11 items), Japanese and Korean (8 each); no other language checked is on more than 4.

## 4. The first private upload (2026-12-18)

- [x] **Thumbnails** (1024×1024 PNG, under 1 MB each), and the workspace layout, checked against the uploader's source
  and template.
- [x] **Cairn Recorder 1.26.0** uploaded, built from `8814e07`. Its page shows "Current visibility: Hidden", and the
  image, tags and the description's BBCode display properly; without a sign-in Steam says there is no such item.
- [x] **Cairn Playback 0.49.0** uploaded from the same commit, about ten minutes after the rate limit refused it;
  its page shows the same.
- [x] **Review result** (`status`): both approved, no rules named, within 50 minutes of the Recorder's upload (the
  Recorder "Waiting to be checked" after half an hour). So private items are reviewed, which no page of Mega Crit's or
  Steam's says, and `ModStorage.ShowFolder()` (R2) and `AssetLoadKeepAlive.cs`'s transpiler `OpCodes` (R3) pass today's
  scanner. It says little about file storage: the rules page says rule 5 is not enforced for now. Each update is
  reviewed again, and the scanner changes, so ask for the `status` after every upload.
- [x] **Link the two mods** in each other's description ("Companion Mod"), by the IDs above: in the text since 2026-12-18,
  on Steam with the next upload. Others can open the links once the items are public.

## 5. On Steam, after the private upload and before going public

The descriptions (`recorder/workshop/description.txt`, `playback/workshop/description.txt`) are in Steam's BBCode
(`[h2]`, `[list]`, `[b]`, `[url=…]`); check they render on the item pages. Then, on each item page (the user, 2026-12-17):

- [ ] **Screenshots and a short video** (shot list: `docs/WORKSHOP-SHOTS.md`; the eight screenshots are taken and chosen, retaken with Playback 0.53.1, 2026-12-19; the video, recorded again with 0.53.1, is cut and approved the same day, `tapes\shots\video\cairn-video-2.mp4`, on YouTube as https://youtu.be/yXJHNveBl3I, unlisted: make it public with the items). Add them with the item page's "Add/edit images & videos": Run History with the
  tape icon and Show tape file; the overlay mid-fight (both skins); the floor strip; Back and turn seeks; Watch as in
  co-op; the Attention panel. Steam takes images and YouTube videos there; record a short clip of a seek and a Back.
- [x] (done 2026-12-19, Cairn Sync 2026-12-29) **A pinned "Report problems here" discussion** on each item, pointing to the Discord server's #bug-reports and
  saying how to attach a tape, for players who stay on Steam.
- [x] **Check the description's claims in the Steam test** (2026-12-18, Recorder 1.27.2, Playback 0.50.8). Over Steam, v0.115.0, a Mac hosting
  with the Recorder: a PC with no mods at all joined and played two fights; Cairn was added on the PC mid-run and it rejoined; then taken out, and it rejoined
  and played on. Only the host's game writes a co-op run's save, so the save was checked in a solo run on v0.111.1: with both mods
  taken out mid-run, Continue and Save and Quit changed only what the game itself writes at each Continue (`num_reloads`, `can_modify`).
  Every overlay button is reached by the keyboard. **Left: a controller** (none at hand).
- [ ] **Upload a new build when the game's version moves on.** Each item holds one build, for every game version in
  `CairnGameLines` (v0.111, v0.114 and v0.115 now; `docs/design/game-versions.md`). On a newer one both mods switch themselves off
  until a build that knows it is uploaded, and say so only in the game's log.
  Steam can keep one version of an item per game branch (`ISteamUGC::SetRequiredGameVersions`): branches are Steam's
  (`public`, `public-beta`), not game versions. Mega Crit's uploader passes `minBranch` / `maxBranch` from
  `workshop.json` through, but its template README says they "seem to have weird behavior" and to prefer setting them on
  the item's web page. So a public build and a beta build can share one item by branch; untested.

## 6. Updates since going public

- **Playback 0.58.0, uploaded 2026-12-24** (19:12 Pacific; tag `playback-v0.58.0` on `e344657`; in place of 0.53.6), with new English and Chinese texts. It is the first version that goes online (Open from link),
  so its review is the first of a web request. Steam's public API and the change notes show an update at once; the item page keeps the approved version's text and size until the review passes.
  **Approved** the same evening, within 30 minutes and with no rules named; the item page then showed the new text in both languages, the video and all pictures. The user then tried it in the real game, through Steam: "It works" (asked to try the controller with Steam Input and a Discord link; no list of single controls).
- With Playback 0.58.0 the Recorder stayed at 1.28.1.
- **Recorder 1.29.0 and Playback 0.59.0, uploaded 2026-12-25** (UTC; tags `recorder-v1.29.0` and `playback-v0.59.0` on `f68b0e4`; solomon passed on that commit): a name the player types for their tapes
  (`design/player-name.md`). Both pages, English and Chinese, now say a tape holds a name only if the player entered one. **Both approved** within 30 minutes, no rules named; the pages show the new texts in both languages. Left: both in the real game, `UI-MANUAL-TESTS.md` AE by hand.
- **Playback 0.59.2, uploaded 2026-12-26** (UTC; tag `playback-v0.59.2` on `354df00`; solomon passed on `cacf75a`, the same mod code): two co-op replay fixes and the tape folder path copied by "Show tape file". 0.59.1 was never uploaded.
  The Recorder stayed at 1.29.0, the texts are unchanged. **Approved** within an hour, no rules named. Left: the button clicked and the path pasted in the real game (`UI-MANUAL-TESTS.md` AC8).
- **Playback 0.59.3, uploaded 2026-12-27** (UTC; tag `playback-v0.59.3` on `bd3e4ea`; solomon passed on that commit): a replay fast-forwarded through a shop with thousands of purchases no longer freezes and crashes the game.
  The Recorder stayed at 1.29.0, the texts are unchanged. **Approved** within about half an hour, no rules named.
- **Playback 0.59.5, uploaded 2026-12-28** (UTC; tag `playback-v0.59.5` on `1b78a23`; solomon passed on that commit): Play at high speed gives the game a frame between decisions, so a shop with thousands of purchases
  no longer runs in one frame; and no line says who played a run (0.59.4, never uploaded). The Recorder stayed at 1.29.0, the texts are unchanged. **Approved** within half an hour, no rules named.
- **Recorder 1.30.0, uploaded 2026-12-29** (UTC; tag `recorder-v1.30.0` on `94dd7d5`; solomon passed on that commit): it notes on the player's computer which game profile each new tape was played on
  (`data/tape-profiles.json`, `../src/CLAUDE.md`). Playback stayed at 0.59.5, the texts are unchanged. **Approved** within 35 minutes, no rules named. Left: seen in the real game, and in co-op.
- **Cairn Sync 0.1.0, uploaded 2026-12-30** (UTC; tag `sync-v0.1.0` on `0b6a87a`; solomon passed on that commit): the first version, a new **private** item. Uploaded and tagged by hand, as every first upload. **Approved** within 40 minutes, no rules named.
  Tried by the user in the real game against their own server the same day: it works. **Public** since 2026-12-30, after Playback 0.60.0 was approved.
- **Playback 0.60.0, uploaded 2026-12-30** (UTC; tag `playback-v0.60.0` on `5b2bd38`; solomon passed on `0b6a87a`, the same mod code): runs Cairn Sync brought are listed in Run History, and a made-up tape can no longer take up memory.
  The page names Cairn Sync, in both languages. **Approved** within half an hour, no rules named. Left: seen in the real game with a run from another computer.
- **Playback 0.61.0 and Cairn Sync 0.2.0, uploaded 2027-01-01** (UTC; tags `playback-v0.61.0` and `sync-v0.2.0` on `16e8490`; solomon passed on that commit): the doors that Cairn History uses, and all runs of the player's other
  computers in the game's own Run History. Both texts are new, in both languages. The Recorder stayed at 1.30.0. **Both approved** within 40 minutes, no rules named.
- **Cairn History 0.1.0, uploaded 2027-01-01** (UTC; tag `history-v0.1.0` on `16e8490`): the first version, a new item, private at first, uploaded and tagged by hand. Its six pictures went onto the page the same evening
  (`docs/WORKSHOP-SHOTS.md`). **Approved** within an hour and a half, no rules named, and **public** since then, with the user's yes. A change of visibility sends the page to the review again; visitors see the approved version meanwhile.
- **Cairn History 0.1.1, uploaded 2027-01-01** (UTC; tag `history-v0.1.1` on `64bfbb8`; solomon passed on that commit): the author's own tape icon, a search by `score:` says that run files have none, and "1 floor" and "1 run" in place of their
  plurals. The texts are unchanged. **Approved** within 40 minutes, no rules named. Pictures 1, 2 and 4 on the page were then replaced by ones with the new icon, with the user's yes, which sent the page to the review again.
