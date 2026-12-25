# The Cairn tape format (`.cairn`) 0.1

Status: **draft 0.1** (2026-12-11; RunEnd, kind 23, 2026-12-13), for game v0.114.0 and v0.115.0. Written from the design (`../docs/design/next-format.md`) and
from SPGN's core text where it still applies (CBOR profile, records, boundaries, checksums; cairn-old-spgn
`spec/spec/core.md` and `spec/spec/extensions/cairn.md`). The reference reader and writer is `../src/Cairn.Tape/`;
the conformance vectors are in [`vectors/`](vectors/), the numbers in [`registry.md`](registry.md), a CDDL schema in
[`schema/cairn.cddl`](schema/cairn.cddl).

The key words MUST, MUST NOT, SHOULD, SHOULD NOT and MAY are to be read as in RFC 2119 and RFC 8174 when, and only
when, they appear in all capitals.

Until the first Workshop release, 0.x versions may change anything; a change bumps the minor and updates the vectors.

## 1. Overview

A `.cairn` tape records one Slay the Spire 2 run as seen by one machine: a header map, then records (CBOR maps), Brotli
compressed in chunks, with the game's own saves as checkpoints, so that a reader can seek to any room by loading a save
instead of replaying from the start. The file is valid at every moment: a recorder only appends to it (or replaces it
whole), a crash loses at most the record being written, and there is no finalizer.

```
file    = lead, { chunk }, [ trailer ]
lead    = "CAIRN", u8 major, u8 minor, u8 flags                      (8 bytes)
chunk   = u32 length L, u8 kind, u8 cflags, u16 reserved,
          u32 first record number, L bytes payload, u32 CRC-32C       (CRC over kind..payload)
trailer = u64 offset of the index chunk, "CAIRN", 3 zero bytes,
          u32 CRC-32C of the 16 bytes before it                       (20 bytes)
```

Beside a tape in progress lives a **tail sidecar**, `<tape>.tail`: a lead with flag bit 0 set, then tail chunks holding
the records written since the last body chunk (section 3.2).

## 2. Container

All container integers are **little-endian** unsigned. (CBOR's integers inside payloads are big-endian, as RFC 8949
requires.)

### 2.1 Lead

| Offset | Size | Field | Value |
|---|---|---|---|
| 0 | 5 | magic | ASCII `CAIRN` (`43 41 49 52 4E`) |
| 5 | 1 | major | `0` |
| 6 | 1 | minor | `1` |
| 7 | 1 | flags | bit 0: this file is a tail sidecar, not a tape. Other bits 0. |

- A reader MUST reject a file whose magic is not `CAIRN` or whose major it does not support. It SHOULD read any minor
  of a supported major, using what it knows (section 6.3).
- A reader MUST reject, as a tape, a file with flag bit 0 set. Other flag bits are reserved: writers write 0, readers
  ignore them.

### 2.2 Chunks

| Offset in chunk | Size | Field |
|---|---|---|
| 0 | 4 | payload length *L* |
| 4 | 1 | kind |
| 5 | 1 | cflags |
| 6 | 2 | reserved, 0 |
| 8 | 4 | first record number |
| 12 | *L* | payload |
| 12+*L* | 4 | CRC-32C of bytes 4 to 12+*L*−1 (kind through payload) |

A chunk is 16 + *L* bytes. The length field is not under the CRC; a wrong length makes the chunk run past the file's end
or fail its CRC, and a reader treats both the same way (section 6.2).

| Kind | Name | Payload | Where | First record number |
|---|---|---|---|---|
| 1 | header | one CBOR map (section 5.2); with cflags bit 0, that map as one whole Brotli stream | the tape's first chunk, written at recording start | 0 |
| 2 | body | Brotli-compressed records (2.3) | the tape | number of the first record the chunk's bytes complete |
| 3 | tail | one record, uncompressed CBOR | the tail sidecar only | that record's number |
| 4 | index | one CBOR map (section 4), uncompressed | the tape's last chunk, written on close | the number of records in the tape |

- **cflags** bit 0, on a body chunk: the chunk starts a **segment** (a new Brotli stream). On the header chunk: the
  payload is Brotli-compressed (a writer SHOULD compress a header whose CBOR is over 1 KB: the net ID table, header key
  110, is about 38 KB and compresses to about 12 KB at quality 11). Other bits are reserved (0;
  ignored). cflags is 0 on tail and index chunks.
- A tape has exactly one header chunk, first. A resumed session adds a Session record, never a second header.
- A reader MUST skip chunks of a kind it does not know (it can, since every chunk carries its length) and MAY report
  them.

### 2.3 Body, segments and records

The payloads of a segment's body chunks, concatenated in file order, are one Brotli stream (RFC 7932). Decoded, it is a
sequence of CBOR records (section 5): no array head, no count, no padding.

- Each body chunk ends where the writer flushed the encoder, so the decoded bytes of a segment's chunks up to and
  including any chunk end exactly at a record boundary. A chunk's first record number is the number of the first
  record it completes; it equals the number of records in all earlier chunks.
- A chunk with cflags bit 0 starts a new stream; the first body chunk of a tape MUST have it.
- A segment's stream MAY end with Brotli's final block (the writer does this on close); a reader MUST accept a stream
  that has none yet. A body chunk after the final block of its segment's stream is damage.
- **Record numbers** count every record of the tape from 0, across all segments and the tail, superseded ones
  included (5.6). They are positions, not stored in the records.

### 2.4 Trailer

The last 20 bytes of a **closed** tape: the u64 file offset of the index chunk (the offset of its length field), the
ASCII `CAIRN`, three zero bytes, and the CRC-32C of those 16 bytes. A tape whose last 20 bytes are not a valid trailer,
or whose trailer does not point at an index chunk that ends right before it, is **in progress** (section 6.1).

A writer MUST NOT append to a tape that has a trailer. It closes a tape only when the run ends (victory, defeat,
abandon); a save and quit leaves the tape in progress.

### 2.5 CRC-32C

