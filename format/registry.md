# `.cairn` registry

Every number the format uses, once (spec section 5). New numbers are taken here, in the same change as the spec, the
schema, the vectors and `src/Cairn.Tape/`. There are no extensions.

**Source** says where a number's convention comes from: `core x` is SPGN core 0.2 section x, `En` is Cairn's SPGN
extension n (both in cairn-old-spgn `spec/spec/`), `design x` is `../docs/design/next-format.md`, `new` is new here.
Where a value's layout is the same as in that source, the source's text is the detailed definition until this
registry is fleshed out; the CDDL schema gives every type.

**Cap** is the capability flag (section 6) that promises the key; blank means any tape may hold it.

Conventions: *opt* = absent when there is no value. `net ID` = a player's 64-bit net ID (1 in single player). With capability
14 (spec 5.14) a co-op net ID is a stand-in, 1, 2, 3… in the order of the real IDs; in an older tape it can be a platform
account ID, so tools must not print it. Text model IDs are `CATEGORY.ENTRY`.

## 1. Header keys

| Key | Name | Type | Content | Source |
|---|---|---|---|---|
| 1 | seed | text | Run seed. | core 4 |
| 2 | game version | text | e.g. `"v0.114.0"`. | core 4 |
| 3 | mods | array of `[id, version]` | Every loaded mod, in the game's load order. Loaded mods only (no producer metadata entries). | core 4, 4.0.1 |
| 5 | run params | map | Section 1.1. | core 4.1 |
| 6 | recorder | `[name, version]` | The producer, e.g. `["cairn-recorder", "1.0.0"]`. | core 4.2 |
| 7 | | | Not used: claims are index key 7. | core 4.3 |
| 8 | recording start | uint | Unix seconds when this tape's recording started. | core 6.1 (preamble 8) |
| 9 | | | Not used: integrity is index key 9. | core 4.4 |
| 10 | multiplayer | bool | Any non-single-player net service or more than one player. | core 6.1 (preamble 10) |
| 100 | model ID hash | uint | `ModelIdSerializationCache.Hash`. | core 4 |
| 101 | commit | text | The game build's commit. | core 4 |
| 103 | vocabulary | text | `"net:" + game version`. | core 4 |
| 104 | locked epochs | array of text | *opt* Of the run's merged unlock state. | core 4.5 |
| 105 | unseen encounters | array of text | *opt* Merged. | core 4.5 |
| 106 | first-run profile | bool | *opt*, only when true. | core 4.5 |
| 110 | net ID table | text | The game's net-ID vocabulary, as SPGN's NetIdTable key 2. | core 6.2 |
| 120 | unlocks per player | map net ID → map | E9's map (1 epochs, 2 seen encounters, 3 number of runs). | E9 |
| 121 | branched from | map | *opt* A branched tape (spec 5.11): section 1.2. | E11 |
| 122 | build | map | 1 platform (`OS.GetName()`), 2 `main_assembly_hash` (int). | E20 |
| 130 | mod builds | array of map | E13 part A preamble key 30: per mod, in key 3's order (1 source, 2 Workshop ID, 3 affects gameplay, 4 dll hash, 5 pck hash, 6 extra assemblies, 7 patch summary, 8 other DLL hashes). | E13 A |
| 131 | unattributed patches | array | E13 part A preamble key 31: `[[owner, methods, outside UI, digest], …]`. *opt* | E13 A |
| 133 | console settings | map | 1 `SettingsSave.FullConsole` (bool), 2 the run's `UsedDebugCommand` (bool). *opt* | E14 (preamble 32) |
| 140 | schema version | uint | 1 for this registry. Bumped when a header or record key changes meaning. | new |
| 141 | capabilities | array of uint | Section 6. | design 4 |
| 142 | local net ID | uint | The net ID of the player whose machine recorded the tape (co-op). | design 8 |
| 143 | starts mid-run | uint | *opt* The floor the tape starts at; absent when it starts at the run's start (spec 5.5). | design 3.4 |
| 145 | declared mod config | map mod ID → map text → any | *opt* E13 part C's values at recording start (as ModState key 4). | E13 C |
| 146 | replayed run | map | *opt* A recording of a run a replayer drove (spec 5.13): section 1.3. | new |
| 147 | player name | text | *opt* The name the recording player typed for their tapes (spec 5.16), at most 32 code points; their seat is key 142. A claim, not checked by anybody. Absent when they typed none. Cairn Recorder 1.29.0 on. | new |

