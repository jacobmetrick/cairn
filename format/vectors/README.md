# `.cairn` vectors

Files every `.cairn` reader is checked against (spec section 8). Each vector is:

- `NAME.json`: `description`, the `build` steps that made the files, and `expect`: what a reader makes of them.
- `NAME.cairn`: the tape. `NAME.cairn.tail`: its tail sidecar, when the vector has one with records.

`expect` holds: `status` (`closed`, `in_progress` or `rejected` with a `reason`), the `version`, the `header` in CBOR
diagnostic notation (RFC 8949 section 8, with appendix G's `_` encoding indicators), the `chunks` (`offset kind
r<first record> len <payload length>`, `body+` = segment start), `valid_length`, every record as `number
s<segment>@<offset in the decoded segment>` (or `tail@<offset>`), `superseded` when it is, then the record in
diagnostic notation; `tail_records`, `stale_tail_records`, the `problems` by code (spec 6.2), the `index` (stored on a
closed file, built otherwise) and whether the built index matches it.

| Vector | What it checks |
|---|---|
| minimal-closed | A whole short run: three body chunks, index, trailer; every new record kind (RunEnd after the run-end Boundary), RewardClaim keys 10 and 11, key 41, Checksum bytes, Checkpoint key 6 |
| event-fight | A fight inside an event: Checkpoint point 4 at its start, its room entry naming it (key 41), point 2 at its end |
| in-progress-tail | No trailer; the last room's records only in the tail sidecar |
| torn-tail | The tail's last record cut short: only it is lost |
| stale-tail | A crash between a body append and emptying the tail: stale tail records dropped |
| torn-body-chunk | A crash inside a body append: the torn chunk dropped, its records from the tail |
| resume-continue | Save and quit, resume: a second segment, Session key 43, superseded records |
| repacked | resume-continue repacked: one segment at q11, index key 6 |
| resume-rollback | A Session naming an earlier checkpoint: a whole room superseded |
| resume-gap | A gap: nothing superseded, incomplete |
| resume-in-place | A Session in place (key 42 = 3): nothing superseded, complete |
| mid-run-start | Header key 143, a point-0 Checkpoint first |
| attention | Keys 33 and 34 (spec 5.12, registry 2.1 and 2.2) on records of several kinds, capability 10: every attention and offer entry type, a slot, an overflow, a game name as text |
| timing | Decision timing (spec 5.13): keys 22–28 across two segments and a rollback, an untimed record ending a segment, header key 146 |
| branched | A branched tape (spec 5.11): header key 121, the source's records first with their numbers, the live play after the copy end, no Session at the hand-off |
| player-name | Header key 147, the name the player typed (spec 5.16), without a capability flag. `expect.played_by` lists `[first record, name or null]` for each player's part, written only when a header has a name key |
| player-names-branched | Key 121 keys 8 and 9: who took over, and an earlier hand-off by a player without a name |
| player-names-hostile | Names that are not plain text or shaped like an ID, and a list of hand-offs that is no such list: the tape reads, `played_by` is plain |
| unknown-data | Unknown kinds, keys and every CBOR item a reader must accept, kept as written |
| coop-console | Multiplayer header keys, a teammate's NetMessage, console records and the index's console summary |
| coop-standins | Player stand-ins (capability 14, spec 5.14): the recording host is 2 because its real ID is the larger, owners, keys, a save and a checksum label in stand-ins, a mod's message left out (kind 13 key 9) |
| opened | Openings (kind 19, capability 13): bought, closed, nested, a teammate's pick before its opening, a chest |
| unknown-capability-must, unknown-capability-may | Capability flags this reader does not know (spec 5.10): 15 (must-understand: a replayer refuses the tape) and 150 (may-ignore: it plays); both read. `expect.unknown_capabilities` lists them by kind, written only when a header has one |
| corrupt-middle-chunk | A bad CRC before the end: read up to it, damage |
| trailer-cut | A close cut short: read as in progress, the lone index chunk ignored |
| big-header | A header over 1 KB (a net ID table): its chunk Brotli-compressed |
| rejected-magic, rejected-major | Files a reader must refuse |
| hostile-header, -body, -record, -records, -items, -all-items, -depth | Files of 120 bytes to 2 KB past one limit of spec 6.4 each: refused, quickly and in little memory |
| hostile-index | A closed tape whose index names records it does not hold: damage, the built index used |

The saves inside are stand-ins (`{"floor":1}`), not game saves: the vectors test the container and records, not the
game. No vector holds user data.

**Checking** (`../t0.ps1`, `../../src/t0.ps1`): `Cairn.Tape.Check vectors check format/vectors` reads every committed
file and compares with `expect`; then runs the `build` steps with `Cairn.Tape`'s writer and compares the files it
writes with the committed ones (Brotli's bytes may differ with another runtime's encoder; then the files must still
read the same); closed vectors without problems must also repack to the same records.

**Changing them**: edit or add a `NAME.json` with its `build` steps (ops: `create` header, `append` record, `cut`,
`close` claims, `craft` (a file the writer never makes: `src/Cairn.Tape.Check/Craft.cs`), `crash`, `resume`, `repack`, `save-tail`, `restore-tail`, `truncate` file bytes, `xor` file offset
value, or `xor` with `chunk` = the chunk's index and `offset` in its payload), then

```powershell
dotnet run --project src\Cairn.Tape.Check -c Release -- vectors gen format\vectors
```

which writes the files and fills `expect`. Review the `expect` diff by hand before committing: it is the format's
truth, and `gen` only records what the current reader says.