CRC-32C (Castagnoli): reflected polynomial `0x82F63B78`, initial value `0xFFFFFFFF`, final XOR `0xFFFFFFFF`. The check
value of ASCII `123456789` is `0xE3069283`. Same as SPGN core 2.1.

## 3. Writing

### 3.1 Storage

A tape is written with three operations only, those of the game's mod storage (`ModStorage`, v0.115): **append** bytes
durably to the end of a file, **replace** a whole file at once (write a temporary file, move it over), and **delete**
a file (the tail sidecar when the tape closes). No writes at an offset and no truncation. On v0.114.0, which has no
`ModStorage`, the mods do the same through plain files in the same account-scoped folder (design 3.3).

### 3.2 Records, cuts and the tail sidecar

- **Start.** The writer replaces the tape with the lead and the header chunk in one write, and replaces the tail
  sidecar with its lead (flags = 1).
- **Each record** goes to the Brotli encoder (quality 5, window 22 while recording) and, as one tail chunk, is appended
  durably to the tail sidecar. Encoder output is held in memory until the next cut.
- **Cut** (at each room entry, before the room's Checkpoint record; design 3.1): the writer flushes the encoder,
  appends what it produced since the last cut to the tape as one body chunk, then replaces the tail sidecar with its
  bare lead. A cut with no record since the last one writes nothing.
- A crash leaves the tape's body chunks plus a tail holding the records since the last cut: the reader takes both, so
  at most the record being appended is lost. A crash between appending a body chunk and emptying the tail leaves tail
  chunks the body already holds; their record numbers say so and the reader drops them. A crash inside the append of a
  body chunk leaves a chunk cut short, which the reader drops; the tail still holds its records.
- Cuts cost a few hundred bytes each: +6–8% at one per room, against +65–75% for one per record (design 7.2).

### 3.3 Segments: resuming a tape

The encoder's state is in memory, so a resumed session (save and quit, crash) cannot continue the old stream. The
writer:

1. reads the tape and its tail (section 6). A closed or damaged tape is never resumed (the recorder starts a new
   tape that starts mid-run, section 5.5);
2. if the tape ends in a chunk cut short, replaces the tape with its valid prefix (the only rewrite besides repack);
3. starts a new segment: a new encoder, whose first body chunk carries cflags bit 0;
4. replaces the tail sidecar with its lead and the tail records it found, renumbered as they were, and feeds those
   records to the new encoder first. The next cut moves them into the new segment's first chunk;
5. then the recorder appends the Session record (5.6) and goes on.

So the window resets only at a resume, a handful of times per run at most.

### 3.4 Close and repack

- **Close** (the run ended): the writer ends the stream with Brotli's final block as the last body chunk, then appends
  the index chunk and the trailer in one append, then deletes the tail sidecar. A crash in that append leaves an
  in-progress tape whose last chunk may be a whole index chunk without a trailer; readers ignore it (6.2), and the
  next writer may close the tape again. A crash before the delete leaves the sidecar beside a closed tape; readers
  ignore it (`tail-ignored`, 6.2).
- **Repack** (a writer SHOULD, best effort): the whole body re-encoded as **one segment at quality 11** with the same
  chunk boundaries (cuts at the same record numbers), a new index with key 6 true, written to a temporary file and moved
  over the tape. If the game quits first, the next launch repacks closed tapes whose index lacks key 6. A failed repack
  leaves the quality-5 file, which is just as valid. Readers MUST NOT depend on it. Measured gain 10–15% (design 7.4).

## 4. The index

The index chunk's payload is one CBOR map. It lists only **live** checkpoints and room entries (not superseded, 5.6).

| Key | Type | Content |
|---|---|---|
| 1 | uint | Number of records. |
| 2 | array of `[file offset, first record, decoded length]` | Per segment: the file offset of its first chunk, the number of its first record, the length of its decoded stream. |
| 3 | array of `[record, segment, offset, point, floor]` | Per live Checkpoint record: its number, segment, byte offset in the decoded segment, Checkpoint key 1 and key 2. |
| 4 | array of `[record, segment, offset, floor, room class, checkpoint]` | Per live room-entry Boundary (type 1): its number, segment, offset, key 5, key 7, and the record number of the room's checkpoint (Boundary key 41, else the last live checkpoint before it, else -1). |
| 5 | bytes (32) | SHA-256 of every record's bytes, in record order, concatenated (superseded records included): a content hash for caches and branch references. |
| 6 | bool | *opt*, present only when true: repacked (3.4). |
| 7 | map | *opt* Claims, as SPGN header key 7: 1 result (0 victory, 1 defeat, 2 abandoned), 2 floor reached, 3 score, 4 act index, 5 (*opt*) the run's start time as it ended (Unix seconds), when it is not the header's (run params key 9): a co-op joiner's own clock stamped the header, and a run continued from the host's save has the host's. From the writer at close. |
| 9 | map | Integrity: 1 sessions (Session records + 1), 2 rollbacks (Session key 42 = 1), 3 superseded records, 4 multiplayer (header key 10), 5 faults (kind 6 records), 6 incomplete (a fault, a gap, a tape that starts mid-run, or damage), 10 gaps (Session key 42 = 2). |
| 132 | map | *opt* Console summary, as SPGN header key 132: 1 full console (header key 133.1), 2 debug flag (header 133.2, any Session 32.2 or any kind-15 key 7), 3 kind-15 records, 4 of them with key 6 true. Present when header key 133 is or any kind-15 record is. |

Everything but keys 6 and 7 is a function of the header and the records, so a reader of a tape in progress builds the
same index itself (`Cairn.Tape` does, with the same code the writer uses). A reader of a closed tape MAY check the
stored index against the records and MUST report a difference as damage.

**Seek.** To start at a checkpoint, a reader takes its segment and offset from key 3, decodes that segment from its
first chunk (key 2) up to the offset, and parses records from there. Decoding is cheap enough (0.3 ms for a lean run,
4 ms for a run with full dumps, design 7.3) that `Cairn.Tape` simply decodes the whole tape.

## 5. Records

### 5.1 CBOR profile

As SPGN core 3:

- Definite-length items with the shortest head for every integer and length (RFC 8949 preferred serialization).
  Writers SHOULD keep to it; readers MUST NOT require it.
- Value types written: unsigned and negative integers, text (UTF-8), byte strings, arrays, maps, `true`, `false`.
  No `null`: an absent value is an absent key. No floats, no tags.
- Maps have integer keys, except where a map is keyed by data (net IDs, RNG stream numbers, mod IDs, as the registry
  says).
- Map key order is the writer's; readers MUST NOT depend on it. No duplicate keys.
- Readers MUST be able to read or skip any well-formed CBOR item (indefinite lengths, floats, tags, simple values)
  wherever it appears in a record, the header or the index, and MUST NOT require a key order or head width.

### 5.2 Header

One CBOR map, everything known at recording start (design 4): the seed, the game's version, commit, build and content
fingerprint, run parameters, the recorder, unlocks, mods and their builds, console settings, and the format's own
schema version and capability flags. Keys and value types are in [`registry.md`](registry.md) section 1. What SPGN's
preamble and NetIdTable records held is here; what SPGN's header held only after the run (claims, integrity, the
console summary) is in the index. By convention a key that holds what an SPGN header or preamble held keeps that
number; new keys are 140 and up.

