# No Steam IDs: what to do next (2026-12-17)

Phase 1 of `design/reports-and-sharing.md` is on main (`12672d6`: Recorder 1.23.0, Playback 0.44.0; format spec 5.14,
capability 14). What it was proved on is in `FEATURE-PARITY.md`, "No Steam IDs in tapes". This note lists what is still
untested, and the order to test it in: local tests first, because they take minutes and a Steam run needs two people and
two machines.

## 1. Locally, now (done 2026-12-17, Recorder 1.23.1, Playback 0.44.1)

All local checks passed in `cn-standin-3p` (v0.115.0, 3 players, `-JoinerIds 76561198000000200,76561198000000100`,
save-and-quit `Continue` on all 3 seats, won to completion so `1797508280.run` was written; 0 ID hits in both
`Cairn.Tape.Check ids` and `scan-ids`) and `cn-standin-mod` (v0.114.0, 2 players with Downfall and long joiner ID):

| Check | How | Result |
|---|---|---|
| Run History's seats on a `.run` page | `--cairn-ui`: `open`, `pick:STANDIN3P1`, `seat:1`, `seat:2`, `seat:3`, `replay`, `watch:1`, `watch:2`, `quit`, `page` (with all 3 seats, and with seat 3's tape removed) | **Passed:** each icon picks its own tape despite out-of-order IDs; missing seat 3 shows "watched as player 3" and returns to seat 3; mid-replay `Watch as` keeps names and lands back on the watched icon |
| The page of a tape with no `.run` | `.run` moved aside; `--cairn-ui`: `open`, `pick:STANDIN3P1`, `names:Player+1/Player+2/Player+3`, `replay`, `names:Player+1/Player+2/Player+3`, `quit`, `page` | **Passed:** players read "Player 1", "Player 2", "Player 3" on Run History and in the replay |
| Real names in a replay | `mp_names.json` naming the three IDs (`Alice`, `Bob`, `Carol`); `--cairn-ui` `names:Alice/Bob/Carol` on Run History and during replay (game labels and overlay seat tooltips); then mismatched `.run` (swapped joiner IDs) | **Passed:** real names shown in game labels and overlay tooltips (`Playback 0.44.1`); mismatched `.run` logs mismatch and falls back to "Player 1", "Player 2", "Player 3" |
| Seek and Back on stand-in co-op tapes | `--cairn-check-seek=all --cairn-check-replay` and `--cairn-check-back=rooms:3` on all 3 seats of `STANDIN3P1` | **Passed:** 9/9 seek+replay clean, 3/3 Back sweeps clean (18 Backs, 0 differing checksums) |
| Mod net message with long joiner ID | `cn-standin-mod` (Downfall with `PrismaticOption=VanillaOnly`, sending `PrismaticConfigMessage` carrying `OwnerNetId`) + replay of a copy with key 9 left-out mod messages | **Passed:** `PrismaticConfigMessage` swapped `OwnerNetId` to stand-in `2` cleanly (0 ID hits in `ids` and `scan-ids`, 2/2 clean replay); Playback passes over kind 13 key 9 left-out mod messages cleanly |

## 2. The second Steam run (done 2026-12-17, Recorder 1.24.0, Playback 0.45.0, v0.115.0)

Played over Steam (`FG83NH7JTA66`, start time `1797542779`, PC host + Mac joiner, 4 rooms including a shop, one Mac
disconnect/rejoin, abandoned at the end; tapes, `.run` files, `data/names.json`, and `godot.log`s in the git-ignored
`tapes/steam-coop-2026-12-17/`).

- **Free of IDs:** `Cairn.Tape.Check check` clean on both (`175` records PC, `177` records Mac, closed and repacked);
  `Cairn.Tape.Check ids` (`1 of 1 tape(s) free of IDs` on both) and `scan-ids --from ...` (`2 tape(s), all clean`, 0 ID hits).
- **Rejoin continues its tape:** both PC and Mac `godot.log`s say `Continue (the loaded save is the tape's last checkpoint)`.
- **`Stand-ins:` lines clean:** `2 ID(s) replaced; 50 checksum(s) over the stand-ins, 128 µs each on average` (PC) and
  `37 checksum(s) ... 158 µs` (Mac), with 0 differing checksums and 0 unknown IDs.
- **No Steam IDs in Cairn logs or `names.json`:** 0 SteamID64 hits in any `[Cairn Recorder]` / `[Cairn Playback]` line
  across all `godot*.log` files from startup onward on both PC and Mac, and 0 SteamID64 hits in either `data/names.json`
  (`version: 1`, `FG83NH7JTA66|1797542779` with keys `1, 2`).
- **Real Steam names in Run History and replays:** before `.run` existed, an in-progress replay on PC showed real Steam
  names (`Player names: from the Recorder's local name cache (2 players)`); after finishing, Run History and replays of
  both seats on PC showed real Steam names (`from the run's .run (2 players, platform Steam)`). While still in progress
  on `Playback 0.45.0`, the Run History page itself showed `"1"` and `"2"` on index 0 because `NSubmenuStack.Push` calls
  `OnSubmenuOpened` (`DisplayRun`) before setting `Visible = true`; fixed in **Playback 0.46.1** (along with setting
  `PlatformType.None` on stand-in tape-only `RunHistory` pages so offline/non-Steam opens don't throw on
  `GetLocalPlayerId(Steam)`), proved in `cn-rh-open-names` (`--cairn-ui=open,names:HostAlice/JoinerBob,replay,names:HostAlice/JoinerBob,quit,page`, checking baked icon hover tips too: clean).
- **Non-friend (`SteamFriends.RequestUserInformation`):** still untested (both accounts were Steam friends; else
  `"Player N"`, which is fine).

## 3. Later (phases 2 and 3)

- Report and Share refuse a tape without capability 14: an older tape holds the players' real IDs.
- Re-record the co-op test tapes over time, so they hold stand-ins too.
