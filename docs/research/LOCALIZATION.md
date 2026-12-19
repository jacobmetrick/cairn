# A Chinese interface for Cairn: is it possible, and how

Investigated 2026-12-19 at `24e1836` (Recorder 1.27.3, Playback 0.50.17). **Built the same day as recommended here, for the launch (the user's choice):
Recorder 1.28.0, Playback 0.52.0; how it works now: `src/CLAUDE.md`, "Texts".** The rest of this file is the investigation as it was.
Game code: decompiled `sts2.dll` of v0.111.1, v0.114.0 and v0.115.0. Trial: a throwaway build, not committed (section 4).

**Short answer: yes.** Put the texts in JSON files embedded in each DLL, look them up by the game's current language, fall
back to English, and draw them with the game's own Chinese font. It works the same on all three game versions.

## 1. What the game offers

- **Languages:** 16 on v0.111, 17 from v0.114 on (Arabic added, hidden). Simplified Chinese is `zhs`, Traditional `zht`, English
  `eng` (`LocManager._supportedLanguages`). The first start takes Steam's language; the setting is `language` in `settings.save`.
- **Mods' tables:** `LocManager.LoadTablesFromPath` merges `res://<mod id>/localization/<language>/<file>.json` of each loaded mod
  (`ModManager.GetModdedLocTables`). `res://` means the files must be in a `.pck` (`has_pck` in the manifest); loose files are never
  read. v0.111 and v0.114 find them with `ResourceLoader.Exists`, v0.115 with `ModHelper.IsInGamePacks`: same path, same result.
- **Only the game's own file names count.** The loop goes over the game's files, so a `cairn.json` is never loaded: a mod adds its
  keys to, say, `main_menu_ui.json`, where they could overwrite the game's.
- **Missing things:** a key missing in the language falls back to English (`LocTable._fallback`); missing in English too it
  throws `LocException`. A mod's table that is not valid JSON throws while the language loads, for the whole game.
- **Switching:** only from the main menu: the language list is disabled during a run. `NGame.Relocalize` then
  builds the main menu again. So a replay's overlay never lives through a switch, and Cairn's other controls are built again
  with their screens. `SubscribeToLocaleChange` also fires when the game turns itself to English for a moment for its
  statistics upload (`MetricUtilities`), so don't use it: read `LocManager.Instance.Language` when a text is made.

**What other mods do** (copies in `sts2-envs\mod-builds\workshop`, sources in `Development\replay-mods`):

| Way | Mods |
|---|---|
| The game's tables in a `.pck` | BaseLib, Downfall, Acts From The Past, AutoAnthony, HextechRunes, both Watchers: content mods, which need a `.pck` anyway; all have `zhs` |
| JSON embedded in the DLL, looked up by `LocManager.Instance.Language` | Seedline: 17 languages, English fallback |
| Texts in C# tables, same lookup | Spire Rewind (with `zhs` and `zht`), SpireReplay |

## 2. What fits Cairn

| | The game's tables | **Embedded in the DLL (recommended)** |
|---|---|---|
| Package | a new `.pck`, made with Godot's tools | unchanged: DLL, manifest, license |
| Own keys | inside the game's tables | our own |
| A bad file | can break the game's language load | T0 finds it; at run time, English |
| Tests without the game | no | yes: the lookup is game-free, like `Cairn.Tape` |
| Workshop rules | fine | fine: plain JSON a reviewer can read, no code loading, nothing written |

- **Loose `.json` files in `content\`** are out: the game never reads them as translations. It does open each as a manifest. One
  with no `id`, `name`, `author`, `description` or `version` key is skipped with a log line; one with any of them but no `id`
  logs an error (`ModManager.ReadModManifest`, all three versions). Keep the rule of `docs/WORKSHOP-READINESS.md`: no other `.json`.
- **The Mods screen** shows `name` and `description` straight from the manifest, with no language (`NModInfoContainer.Fill`); its
  "Author" and "Version" are English in the game too. Cairn already patches `Fill` for its settings panel, so it can put a
  Chinese description there for its own entry. The names stay "Cairn Recorder" and "Cairn Playback", as on Steam.

## 3. How much text

Counted from the source's string literals, then sorted by reading: estimates, except the Recorder's.

| Where | Texts | Built from pieces |
|---|---|---|
| Recorder: settings on the Mods screen, and nothing else | 5 | 0 |
| Playback: overlay buttons, tooltips, speed, seats, status | about 70 | about 30 |
| Playback: messages of a replay (loading, going back, take over, refused moves) | about 55 | about 20 |
| Playback: Run History (buttons, page texts, tape file, import) and the floor chooser | about 40 | about 20 |
| Playback: Attention lines | about 45 | most |
| Playback: why a tape is refused (game version, mods) | about 15 | about 10 |
| Playback: settings, pause menu's Stop | 5 | 0 |
| **Both** | **about 235, some 1,800 words** | **about a third** |

- **Pieces to change first:** `"You can't {what} during a replay"` with 11 verbs (`ReplayInputGuard`); "a, b and c" lists and several
  sentences in a row (`ModBuildCheck`); point names made from enum names (`ReplaySession`: "has no rewards to go to"); a button's
  `name: what it does`. Each needs whole templates with numbered places (`{0}`).
- **Plurals:** few ("N divergence(s)", "N more"). Chinese has none. One template each for "one" and "many" in English is enough.
- **Already Chinese for such a player:** card, relic and potion names in Attention lines come from the game. Event options there are made
  from the option's key, so they stay English.
- **Stays English:** logs, test output (`Describe()`, `--cairn-ui` lines), file names, tape contents, the console, the look names, the VHS
  front's "CAIRN PLAYBACK". Also the technical texts in the open Details and the divergence line (16 record descriptions, about 35
  "Waiting for …", 96 places that report a divergence): they serve bug reports, and an English one can be searched.

**Tests.** `--cairn-ui` finds controls by node name, never by label. The `expect:` texts in `sts2-envs\regression` read the state
line (`ReplayOverlay.Describe`, `RunHistoryTapes.Describe`), which is for tests, but it copies a few player texts into itself: the Play
button's accessible name, the status line, refusals. Three checks in `UiCheck*.cs` also compare a message ("first decision", "could not
be replayed", `StillFinishingText`). **The language is pinned already:** `sts2-envs\template\seed\settings.save` has `"language": "eng"`, so every test
copy is English. A Chinese test sets `zhs` there.

## 4. Fonts and layout: tried

A build that put sample translations over Cairn's controls ran in two copies (v0.111.1 solo tape, v0.115.0 co-op tape, 1920x1080, game in
`zhs`). Pictures and code: the shared notes' `chinese-ui-trial\` (`local_89a51549…`).

- **Without any change Chinese shows**, but only because Godot borrows a font from Windows: Cairn's labels use Godot's
  Open Sans, the settings panels the game's Kreon, and neither has Chinese characters. Another computer (Linux, Steam Deck) may have none to borrow; not tried.
- **With the game's font it looks like the rest of the game:** `FontManager.GetSubstituteFont("zhs", FontType.Regular)`, present in all three
  versions, gives Noto Sans Mono CJK SC, and Source Han Serif for `Bold`. It returns null for English, so English keeps today's fonts.
- **Nothing overflowed** in what was shown: both looks, Details and Attention open, the co-op row, the turn chooser with 12 turns, Run History's buttons,
  both settings panels. Chinese is shorter than the English, and long lines wrap.
- **The VHS counter** is drawn pixel by pixel from digits and has no text; it is unchanged.
- **Small things:** the font has wide Latin letters, so write no spaces round numbers (`第17层`, as the game does).
- **Not looked at:** hover tooltips (Godot draws them with the theme's font, so they need it set too), the loading screen, the long
  messages, windows smaller than 1920x1080, game v0.114 (same font files and code).

## 5. The work, and keeping it up

1. `src/Cairn.Mods/Texts.cs`, game-free: the embedded `eng.json` and `zhs.json` of each mod, `Get(key, args)`, English when a key, a language or a file is
   missing. A small game part: the current language and font. Shared by both mods.
2. Playback's and the Recorder's player texts become keys; joined sentences become whole templates. Most of the work, in about 12 files.
3. The state line for tests gets its own English words instead of the buttons' texts.
4. The font set in `UiKit` and the two settings panels, tooltips included.
5. Translation, with the terms of `*/workshop/description.schinese.txt` and the game's own `zhs` words, then a back-translation by a reader who has not seen
   the English, as for the descriptions.
6. T0 for both mods: the same keys in both files, the same `{0}` places, no empty text, every key used in the code exists, and the English a
   translation was made from is unchanged (a hash for each key, as `workshop-text.ps1 -Reviewed` does for the descriptions).
7. One Chinese entry in the `--cairn-ui` regression, and a look through all screens in a window.

**Size:** one branch over both mods, about 235 texts twice and about 15 source files; format, tapes and replay logic are not touched. The main risk is an
English text or a test line that changes by accident, and conflicts with other work on Playback's `Ui/` files.

**New texts later:** add both languages in the same change (Claude writes the Chinese); T0 fails otherwise, so nothing is forgotten and nothing
waits for a translator. A release that must go out can leave a key out of the check's list on purpose: players then see that text in English.

**Telling players it is machine-made:** "（机器翻译）" in the settings panel's heading, one line under it ("wrong words? tell us on Discord"), and a check box there
for the English interface. The Workshop pages say it already. Their two lines per item saying that the mods are in English only must change in the
same upload: the note at the top and the one under requirements in `description.schinese.txt`; and "English only for now" in `description.txt`.

**Other languages afterwards:** one more JSON file each and the same check; the font call covers Japanese, Korean, Russian, Polish, Thai and
Traditional Chinese too. Not quite free: German or Russian texts are longer than English and need a look at the layout, and every language adds a translation to each new
text. Until there is a `zht` file, Traditional Chinese players get English.

## 6. Screenshots

- **Steam has one set of pictures per item.** `SetItemUpdateLanguage` covers the title and description; `AddItemPreviewFile` and
  `SetItemPreview` take no language ([ISteamUGC](https://partner.steamgames.com/doc/api/ISteamUGC)), and that page says nothing of pictures per language. Chinese shots would join the set,
  at its end, for everyone.
- **Best two** (`docs/WORKSHOP-SHOTS.md`): shot 1 again in Chinese (the overlay in the boss fight), and shot 7 (Attention at the shop, in co-op), which has the most text.
  One is enough if the set should stay short. The Recorder's item could get shot 8 (settings).

## 7. Recommendation

Do it with embedded JSON, **after the next private upload and before going public**. Not in the next upload: Playback's visuals are still being changed in the same
files, and that upload shouldn't wait for this. Before going public, because the Chinese pages now promise a mod in English only, and first reviews count.
Going public doesn't depend on it, though: it can follow as a normal update.
