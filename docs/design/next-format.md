# A Cairn tape format without SPGN's constraints: design (2026-12-10)

Copied from `jacobmetrick/cairn-old-spgn` (`spec/design/next-format.md` at baf6829e). Paths such as `recorder/...`, `playback/...`, `spec/...` and `HANDOFF-next-format.md` refer to that repository.

Status: **design only, nothing built.** It answers `HANDOFF-next-format.md`. Game version for every claim: v0.114.0.

## 0. Decisions (the user, 2026-12-10)

- **The new format stands alone.** A new recorder and a new playback are built on `.cairn` only, wholesale, not by
  migrating the current mods piece by piece. Nothing in the new world writes `.spgn`.
- **SPGN interop is not a priority.** A `.spgn` exporter is a stretch goal for later; importing Spirebird `.spgn` tapes
  into the new playback is a later goal too. Cairn-written `.spgn` tapes (with Cairn's E extensions) are not supported
  any further: only the user made them.
- **Numbering is a convention, not a constraint.** Where the new format records what a `.spgn` tape records today, it
  reuses SPGN's numbers for it; it is free to restructure everything else.
- **Name:** the format is Cairn; the magic is `CAIRN`, the file extension `.cairn`.
- **A new repository** (decided 2026-12-10): the new work goes to a new, public `jacobmetrick/cairn`; the old one
  became `cairn-old-spgn` (section 11.2).
- **Same mod IDs and names:** the new mods are `CairnRecorder` "Cairn Recorder" and `CairnPlayback` "Cairn Playback",
  as before. If an env ever has to load an old and a new mod of the same kind together, the *old* ones get new IDs
  and names (for example `CairnRecorderOldSpgn`, "Cairn Recorder (Old SPGN)"). The bootstrap env of section 12.2 loads
  the old Playback with the new Recorder, so it needs no rename.
- **Step back inside a fight is in the first version** (section 11.4). Seeking arbitrarily into the middle of a fight
  or a floor is still not supported.
- **Environments:** `sts2-envs` stays the env repository for both worlds (section 12).
- **A fourth migration measure:** how long Back takes, by case (section 12.1).

## 1. What changed from the hand-off

Checked against `spec/spec/core.md`, `spec/spec/extensions/cairn.md`, `recorder/docs/FORMAT.md`,
`playback/src/Spgn/RunCounters.cs` and `playback/docs/GAME-SEEK.md`. Most claims hold (container layout, no
compression, 19 extensions E1–E20 with no E15, dump keys 5 and 6, the dump defaults of both recorders, the two reader
copies, the byte-for-byte match with four Spirebird tapes). Corrections:

1. **"+12–16% on a lean tape" compares compressed saves with an uncompressed tape.** 48 saves in one Brotli stream
   (16–19 KB) are 10–13% of a lean `.spgn` (146–161 KB). Against the lean tape *compressed* the same way (29–32 KB)
   they add **48–60%**. The useful number is the total: a compressed tape with all 48 checkpoints is **46–51 KB, about
   a third of today's uncompressed lean tape** (section 7).
2. **Cairn Recorder already records the action and hook IDs** (E4: action key 6; E5: hook IDs on `hook_action`,
   `action_resumed`), and choice records carry their choice ID (core 6.4). `RunCounters` uses them when present. What
   is *not* recorded is: choices the game settled by itself (they reserve a choice ID, and inside a card play they take
   an action ID on resume, with no record), and reward set IDs. Proposal 3 is therefore two new records and counters
   at checkpoints, not a rewrite (section 5).
3. **The floor-46 miss (518 vs 517) was `combat.lastExecutedActionId`** (GAME-SEEK.md, step 2), the action counter,
   on a Cairn Recorder tape that has E4 IDs. The tape's derivation could not place the action ID of a game-settled
   choice's resume. Same conclusion as the hand-off, sharper cause.
4. **Random access by chunk is not needed.** With one Brotli window across chunks a chunk cannot be decoded alone,
   and a keyframe that resets the window costs 2.5–2.8× in size (section 7.1). But decoding a whole run is cheap: the
   largest Spirebird tape (36 MB raw) decodes in 12 ms, a dump tape in 4 ms, a lean tape in 0.3 ms. A seek decodes
   from the start of the stream and parses only from the checkpoint on.
5. **Not every out-of-combat input is a net action** (open question 4). Map votes, treasure relic picks, the next-act
   vote, potions and console commands are; rewards, the shop, events (Neow included), rest sites and chests are net
   *messages*, whose receive handlers only act for a remote sender. Each still has a serialized form (section 6).
6. Smaller: GAME-SEEK.md gives a kept save as about 70 KB (game JSON); the hand-off's 95 KB is the indented
   `cairnstart.json` file. Compact JSON of the save plus counters is 40–41 KB. The hand-off's 7X40QM2N7HKV one-stream
   figure (20.3 KB) was of the whole start files; the save and counters alone are 16.3 KB.

## 2. Goals and non-goals

Goals: exact, fast seek to any room on any tape without a replay having been there; one file that is valid at every
moment (no finalizer); a crash loses at most the current record; counters recorded, not inferred; smaller files than
today, dumps included; one reader, shared by the new recorder, the new playback and the tools.

Non-goals: SPGN interop (the exporter and the Spirebird import are later goals, sections 9 and 10); reading
Cairn-written `.spgn` tapes; replacing SPGN for other producers; seeking arbitrarily into the middle of a fight or floor (the game has no combat save;
GAME-SEEK.md (b)); decoding a chunk alone.

Constraints: C# only, using what the game's runtime already ships (`System.IO.Compression.Brotli.dll` and
`System.IO.Compression.Native.dll` are in the v0.114.0 Windows build; the game itself uses `GZipStream` from the same
native library); generic mod handling only; mod storage per Workshop rule R5.

## 3. Layout

All container integers little-endian. CRC is CRC-32C as in core 2.1.

```
file    = lead, { chunk }, [ trailer ]
lead    = "CAIRN", u8 major, u8 minor, u8 flags                      (8 bytes)
chunk   = u32 length L, u8 kind, u8 cflags, u16 reserved,
          u32 first record number, L bytes payload, u32 CRC-32C       (CRC over kind..payload)
trailer = u64 offset of the index chunk, "CAIRN", 3 zero bytes,
          u32 CRC-32C of the 16 bytes before it                       (20 bytes)
```