### 5.3 Records

Each record is **one CBOR map** with integer keys. **Key 0 is the kind** (uint). The other keys belong to the kind
(registry section 3), except the keys that may appear on any record (registry section 2: decision timing, attention and
offers). Records have no anchors: SPGN's key 1 (anchor) is not written, and kinds that had it keep key 1
unused. A record is one self-delimiting CBOR item, so a reader that does not know a kind skips it by parsing past it.

By convention, a kind or key that holds what an SPGN tape holds keeps SPGN's number (core and Cairn's E1–E20); the
registry gives each one's source. Kinds 0 (Preamble) and 11 (NetIdTable) are not used: they fold into the header.

### 5.4 Checkpoints (kind 20)

A Checkpoint holds a save of the run the game can load as is (design 5.4): full saves, never diffs.

- **Where** (key 1, the point): 0 at recording start and at each resume (the save the game loaded); 1 at each map move,
  at room entry, after the cut; 2 at each fight's end (`pre_finished_room`); 3 when an ancient event ends; 4 when a
  fight inside an event starts (below).
- **Event fight start** (point 4): a fight an event starts without leaving the event (the game's
  `EnterRoomWithoutExitingCurrentRoom`) has no game save at its start, so a reader seeking into it would load the
  event's room entry and replay the event up to it. The recorder writes one by the rule of a fight's room entry: the
  save is made as the fight's room is entered, before its hooks, with its monsters not yet made, so a load builds the
  fight as the game did. It is `ToSave(null)` with the fight as `pre_finished_room`, written as the game writes a combat
  room, with `is_pre_finished` false, `parent_event_id` the event. The game never writes such a save (it refuses to
  serialize an unfinished fight inside an event), and its own load enters such a room alone; a reader puts the event
  under it as the base of the room stack, as the game's load of a finished one does (Cairn Playback
  `EventFightLoad`). A fight whose monsters already stand in the event before it starts (a combat-layout event: the
  game makes them, rolling their HP, as the event is entered) gets one from Cairn Recorder 1.11.0 on, with the run's
  RNG streams those rolls moved put back to before them, so a reader that enters the event again (which makes the
  monsters again) has the fight's monsters and RNG as they were; it then enters the fight over the combat state the
  event made, as the game did, not a room that makes monsters of its own (Cairn Playback 0.21.0). It is written only
  when nothing drew from those streams between the event's start and the fight; else none, and a reader replays the
  event (as for every such fight before 1.11.0). It is written in the same body chunk (no cut), the fight's room-enter Boundary
  names it (key 41), and a reader that does not know point 4 passes over it (it is not a room checkpoint). Key 7 is the
  save's mod state, read only: mod state change records follow the game's saves alone. A resume never matches it (5.6).
- **Key 3** says how key 4 is encoded: 0 = the game's `SaveManager.ToJson` of `SerializableRun`, UTF-8. Key 8 is the
  game's save schema version.
- **Counters** (key 5, design 5.3): `{1: next action ID, 2: next hook ID, 3: {net ID: [next choice ID, next reward set
  ID]}}`, read at the save point. With ChoiceReserved (21), RewardSetBegun (22) and the action and hook IDs on records,
  every counter between checkpoints is "one past the highest seen". A writer that cannot read a counter leaves key 5
  out and clears capability 4 (registry 6).
