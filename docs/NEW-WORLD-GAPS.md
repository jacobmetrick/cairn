# The new world's gaps

Which route-A tapes (design 12.2; `docs/SCENARIO-INVENTORY.md`) the new world does not yet replay clean, and why,
ranked by how many tapes each gap stops first. Clean means: the dual run replayed the old tape clean, the recorded
seat's `.cairn` has as many steps as the old Playback's replay it recorded, and the new Playback replays it clean from
the start and from seeks at floors 19, 30 and 46; for a co-op run, every seat's `.cairn` (the coverage table in
`MIGRATION-MEASURES.md` counts the replay from the start only; both are 67 now).

Made 2026-12-11 by `tools/migration-measures/rerecord-route-a.ps1` (its README): every route-A tape re-recorded by
Cairn Recorder 1.3.0 (Session in place at a resume, console kinds 15 and 17; old Playback 0.9.115 for the dual run),
the four that needed it by Cairn Recorder 1.4.0 (mod-screen picks: `VW1VLVVB5EQU`, `BMK3VTXB1KD8`, `D206P7HKQDH4`,
`D666EULNXUTP`), and replayed by Playback 0.7.0 (co-op seats, console commands, resumes, act entry hooks after a Neow
checkpoint, mod state and mod-screen picks), v0.114.0 headless and muted, lean envs,
Workshop mods per tape. The tables are generated from `docs/measures/new-rerecord.tsv`, `new-replay.tsv` and
`old-resume-reloads.tsv`; a tape's cause is what the Playback says it stopped on (a Session or gap it names counts as
a resume), else its first unported feature (console, mod screen, mod state, co-op, in that order), else "seek" or
"other". Rerun the command after a Recorder or Playback change; the prose below is by hand.

<!-- generated: GAPS_TABLE -->
67 of 69 route-A tapes replay clean in the new world (from the start and from floors 19, 30 and 46); 2 do not.

| Rank | Gap | Tapes it stops first | Of those, the only gap the tape has | Other gaps the same tapes have |
|---:|---|---:|---:|---|
| 1 | Re-record: the dual run made no whole `.cairn` (old Playback or new Recorder) | 2 | 0 | co-op 2, mod state 2 |
<!-- /generated: GAPS_TABLE -->

## The gaps, in order

These are replay-coverage gaps only. The features the new mods don't have yet (the overlay, Back, the tape browser,
the Playback's mod build check) are listed in [`FEATURE-PARITY.md`](FEATURE-PARITY.md).

Co-op is no longer a gap of its own (Playback 0.4.0, 2026-12-11): every seat's `.cairn` of the co-op runs replays
clean from the start, and from seeks to floors 5 and 8 as well (a by-hand check in env `cn-coop`: `743C77T9VBXN` and
`UKZK8EKNGQ67` end before floor 19).

1. **Re-record (2 tapes, one co-op run): `D206P7HKQDH4`** (co-op with Downfall, host and joiner tapes). Every seat's
   `.cairn` replays clean (33/33, 26 of 26 checksums, with its mod state and Downfall's config applied), but the old
   Playback's replay counted 35 steps: the two extra are the joiner's two `PrismaticConfigMessage`s (a mod's own net
   message) right after the run start. In the dual run the old Playback's stand-in net service (`ReplayHostService`)
   hands a teammate's message straight to the handlers registered with it, never through the game's
   `NetMessageBus.SendMessageToAllHandlers`, which is where the Recorder sees a mod's messages (generically, as in a
   real co-op game). So the dual run cannot show them to the Recorder; this is not a Recorder or Playback fault, and
   both seats replay clean without them. Closing it needs the frozen old Playback to deliver mod-type messages through
   a real `NetMessageBus` (allowed for re-recording, design 12.2), a new old-Playback build, and a `-Only
   D206P7HKQDH4` re-record with it.

The last six (2026-12-11, Cairn Recorder 1.4.0 and Playback 0.7.0): four closed, D206 above left.

- **Mod-screen picks** (`VW1VLVVB5EQU`, `BMK3VTXB1KD8`): the Recorder writes kind 16 (`Mods/ModChoices.cs`) and
  Playback answers it (`Replay/ModChoiceReplay.cs`), both ported and generic. Re-recorded; clean 203/203 and 3/3.
- **Mod state** (kind 14, Boundary key 30) in Playback (`Mods/ModStateReplay.cs` and the ported core): VW1VLVVB5EQU
  needed it. One rule is new: a change record (occasion 3) is applied at the replay's save point of the checkpoint it
  was written with, not when the step loop reaches it. In the dual run the old Playback put the mod's state after the
  first pick back between two saves, so the Recorder wrote it with the next room entry's checkpoint; applied at its
  step, the floor-2 room had already loaded with the mod's earlier monster hexes, and 198 of 260 checksums differed.
