# No Steam IDs: what to do next (2026-12-17)

Phase 1 of `design/reports-and-sharing.md` is on main (`12672d6`: Recorder 1.23.0, Playback 0.44.0; format spec 5.14,
capability 14). What it was proved on is in `FEATURE-PARITY.md`, "No Steam IDs in tapes". This note lists what is still
untested, and the order to test it in: local tests first, because they take minutes and a Steam run needs two people and
two machines.

## 1. Locally, now (recommended first)

The scripted co-op runs of 2026-12-16 were left in progress, so the game wrote no `.run` for them, and three parts of
Playback were never run in the game. A scripted co-op run **played to its end** (sts2-envs `drive`, three players,
`-JoinerIds` long and out of seat order) gives the `.run` they need:

| Check | How | What passes |
|---|---|---|
| Run History's seats on a `.run` page | `--cairn-ui`: `open`, pick the run, `seat:1`, `seat:2`, `seat:3`, `replay`, `quit` | Each icon opens that seat's own tape; "watched as" only where a seat has no tape; the way back from a replay lands on the right icon (`HistoryRun.TapeIdOf`, `PageIdOf`) |
| The page of a tape with no `.run` | the same with the `.run` moved aside | The players read "Player N", not "1", "2", "3" (`RunHistoryTapes.TapePageName`) |
| Real names in a replay | An `mp_names.json` in the env's game folder naming the long test IDs (the game's no-Steam platform reads it); replay the run from Run History | The overlay and the game's labels show those names through the stand-ins (`Replay/PlayerNames.cs`), and "Player N" when the `.run` is missing or does not match seat by seat |

Also locally: **a mod's message left out.** A few minutes of a modded co-op game with long joiner IDs, with a Workshop mod
that sends its own net messages, to see the generic rule work in the game: a message that can't be packed again, or still
holds an ID, is written with kind 13 key 9 and no payload, and the replay passes over it.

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
