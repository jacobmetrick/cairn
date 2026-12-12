# cairn-tool

Looks inside `.cairn` tapes (design 11.1; it replaces `spgn-info`, `spgn-dump` and `tape-convert` of the old world).
It reads through the one reader, `src/Cairn.Tape`, compiled in as source, and never writes to a tape. Import, export
and join are not built yet.

```powershell
dotnet build tools\cairn-tool -c Release
dotnet tools\cairn-tool\bin\Release\net9.0\cairn-tool.dll info path\to\run.cairn
```

(`dotnet run --project tools\cairn-tool -c Release -- info run.cairn` also works.)

A tape's tail sidecar (`run.cairn.tail`) is read with it when it exists; `--tail FILE` names another, `--no-tail`
reads the tape alone. Reading does not block a recorder that is writing the tape, but tapes are the user's data: for
tests, work on copies in the git-ignored `tapes\` folder.

## Commands

| Command | Shows |
|---|---|
| `info TAPE` | Header, sizes by part, record counts and bytes by kind, segments, live checkpoints (with save sizes) and rooms, result, integrity, console summary, SHA-256, reading problems. |
| `dump TAPE` | One line per record: number (`~` before a superseded one), segment and offset (`s1@233`, or `tail@0`), kind, then fields by the registry's names. |
| `verify TAPE...` | Every CRC, the Brotli streams, each record's CBOR and the stored index against the records (all `Cairn.Tape`'s checks), what was recovered from the tail, how many bytes were dropped, and each problem by its code (format spec 6.2). |
| `raw TAPE...` | The raw input layer (format spec 5.7): every RawInput (kind 18) is well formed (sender, form 2, a known message type, bytes), and the local player's RawInputs pair with the meaning-level records of the same inputs. Per room: every RewardClaim taken has a `RewardSelectedMessage`, and the room's extra ones are at most its Choices (a card reward screen closed without a pick); `MerchantEntryPurchasedMessage` against ShopBuys and Blitz `shop_purchase` Auxes; `OptionIndexChosenMessage` in a rest site against RestOptions. In order: each `event_option` Aux is followed by one event message (`OptionIndexChosenMessage` outside a rest site, `VotedForSharedEventOptionMessage`) before the next option, past a room entry too (an option that starts a fight); an option the run ends inside is a note. No Fault from the recorder's round trip (`check_raw_inputs`). Other messages are counted. Exit 1 on any problem. The bytes are the game's: only the recorder, in the game, decodes them. |

`dump` options:

- `--from N`, `--to N`: record numbers, both included.
- `--kind NAME|N[,...]`: for example `--kind checkpoint,boundary`, `--kind reward-claim`, `--kind 1`, `--kind malformed`.
- `--live`: leave out superseded records (what a replay plays).
- `--header`: the header too.
- `--bytes`: byte strings (saves, packets, full dumps) as hex; otherwise only their length.
- `--full`: don't shorten long texts, byte strings and lists.

`--json` on any command gives JSON. In `dump` it is one document with one record per line; known keys have the same
names as in the text, unknown ones their number; a byte string is `{"$bytes": length}` (plus `"hex"` with `--bytes`),
a tag `{"$tag": n, "value": ...}`. `info --json` gives the header, sizes, segments, checkpoints and rooms; the index's
`claims`, `integrity` and `console` maps keep their registry numbers. `verify --json` is an array, one entry per tape.

## Exit codes

| Code | Meaning |
|---|---|
| 0 | OK. For `verify`: no damage (a torn chunk or tail after a crash is a note, not damage). |
| 1 | `verify`: damaged; records may be missing or wrong. `raw`: a RawInput is malformed, unpaired, or failed the round trip. |
| 2 | Not a readable tape (wrong magic, unsupported major version, no header, a tail sidecar). |
| 3 | Wrong usage, or a file that cannot be opened. |

`verify` with several tapes exits with the highest of their codes. `info` and `dump` exit 0 on a damaged tape they can
read, and list its problems.

## Player IDs

A co-op net ID can be a platform account ID, so `info` and `dump` print those as `player#1`, `player#2`, ...
(the same number for the same player within one tape): any net ID of 2^32 or more where the registry puts one, and any
SteamID64 anywhere, in texts too. Small net IDs (1 in single player) print as they are. `--show-ids` prints them all.
**`--bytes` is not masked**: saves and packets can hold account IDs, so don't paste its output elsewhere.

## Tests

`tools\cairn-tool\t0.ps1` (part of `tools\t0.ps1`): builds the tool and `tests\`, and runs the CLI on
`format\vectors`, on a copy of them written again by `Cairn.Tape.Check vectors gen`, and on a co-op tape made in the
test, checking exit codes, records, filters and masking.
