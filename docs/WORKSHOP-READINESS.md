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
| **R2 — No launching or stopping programs** | Pass (1 review check) | Zero calls to `System.Diagnostics.Process` or `OS.ShellOpen` (`Back/CopyMeasure.cs` now uses `Environment.WorkingSet`). "Show tape file" on v0.115+ calls the game's own `ModStorage.ShowFolder()` (`src/Cairn.Mods/ModFiles.Game.cs`), which internally invokes the OS file manager; on v0.114 it copies the folder path to the clipboard instead. Verify on a private upload via `ModUploader status` that the scanner accepts `ModStorage.ShowFolder()`. |
| **R3 — No runtime code loading / generation** | Pass (1 note) | Zero `Assembly.Load*`, `LoadResourcePack`, `DynamicMethod`, `AssemblyBuilder`, `TypeBuilder`, MonoMod `DynamicMethodDefinition`, or Roslyn calls. All patches are attribute-based Harmony patches. Note: `playback/src/CairnPlayback/AssetLoadKeepAlive.cs` imports `System.Reflection.Emit` solely for Harmony transpiler `OpCodes` (matching/inserting IL instructions in a Harmony transpiler, which R3 permits). |
| **R4 — No hidden or obfuscated code** | Pass | Plain un-obfuscated C# assemblies built cleanly in Release configuration with MIT `LICENSE.txt`. |
| **R5 — Dedicated mod storage (`ModStorage`)** | Ready | All mod-owned data (`tapes/`, `config.json`, `names.json`, `checks/`, `logs/`, `scratch/`) uses `ModStorage.For(modId)` on v0.115+ via `src/Cairn.Mods/ModFiles.Game.cs` (plain files in the identical `mod_data/<id>-<hash>/` folder on v0.114). Remaining outside reads are isolated behind `Cairn.Mods.IOutsideFiles` (`src/CLAUDE.md` "Outside reads") and can be switched off in one line if R5 enforcement blocks them. |
| **Network / privacy** | Pass | Zero `HttpClient`, `WebClient`, `TcpClient`, `UdpClient`, or `Socket` usage in v1. Tapes never write Steam IDs (format spec 5.14, capability 14). When in-game bug reporting (`docs/design/reports-and-sharing.md` §3) is added later to Playback, its Workshop description must document what is sent and when; Recorder stays offline. |
| **Content policy** | Pass | Free, open source (MIT), no monetization/paywalls, no Mega Crit branding, explicit unofficial-mod disclaimer in both descriptions. |

## 2. Manifest & dependency design

- **Single-sourced versions:** `<Version>` in `recorder/src/CairnRecorder/CairnRecorder.csproj` and
  `playback/src/CairnPlayback/CairnPlayback.csproj` is stamped into the packaged manifests by `recorder/build.ps1` and
  `playback/build.ps1`, and asserted equal to the committed `content/<Mod>/<Mod>.json` manifests in `recorder/t0.ps1`
  and `playback/t0.ps1`.
- **`min_game_version`:** Both `recorder/build.ps1` and `playback/build.ps1` stamp the oldest game version the one build is for
  (`CairnGameLines`; `0.114.0` now). The mods themselves refuse a newer one than they are for.
