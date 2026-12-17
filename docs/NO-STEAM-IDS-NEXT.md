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

## 2. The second Steam run (after step 1)

A short run of a few floors, two players, with one rejoin. It checks what only Steam can show:

- Each player's tape is free of IDs: `Cairn.Tape.Check ids TAPE --run THE.run` (and `scan-ids --from THE.run TAPE`).
- The rejoin continues its tape (the log says `Continue`, not a new tape).
- Each player's log has its `Stand-ins:` line, with no checksum that differed and no unknown ID.
- A replay of the run from Run History, as each seat, shows the players' real Steam names.
- A single player's own Steam ID nowhere in the tape or in the Recorder's log lines (paths with the account folder).
- If one player is not a Steam friend of the other: whether `SteamFriends.RequestUserInformation` brings a stranger's
  name (untested; else "Player N", which is fine).

## 3. Later (phases 2 and 3)

- Report and Share refuse a tape without capability 14: an older tape holds the players' real IDs.
- Re-record the co-op test tapes over time, so they hold stand-ins too.