| Chunk kind | Payload | Notes |
|---|---|---|
| 1 header | CBOR map (section 4), uncompressed | First chunk. Written at recording start. A resumed session adds a Session record, never a second header. |
| 2 body | the bytes a `BrotliEncoder` produced up to a `Flush` | Concatenated in file order they form one Brotli stream per *segment*. `cflags` bit 0 = first chunk of a segment (new encoder). |
| 3 tail | raw CBOR records, uncompressed | The current room's records, appended and flushed one by one (as today's journal). They live in a sidecar file, `<tape>.tail`, never in the tape itself (3.1). |
| 4 index | CBOR map, uncompressed | Written on close (section 3.2). |

Decoded body = a sequence of CBOR records (section 5), no array head, no count.

### 3.1 Writing

- **Body chunks at room boundaries.** The writer feeds each record to the encoder, and at each room entry (before the
  room's checkpoint record) flushes, then writes the encoder's output as one body chunk. Measured: +6–8% over one
  stream, against +65–75% for a flush per record (section 7.2).
- **Per-record durability through a tail file.** Between room boundaries, each record is also appended, as a tail
  chunk, to a sidecar file beside the tape (`<tape>.tail`) and flushed. At the next boundary the writer appends the new
  body chunk (whose content includes those records) to the tape, then empties the tail file. A crash leaves the tape's
  body chunks plus a tail file; the reader takes both. A torn last chunk fails its CRC and is dropped (at most one
  record). The tape itself is only ever appended to, or replaced whole (repack): the game's mod storage
  (`ModStorage`, v0.115) offers `AppendBytes` and an atomic `WriteBytes` but no truncation or writes at an offset,
  which an earlier draft's in-file tail needed.
- **Segments.** A resumed session (save and quit, crash) cannot continue the old encoder, whose state was in memory. It
  starts a new segment: a body chunk with `cflags` bit 0 and a fresh encoder. The window resets only there (a handful
  of times per run at most), and the tail chunks a crash left are re-encoded into the new segment first.
- **Encoder settings: quality 5, window 22 (4 MB).** q11 is 10–15% smaller but costs 70–120 ms per save alone on
  this machine, q5 1.5–3.6 ms. Window 20 already holds the previous save (the saves alone measured the same at windows
  20, 22 and 24); 22 leaves room for dump tapes. Encoding runs off the game thread (as today's in-progress snapshots).
- **Repack on close (best effort, the writer SHOULD do it):** when a run ends, the writer re-encodes the body as one
  q11 segment with the same chunk boundaries (1–4 s on a full run, off the game thread; measured gain 10–15%), writes
  it to a temporary file beside the tape, then replaces the tape. The index records `repacked`. If the game quits
  first, the next launch repacks closed tapes that lack it; a failed repack leaves the q5 file, which is still valid.
  Readers never depend on it.

### 3.2 Reading and the index

- A file with a valid trailer is closed; its index chunk gives, per segment, the file offset of its first chunk, and per
  checkpoint and room: record number, floor, room type, and the byte offset of the record in the decoded segment. A
  seek decodes the segment up to that offset (milliseconds) and parses from there.
- A file without a trailer is in progress (today's E6 result 3 without a separate snapshot file). The reader scans
  chunk headers (one 12-byte read per chunk, ~50 per run), drops a bad last chunk, decodes, and builds the index
  itself. Nothing else differs.
- Integrity: each chunk's CRC replaces the whole-file CRC. The index holds a SHA-256 of the decoded records for tools
  that want a content hash (the seek cache key, branched tapes' E11 reference).

### 3.3 Where tapes live

Checked in the game (v0.114.0 and v0.115.0 `sts2.dll`, 2026-12-11):

- **v0.115.0 adds `ModStorage.For(modId)`**, the storage the Workshop rules (R5) point mods to. Its own documentation:
  data lives "per account and local only", under `user://{platform}/{userId}/mod_data/`, "outside Steam Cloud". Names
  are at most 72 characters, relative to the mod's data folder. Writes are `WriteBytes` (to a temporary file, then
  moved over the old one) and `AppendBytes`.
- **v0.114.0 has no `ModStorage`.** On it, the mods write to the same account-scoped folder layout through plain
  `user://` paths, and switch to `ModStorage` on builds that have it, so files are in one place on both.
- **Done (2026-12-12, Recorder 1.8.0, Playback 0.14.0).** Mega Crit's rules (megacrit.com/sts2-mod-rules, rule 5 "No
  Global Filesystem Access") encourage mods to move to `ModStorage` now and say new mods will be required to use the
  dedicated mod storage later. `src/Cairn.Mods/` is one storage interface (`IModFiles`) with two backends, chosen at
  compile time from the build's game target (`STS2_0_115_OR_GREATER`): the game's `ModStorage` from v0.115, plain
  files in the same folder on v0.114. The folder is the one `ModStorage` gives a mod,
  `mod_data/<id in lower case>-<8 bytes of the id's SHA-256 in hex>/data/` (`cairnrecorder-7a75b30c05ff7899`,
  `cairnplayback-8a6aec4b9f503a61`), the same on every OS. Each mod moves its files from its old `mod_data/<ModId>/`
  at start (copy, read back, compare, then delete the original). The tape writer maps onto `ModStorage` as it is: it
  never writes back over earlier bytes (body chunks, then the index and trailer, are appended; a resume's cut of a
  torn tail and the repack replace the whole file with `WriteBytes`), `AppendBytes` opens, writes and fsyncs per
  call just as the plain-file sink did (one call per record to the tail sidecar, one per body chunk to the tape), and a
  torn last chunk is still found by its CRC and dropped.
- **What Steam Cloud carries** is fixed by the game: at startup it syncs the profile save, each profile's progress,
  `current_run.save`, `current_run_mp.save` and preferences, and the run history (`SaveManager.SyncCloudToLocal`).
  Nothing a mod writes is in that list.
- **A save has no field a mod can add to.** `SerializableRun` has a fixed set of members; its `extra_fields` is a fixed
  set of four flags. So the Recorder cannot stamp a tape reference into the save for another computer to find.

### 3.4 Resuming without the tape, and across computers

The game resumes a run only from a save, and saves only at a map move, at a fight's end and when an ancient event ends (cairn-old-spgn `spec/design/mid-room-saves.md`); quitting in
the middle of a room resumes at the last of those saves. So every resume starts exactly at a checkpoint the format holds.
On every run start from a save, the Recorder looks in its storage for an in-progress tape of the same run (seed,
start time, character, game mode; a co-op joiner's tape can have its own clock's start time, format spec 5.6) and compares the loaded save with that tape's checkpoints. Saves are compared by a
hash of their JSON with the fields a load changes left out (`num_reloads`, `save_time`; to confirm when built).

| What it finds | What it writes |
|---|---|
| **No tape** (the Recorder was installed mid-run, the tape was lost, or the run was played elsewhere) | A new tape that starts mid-run: the header says so and names the floor, and its first record is a Checkpoint with point 0 holding the loaded save, its counters (a resumed session starts them all at 0) and mod state. It replays, seeks and steps back like any tape from there on. Nothing before it is known except what the save itself holds (the map history, the deck, relics). The old world needed the run history and the engine for this case; the new one needs nothing. |
| **A tape whose last checkpoint is this save** (an ordinary save and quit, a crash) | A new segment in the same tape: a Session record, then on. Records after the last checkpoint (the part of a room played before quitting) are marked superseded: the game replays that room from its start. |
| **A tape with this save at an earlier checkpoint** (a rollback: an older cloud save won a conflict, a backup restored) | The same, with the Session record naming the checkpoint it resumes from; everything recorded after that checkpoint is superseded. Superseded records stay in the file for analysis (the old world counted rollbacks), and a replay skips them. |
| **A tape with no matching checkpoint, and the save is further on** (the run was played elsewhere in between) | A gap: a Session record marking it, then a point-0 Checkpoint. A replay plays to the gap, then loads the checkpoint after it (a covered load, like a room load) and goes on; a seek crosses it freely; the decisions inside the gap are missing. |

**Across two computers with Steam Cloud on both:** the save moves, the tape does not (3.3). Say computer A records
floors 1–20 and quits, and computer B loads the synced save and plays to the end. B's Recorder finds no tape (or an
older one of this run) and starts a mid-run tape at floor 20. The run then exists as two files, A's (floors 1–20) and
B's (20 to the end), which overlap at exactly one checkpoint: the save B loaded is A's last room save. A **join**
(`cairn-tool join`, and the new Playback when both files are in its folder) makes one tape of them, exactly: A's
records up to that checkpoint, A's records after it superseded, then B's. So a run played across computers is
recorded completely, and replays as one, once both files are on one computer.

Bringing them together is the open part. Copying a file by hand works. Doing it automatically would mean writing the
tape somewhere both computers see: into the game's own Steam Cloud store (the game's `CloudSaveStore` and Steam
remote storage) is outside the mod's own storage (R5) and uses the game's cloud quota, so it needs MegaCrit's
agreement first; a sync service of our own is far outside what the mods should do. Suggested: the join in
Playback and `cairn-tool`, and an export and import of tapes in the mods' menus; nothing automatic.

## 4. Header

One CBOR map, keys from one registry (section 5.1). It holds what today is split over header, preamble and late
extensions, all known at recording start:

- schema version (uint) and **capability flags** (array of uint): 1 action IDs, 2 hook IDs, 3 choice IDs and settled
  choices, 4 reward set IDs, 5 checkpoints, 6 raw inputs (taken out again 2026-12-12: free, section 6), 7 checksums, 8 full-state dumps, 9 decision timing (E12),
  10 attention and offers (E17), 11 mod state (E13 B), 12 co-op seat logs. **Until the first Workshop release**
  every reader handles every capability, so writers set the flags and readers don't check them. From that release on,
  anything added where SPGN would have added an extension gets a new flag, and readers test flags, not recorder
  versions.
- seed, game version, commit, build (platform, `main_assembly_hash`, E20), model-ID hash, vocabulary (`net:` + version).
- run params with custom-run flag (E8), modifier settings (E10), start time (E16), acts (E19).
- recorder `[name, version]`, unlock state (core 4.5, E9 per player), mod inventory with builds and Harmony summary
  (E13 A), declared mod config (E13 C), console settings (E14 A), branched-from reference (E11).
- result, claims and integrity counts move to the index (known only at close); a reader of an in-progress file counts
  them itself, as `spgn-info` does today.

## 5. Records

Each record is a CBOR map with integer keys, key 0 = kind, as today (core 5, CBOR profile of core 3 unchanged:
definite lengths, no floats, no tags, insertion order free). **By convention, a record or key that holds what a
`.spgn` tape holds today keeps SPGN's number** (extensions included), which also keeps a later exporter simple. It is
not a constraint: records can be merged, split or dropped where that is cleaner (for example the preamble and the
NetIdTable fold into the header, section 4). Readers skip unknown kinds and keys (core 9).

### 5.1 One registry

A `registry.md` in the new format's spec lists every kind and key once, with its type, the capability flag that
promises it, and where the convention came from (core section or E entry). New numbers are taken there; there are no
extensions. SPGN's `core.md` and `cairn.md` stay as they are, describing `.spgn`.

### 5.2 New record kinds

| Kind | Name | Keys |
|---|---|---|
| 20 | Checkpoint | 1 point (0 recording start or resume, 1 map move / room entry, 2 fight end `pre_finished_room`, 3 an ancient event's end); 2 floor; 3 save encoding (0 = the game's `SaveManager.ToJson` of `SerializableRun`, UTF-8); 4 save (bytes); 5 counters (5.3); 6 per-player combat leftovers (today's `cairn_player_combat`); 7 mod state (E13 part B's records, as bytes, keyed by mod); 8 the game's save schema version |
| 21 | ChoiceReserved | 1 owner net ID; 2 choice ID; 3 action ID of the action it was made in (absent outside combat); 4 action ID its resume took. A choice the game reserved and settled by itself (`CardSelectCmd.FromHand` with no more cards than must be picked), written at the next record. |
| 22 | RewardSetBegun | 1 owner net ID; 2 reward set ID (`RewardsSetSynchronizer.BeginRewardsSet`), empty sets included (rest-site heal). |

New keys: **40** raw input (6; built as kind 18 RawInput's key, taken out again 2026-12-12 and free, see 6), **41** a checkpoint reference on a Boundary record (the record
number of the room's checkpoint, so a tool that walks rooms finds it without the index).

### 5.3 Counters

Checkpoint key 5 = `{1: next action ID, 2: next hook ID, 3: {net ID: [next choice ID, next reward set ID]}}`, read at
the save point: `ActionQueueSet._nextId`, `ActionQueueSynchronizer._nextHookId` (both reflected today in
`GameSeekCache`), `PlayerChoiceSynchronizer` and `RewardsSetSynchronizer.GetNextRewardIds()`. With kinds 21 and 22 and
the existing E4/E5 IDs, every counter between checkpoints is "one past the highest seen". `RunCounters`' inference
stays only for old tapes. If a reflected field is renamed in a patch, the writer leaves key 5 out and clears flag 4,
not the whole checkpoint.

### 5.4 Checkpoint encoding

**Full saves, no diffs.** Measured (7.1): inside a shared Brotli window a JSON patch saves nothing (16.7 vs 16.3 KB;
18.8 vs 18.5 KB), a line diff is worse (20.9 vs 18.4 KB), and both add a patch format, its version drift and a chain to
walk. Diffs pay only when each save is compressed alone (98 KB of gzipped patches against 391 KB of gzipped saves),
which this format never does. A checkpoint decodes to a save the game loads as is.

Where: one at recording start (point 0; a resumed save then carries its starting state, so Playback needs no run
history lookup), one at every map move, one at each fight end (point 2), one when an ancient event ends (point 3; the
game saves there too), and one at each resume (the save the game
loaded). Writing cost: the game already runs `RunManager.ToSave` at those points when saving is on; the recorder must
call it itself only on runs with saving off (replays). Serializing measured 0.1–2 ms per save, compression 1.5–3.6 ms
at q5, both off-thread except `ToSave`.

### 5.5 Checks

- Checksum records (kind 7) on every action, as today.
- Full dumps: key 5 as a CBOR **byte string** (the `NetFullCombatState` bytes, not base64), key 6 (the text copy) not
  written. Opt-in, or automatic around a checksum that differed (a replay can write a branched tape with them).
  Compressed, a full-dump tape is 190–230 KB already (7.3), so opt-in is cheap; the text copy only doubled raw size.

## 6. Two layers for inputs

The meaning-level records stay (Action, Choice, RewardClaim, ShopBuy, RestOption, Aux, E13 E screen choices). Key 40
adds, beside each, the game's own serialized form, written with the game's `PacketWriter`:

`40 = [form, type name, bytes]`, form 0 = net action (`INetAction`), 1 = player choice (`NetPlayerChoiceResult`),
2 = net message (`INetMessage`).

Survey of v0.114.0 `sts2.dll` (ilspycmd), every input outside combat:

| Input | Game entry point (local player) | Serialized form | How a replayer feeds it |
|---|---|---|---|
| Map move | `MapSelectionSynchronizer.OnLocalPlayerVotedFor` | net action `NetVoteForMapCoordAction` | enqueue |
| Next act | `ActChangeSynchronizer.SetLocalPlayerReady` | net action `NetVoteToMoveToNextActAction` | enqueue |
| Treasure relic | `TreasureRoomRelicSynchronizer.PickRelicLocally` | net action `NetPickRelicAction` | enqueue |
| Potion use or discard | action queue | `NetUsePotionAction`, `NetDiscardPotionGameAction` | enqueue |
| Console command | action queue | `NetConsoleCmdGameAction` | enqueue |
| Reward take / skip set | `RewardsSetSynchronizer.SelectLocalReward`, `SkipLocalRewardsSet` | message `RewardSelectedMessage` (set ID, index), `RewardSetSkippedMessage` | call the local method with the decoded index |
| Card reward pick, any card or relic select (events, smith, mend, Neow's picks) | `CardReward`, `CardSelectCmd`, `RelicSelectCmd` through `PlayerChoiceSynchronizer` | player choice `PlayerChoiceMessage` / `NetPlayerChoiceResult` | `ReceiveReplayChoice` (as UndoAndRedo does) |
| Shop purchase | `MerchantSynchronizer.PurchaseLocalEntry` | message `MerchantEntryPurchasedMessage` | local method |
| Shop card removal | `RewardSynchronizer.DoLocalCardRemoval` | message `CardRemovedMessage`, then a player choice | local method, then choice |
| Event option (Neow is an event) | `EventSynchronizer.ChooseLocalOption` | message `OptionIndexChosenMessage` (type Event) or `VotedForSharedEventOptionMessage` | local method |
| Rest site option / leave | `RestSiteSynchronizer.ChooseLocalOption`, `BeforeLocalRestSiteExited` | message `OptionIndexChosenMessage` (type RestSite), `RestSiteSkippedMessage` | local method |
| Chest open, Crystal Sphere | `OneOffSynchronizer.DoLocalTreasureRoomRewards`, `DoLocalCrystalSphereRewards` | `TreasureChestOpenedMessage`, `CrystalSphereRewardsMessage` | local method |
| Reward results (gold, relic, potion obtained, gold lost) | `RewardSynchronizer.SyncLocal*` | `RewardObtainedMessage`, `GoldLostMessage` | none: results of the inputs above, kept for checks |

Findings:

- **Every out-of-combat input has a serialized form**, but only five are net actions. The rest are messages the game
  builds even in single player and hands to `NetSingleplayerGameService.SendMessage`, which is empty. Their receive
  handlers apply the input for the *sender* as a remote player, so they cannot drive the local player in a replay.
- So "no per-action decoder" holds for combat and for the five net actions; out of combat the raw layer needs a fixed
  table of about ten message types, each decoded with the game's own `Deserialize` and passed to the matching local
  method. That is still far less than today's screen driving, and it is version-checked by the type name.
- The game's own `CombatReplay` covers combat only (`CombatReplayEventType`: GameAction, HookAction, ResumeAction,
  PlayerChoice). Nothing in the game records the out-of-combat messages; the recorder must capture them itself.
- Capture: Harmony postfixes on the local entry points above (about twelve methods). Patching
  `INetGameService.SendMessage<T>` instead would need one patch per message type instantiation; the entry points are
  simpler and also carry the local context. Mods' own messages stay with E1 (kind 13), handled generically.
- The raw layer is tied to the game version (`vocabulary` and build in the header). A replayer on another version uses
  the meaning layer, as today.

**Built (2026-12-11, the user's choice; format spec 5.7, Recorder 1.5.0).** Key 40 is not written beside every record:
an Action's keys 5 and 4 and a Choice's key 4 already are the game's bytes (forms 0 and 1), so a copy would only
double them. Form 2 is its own record, **RawInput (kind 18)**, written when the local player's message is sent: many of
these inputs have no meaning-level record at that moment (a card reward's RewardClaim waits for its Choice) or none at
all (rest site left, chest opened, reward set skipped). Capture is at
the synchronizers' calls of `SendMessage<T>(T)` (a transpiler that routes each call sending one of the nine types
through a helper that records it first; patching the shared generic `SendMessage<T>` body itself breaks the game). Inputs with no raw
form: mod screens (ModChoice), Crystal Sphere cell clicks, console commands run without an action.

**To decide after Playback feeds from it (the user, 2026-12-11):** whether recreating a run through the input stream
(decoding RawInputs, Actions and Choices with the game's own `Deserialize` and calling the local methods) turned out
simpler than Playback's meaning-level driving. If it did not, remove the raw layer again (kind 18 and capability 6).

**Fed and compared (2026-12-12, Playback 0.10.0 `--cairn-feed=raw`; `docs/RAW-FEED.md`).** Raw feeding works: 17 of 17
seat tapes with RawInputs replay clean from the start fed from them (833 inputs; only The Architect's option, whose
message is never sent, stays with its Aux), as they do meaning-level. What it showed:

- Forms 0 and 1 are fed the same way in both modes: Playback already decodes Actions' and Choices' bytes. The table's
  `ReceiveReplayChoice` does not reach the local player (the game's choice sites show their own screen unless the net
  service is `Replay`, and `WaitForRemoteChoice` throws in single player), so choices go through the selector and screens.
- Only the messages differ, and the local methods do only the game's half of an input: each delivery adds the screen's
  half (a reward through its button, the skipped screen removed, the event layout cleared, the rest site's options
  disabled and `AfterSelectingOption`, the chest through its node), and the live rewards set is found by reflection.
- It needed its own workarounds: a pairing plan per room (fall back where counts differ), an event message moved up to
  its option (an option that starts a fight sends it after the fight's room entry), and rules for the skips the game
  sends itself when a room is left (after a next-act vote, before a console `fight`: two stops on the way).
- It removes the meaning-level look-ahead for these inputs (139 inputs started early for their choice on 11 seats, 0 raw),
  but the meaning-level path must stay whole: tapes without RawInputs, other game versions, inputs with no raw form.
  About 420 lines beside about 550 it cannot replace.

**Recommendation: remove the raw layer** (kind 18, capability 6, the raw feed) and keep one path; if wanted, take its one
gain (a reward's set ID and index, driving a card reward without look-ahead) into the meaning layer. The user decides
(section 13).

**Taken out (2026-12-12, the user's decision; Cairn Recorder 1.9.0, Playback 0.16.0).** The raw layer is gone: no
RawInput record, no capability 6, no `--cairn-feed=raw`, no `cairn-tool raw`. Kind 18, key 40, capability 6 and the raw
forms are **free** for reuse (registry section 7), not reserved: no released Recorder wrote them, and the test tapes
that had RawInputs were re-recorded without them the same day (all 69 route-A tapes, `tapes\rra17`, which covers the
17 raw-feed seat tapes' runs, and the v0.115 test tapes). An Action's and a Choice's bytes stay,
as they always were the meaning-level records' own; the Recorder's optional round-trip check of them is now
`check_round_trip`. Its one gain moved into the meaning layer (format spec 5.7): a RewardClaim carries the reward set's ID
and the reward's position in it when it was selected (keys 10 and 11), and the local player's card reward completed by
a pick has its claim written **before** that pick's Choice. Playback 0.16.0 drives such a claim as an input (the reward
at that set and position, then the pick answers its screen), so these picks need no look-ahead; older tapes keep the
look-ahead and `CardRewardPlan`. (2026-12-16, Playback 0.40.0: both are gone, and the claim is after its pick again; every opening is an Opened
record, `opened-record.md`.)

## 7. Measurements

Tool: `tools/measure-compression` (output in `results-2026-12-10.txt`). Data: copies of the Cairn
Recorder lean tapes of N5WQALPVD6BR and 7X40QM2N7HKV, their repro tapes with full dumps, their 48 kept room-entry
saves each (`gameseek-proto` env), and the largest Spirebird tape in the corpus. .NET 9 `BrotliEncoder`; times on this
machine. Saves measured as compact JSON of the save plus `cairn_counters`, 40–41 KB each.

### 7.1 Saves alone (48 per run)

| | 7X40QM2N7HKV | N5WQALPVD6BR |
|---|---:|---:|
| raw (compact JSON) | 1,978 KB | 1,927 KB |
| each gzipped alone | 391 KB | 383 KB |
| each Brotli q11 alone | 325 KB | 318 KB |
| one stream, q11 | 16.3 KB | 18.5 KB |
| flush per save, q11 / q9 / q5 | 18.4 / 19.6 / 20.3 KB | 20.2 / 22.3 / 23.0 KB |
| flush per save, keyframe (window reset) every 16 / every 8 saves | 32.0 / 51.3 KB | 33.5 / 52.4 KB |
| flush per save, window 20 / 22 / 24 | 18.4 KB each | 20.2 KB each |
| JSON patch between saves: raw / each gzipped | 464 / 98 KB | 457 / 97 KB |
| first save + patches, one stream q11 / flush per save | 16.7 / 19.1 KB | 18.8 / 21.1 KB |
| full every 8 + patches, window reset at each full | 53.4 KB | 54.8 KB |
| line diff of indented JSON, flush per save | 20.9 KB | 23.0 KB |
| encode one save alone: q5 / q11 | 3.6 / 120 ms | 1.5 / 72 ms |

### 7.2 A whole tape: lean records plus the 48 saves

| | 7X40QM2N7HKV | N5WQALPVD6BR |
|---|---:|---:|
| today's lean `.spgn` (uncompressed) | 161 KB | 146 KB |
| lean records only, one stream q11 | 32.3 KB | 28.8 KB |
| lean records only, flush per record | 66.1 KB | 56.8 KB |
| lean + saves, one stream q11 | 47.8 KB | 46.0 KB |
| lean + saves, **chunk per room**, q11 | **50.9 KB** (49 chunks) | **49.6 KB** |
| lean + saves, chunk per room, q5 | 57.7 KB | 57.2 KB |
| lean + saves, chunk every 64 records | 50.2 KB | 48.7 KB |
| lean + saves, chunk per record | 83.4 KB | 76.1 KB |
| lean + (full save every 8, patches between), chunk per room | 52.1 KB | 51.2 KB |

### 7.3 Chunk size on dump tapes (records with full `NetFullCombatState` dumps)

| | N5WQALPVD6BR dumps | 7X40QM2N7HKV dumps | largest Spirebird |
|---|---:|---:|---:|
| raw | 5,594 KB | 7,192 KB | 36,196 KB |
| one stream (q11; Spirebird q9) | 200.0 KB | 187.8 KB | 282.6 KB |
| flush per 16 KB raw | 224.1 (+12%) | 215.2 (+15%) | 314.2 (+11%) |
| flush per 64 KB raw | 210.9 (+5%) | 201.1 (+7%) | 302.1 (+7%) |
| flush per 256 KB raw | 204.2 (+2%) | 193.1 (+3%) | 289.3 (+2%) |
| flush per 1 MB raw | 201.5 (+1%) | 189.7 (+1%) | 284.3 (+1%) |
| flush per record | 252.3 (+26%) | 245.6 (+31%) | 340.1 (+20%) |
| q5, one stream | 228.9 KB | 216.5 KB | 299.8 KB |

Decoding a whole one-stream file (q5): 0.3 ms for a lean tape, 4.0–4.3 ms for a dump tape, 11.6 ms for the 36 MB
Spirebird tape.

### 7.4 What the numbers decide

- A flush costs a few hundred bytes; per room it is +6–8%, per record +65–75%. Hence body chunks per room and raw tail
  chunks for durability (3.1).
- Window resets are what cost (2.5–2.8× at every 8 saves); decoding is so cheap that keyframes buy nothing.
- Diffs buy nothing inside the window; full saves stay.
- q5 vs q11: +13–15% on the whole tape for 30–50× less CPU. q5 live, q11 repack on close.
- With every checkpoint, the new tape is a third of today's lean tape; with dumps too, about 200 KB against 6–7 MB.

Not measured: the time of `ToSave` itself at a map move in a live game (the game already calls it there when saving is
on); co-op saves; tapes from other game versions; macOS and Linux builds' shipping of `System.IO.Compression.Native`
(checked on Windows only).

## 8. Co-op

Each machine records its own file (a seat cannot see the others' local inputs before they arrive), as today, with the
seat's net ID in the header. Records already carry owners (E2) and teammates' messages (E1). New here: every checkpoint
is the full multiplayer save (`current_run_mp`), which holds all players, and its counters list every player's choice
and reward set IDs. One merged log per run is left open: it needs a merge tool over seat files, and the host's file
alone already holds every action (they pass through the host's queue), so the gain is small.

## 9. Later: a `.spgn` exporter (stretch goal)

Not part of the first build. If Spirebird Stats or Spire Codex users want a run, a `cairn-tool export` would decode the
records, drop what SPGN has no place for (checkpoints, settled choices, reward set records, raw inputs), turn dump bytes
back into base64, rebuild the preamble, NetIdTable and header from the header map, and write the SPGN container with
its count and CRC. The numbering convention (section 5) keeps that a filter rather than a translation. Output would be
core SPGN plus whatever E entries still match; byte-identity with Spirebird is not a goal.

## 10. Old tapes

- **Cairn-written `.spgn` tapes:** not read by the new mods, not migrated. The current Cairn Recorder and Playback
  stay as they are for them, frozen (their docs say so), until the user retires them.
- **Spirebird `.spgn` tapes (later goal):** an importer turns one into a `.cairn` file with no checkpoints, no raw
  inputs and only the capability flags its records support. The new playback would then fast-forward through it once
  and write the checkpoints it reached into the file (the same saves `GameSeekCache` keeps today), so a second seek is
  fast. That needs the new playback to drive the game from meaning-level records alone, which it must do anyway for any
  tape whose raw layer is from another game version.
- Tapes are the user's data: an import writes a new file and never changes the source.

## 11. Building it

### 11.1 What is new and what is ported

The current mods are about 33,000 lines of C# (`recorder/src`, `playback/src`). Much of that exists because of SPGN:
two reader copies, `RunCounters`' inference, `ChoiceIdSettle`, `CancelledActionIds`, `RunHistoryLookup`, journals,
finalizers and in-progress snapshots, the engine-backed seek (`SimSeek`, `EngineStates`, `CombatLoader*`, native
`cairn_sim`), the run-history inference of tapes that start mid-run. None of it is needed with checkpoints and
recorded counters. What carries over, rewritten against the new reader:

- **Recorder:** the Harmony capture points (`Patches.cs`, `SidePatches.cs`, `ConsolePatches.cs`), game facts
  (`GameFacts.cs`), mod inventory, declared config and mod state (`ModBuilds`, `ModStateCapture`, `ModSaveWalker`,
  `ModChoices`, `ModNetMessages`), decision timing and attention (`FocusWatch`, `SideData`). New: the writer (3.1),
  checkpoints and counters (5.3, 5.4), the raw input layer's twelve capture points (6; built, then taken out again).
- **Playback:** the game-side load path (`SavedRun`, `RunSetup`, `LoadGuard`, `ResumeReload`), checksum and state
  checks (`ChecksumCheck`, `StateCheck`, `CombatDump`), screen driving for tapes without a usable raw layer
  (`UiDriver`, `ScreenAnswer`, `RewardScreen`, `RoomScreens`, `ReplayChoices`), the overlay and tape browser, co-op
  replay, mod replay (`ModStateReplay`, `ModChoiceReplay`, `DeclaredConfigReplay`), console replay, step back.
  New: seek by checkpoint as the only seek (GAME-SEEK.md (c) with the saves in the tape), feeding raw inputs
  (net actions enqueued without synchronizing, choices through `ReceiveReplayChoice`, messages through the local
  methods of section 6; built as an option, then taken out again with the raw layer).
- **Tools:** one `cairn-tool` (info, dump, verify, later import and export) on the shared reader, replacing
  `tape-convert` and `spgn-info`/`spgn-dump`.
- **Spec:** a new spec for `.cairn` (container, registry, CBOR profile, vectors with a CDDL schema), written from this
  doc and SPGN's core text where it still applies (CBOR profile, records, boundaries, checksums).

Neither mod needs native code or the engine: seek is by the game's own saves. That removes the Workshop blocker that
GAME-SEEK.md started from.

### 11.2 Where: a new repository or this one

A new repository fits the decisions:

- The new mods share no code at runtime with the old ones, and the old ones stay frozen for old tapes.
- The engine subtree (`engine/`, Rust) is not needed by either new mod. It stays where it is for analytics and the
  Spire Mentor fork.
- The old spec, vectors and SPGN tooling would be noise beside the new ones.
- New mod IDs and Workshop items are needed anyway (a different format is a different product for anyone holding
  tapes).

Costs: the test environments (`sts2-envs`, its builds, tapes sync and the solomon CI) and this repo's working rules
(`CLAUDE.md`, `tools/check-touched.ps1`, `.githooks`) point here and would need an equivalent; ported code loses its
`git blame` (the commit message of each port can name the source commit).

Suggested layout: `format/` (spec, registry, vectors, schema), `src/Cairn.Tape/` (the shared reader and writer,
compiled as source into each mod), `recorder/`, `playback/`, `tools/cairn-tool/`, `docs/`. Mod IDs and names stay
`CairnRecorder` and `CairnPlayback` (section 0).

### 11.3 Order inside the wholesale build

One build, in dependency order, each step with its own tests:

1. Format spec, registry and `Cairn.Tape` (writer, reader, index, crash recovery) with vectors and fuzzed torn files.
2. Recorder: header, meaning-level records, checkpoints and counters, writer on a background thread.
3. Playback: open, index, seek by checkpoint, replay by meaning-level records with checks; this already beats the
   current Playback's cold seek.
4. Raw input layer in both (capture, then feeding), checked against the meaning layer on the same tapes. Done, and
   taken out again on 2026-12-12 (section 6).
5. Step back (11.4), co-op, mods, console, overlay polish; then `cairn-tool`. Exporter and Spirebird import
   afterwards.

### 11.4 Step back

Back goes to the previous decision. Without arbitrary seeks into a fight or floor, every Back is one of two kinds:

1. **A Back after a step, within the current floor.** The state is already in memory, and the solution is the old
   Playback's (cairn-old-spgn `playback/docs/BACK-ROOM-LOADS.md`, steps 1–4, ported): the fight copy taken before the
   target's action is written back (milliseconds); outside a fight the room copy (reward screen, rest site, shop,
   event, Neow included); from an event's fight back to the event, the event's copy over the ended fight; inside a
   fight with no copy of the target, the fight's first copy plus an in-game replay to the target (1.3–3.6 s).
2. **A Back into the end of the previous floor.** The copies are gone (they are dropped at each room entry, since all
   of a run's copies cost over a gigabyte), so the game reloads and replays: load the previous room's checkpoint from
   the tape (its fight-end save when the room was a fight, which lands on the reward screen; otherwise its room-entry
   save) and fast-forward to the target, with the screen covered. What is new: the checkpoint is always in the tape,
   so this never needs the engine, a save kept from an earlier session, or a replay from the run's start.

Rules carried over:

- **Minimize reloads in the middle of a floor.** The old Playback's remaining mid-floor room loads (BACK-ROOM-LOADS.md
  "Inside a fight" and "Outside a fight": into a fight from its reward screen, a choice paused inside an action, a
  target before the fight's earliest copy, a mini-game screen, an overlay open, a room not yet idle) are the list to
  shrink, most frequent first. A Back from a fight's reward screen into the fight is the common one: today it is a
  room-entry load plus a replay of the fight (median 1.08 s headless); the fight-end checkpoint does not help it,
  since it lands after the fight.
  Weighed on 2026-12-12 (the user's decisions):
  - **Parked: write a copy back over the ended fight and restart its turn loop** (the private
    `CombatManager` loop, the combat screen revived). The old world parked it for the same reasons
    (cairn-old-spgn `UNDO-VIA-SIMULATOR.md` §8.18): the end hooks have run and the loop is the game's own.
  - **Tried and stopped: keep the fight's copies through the room load and write the nearest one back.** A copy
    is written back into the objects it was taken from (`Memento`), and the load builds new ones: on LHDBKP9JATAT's
    27 Backs from a reward screen into its fight, the copy at the target and the live state after the load and
    replay had equal checksums every time, but shared only 60-68 of their 2,400-10,300 objects (the singletons).
    Writing it back would change the torn-down run, not the live one. Making it fit means pairing every object of
    the old fight with the new one (objects made during the fight have no partner) or making the old objects live
    again with their room rebuilt and the turn loop restarted, which is the parked option above. Too much work for
    at most the fight replay's share of the 1.1 s median: the load (about 0.25 s) would stay.
  - **Open: a quicker fight replay** after the load (its own session).
- **Cover, never leave the run.** A load keeps the old cover-ups (the screen covered during the load and the
  fast-forward, the load skipping the game's asset preloads, the fast-forward run with a check's switches; old
  Playback 0.9.117, UNDO-VIA-SIMULATOR.md §8.38). A Back never returns to the main menu.
- **Copies stay in-process and per room**, capped as before (`FightCopies.Max` = 80). Whether to also keep the
  previous room's copies is section 11.5.

The new format adds nothing for Back but the checkpoints. Mid-fight states are never written to the tape.

### 11.5 Keeping the previous room's copies: the trade-off

**What it would be.** Today every room entry drops the room's copies, so the first Back after a room change (to the
previous room's last decision: usually the decision that left the room, or the last reward taken) is a room load. The
option keeps one more room's copies alive, so that Back, and a chain of Backs through the previous room, writes a copy
back instead of loading.

**What it would save.** With checkpoints in the tape, that Back is already the cheap kind of load: the previous room's
fight-end checkpoint lands on its reward screen, and only the few decisions after it are replayed. The old Playback's
nearest measure is a room load with no fight to replay, median **0.45 s** headless (BACK-ROOM-LOADS.md, 0.9.117), of
which about 0.28 s is the save's load. A write-back of the model is about **1 ms** (UNDO-VIA-SIMULATOR.md §8.2), but
see the next point. So the gain is a few hundred milliseconds and no cover over the screen, on the most common
cross-room Back.

**What it would cost.**

- **Memory.** One copy is 1.3–3.0 MB of managed objects, growing through a run (1,200 objects at floor 1, 7,900 at
  floor 48; §8.2). A room's copies are 35–75 MB for an average fight and about 150 MB for the longest measured
  (77 decisions; §8.7). A second room doubles the peak to about 300 MB late in a run. Copies also keep the old room's
  objects alive, and garbage collection pressure made checks 3–4× slower when every copy of a run was kept (§8.2);
  one extra room is far from that, but it is not free.
- **A room rebuild, which no copy does today.** A copy holds the model only. Every write-back so far rebuilds the
  screen *on the same room node* (the combat room, the reward screen, the rest site, the shop, the event;
  `RoomScreens`). After a room change, the previous room's nodes are gone and the map has moved on. Writing back a
  previous room's copy means making that room's node tree again from the restored model (the room, its screen in the
  right state, the map position, music and ambience) without the game's load path, which is what builds those nodes
  today. That is new work with its own fidelity risk (every room kind, mods' screens), and its time is not measured; a
  combat room's node is the slow part of a load. If the rebuild costs most of the 0.45 s, the option buys little.
- **Code.** A second store, eviction rules (which room's copies go first under the 80 cap), and the rebuild per room
  kind.

**Cheaper variants.**

- **Only the previous room's last few copies** (the reward screen's and the leaving decision's): those are the targets
  of the first Back after a room change. A handful of copies is about 5–15 MB, but it still needs the room rebuild.
- **Smaller copies:** store only the fields that changed since the previous copy. §8.2 infers this would shrink copies
  a lot, since most of the graph doesn't change between two decisions; not measured. It would make both the current
  room's and a previous room's copies cheaper.
- **Faster room loads** instead: the old Playback's profile (cairn-old-spgn `playback/docs/PROFILE-CHECK.md`) found
  node and Godot work is 63% of a headless step, and 0.9.117 already cut a load from 0.70 to 0.45 s by skipping asset
  preloads. Making the load itself faster helps every cross-room Back and every seek, with no memory cost.

**Recommendation (decided 2026-12-10: left out for now).** Not in the first version. Cross-room Backs reload, as the user's rule for Backs into the previous
floor already expects, using the tape's checkpoints and the old cover-ups. Measure first, on the scenario set (section
12.1, Back time): how often a person's Back crosses a room, the load's time on the new Playback, and the time of a
prototype room rebuild for one room kind (a won fight's reward screen, the most common target). Revisit if the
cross-room Back is both frequent and still noticeably slow. Work on mid-floor reloads first (section 11.4): those break
the rule that a Back inside a floor is instant, which a cross-room Back does not.

## 12. Test environment and migration measures

The new world needs what `sts2-envs` gives the old one: sandboxed game installs per game build, headless runs, test
tiers (T0 fast checks per folder, replay sweeps, CI on solomon), tapes synced to CI. Decided (2026-12-10): `sts2-envs`
stays the env repository for both worlds (its game builds, env template and sandboxing are not SPGN-specific; a second
copy of the builds would be tens of GB). The new world's envs, tests and CI lane go there under their own names, and
the old lanes are frozen as the baseline. The test suite is to be as thorough as the old one, minus the tests that only
make sense for SPGN or the engine (SPGN vectors, `RunCounters`, simulator seek, engine states).

### 12.1 Four measures, old against new, kept from the first build on

A table regenerated by one command and kept in the new repository (`docs/MIGRATION-MEASURES.md`), with the old
world's numbers as fixed baselines:

| Measure | Old baseline | New |
|---|---|---|
| Tape size | each scenario's `.spgn` (lean, and with dumps where one exists) | its `.cairn` (q5 live and q11 repacked) |
| Seek to a room | old Playback on the same run: fast-forward from the start (cold), kept game save (warm, `--cairn-game-seek`), simulator seek where it works; floors 19, 30, 46 and the last room | new Playback, checkpoint seek, from a cold start |
| Replay coverage | per scenario: steps and checksums the old Playback replays clean (today's sweeps and `regression/manifest.json`) | the same counts on the scenario's `.cairn` |
| Back time | old Playback's Back sweeps (`back-cases`, `stepback-rooms`, `--cairn-measure-stepback-from-rewards`), by case: fight copy, room copy, event copy over its fight, fight's first copy + replay, room load without a fight, reward screen into the fight, previous floor; median and maximum, and how many Backs needed a room load | the same sweeps on the `.cairn` tapes |

Coverage is the gate: the new world replaces the old only when every scenario the old one replayed clean replays clean
in the new one, and each scenario it did not is listed with why.

### 12.2 Scenarios and re-recording them

Every scenario we have a tape for is to be covered: the Cairn Recorder tapes in `cairn-tapes/recorder` (57), the
Spirebird corpus (70), `sts2-envs` played, smoke, synthetic and regression tapes, co-op pairs, mods, console and
branched tapes. The first task is an inventory: one list of scenarios, each with its source tape, game build, mods,
mode and what it exercises.

To get each one as a `.cairn` without playing it again by hand, an env runs **both worlds at once**: the old Cairn
Playback replays the old tape, and the new Recorder, loaded beside it, records the run it drives. The result is the same
run as a `.cairn`, made by the real game, and it is checked twice: the old Playback's checksums during the recording,
and the new Playback's replay of the new file. This needs the new Recorder to record during a replay (the old one does,
with `record_unsaved_runs`) and the old mods' builds kept runnable locally (built from `cairn-old-spgn` at a fixed
commit into the env's mods). Scenarios the old Playback cannot replay clean are played again by hand or by a scripted
run, and listed. Spirebird tapes go the same way, which makes their later import (section 10) a fallback rather than
a need.

## 13. Decisions and open questions

Settled 2026-12-10 (section 0): public repository, same mod IDs and names, step back inside a fight in the first
version, `sts2-envs` as the env repository, Back time as a fourth measure. Also settled the same day:

- **The previous room's copies (11.5): left out for now**, as recommended; revisit only with measured Back times.
- **Game version: v0.114.0 first** (every existing tape and the old world's baselines are on it). v0.115.0 follows;
  sts2-envs `docs/V0115-SUPPORT.md` lists what it changes.
- **The local folder swap**: put off at first, then done 2026-12-11: this repository is `Development\cairn`, the old
  world `Development\cairn-old-spgn`.
- **The first two pieces run at once, in separate sessions**: the format spec and `Cairn.Tape` (11.3 step 1), and the
  scenario inventory with the old-world baselines (12.2). A new parent session for the new work starts them.

Settled 2026-12-11:

- **The v0.111.0 / v0.113.1 scenarios (route C, 89 tapes): old-world coverage only for now**, with their combat-loader
  cases re-played on v0.114.0 (`docs/SCENARIO-INVENTORY.md`). The new world's gate (12.1) counts v0.114.0 and later.

Later (wanted, not a first priority):

- **The new mods on the old builds (v0.111.0, v0.113.1)**, as the old mods did with `GameVersions.props`. It would
  bring the 89 route-C scenarios and nearly all of the Spirebird corpus into the new world's gate.

Settled 2026-12-12:

- **The raw input layer is taken out** (section 6, `docs/RAW-FEED.md`): Playback fed from it clean on the 17 seat
  tapes that had it, but it can only sit beside the meaning-level path, never replace it, and needed workarounds of
  its own. Its numbers are freed for reuse (registry section 7), the tapes that carried them re-recorded, and its one
  gain (a reward's set ID and position, a card claim before its pick) is in the meaning layer.
