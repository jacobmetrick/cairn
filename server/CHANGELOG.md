# Cairn Server: changes

For people who host a Cairn Server. The server and `cairn-cli` have the same version. Make a backup before every update: the server can't go back to an older version without one.

## Not released yet

- **Badge levels in searches:** `badge:elite+silver` finds silver or better, `badge:elite+gold` only gold.

**When you update:** the server reads all stored runs once more after its first start, in the background.

## 1.2.0

Search and statistics over your own runs, with `cairn-cli`. Cairn Sync doesn't show them yet; it goes on working as before.

- **Search:** `cairn-cli list char:ironclad result:win card:bash` finds runs by character, result, ascension, mode, date, cards, relics, potions, fights and more, and says from which floor a tape can be played. `cairn-cli list help` has all words.
- **Statistics:** `cairn-cli stats` shows win rates and streaks by character, ascension, mode, game version or month; `cairn-cli stats cards` which cards you were offered, took and won with. The same goes for relics, potions, fights, event choices, rest sites and teammates. `cairn-cli stats help` explains the numbers.
- **Stars and notes** on runs: `cairn-cli star`, `cairn-cli note`.
- Tables for a spreadsheet: `--csv` or `--json` behind `list` and `stats`.
- Everybody sees only their own runs, as before.

**When you update:** there is nothing to change in your setup files or settings. After its first start, the server reads all stored runs once more, in the background; that takes about a minute for 5,000 runs, and it can be used meanwhile. The database grows by about 40 KB per run. Everybody who wants to search needs the new `cairn-cli`.

## 1.1.0

The first released version.

- Keeps the tapes and run files of a few people, and syncs them between their computers with the mod Cairn Sync.
- Signs people in with a provider of yours that speaks OpenID Connect, such as Authelia. The setup files bring one.
- Public links: a user can share one tape by an address that opens in Cairn Playback. `CAIRN_PUBLIC_LINKS=false` turns them off.
- `cairn-cli`, the command-line tool, for importing and exporting runs, for links, and for admins.