- **Companion relationship (`dependencies: []`):** STS2's loader (`ModManager.TryLoadMod`) treats manifest `dependencies`
  as hard requirements with no optional mode. Keeping `dependencies: []` in `CairnPlayback.json` lets players import and
  watch shared tapes without installing Recorder. Link the two mods in their Workshop descriptions (and optionally via
  Steam Workshop's Required Items once Recorder has a published Workshop ID).
- **`affects_gameplay: false`:** Both manifests declare `affects_gameplay: false`. Recorder observes runs without
  changing gameplay; Playback replays are unsaved, non-profile runs that cannot alter a player's normal progression or
  co-op lobbies. Confirm during private-upload review if Mega Crit has any feedback on Playback's flag.

## 3. Packaging & private-upload workflow (`sts2-mod-uploader`)

`sts2-mod-uploader` does not run a local rule scanner; it uploads the workspace to Steam Workshop and `status` queries
`modstatus.megacrit.com` for the backend review result (`waiting`, `approved`, or `not approved` with rule numbers).

Templates are checked in under:
- `recorder/workshop/workshop.json` and `recorder/workshop/description.txt`
- `playback/workshop/workshop.json` and `playback/workshop/description.txt`

Both templates default to `"visibility": "private"`.

### Steps to stage a private review upload (do not automate without user approval)

1. **Build for the current live Steam game version** (e.g. `v0.115.0`) into staging directories outside the repo:
   ```powershell
   powershell -ExecutionPolicy Bypass -File recorder\build.ps1 -GamePath ..\sts2-envs\builds\v0.115.0 -OutDir <stage-recorder>\content
   powershell -ExecutionPolicy Bypass -File playback\build.ps1 -GamePath ..\sts2-envs\builds\v0.115.0 -OutDir <stage-playback>\content
   ```
   (Verify whether `ModUploader` expects the mod files directly under `content/` or under `content/<ModId>/` against the
   template `NewModWorkspace` created by `ModUploader.exe` on first run.)
2. **Copy metadata & thumbnail** into each uploader workspace:
   - `workshop.json` (verify keys against `NewModWorkspace/workshop.json` generated by your `ModUploader.exe` build;
     keep `"visibility": "private"` for the first upload)
   - `description.txt`
   - `image.png` (**must be under 1 MB** — see §4 below)
3. **Upload privately and poll review status:**
   ```powershell
   ModUploader.exe upload -w <workspace-folder>
   ModUploader.exe status -w <workspace-folder>
   ```
   Keep the generated `mod_id.txt` and `uploaded_content.txt` outside git (in your local release workspace) so future
   updates push to the same Workshop item IDs.
4. **Go public** only after `status` reports `approved` on both mods, private Workshop subscription testing passes in
   real Steam, and pre-launch items (second real Steam co-op run, current-version regression sweep) are complete. Bug reports at
   launch go through the Cairn Discord server (https://discord.gg/7YFtcpJ8Bk), not a server of ours (the user, 2026-12-17): the description says
   where to report and what a tape holds (every player's actions, teammates' included; mods and versions; map drawings;
   no Steam IDs).

## 4. Remaining items before first private upload

- [x] **Workshop thumbnails (`image.png`, < 1 MB each):** Created matched 1024×1024 PNG thumbnails at
  `recorder/workshop/image.png` (~209 KB) and `playback/workshop/image.png` (~219 KB).
- [ ] **Verify `ModUploader.exe` workspace layout:** Run `ModUploader.exe` once locally to inspect its generated
  `NewModWorkspace` (`workshop.json` keys and `content/` nesting).
- [ ] **Run private upload + `status` check:** Confirm `ModStorage.ShowFolder()` and `AssetLoadKeepAlive.cs`'s
  Harmony transpiler `OpCodes` pass Mega Crit's automated review cleanly.

## 5. On Steam, after the private upload and before going public

The descriptions (`recorder/workshop/description.txt`, `playback/workshop/description.txt`) are in Steam's BBCode
(`[h2]`, `[list]`, `[b]`, `[url=…]`); check they render on the item pages. Then, on each item page (the user, 2026-12-17):

- [ ] **Screenshots and a short video.** Add them with the item page's "Add/edit images & videos": Run History with the
  tape icon and Show tape file; the overlay mid-fight (both skins); the floor strip; Back and turn seeks; Watch as in
  co-op; the Attention panel. Steam takes images and YouTube videos there; record a short clip of a seek and a Back.
- [ ] **A pinned "Report problems here" discussion** on each item, pointing to the Discord server's #bug-reports and
  saying how to attach a tape, for players who stay on Steam.
- [ ] **Check the description's claims in the Steam test:** a teammate without Cairn joins a co-op run of a player who
  has it (both mods declare `affects_gameplay: false`); adding and removing the mods mid-run leaves the run save alone;
  keyboard and controller reach every overlay button.
- [ ] **Upload a new build when the game's version moves on.** Each item holds one build, for every game version in
  `CairnGameLines` (v0.114 and v0.115 now; `docs/design/game-versions.md`). On a newer one both mods switch themselves off
  until a build that knows it is uploaded, and say so only in the game's log. `public` (v0.111.1) is not covered yet.
  Steam can keep one version of an item per game branch (`ISteamUGC::SetRequiredGameVersions`): branches are Steam's
  (`public`, `public-beta`), not game versions. Mega Crit's uploader passes `minBranch` / `maxBranch` from
  `workshop.json` through, but its template README says they "seem to have weird behavior" and to prefer setting them on
  the item's web page. So a public build and a beta build can share one item by branch; untested.