- **`D666EULNXUTP`** (Acts from the Past + Act Toggler 2): the dual env lacked Act Toggler 2's own settings file, which
  the sts2-envs regression manifest carries for this tape (`mod_configs`); `rerecord-env.ps1` now puts a tape's
  mod_configs files in the profile for its launch. The old Playback then replays it clean (235/235), and the new
  Playback replays the `.cairn` clean with no settings file (the checkpoint saves hold the acts).
- **`J342LPTVTCR2`** (a Blitz merchant): the dual run recorded the map vote (#83, #84) between the third purchase's card
  choice (#82) and the purchase itself (#86). `ReplayScript.MovePurchasesBeforeTheirEffects` now looks past a map vote
  and move when an effect of the same purchase comes before them; of the 69 tapes' scripts only J342's changes.
  Playback only, no re-record.
The seek gap and the daily run are closed (Playback 0.6.1, 2026-12-11), both in Playback with no Recorder or format
change. `2Q8ER2S6B9XM` from floor 46: the checkpoint held the right counters, but the player's Ocarina draws a card from
CombatCardGeneration on turn 1, and after a load the first turn runs before the room-entered event; the room entry
kept only one alternative snapshot (combat set-up), dropping the one that matches (when the combat began). A boundary
snapshot now carries every alternative. `25_11_2026_1P` (Cursed Run): a run that starts with Neow saves its first room
inside `EnterAct`, before `Hook.AfterActEntered` adds the modifier's curse, and a load never runs that hook; Playback
now runs it after such a load, before the first step.

Console commands are no longer a gap (Recorder 1.2.0 and Playback 0.5.0, 2026-12-11): all 11 route-A tapes with
console commands replay clean from the start and from every seek, the 6 with mod state as well. The Recorder writes
kinds 15 and 17 (`ConsolePatches`); Playback issues each run-changing command through the game's console
(`ConsoleReplay`), runs one typed during a fight's first turn start inside it (`TurnStartConsole`;
`188_REGENT_Standard_0` also needed the fight-end checkpoint read as the fight ending first) and moves its action-ID
counter on to an input's recorded ID when the recording's game spent IDs the tape has no record of (`L865GRZWSP5A`
victory: two actions its player cancelled, which the old Playback skipped in the dual run).

Resumes are no longer a gap (Recorder 1.3.0 and Playback 0.6.0, 2026-12-11): of the 26 tapes with a resume (12 co-op),
24 replay clean from the start and from every seek; `J342LPTVTCR2` and `VW1VLVVB5EQU` stop earlier on other gaps
(above). The dual run's old Playback does not reload at an old tape's resume: it resets the run's ID counters where
they stand (its `ResumeReload`). The Recorder now sees that reset (a `FastForward` of a counter to below where it
stands) and writes a Session in place (format spec 5.6, key 42 = 3); Playback's port of `ResumeReload` makes the
same reset there, and also at a played continue or rollback (key 42 = 0, 1). A gap (42 = 2) ends the replay at its
point-0 checkpoint and the check goes on from it. The room entry a reload echoes is now taken as the boundary the
replay raised (before, a seek to a point-0 checkpoint compared every later boundary with the previous room's state:
the "run RNG drift past a resume" of the hand-played `KPFVKNM6DRN8`, which now replays clean from the start through
its two continues, rollback and two gaps, and from floors 8, 13, 16 and 20). A seek also compares the run with the
save before its room is entered (`9LJM56441HVB` floor 46: Lord's Parasol buys the shop's stock on entry).

## Every tape not clean

<!-- generated: GAPS_TAPES -->
| Tape | Players | Has | New result (from the start) | First divergence | Cause |
|---|---:|---|---|---|---|
| `D206P7HKQDH4_NECROBINDER_Standard_4_v0_114_0_inprogress_host.spgn` | 2 | co-op, mod state | clean 33/33; clean 33/33 | the .cairn has 33 steps, the old tape 35: the Recorder left some out | re-record |
| `D206P7HKQDH4_NECROBINDER_Standard_4_v0_114_0_inprogress_joiner.spgn` | 2 | co-op, mod state | clean 33/33; clean 33/33 | the .cairn has 33 steps, the old tape 35: the Recorder left some out | re-record |
<!-- /generated: GAPS_TAPES -->