- **Combat leftovers** (key 6): `{net ID: [turn number, turn phase, energy, stars]}`, read at the save point from each
  player's combat state; at a fight's end (point 2), once the fight's end has settled (the game can still change them
  after that save: a fight won as the enemies' turn ends counts the players' turn up). A writer that waits holds the
  checkpoint and the records after it and writes them in their order, so the record order is the save's. Cairn Recorder
  before 1.6.0 read a fight end's at the save: a reader loading one of its fight-end checkpoints takes the room's next
  checkpoint's key 6 (header key 6 names the producer). The game keeps these from a fight's end until the next fight and its state checksum reads them
  (the full combat state's player entries), but its save does not hold them: a reader that loads a checkpoint after a
  fight puts them back on the players, or the first checksum there differs. Players with no combat state (no fight yet)
  are left out, and key 6 with them when no player has one. The old Playback's saves held the same as
  `cairn_player_combat` (without the phase).
- A room-entry Boundary (type 1) carries key 41, the record number of the room's checkpoint.
- Co-op: each checkpoint is the full multiplayer save (all players), and key 5's map lists every player.

### 5.5 A tape that starts mid-run

When the recorder starts on a run already under way (installed mid-run, the tape lost, the run played elsewhere), the
header carries key 143 (the floor) and the first record is a point-0 Checkpoint of the loaded save. It replays, seeks
and steps back like any tape from there on. The index marks it incomplete.

### 5.6 Sessions and superseded records

A resumed session writes a **Session** record (kind 4) first in its new segment (after any re-encoded tail records).
Key 42 says what the recorder found (design 3.4):

| Key 42 | Meaning | Key 43 |
|---|---|---|
| 0 (or absent) | continue: the save the game loaded is the tape's last checkpoint (save and quit, crash); an event fight's start (point 4) is not a save the game loads and is not counted | record number of that checkpoint |
| 1 | rollback: the loaded save is an earlier checkpoint (an older cloud save won, a backup restored) | record number of that checkpoint |
| 2 | gap: no checkpoint matches and the save is further on (played elsewhere) | absent |
| 3 | in place: no reload; the run's ID counters were reset where they stand, as a reload leaves them (a replay of a run that resumed here, recorded while it plays) | absent |

**Superseded records.** On a Session with key 42 = 0 or 1, every record after the checkpoint named by key 43 (or, if key
43 is absent, the last live checkpoint before the Session) and before the Session is **superseded**: the game undid it
by loading the save. Superseded records stay in the file for analysis; a replay MUST skip them, and the index leaves
them out. A gap supersedes nothing: the next record is a point-0 Checkpoint of the save the game loaded, and the
decisions inside the gap are missing.

**In place (key 42 = 3).** A recorder that records a replay (the old Playback replaying an old tape, design 12.2)
sees the replay reset the run's ID counters (next action, hook, choice and reward set IDs) and drop the players'
combat state at the old tape's resume, as the game's reload would have, without loading anything. It writes a Session
with key 42 = 3 at that moment, before its next record. Nothing is superseded, no point-0 Checkpoint follows and the
boundaries after it are not echoes. A replay of the tape makes the same reset there: when the next record is a
CombatStart boundary, as that fight is set up, before its first record; otherwise before the next record runs.

**Which tape a save belongs to.** The seed, character, game mode and start time (run params) name the run. In co-op every
machine stamps a new run's start time with its own clock, and a continued run has the stamp of the host's save: a joiner's
tape can carry another start time than the save it goes on from. A recorder on a joiner's machine may go on with such a
tape only when it is sure of the run (Cairn Recorder 1.27.1: the tape already holds a point-0 Checkpoint with the host's
start time; or the save is one of its checkpoints, the run timers agree, and the stamps are within 10 s or the run is at least
two minutes old). The header stays as written; the claims give the start time the run ended with (section 4).

After a resume, the recorder writes a point-0 Checkpoint of the loaded save and the game's echo of the room entry, as
usual for a room entry.

### 5.7 Inputs and reward claims

Inputs are the meaning-level records: Action, Choice, Opened, the RewardClaim of a reward that has no Opened, the input Auxes
(an `event_option`, an `end_turn`), ConsoleCommand and ModChoice. An Action and a Choice also hold the game's own
serialized form of the input, written with the game's `PacketWriter` (Action key 5 the type name and key 4 the bytes,
Choice key 4), which a replayer on the build named in the header (keys 2, 101, 103, 122) may decode with the game's
own `Deserialize`. A tape holds no other raw form: the RawInput record (kind 18, key 40) and capability 6, the local
player's out-of-combat messages, were taken out again on 2026-12-12 (design 6) and their numbers are free (registry).

A player's turn usually ends with the end-turn button's action (an Action record, `NetEndPlayerTurnAction`), and a card
or a death ends it from inside the action that runs it. The game's own command that ends a turn (`PlayerCmd.EndTurn`)
can also be called with no game action running: the game's AutoSlay does, and so can a tool or mod that drives the
game. That end takes no action ID and sends nothing, so no Action holds it; the writer records it as an `end_turn` Aux
(key 3 the player, key 5 the turn number, key 4 `can_back_out` or `cannot_back_out`, the call's argument), at the
point of the call, before the turn's end runs. A replayer makes the same call there once the player can act in that
turn; a turn already ended is left as it is (the call changes nothing then). A writer before Cairn Recorder 1.14.0
wrote nothing for such an end, and a replay of its tape waits at that turn.

**Openings.** Some inputs are over only after a choice they ask for, or a reward they offer: a purchase, a rest-site option, a
card, card-removal or card-upgrade reward. Their own records (ShopBuy and `shop_purchase`, RestOption and `rest_option`,
RewardClaim) say what came of them and are written when they are done. An **Opened** record (kind 19, registry 3.12) is written
as the player opens them, before anything they ask or do, and is the input a replayer performs; so is a treasure chest's
opening, which pays its gold. It is written for every player of a co-op run.

- A purchase has one when it can go ahead: the entry in stock, the gold there. A purchase the game makes by itself (Lord's
  Parasol) has none: a ShopBuy with no Opened before it is the game's.
- A gold, potion, relic or special-card reward has none: its RewardClaim is written as it is picked, before its effects.
- **Closed without a choice** is an Opened, an empty Choice (or a card reward's Choice of no card), and no purchase or claim of
  it; a closed rest option has its RestOption with key 4 false. Nothing else says so.
- One opening can hold others: a Blitz merchant's card rewards are the purchase's Opened, then one for each reward opened.
- A choice belongs to the opening that asked: the player's latest whose key 7 is not above the Choice's ID. A teammate's Choice can
  reach the recording machine before the opening it answers is made there, and so stand before it on the tape; by key 7 a
  replayer can tell.

A writer that writes openings promises capability 13. Tapes before Cairn Recorder 1.22.0 have none: their reader must work out
from the records after a choice what had asked for it. Cairn Playback does not read them any more; `Cairn.Tape.Check opened`
writes converted copies.

A RewardClaim names the reward as the game's reward set held it when it was selected: key 10 the set's ID (the one a
RewardSetBegun, kind 22, gave it) and key 11 the reward's position among the set's rewards, so a replayer can select
exactly that reward. Both are absent when the writer never saw the selection (a reward skipped without being opened;
tapes before Cairn Recorder 1.9.0). A card, removal or upgrade reward's RewardClaim comes after the Choice that completes it (Cairn Recorder 1.9.0 to 1.21.0 wrote
the local player's card claim right before its pick). A card reward screen closed without a pick has no claim then (a skipped
claim, key 6, follows when the room is left).

### 5.8 Full dumps

A Checksum record's key 5 MAY hold the game's `NetFullCombatState` as a **byte string** (not base64 as in SPGN); SPGN's
text copy (key 6) is not written. Opt-in, or written around a checksum that differed.

### 5.9 The run's end (RunEnd, kind 23)

When the run ends (victory, defeat or abandon), the game makes one last save of it, `RunManager.ToSave(null)` in
`RunManager.OnEnded`, and hands that `SerializableRun` to `RunHistoryUtilities.CreateRunHistoryEntry`, which builds the
run's history entry from it (a `RunHistory`: players' decks, relics, potions and badges, the map history, seed, times,
mode, ascension, the dread streak, build and platform) and writes it as the `.run` file. A writer that sees the run end
writes that entry once, as a **RunEnd** record (kind 23), after the run-end Boundary (type 7) and before the close: key
1 the result (as index claim 1) and key 11 the `RunHistory` exactly as the game writes its `.run` (the game's JSON, with
its `schema_version`). For a run the game keeps, that is the entry the game wrote; for one it does not keep (a replay,
an unsaved run), the writer has the game build the same entry without writing it.

