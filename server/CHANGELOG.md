# Cairn Server: changes

For people who host a Cairn Server. The server and `cairn-cli` have the same version. Make a backup before every update: the server can't go back to an older version without one.

## 1.1.0

The first released version.

- Keeps the tapes and run files of a few people, and syncs them between their computers with the mod Cairn Sync.
- Signs people in with a provider of yours that speaks OpenID Connect, such as Authelia. The setup files bring one.
- Public links: a user can share one tape by an address that opens in Cairn Playback. `CAIRN_PUBLIC_LINKS=false` turns them off.
- `cairn-cli`, the command-line tool, for importing and exporting runs, for links, and for admins.