### 1.1 Run params (header key 5)

| Key | Type | Content | Source |
|---|---|---|---|
| 1 | array of text | Character model IDs in player-slot order. | core 4.1 |
| 2 | uint | Ascension. | core 4.1 |
| 3 | uint | `GameMode` as numbered by the recording build (spec 5.15: 3 is custom before v0.113, Dread since). | core 4.1 |
| 4 | array of text | Modifier model IDs. | core 4.1 |
| 5 | bool | Daily run. | core 4.1 |
| 6 | uint | Player count. | core 4.1 |
| 7 | bool | Custom run (`RunState.IsCustomGame`; before v0.113, game mode 3: spec 5.15). | E8 |
| 8 | array of map | Modifier settings, E10's layout. | E10 |
| 9 | uint | Run start time (`start_time`), Unix seconds. | E16 |
| 10 | array of text | Act model IDs in order. | E19 |

### 1.2 Branched from (header key 121, spec 5.11)

| Key | Type | Content | Source |
|---|---|---|---|
| 1 | text | The source tape's file name. | E11 |
| 2 | bytes (32) | The source's content hash: SHA-256 of its records' bytes in record order (index key 5's definition), over the records it had when branched. | E11 |
| 3 | uint | Records copied: records 0 to this number - 1 are the source's; from this number on, the live play. | E11 |
| 4 | uint | The source's record count when it was branched. | E11 |
| 5 | text | Why the replay handed the run over, e.g. `"the player took over"`. | E11 |
| 6 | uint | When, Unix seconds. | E11 |
| 7 | `[name, version]` | The recorder that wrote the branch (header key 6 stays the source's). | new |
| 8 | text | *opt* The name the player who took over typed (spec 5.16). Header key 147 stays the source's. | new |
| 9 | array of `[uint, text]` | *opt* A branch of a branch: each earlier hand-off among the copied records, oldest first, at most 32: its first live record, and that player's name (`""`: none). Written only when header key 147 or one of these names is there. | new |

### 1.3 Replayed run (header key 146, spec 5.13)

| Key | Type | Content | Source |
|---|---|---|---|
| 1 | uint | *opt* The replayed run's start time, Unix seconds: the replayed tape's key 146 key 1, else its run params key 9. | new |
| 2 | text | *opt* The replayed tape's file name. | new |

## 2. Keys on any record

| Key | Type | Content | Cap | Source |
|---|---|---|---|---|
| 0 | uint | Kind (section 3). Always present. | | core 5 |
| 1 | | Not written (SPGN's anchor; records are numbered by position). Kinds that define key 1 below use it for their own field. | | core 5.1 |
| 22–28 | | Decision timing (2.3): 22 think time, 23 ms since previous record, 24 segment clock start (Unix ms), 25 paused ms, 26 unfocused ms, 27 input lag, 28 game speed. | 9 | E12 |
| 33 | array | Attention since the previous record (2.1). | 10 | E17 |
| 34 | array | Offers shown since the previous record (2.2). | 10 | E17 |

### 2.1 Attention (key 33, spec 5.12)

An array of entries, each an array `[type, ago, ...]`. `ago` is the ms from the entry's start to the moment the record
carrying it was written (the recorder's own clock), so it can reach back before the previous record. `slot` is the
player's position in the run's player list (the save's `players`, 0 in single player). A **model** is a model ID text
(`CARD.STRIKE_IRONCLAD`), as in registry 3. A game name that a table below lacks (a later build) is written as text
in place of its number.

| Type | Entry | What |
|---|---|---|
| 0 | `[0, 0, n]` | Overflow: n more entries ended in the gap than one record keeps (64). |
| 1 | `[1, ago, duration, slot, screen, detail?]` | A screen open for `duration` ms. |
| 2 | `[2, ago, duration, slot, hover, what]` | A hover held at least the recorder's threshold (`min_hover_ms`, 250 by default). Hover 1 card, 2 relic, 3 potion (`what` a model); 4 rest-site option (`what` its index among the room entry's options, Boundary key 11). |
| 3 | `[3, ago, slot, reaction, x, y]` | An emote from the reaction wheel; x and y the game's normalized screen position × 1000. |
| 4 | `[4, ago, slot]` | An end-turn ping. |
| 5 | `[5, ago, slot, col, row]` | A map ping on node (col, row). |

**Screens** (the game's `NetScreenType`, v0.114.0 order): 1 Room, 2 Map, 3 Settings, 4 Compendium, 5 DeckView, 6
CardPile, 7 SimpleCardsView, 8 CardSelection, 9 GameOver, 10 PauseMenu, 11 Rewards, 12 Feedback, 13
SharedRelicPicking, 14 RemotePlayerExpandedState (a teammate's deck, relics and potions); Cairn's own: 20 InspectCard,
21 InspectRelic. Detail: on 6 the pile (the game's `PileType`: 1 Draw, 2 Hand, 3 Discard, 4 Exhaust, 5 Play, 6
Deck); on 14 the slot of the player viewed; on 20 and 21 the model. **Reactions** (the game's `ReactionType`): 1
Exclamation, 2 Skull, 3 ThumbDown, 4 SadSlime, 5 QuestionMark, 6 Heart, 7 ThumbUp, 8 HappyCultist.

### 2.2 Offers (key 34, spec 5.12)

An array of entries, each `[type, ...]`, for the recording player's own screens. A **card** is a model, or `[model,
upgrades]` when upgraded.

| Type | Entry | Shown by |
|---|---|---|
| 1 | `[1, card...]` | A card reward's cards (after relics changed them). |
| 2 | `[2, can skip, card...]` | A choose-a-card screen (Discover and the like, in or out of a fight). |
| 3 | `[3, relic...]` | A choose-a-relic screen. |
| 4 | `[4, relic...]` | A treasure chest's relics. |
| 5 | `[5, reward...]` | A rewards screen. A reward is `[type]` or `[type, value]`: the type as RewardClaim key 3, then the gold, or the relic, potion or special card's model. |
| 6 | `[6, entry...]` | A shop's stock as it opens. An entry is `[kind, price, state, model?]`: kind as ShopBuy key 2, state 0 for sale, 1 on sale, 2 sold out; no model for card removal. |
| 7 | `[7, option...]` | An event page's options (a page with none is not written). An option is its text key, or `[key, locked, relic?]` when it is locked or shows a relic. The usual key `EVENT.pages.PAGE.options.OPTION` of the room's event (Boundary key 10) is written `PAGE.OPTION`; any other key in full. |

One record carries at most 16 offers; more in one gap are dropped.

### 2.3 Decision timing (keys 22–28, spec 5.13)

| Key | Type | On | Content |
|---|---|---|---|
| 22 | uint | the local player's decisions | Think time: active ms (paused and unfocused out) from the game's last ready moment to the input. Absent when none is known yet in the segment. |
| 23 | uint | every timed record | Ms since the previous record of the segment; on its first record, since the segment's clock started. Absent: untimed, and the segment ends. |
| 24 | uint | a segment's first record | The segment's start, Unix ms (UTC), the recording computer's clock. |
| 25 | uint | *opt*, when > 0 | Of the key-23 gap, ms with the game paused. |
| 26 | uint | *opt*, when > 0 | Of the key-23 gap, ms with the window unfocused and the game not paused. |
| 27 | uint | *opt*, when > 0 | Ms from the input the record stands for to the record. |
| 28 | map | a segment's first record, and when it changes | Game speed: 1 the fast-mode setting by name (`Normal`, `Fast`, `Instant`), 2 the engine time scale × 1000. |

## 3. Record kinds and their keys

| Kind | Name | Source |
|---|---|---|
| 0 | not used (SPGN Preamble: in the header) | core 6.1 |
| 1 | Action | core 6.3 |
| 2 | Choice | core 6.4 |
| 3 | Boundary | core 7 |
| 4 | Session | core 6.5, design 3.4 |
| 5 | Aux | core 6.6 |
| 6 | Fault | core 6.7 |
| 7 | Checksum | core 6.8 |
| 8 | RewardClaim | core 6.9 |
| 9 | ShopBuy | core 6.10 |
| 10 | RestOption | core 6.11 |
| 11 | not used (SPGN NetIdTable: header key 110) | core 6.2 |
| 12 | PlayResolved | core 6.12 |
| 13 | NetMessage | E1 |
| 14 | ModState | E13 B |
| 15 | ConsoleCommand | E14 |
| 16 | ModChoice | E13 E |
| 17 | ConsoleResult | E14 B |
| 18 | free (RawInput until 2026-12-12: section 7) | |
| 19 | Opened (2026-12-16) | spec 5.7, design `../docs/design/opened-record.md` |
| 20 | Checkpoint | design 5.2 |
| 21 | ChoiceReserved | design 5.2 |
| 22 | RewardSetBegun | design 5.2 |
| 23 | RunEnd (2026-12-13: the final save in Cairn Recorder 1.12.0, the `RunHistory` from 1.13.0) | spec 5.9 |

### 3.1 Action (1)

| Key | Type | Content | Cap | Source |
|---|---|---|---|---|
| 2 | uint | Net action type ID in the recording build (prefer key 5). | | core 6.3 |
| 3 | uint | Owner net ID. | | core 6.3 |
| 4 | bytes | `action.ToNetAction()` serialized with `PacketWriter`. | | core 6.3 |
| 5 | text | Net action type name. | | core 6.3 |
| 6 | uint | *opt* `GameAction.Id`. | 1 | E4 |

### 3.2 Choice (2)

| Key | Type | Content | Cap | Source |
|---|---|---|---|---|
| 2 | uint | Choice ID. | 3 | core 6.4 |
| 3 | uint | Owner net ID. | | core 6.4 |
| 4 | bytes | `NetPlayerChoiceResult` serialized. | | core 6.4 |
| 5 | uint | `PlayerChoiceType`. | | core 6.4 |
| 6 | text | *opt* Event page key. | | core 6.4 |

### 3.3 Boundary (3)

| Key | Type | Content | Cap | Source |
|---|---|---|---|---|
| 2 | uint | Type: 0 run start, 1 room enter, 2 room exit, 3 act enter, 4 combat start, 5 combat end, 6 turn start, 7 run end. | | core 7.1 |
| 3 | map | *opt* Run RNG counters (`RunRngType` → counter). | | core 8.2 |
| 4 | map | *opt* Player RNG counters (net ID → map). | | core 8.2 |
| 5 | uint | Total floor. | | core 7 |
| 6 | uint | Act index. | | core 7 |
| 7 | text | Room class name; empty at run start and end. | | core 7 |
| 8 | text | *opt* Data (encounter ID at combat start). | | core 7 |
| 9 | map | *opt* The local player's state anchor (core 8.1). | | core 7.2 |
| 10 | text | *opt* Event ID on entry into an event. | | core 7 |
| 11 | array of text | *opt* Rest-site option IDs on entry into a rest site. | | core 7 |
| 12 | map net ID → map | *opt* Every player's state anchor (multiplayer). | | E3 |
| 30 | | *opt* Mod-state digest at room entry. | 11 | E13 B |
| 41 | uint | *opt* On room entry: the record number of the room's Checkpoint. | 5 | design 5.2 |

### 3.4 Session (4)

| Key | Type | Content | Cap | Source |
|---|---|---|---|---|
| 2 | uint | Unix seconds of the resume. | | core 6.5 |
| 3 | map | *opt* Run RNG counters. | | core 6.5 |
| 4 | map | *opt* Player RNG counters. | | core 6.5 |
| 10 | array of text | *opt* The resumed run's acts. | | E19 |
| 20 | map | *opt* Unlocks per player, from the resumed save. | | E9 |
| 30 | array | *opt* Mod inventory, when it differs from header key 130. | | E13 A |
| 32 | map | *opt* Console settings at the resume (as header 133). | | E14 |
| 42 | uint | Resume kind: 0 continue, 1 rollback, 2 gap, 3 in place (spec 5.6). Absent = 0. | 5 | design 3.4 |
| 43 | uint | *opt* Record number of the checkpoint the game loaded. Absent on a gap. | 5 | design 3.4 |

### 3.5 Aux (5)

Keys 2 aux type (text), 3 owner, 4 data, 5 index, 6 data 2, 7 gold, 8 game action ID, 9 hook ID, 10 `GameActionType`
name; aux types `event_option`, `rest_option`, `treasure_relic`, `card_select`, `shop_purchase`, `reward_obtained`,
`reward_skipped`, `crystal_sphere_board`, `crystal_sphere_click`, `hook_action` (core 6.6), `action_resumed` (E5),
`action_cancelled` (E18), `end_turn` (spec 5.7: the owner's turn ended with no game action; key 5 the turn number,
key 4 `can_back_out` or `cannot_back_out`; Cairn Recorder 1.14.0). (`shop_cancelled`, a purchase closed
without a card, was written by Cairn Recorder 1.21.0 alone, for a day; kind 19 says it now.) Keys 8–10 are promised by caps 1 and 2.

### 3.6 Fault (6), Checksum (7), PlayResolved (12)

| Kind | Key | Type | Content | Cap | Source |
|---|---|---|---|---|---|
| 6 | 2 | text | The recorder's error message. | | core 6.7 |
| 7 | 2 | uint | Checksum ID. | 7 | core 6.8 |
| 7 | 3 | uint | Checksum value (with capability 14: over the stand-ins, spec 5.14). | 7 | core 6.8 |
| 7 | 4 | text | Context. | 7 | core 6.8 |
| 7 | 5 | bytes | *opt* `NetFullCombatState`, as bytes (spec 5.8). | 8 | core 6.8 |
| 7 | 6 | | Not written (SPGN's text copy). | | core 6.8 |
| 12 | 2 | int | Card index. | | core 6.12 |
| 12 | 3 | text | Model ID. | | core 6.12 |

### 3.7 RewardClaim (8), ShopBuy (9), RestOption (10)

| Kind | Key | Type | Content | Source |
|---|---|---|---|---|
| 8 | 2 | uint | Reward set index. | core 6.9 |
| 8 | 3 | uint | Reward type: 1 card, 2 gold, 3 potion, 4 relic, 5 card removal, 6 special card, 7 card upgrade. | core 6.9, E7 |
| 8 | 4 | text | *opt* Model ID. | core 6.9 |
| 8 | 5 | bool | *opt* Upgraded. | core 6.9 |
| 8 | 6 | bool | *opt* Skipped. | core 6.9 |
| 8 | 7 | uint | *opt* Gold. | core 6.9 |
| 8 | 8 | array of uint | *opt* Deck indices. | core 6.9 |
| 8 | 9 | uint | Owner net ID. | E2 |
| 8 | 10 | uint | *opt* Reward set ID when the reward was selected (the ID kind 22 gave the set). | spec 5.7 |
| 8 | 11 | uint | *opt* The reward's position among the set's rewards when it was selected. | spec 5.7 |
| 9 | 2 | uint | Entry kind: 0 character card, 1 colorless card, 2 relic, 3 potion, 4 card removal. | core 6.10 |
| 9 | 3 | int | Slot. | core 6.10 |
| 9 | 4 | text | *opt* Model ID. | core 6.10 |
| 9 | 5 | uint | Price. | core 6.10 |
| 9 | 6 | bool | *opt* Upgraded. | core 6.10 |
| 9 | 7 | array of uint | *opt* Deck indices. | core 6.10 |
| 9 | 8 | uint | Buyer net ID. | E2 |
| 10 | 2 | text | Option ID. | core 6.11 |
| 10 | 3 | array of uint | *opt* Deck indices. | core 6.11 |
| 10 | 4 | bool | Success. | core 6.11 |
| 10 | 5 | uint | Player net ID. | E2 |

### 3.8 NetMessage (13), ModState (14), ConsoleCommand (15), ModChoice (16), ConsoleResult (17)

As their sources, without key 1 (anchor):

| Kind | Keys | Source |
|---|---|---|
| 13 | 2 sender net ID, 3 message class name, 4 bytes, 5 type ID, 6 deferred, 7 owning mod ID, 8 released before the run, 9 left out (spec 5.14: a mod's message whose players' IDs could not be replaced; why, text; then no key 4) | E1, new (9) |
| 14 | 2 occasion, 3 save entries, 4 declared config, 5 reserved, 6 left out, 7 removed members, 8 scanned mods | E13 B, C (cap 11) |
| 15 | 2 command, 3 arguments, 4 issuing net ID, 5 game action ID, 6 networked, 7 debug only | E14 |
| 16 | 2 owner, 5 screen type name, 6 completion field, 8 result, 9 run RNG, 10 outcome, 11 player RNG | E13 E |
| 17 | 2 success, 3 message, 4 encounter seed, 5 exception type | E14 B |

A kind 13 record is a message the recording machine received, with one exception: the option a shared event takes after the
players' votes (`SharedEventOptionChosenMessage`). The host decides it and receives nothing, so from Cairn Recorder 1.20.0 on
a host's tape holds its own decision as that record, with itself as the sender. The game picks among split votes with
an RNG that no save holds; a reader that starts past an earlier vote takes the option from this record.

### 3.9 Checkpoint (20)

| Key | Type | Content | Cap | Source |
|---|---|---|---|---|
| 1 | uint | Point: 0 recording start or resume, 1 map move / room entry, 2 fight end, 3 ancient event end, 4 event fight start (2026-12-12, Cairn Recorder 1.10.0; spec 5.4: a save the game never makes). | 5 | design 5.2 |
| 2 | uint | Total floor: the game's `TotalFloor` when it saves. A room-entry save (point 1, and point 0 when it resumes one) is made before the move, so it carries the floor being left; the room it opens is the next room-enter Boundary (key 41 links them, index key 4). Neow is floor 1 (entry 0, ancient end 1); the act change after a boss has no save. | 5 | design 5.2 |
| 3 | uint | Save encoding: 0 = `SaveManager.ToJson` of `SerializableRun`, UTF-8. | 5 | design 5.2 |
| 4 | bytes | The save. | 5 | design 5.2 |
| 5 | map | *opt* Counters: `{1: next action ID, 2: next hook ID, 3: {net ID: [next choice ID, next reward set ID]}}`. | 4 | design 5.3 |
| 6 | map | *opt* Combat leftovers: `{net ID: [turn number, turn phase, energy, stars]}`, each player's combat state as the last fight left it, read at the save point (a fight end's: once the fight's end settles; spec 5.4). | 5 | design 5.2 |
| 7 | map mod ID → bytes | *opt* Mod state (E13 part B's records). | 11 | design 5.2 |
| 8 | uint | The game's save schema version. | 5 | design 5.2 |

Key 6's turn phase is the game's `PlayerTurnPhase` as a number: 0 None, 1 Start, 2 AutoPrePlay, 3 Play, 4
AutoPostPlay, 5 End (v0.114.0). Turn number and stars are uints, energy an int. A player with no combat state (no fight
yet) is left out, and key 6 with them when no player has one.

### 3.10 ChoiceReserved (21), RewardSetBegun (22)

| Kind | Key | Type | Content | Cap | Source |
|---|---|---|---|---|---|
| 21 | 1 | uint | Owner net ID. | 3 | design 5.2 |
| 21 | 2 | uint | Choice ID. | 3 | design 5.2 |
| 21 | 3 | uint | *opt* Action ID of the action it was made in (absent outside combat). | 3 | design 5.2 |
| 21 | 4 | uint | *opt* Action ID its resume took. | 3 | design 5.2 |
| 22 | 1 | uint | Owner net ID. | 4 | design 5.2 |
| 22 | 2 | uint | Reward set ID (empty sets included). | 4 | design 5.2 |

A ChoiceReserved records a choice the game reserved and settled by itself (`CardSelectCmd.FromHand` with no more cards
than must be picked), written at the next record.

### 3.11 RunEnd (23)

The run's history entry, the `RunHistory` the game builds in `RunHistoryUtilities.CreateRunHistoryEntry` at the run's
end and writes as its `.run` (spec 5.9: why the entry and not the final save, and why a record and not a Checkpoint
point). Written once, after the run-end Boundary, before the close.

| Key | Type | Content | Cap | Source |
|---|---|---|---|---|
| 1 | uint | Result: 0 victory, 1 defeat, 2 abandoned (as index claim 1). | | spec 5.9 |
| 11 | bytes | The `RunHistory` as the game writes its `.run`: `SaveManager.ToJson`, UTF-8, `schema_version` stamped with the game's latest `RunHistory` version. Cairn Recorder 1.13.0 on. | | spec 5.9 |
| 3 | uint | *opt* Cairn Recorder 1.12.0 only: the final save's encoding, as Checkpoint key 3. | | spec 5.9 |
| 4 | bytes | *opt* Cairn Recorder 1.12.0 only: the final save, `RunManager.OnEnded`'s `ToSave(null)`. | | spec 5.9 |
| 8 | uint | *opt* Cairn Recorder 1.12.0 only: the final save's schema version, as Checkpoint key 8. | | spec 5.9 |
| 9 | int | *opt* Cairn Recorder 1.12.0 only: the dread streak the game passed (v0.115; -1 when custom or not Dread mode). | | spec 5.9 |
| 10 | uint | *opt* Cairn Recorder 1.12.0 only: the platform the game passed (`PlatformType` as numbered by the recording build). | | spec 5.9 |

Keys 3, 4, 8, 9 and 10 were written for one day by Cairn Recorder 1.12.0, which no player had (the mods are not on the
Workshop yet); readers may still use them when key 11 is absent, and no writer writes them now.

Size (2026-12-13; 48-floor AutoSlay victories, each tape written again through `Cairn.Tape` with and without its RunEnd
and repacked at q11, so only the record differs): a RunEnd adds 0.0–0.4% (−67 to +186 bytes on 47–52 KB). The entry is
83–88 KB of JSON (the final save 127–128 KB), but almost all of it repeats the run's last checkpoints inside the
compression window. On the same two runs the final save (1.12.0) cost +19 and −67 bytes and the `RunHistory` +227 and +51:
both negligible, the entry a few hundred bytes more at most.

### 3.12 Opened (19)

A player opens something that can ask for a choice or whose own record comes once it is done (spec 5.7). Written for every
player, before anything it asks or does. Cairn Recorder 1.22.0 on, promised by capability 13.

| Key | Type | Content | Cap | Source |
|---|---|---|---|---|
| 1 | uint | Player net ID. | 13 | spec 5.7 |
| 2 | uint | What: 0 shop entry, 1 rest-site option, 2 reward, 3 treasure chest. | 13 | spec 5.7 |
| 3 | text | *opt* Which. Shop: `character_card`, `colorless_card`, `relic`, `potion`, `card_removal` (ShopBuy key 2's kinds), or the class name of an entry of another kind (a Blitz merchant's). Rest site: the option ID. Reward: `card`, `card_removal` or `card_upgrade`. Absent for a chest. | 13 | spec 5.7 |
| 4 | text | *opt* Model ID (a shop's card, relic or potion). | 13 | spec 5.7 |
| 5 | uint | *opt* The shop slot (as ShopBuy key 3), or the reward's position in its set (as RewardClaim key 11). | 13 | spec 5.7 |
| 6 | uint | *opt* Reward set ID (as RewardClaim key 10). | 13 | spec 5.7 |
| 7 | uint | *opt* The player's next choice ID as it opens. | 13 | spec 5.7 |
| 8 | uint | *opt* Price (a shop entry of ShopBuy's kinds). | 13 | spec 5.7 |

## 4. Index keys

1 record count, 2 segments, 3 checkpoints, 4 rooms, 5 SHA-256, 6 repacked, 7 claims (core 4.3; key 5, new: the run's start time as it ended, when not the header's), 9 integrity (core 4.4:
1 sessions, 2 rollbacks, 3 superseded, 4 multiplayer, 5 faults, 6 incomplete, 10 gaps; keys 7 and 8 of SPGN's
integrity are not used), 132 console summary (E14). Spec section 4 has the layouts.

## 5. Container numbers

| What | Values |
|---|---|
| Lead flags | bit 0 tail sidecar |
| Chunk kinds | 1 header, 2 body, 3 tail, 4 index |
| Body cflags | bit 0 segment start |
| Header cflags | bit 0 payload Brotli-compressed |
| Session key 42 | 0 continue, 1 rollback, 2 gap, 3 in place |
| Checkpoint key 1 | 0 start or resume, 1 map move / room entry, 2 fight end, 3 ancient event end, 4 event fight start |
| Checkpoint key 3, RunEnd key 3 | 0 game JSON, UTF-8 |
| RunEnd key 1 | 0 victory, 1 defeat, 2 abandoned (as index claim 1) |

## 6. Capability flags (header key 141)

**Kind** (spec 5.10): *must* = must-understand (a reader that does not know it refuses to replay the tape), *may* =
may-ignore (a reader that does not know it plays the tape as without it). For a flag a reader does not know, the number
says the kind: **1–99 must, 100 and up may**. A new flag takes a number in its kind's range, in the same change as the
spec. Flags 1–14 are the first release's: every reader from it on knows them, so their kind here is information (what a
reader without them would get wrong). Number 6 is free (section 7) and, being below 100, may be taken again only for a
must-understand flag. Readers' known set: `src/Cairn.Tape/TapeCapabilities.cs`.

| Flag | Kind | Promise |
|---|---|---|
| 1 | must | Action IDs (Action 6, Aux 8 on `hook_action` / `action_resumed`). |
| 2 | must | Hook IDs (Aux 9). |
| 3 | must | Choice IDs and settled choices (Choice 2, kind 21). |
| 4 | must | Reward set IDs (kind 22) and counters (Checkpoint 5). |
| 5 | must | Checkpoints (kind 20, Boundary 41, Session 42–43). |
| 6 | — | free (raw inputs until 2026-12-12: section 7) |
| 7 | may | Checksums (kind 7). |
| 8 | may | Full-state dumps (Checksum 5). |
| 9 | may | Decision timing (keys 22–28). |
| 10 | may | Attention and offers (keys 33, 34). |
| 11 | must | Mod state (kind 14, Boundary 30, Checkpoint 7). |
| 12 | must | Co-op seat logs (NetMessage 13 for teammates, every player's state). |
| 13 | must | Openings (kind 19 for every purchase, rest option, card, removal and upgrade reward and chest a player opens). |
| 14 | must | Player stand-ins (spec 5.14): no platform account ID anywhere; net IDs from 2^32 up are 1, 2, 3… in the real IDs' order, and checksums are computed over them. Cairn Recorder 1.23.0 on. |

Unassigned: 15–99 (must) and 100 up (may).

## 7. Freed numbers

Numbers a writer once used and gave up. A freed number may be taken again for something new, here, in the same change
as the spec; until then a reader treats it as unknown (spec 6.3).

| Number | Was | Written by | Freed | Why it is safe to reuse |
|---|---|---|---|---|
| Record kind 18 | RawInput: the local player's out-of-combat input messages as the game serialized them, key 2 sender, key 40 `[form, type name, bytes]` | Cairn Recorder 1.5.0 to 1.8.0 | 2026-12-12 | The raw layer was compared with the meaning-level driving and taken out (design 6, `docs/RAW-FEED.md`). No released Recorder wrote it (the mods are not on the Workshop yet), and the test tapes that had RawInputs were re-recorded without them the same day: route-A (`tapes\rra17`, after `rra16`) and the v0.115 test tapes (`tapes\v115-r17`); the older copies are superseded test data. |
| Record key 40 | RawInput's raw form (defined on RawInput only; until 2026-12-11 listed as a key on any record, which no writer wrote) | as kind 18 | 2026-12-12 | as kind 18 |
| Capability 6 | Raw inputs promised (RawInput records for the local player's messages) | as kind 18 | 2026-12-12 | as kind 18 |
| Raw input forms 0, 1, 2 | RawInput key 40's form: 0 net action, 1 player choice (the Action and Choice records themselves), 2 net message | as kind 18 | 2026-12-12 | as kind 18; an Action's and a Choice's bytes stay (registry 3.1, 3.2) |