**Why the `RunHistory` and not the final save.** The game keeps `.run` files readable across its updates: it loads one
through its save migrations (`RunHistory` has its own schema version and migration chain), and the entry holds only
what the page shows, with the badges already worked out. A page drawn from the final save instead needs that save
read by the viewing build (a `SerializableRun` is much bigger, holds every mod's added save data and changes more
often) and the badges worked out again by the viewing build's rules and content, which can differ or fail on another
version or without a mod the run had. So a reader draws a tape's page from key 11, put through the viewing game's own
`RunHistory` migrations as the game does a `.run`, and gets what the game would show for that `.run`, on any version
and mod set where the game would show it. Either costs a tape almost nothing (registry 3.11).

Cairn Recorder 1.12.0 (2026-12-13, test tapes only) wrote the final save instead: keys 3, 4 and 8 as a Checkpoint's,
key 9 the dread streak and key 10 the platform the game passed. A reader MAY draw from those when key 11 is absent; no
writer writes them now.

A reader that draws a run's history page from a tape (Cairn Playback's Run History) takes the last live RunEnd, and
only when there is none the last checkpoint (a tape in progress, or one from an older writer), knowing that one is as
of a room's entry or a fight's end, not the run's end: the last floor's deck, relics, HP, gold, run time and badges can
miss what came after it.

**Why a record and not a checkpoint point.** A checkpoint is a place a reader can load the run and carry on from
(5.4): the index lists it (index key 3), seeks and steps back pick from those, and a resume matches the game's loaded
save against them. The run's end is none of these: it describes a run that is over (its final save would load a
dead or won run), comes after the last input, and nothing ever seeks to it. As a record it stays out of the index
(whose layout does not change), and a reader that does not know kind 23 skips it (6.3), so earlier readers' seeks and
step-backs are untouched. Finding it costs a reader nothing more: it is among the tape's last records, and a reader
decodes the whole tape on open anyway (section 4, Seek).

### 5.10 Capability flags

Header key 141 lists capability flags (registry 6), the promises a writer makes about which records and keys a tape
holds. From the first Workshop release on, anything new gets a flag, and readers test flags, not recorder versions. The
one exception is an optional key whose absence says all there is to say, because no reader would do anything else on
knowing that the writer could have written it: the player names of 5.16 have no flag.

Each flag is of one of two kinds:

- **Must-understand**: a reader that does not know the flag can't replay the tape correctly (it would read an input
  wrongly, compute a checksum another way, or miss a record it has to act on). A reader that replays tapes MUST refuse,
  before it starts, a tape whose key 141 holds a must-understand flag it does not know, and SHOULD say that a newer
  reader is needed. A tool that only lists or inspects tapes may go on (6.3).
- **May-ignore**: what the flag promises is information a replay is correct without (timing, what the players looked
  at, extra checks). A reader that does not know it plays the tape as if the flag were absent.

A reader tells the kind of a flag it does not know **from its number**: flags 1 to 99 are must-understand, flags from
100 up are may-ignore (0 is no flag; a reader treats it as an unknown must-understand flag). So a new flag gets its kind
when it is added: a number below 100 when older readers must refuse the tape, from 100 up when they may play it. The
first release's flags, 1 to 14 (registry 6), are known to every reader from that release on, so their kind is
information only; the registry marks it anyway. A free number below 100 (registry 7) is unknown, so must-understand, to
every reader that does not know its new meaning. An entry of key 141 that is not an unsigned integer is no flag and is
ignored.

Why by number and not by a registry column alone: a reader can only judge a flag it does not know from the tape itself,
and the number is all the tape says about it. A range costs one comparison and keeps key 141 a plain list. The default
is the safe side: a flag added without thought about its kind lands below 100, and older readers refuse the tape rather
than replay it wrongly. Format version 0.1 is unchanged: the rule was set before the first release, and every tape a
writer has made lists only flags 1 to 14.

### 5.11 Branched tapes (header key 121)

A **branched tape** is a run handed from a replay to a player (Cairn Playback's Take over, `playback/docs/TAKE-OVER.md`):
its first records are the replayed tape's, copied byte for byte, then what was played live. Its header is the source's
header with key 121 set (a branch of a branch replaces the key); every other header key keeps the source's value (key 6
names the recorder of the copied records, which readers may gate on). The copied records keep their record numbers, so
Session key 43, Boundary key 41 and the index's references mean the same; superseded records are copied too and stay
superseded. Key 121 is a map (registry 1.2): 1 the source's file name, 2 the source's content hash (SHA-256 of its
records' bytes in order, as index key 5), 3 the number of records copied (records from this number on are the live
play), 4 the source's record count when it was branched, 5 the reason, 6 when (Unix seconds), 7 the recorder that wrote
the branch `[name, version]`, 8 and 9 player names (5.16). No Session record marks the hand-off: nothing was reloaded. A recorder never resumes a
branched tape from a save: its checkpoints are the source's. A source that ends with its run given up is copied up to its
RunEnd Boundary, not further (Playback 0.36.0). When the player went on past the source's last record, what the game did by
itself in between (the enemies' turn, a hand dealt) is on no record: a reader lets the game finish before the first live
record and compares nothing from before it with the records after it (checksum IDs skip there). A reader replays and seeks a branched tape as any tape.
**Actions left behind** (Cairn Recorder 1.27.3 on): at the hand-off the source's game can have given action IDs to cards that were still
queued behind one waiting for a choice (Headbutt); their records come after the copy end. The branch's first live records note each as an
Aux `action_cancelled` (key 8 its ID), so a reader passes over the ID as for any cancelled action, though the record stands after
the checksum that counts it. An older branch lacks them: that one checksum differs.
Its copied records keep their decision timing (5.13), so its run time goes on from the source's.

### 5.12 Attention and offers (keys 33, 34)

What the players looked at and signalled (key 33: screens, hovers, emotes, pings) and what the game offered the
recording player (key 34: card rewards, choose-a-card and choose-a-relic screens, chests, reward screens, shops, event
options), between one record and the next (registry 2.1 and 2.2; SPGN's E17, with no nulls and model IDs as text).
Neither changes the run. Both keys **ride on the next record written**, of any kind, and describe the gap before it:
they add no records, so record numbers and the index stay what they would be without them. A record carries key 33
only when something ended in the gap, key 34 only when something was offered. A view still open when the run ends is
written on the run's last records; one open at a save and quit is lost. A tape started with them promises capability 10
(the recorder's `record_attention` setting). Records written after a resume or in a branched tape carry them as the
setting is then, whatever the header says, so a reader looks for the keys on every record.

A reader never treats either key as an input: a replay is correct without them. They describe the recording machine (a
teammate's screens and hovers arrive with network latency; an offer to a teammate is not recorded). Records copied into
a branched tape (5.11) keep them. Two recordings of the same run differ in key 33 and may carry key 34 on other records.

### 5.13 Decision timing (keys 22–28, header key 146)

How long the player took over each decision, and when every record was written (registry 2.3; SPGN's E12, cairn-old-spgn
`spec/spec/extensions/cairn.md`, whose design and reasons hold here; capability 9). Cairn Recorder 1.19.0 on.

- **Every record** carries key 23, the ms since the record before it in its segment (written even when 0). A
  **segment** is one clock: a new tape's, a resume's (its Session record) or a hand-off's (the branch's first live
  record), and its first record also carries key 24, the segment's start in Unix ms. A record without key 23 is
  untimed and ends its segment; records with key 23 after it stay untimed until one with key 24. Times are whole ms
  from a monotonic clock.
- **Of the gap**, key 25 is the ms with the game paused (`RunManager.IsPaused`, the pause menu) and key 26 the ms with
  the game window unfocused and not paused; both only when above 0.
- **The local player's decisions** carry key 22, the think time: active ms (pauses and unfocused time out) from the
  moment the game was last ready for an input to the input. Ready moments: a Boundary written; an action of the local
  player or of no player finished; an action paused for the local player's choice; an overlay screen opened or closed;
  the map opened for the next move (not from the top bar); the player's previous input. Absent when none is known yet
  in the segment. Key 22 is on the local player's Actions they asked for (the request, `RequestEnqueue`, is the input),
  Choices, RewardClaims that are the pick itself (gold, relic, potion, special card, a skip; not a card, removal or
  upgrade reward's, whose pick comes later), ShopBuys (the purchase's start), aux `event_option`, `rest_option`,
  `crystal_sphere_click` and `end_turn`, and ModChoices of theirs.
- Key 27, the input lag: ms from the input a record stands for to the record (an action queued behind others; a
  teammate's action from its arrival in the local queue).
- Key 28, the game speed, on a segment's first record and when it changes: `{1: fast mode name, 2: time scale × 1000}`.
- A record the recorder holds back and writes later (a fight end's checkpoint until the fight settles, 5.4) is timed
  at the moment it stands for, so the gaps stay in tape order.

**Reading.** A record's time in its segment is the sum of key 23 from the segment's first record. The **time the
recording took**, as the game's own run timer counts it, is key 23 less key 25 summed over the live records in order:
superseded records (5.6) count nothing, as the game's timer went back to the loaded save's time, and untimed records count
nothing (`Cairn.Tape.RunClock`). The **run's time** is the game's own timer, in the checkpoints' saves and the RunEnd's
history entry (`run_time`, whole seconds): a reader takes it at each of them, and between two goes by the keys where the
two clocks agree there (the reference: `Cairn.Tape.RecordedTime`). On a played run both are the same but for rounding and
play the tape does not have (a gap, 5.6). Key 23 less keys 25 and 26 is the time the player was there. Copied records of a
branched tape (5.11) keep their bytes and so their times; the live play is a new segment, so a branch's run time is the
source's up to the copy end plus the player's own.

**A recording of a replay** (a re-record: a run a replayer drives, recorded) has the replay's own start time in run
params key 9 and the replay's pace in keys 22–28. Header key 146 (registry 1.3) keeps the original run beside it: key 1
the replayed run's start time (Unix seconds: the replayed tape's own key 146 key 1, else its run params key 9), key 2 the
replayed tape's file name. A reader matching a tape to the game's history file (`<start_time>.run`) uses key 146 key 1
when present, else the start time in the index's claims (section 4, key 5), else run params key 9. While Cairn Playback replays a timed tape the game's run timer reads the recorded run's time, so a
re-record's saves and RunEnd carry the original run's `run_time`; its keys 22–28 sum to the replay's.
**So a reader never shows keys 22–28 of such a tape as the player's:** the run's time comes from the saves alone, and its
pace is not offered as the run's. A tape is a recording of a replay when it has header key 146, or when its saves and its
keys disagree on more stretches than they agree on: the old Cairn Playback drives the game's timer too but tells the
recorder nothing, so its re-records have no key 146.


### 5.14 Player stand-ins (capability 14)

A tape holds no player's platform account ID (a Steam ID): the players never agreed to be in someone's report or share,
and an ID leads to a person's profile. So a tape can be passed on as it is, with no cleaning step.

- **The numbers.** A net ID below 2^32 is no account (1 in single player; a local test game's 1, 1000, 2000) and stays as
  it is. Net IDs from 2^32 up get the numbers after the largest small one (in a Steam run 1, 2, 3…), **in the numeric
  order of the real IDs**, not the seats': the game orders some effects by net ID (`DeterministicModelComparer`), so
  another order could change a fight. The game's random numbers use the seat. Every player's machine, and every resume
  or rejoin, gets the same numbers from the same set of players. Other IDs of a player (the local player's account ID,
  which names the game's account folder in paths) get that player's number.
- **Replaced as the recorder writes**, everywhere: header (keys 120, 142), every record's owners, senders, map keys and
  texts, the saves of checkpoints and the RunEnd (numbers, map keys, and the map drawings, which the game packs as gzip
  and base64: unpacked, replaced, packed again), and the packed bytes of actions, choices, messages and full dumps. The
  game writes a net ID as a 64-bit field at any bit position, so these are replaced in place, the same length, at every
  bit offset. The checksum label (key 4) names players too. Text also loses the player's home and the game's user data
  folders (`~`, `user:/`), as mod state does (E13 section 6): an error text (Fault key 2) can hold a path.
- **Checksums** (kind 7) are the game's own over the same state with stand-ins, which is what a replay with stand-ins
  computes. The game's original value is never written: with everything else known, an ID could be worked back from it.
  One whose state keeps an ID that a same-length swap can't replace is left out.
- **A mod's message** (kind 13 with key 7) may pack an ID any way. In a run with account IDs it must read back into its
  type and write the same bytes, before and after the swap, and no known ID may be left in it; else it is written with key
  9 (why, text) and no payload (key 4). No mod is named: the rule is generic.
- **The last check:** before a record or the header is written, its bytes are searched for every known ID: as a 64-bit
  field at every bit offset, big-endian, as decimal text (ASCII and UTF-16, at every bit offset) and hexadecimal, a Steam
  ID's account number as text, any individual Steam ID as text or a CBOR number, and inside gzip streams. On a hit the
  record is not written: a Fault (kind 6, saying which form, never the ID) stands in its place and the recorder writes
  nothing more to the tape, which stays in progress. A header with a hit is never written.
- **Resume.** A loaded save holds the real IDs; the recorder puts it through the same replacement before comparing it
  with the checkpoints (5.6). A tape in progress without capability 14 is not continued: a new tape starts mid-run.
- **Readers** replay with the stand-ins as net IDs. A reader on the machine of one of the players may match the run's
  history file (`<start_time>.run`, header 146 key 1 or run params key 9, and the seed) and work out each stand-in from
  its real IDs, to show real names. No name that comes from the platform, the game or a history file is ever written to a
  tape, a teammate's least of all; the one name a tape can hold is the one its own player typed for it (5.16).
- **Older tapes** (without capability 14) hold the real IDs and still play; a reader that passes tapes on (reports,
  shares) refuses them.

### 5.15 What depends on the recording game's version

Header key 2 says which game recorded the tape. These are written as that game has them, and a reader that shows them, or
compares tapes of different games, goes by that version:

- **The game mode** (run params key 3) is the game's own number:

  | Game | 1 | 2 | 3 | 4 |
  |---|---|---|---|---|
  | before v0.113 | standard | daily | **custom** | |
  | v0.113 and later | standard | daily | Dread | Blitz |

  Run params key 7 (custom run) is right on every game: a writer on a game before v0.113 sets it when the mode is 3. So a
  reader that finds mode 3 on a tape from such a game takes it for a standard run that is custom, as the game's own save
  migration does; key 7 alone is not enough, since an unmapped 3 reads as Dread.
- **Payloads** of actions, choices, messages and checkpoints are the game's own bytes, and only a game of the same version is
  sure to read them (a relic pick, for one, says which round it is for only since v0.114).
- **What a game never says is left out**, never made up. Before v0.113 there are no teammates' map pings (key 33), and in co-op
  another player's shop purchase has no message or opening of its own, only the messages for what it cost and gave.

### 5.16 Player names (header key 147, key 121 keys 8 and 9)

A player can type a name for their tapes (Cairn Recorder 1.29.0 on, "Name in my tapes"). With none typed the tape has none
of these keys and is what it would have been before them.

- **What is written.** Header key 147 is the name of the player whose machine recorded the tape; their seat is header key
  142. A recorder writes no other player's name, never fills one in by itself (from the platform, the game or the system),
  and writes none while a replayer drives the run (5.13). The header is written once, so a tape has the name that was set
  when it was started; a resume (5.6) keeps it, whatever is set by then.
- **Branches** (5.11). Key 147 stays the source's: the copied records are that player's. Key 121 key 8 is the name of the player
  who took over, for the records from key 121 key 3 on. A branch of a branch lists the hand-offs that lie among its copied
  records in key 9, `[first live record, name]` each, oldest first, `""` for a player without a name, so nobody's play passes for
  another's; it is left out when neither key 147 nor any of them has a name. With more than 32 the oldest are written as one
  without a name. A copied name is written as rule "plain text" below would read it.
- **A claim.** Anybody can type any name, so a reader shows it as what the player calls themself, never as an account or as
  checked, and never uses it to tell players or tapes apart. A name the reader has from the player's own machine
  (5.14) comes before it.
- **Plain text**, on writing and again on reading, since the file may come from anywhere: every line break, tab and kind of
  space is one space, none at the ends; no control, format (direction overrides, zero-width), private-use or
  unassigned character, no unpaired surrogate and no letter that draws nothing; at most three combining marks in a row;
  `[` and `]` become `(` and `)`, as square brackets are markup in the game's texts; at most 32 code points. The reference is
  `Cairn.Tape.PlayerName.Clean`. Nothing left means no name.
- **No account ID.** A name shaped like a Steam ID in any written form (also with signs between its digits), or that is only a number of
  eight digits or more, is not written, and a reader takes it for no name. The last check of 5.14 covers the header as it
  did. A recorder looks for the player's own IDs in the name first and leaves the name out on a hit, so that a name never
  stops a recording.
- **Later.** A random player ID or a signature would be keys of their own beside these; the name stays a text.

## 6. Reading

### 6.1 Closed or in progress

1. Check the lead (2.1): wrong magic, an unsupported major or the tail flag → reject the file.
2. If the file ends in a valid trailer whose index chunk ends right before it, and every chunk from offset 8 to the
   index chunk is whole and passes its CRC, the tape is **closed**.
3. Otherwise it is **in progress**: scan chunks from offset 8 (one 16-byte read per chunk), stop at the first chunk
   that runs past the end or fails its CRC (6.2), decode, read the tail sidecar if there is one, and build the index.
4. The first chunk must be the header chunk holding a map; otherwise reject the file.

### 6.2 Damage and what the format expects after a crash

A reader never fails on damage after the header, only on a limit (6.4): it reads what it can and reports problems. `Cairn.Tape` uses these
codes; "note" problems are what the format expects after a crash and lose nothing a recorder had made durable, "damage"
means records may be missing or wrong.

| Code | Severity | When |
|---|---|---|
| `torn-chunk` | note | The tape's last chunk runs past the end, or is its last bytes and fails its CRC: dropped. |
| `corrupt-chunk` | damage | A chunk that is not the last fails its CRC: nothing after it is read. |
| `trailer-invalid` | damage | The file ends like a trailer but its index chunk is not where it points, or a chunk before it is bad: read as in progress. |
| `index-without-trailer` | note | An index chunk with no trailer after it (a close cut short): ignored. |
| `index-invalid`, `index-mismatch` | damage | The stored index does not parse, or differs from the one the records give: the one they give is used. |
| `segment-start-missing`, `record-number`, `after-final-block`, `brotli-invalid`, `record-cut` | damage | The body does not decode as section 2.3 says: reading stops there. |
| `second-header` | damage | A header chunk after the first: ignored. |
| `unknown-chunk` | note | A chunk kind the reader does not know: skipped. |
| `malformed-record` | note | A record that is not a map with an unsigned key 0: kept, not interpreted. |
| `tail-invalid` | note | The sidecar has no tail lead: ignored. |
| `tail-torn` | note | The tail's last chunk is cut short or fails its CRC: that record is lost. |
| `tail-corrupt`, `tail-gap`, `tail-record` | damage | A bad tail chunk before the last, a jump in record numbers, or a tail payload that is not one CBOR item: the tail is read up to it. |
| `tail-stale` | note | Tail records the body already holds: dropped. |
| `tail-ignored` | note | A closed tape's sidecar still holds records: ignored (the tape has them all). |

A reader that recovers records from the tail of a tape in progress MUST take them only in record-number order, starting
at the number after the body's last record.

### 6.3 Unknown data

- A reader MUST NOT fail on a record kind, header key, record key, index key, map key inside a known structure, enum
  value or aux type it does not know. It skips or keeps it, and treats an unknown record as information, never as an
  input.
- A known key holding an unexpected type SHOULD be treated as absent and reported.
- Unlike SPGN (core 9.3), numbers here are not interpreted by producer: there is one registry, and every producer of
  `.cairn` uses it.

### 6.4 Limits

A tape can come from anyone, and a few bytes can claim gigabytes. A reader MUST refuse a tape beyond these limits, whole,
before it uses the memory or the time; unlike damage (6.2), nothing of it is read. A writer MUST NOT write one: it stops
recording to the tape before the limit, and what it wrote stays valid.

| What | At most | Largest seen |
|---|---|---|
| The tape file, and its tail sidecar, each | 8 MiB | 162 KB; tail 455 KB |
| The header's CBOR | 2 MiB | 84 KB |
| All records' CBOR, the tail's included | 128 MiB | 10.5 MB |
| One record's CBOR, so one save | 4 MiB | a save 262 KB, a RunEnd 142 KB |
| Records | 500,000 | 3,779 |
| Chunks in the tape file | 10,000 | 53 |
| Body segments | 1,000 | 6 |
| CBOR items in one record, or in the header | 100,000 | 808; header 612 |
| CBOR items in all records, and in the index | 1,000,000 | 63,935 |
| Levels of arrays, maps and tags inside one another | 96 | 8 |

An item is every CBOR data item, map keys included. The largest seen are over the 564 tapes there were on 2026-12-16 (runs of up to 48
floors, up to four players, Workshop mods); each limit is at least ten times that. A tape's index MUST NOT be trusted
where it differs from the records: a reader uses the one it builds.

## 7. Files

- Tapes live in each mod's own storage (Workshop rule R5): per account, local, outside Steam Cloud (design 3.3). The
  file name is the recorder's choice; the sidecar is the tape's name plus `.tail`.
- A run played on two computers is two files that overlap at one checkpoint; a later `cairn-tool join` makes one tape
  of them (design 3.4). Not part of 0.1.
- Tapes are the user's data. Tools write new files; they never change a source tape except a recorder repacking its
  own tape on close.

## 8. Conformance

- [`vectors/`](vectors/) holds files every reader is checked against, with the expected reading of each
  (vectors/README.md). `Cairn.Tape` passes them in its T0 (`../src/t0.ps1`, `t0.ps1` here).
- [`schema/cairn.cddl`](schema/cairn.cddl) describes the header, the records and the index in CDDL (RFC 8610). It is
  descriptive: it lists every key with its type, and leaves room for unknown keys.
