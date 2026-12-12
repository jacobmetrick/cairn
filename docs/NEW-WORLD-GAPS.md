# The new world's gaps

Which route-A tapes (design 12.2; `docs/SCENARIO-INVENTORY.md`) the new world does not yet replay clean, and why,
ranked by how many tapes each gap stops first. Clean means: the dual run replayed the old tape clean, the recorded
seat's `.cairn` has as many steps as the old Playback's replay it recorded, and the new Playback replays it clean from
the start and from seeks at floors 19, 30 and 46; for a co-op run, every seat's `.cairn` (the coverage table in
`MIGRATION-MEASURES.md` counts the replay from the start only, hence 62 there and 61 here).

Made 2026-12-11 by `tools/migration-measures/rerecord-route-a.ps1` (its README): every route-A tape re-recorded by
Cairn Recorder 1.3.0 (Session in place at a resume, console kinds 15 and 17; old Playback 0.9.115 for the dual run)
and replayed by Playback 0.6.0 (co-op seats, console commands, resumes), v0.114.0 headless and muted, lean envs,
Workshop mods per tape. The tables are generated from `docs/measures/new-rerecord.tsv`, `new-replay.tsv` and
`old-resume-reloads.tsv`; a tape's cause is what the Playback says it stopped on (a Session or gap it names counts as
a resume), else its first unported feature (console, mod screen, mod state, co-op, in that order), else "seek" or
"other". Rerun the command after a Recorder or Playback change; the prose below is by hand.

<!-- generated: GAPS_TABLE -->
61 of 69 route-A tapes replay clean in the new world (from the start and from floors 19, 30 and 46); 8 do not.

| Rank | Gap | Tapes it stops first | Of those, the only gap the tape has | Other gaps the same tapes have |
|---:|---|---:|---:|---|
| 1 | Re-record: the dual run made no whole `.cairn` (old Playback or new Recorder) | 3 | 0 | mod state 3, co-op 2 |
| 2 | Mod-screen picks: a choice on a mod's own screen (11.3 step 5) | 2 | 0 | mod state 2, resume 1 |
| 3 | Other (read the divergence) | 2 | 1 | resume 1 |
| 4 | Seek: clean from the start, not from a checkpoint (counters or state the checkpoint does not restore) | 1 | 1 | — |
<!-- /generated: GAPS_TABLE -->

## The gaps, in order

These are replay-coverage gaps only. The features the new mods don't have yet (the overlay, Back, the tape browser,
the Playback's mod features) are listed in [`FEATURE-PARITY.md`](FEATURE-PARITY.md).

Co-op is no longer a gap of its own (Playback 0.4.0, 2026-12-11): every seat's `.cairn` of the co-op runs replays
clean from the start, and from seeks to floors 5 and 8 as well (a by-hand check in env `cn-coop`: `743C77T9VBXN` and
`UKZK8EKNGQ67` end before floor 19). The co-op runs still not clean stop on a re-record that lost steps
(`D206P7HKQDH4`, 2).

1. **Re-record (3 tapes).** `D666EULNXUTP` (Acts from the Past + Act Toggler 2): the old Playback itself diverged in the
   dual env at RunStart (run RNG UpFront counter 118, recorded 249), so only 21 of 235 steps were recorded. The old
   baseline was clean; the difference is likely Act Toggler's settings, which the dual env does not carry (the mod's own
   config, not a tape matter). Needs the env to carry the mod's config, then a `-Only D666EULNXUTP` re-record.
   `D206P7HKQDH4` (co-op with Downfall, host and joiner tapes): both seats replay clean, but the recorded seat's
   `.cairn` has 33 steps where the old Playback's replay had 35; not looked into yet (a decision the Recorder does not
   write in a modded co-op run).
2. **Mod-screen picks (2 tapes).** `VW1VLVVB5EQU` stops at an ARAM: Mayhem rune screen waiting for a choice the tape
   does not have; `BMK3VTXB1KD8` replays "clean" over 2 steps where the old tape has 3 (the pick left out). The
   Recorder does not record mod-screen choices yet.
3. **Other (2 tapes).** `25_11_2026_1P` (the only daily run): the state differs on leaving Neow, then 7 divergences.
   Not looked into yet. `J342LPTVTCR2`: a Blitz merchant on floor 4 (record #82, before the tape's only resume at
   #543, so not a resume matter although the old list counted it as one): the third purchase's aux record
   (`BlitzMerchantPrismaticCardRewardEntry`, #86) is written after the map vote (#83), so `MovePurchasesBeforeTheirEffects`
   cannot move it in front of its card choice (#82), and the replay has a choice the game is not asking for. The old
   tape's order differs; needs the Recorder to write a Blitz purchase before the vote, or the script to look past it.
4. **Seek (1 tape).** `2Q8ER2S6B9XM` replays clean from the start and from floors 19 and 30, but from floor 46 the room
   entry differs: run RNG CombatCardGeneration counter 3, recorded 2. A counter the floor-46 checkpoint does not
   restore (or restores from the wrong point).

Mod state (kind 14, Boundary key 30) blocks no tape first: the modded solo tapes that are not stopped by another gap
(`17LQB799MZ2F`, `X8B4MJULDAGS`, `9CA8VNJCMAEZ`) replay clean with their mods installed.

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
| `D666EULNXUTP_DEFECT_Standard_1_v0_114_0_inprogress.spgn` | 1 | mod state | no replay | 10-divergences 21/235 (record #2 (step 0) RunStart floor 0: run RNG UpFront counter 118, recorded 249) | re-record |
| `BMK3VTXB1KD8_20261206T043438Z_abandoned.spgn` | 1 | mod state, mod-screen | clean 2/2 | the .cairn has 2 steps, the old tape 3: the Recorder left some out | mod-screen |
| `VW1VLVVB5EQU_NECROBINDER_Standard_1_v0_114_0_inprogress.spgn` | 1 | mod state, mod-screen, resume | 1-divergences 3/200 | record #11 (step 3) mod screen: HextechRuneSelectionScreen is waiting for a choice the tape does not have (_completionSource); the replay stops here rather than close it | mod-screen |
| `25_11_2026_1P_20261125T025909Z_defeat.spgn` | 1 | — | 7-divergences 18/117 | record #10 (step 3) state checksum: after Exiting event room EVENT.NEOW the game's state differs from the recording (checksum 2434908392, recorded 206956805, record #10); later differences are counted in the log | other |
| `J342LPTVTCR2_20261129T035516Z_defeat.spgn` | 1 | resume | 1-divergences 25/200 | record #82 (step 25) choice: the tape has a choice (index [3]) but the game is not asking for one | other |
| `2Q8ER2S6B9XM_20261129T033211Z_victory.spgn` | 1 | — | clean 651/651 | from floor 46: record #1927 (step 593) RoomEnter floor 46 CombatRoom: run RNG CombatCardGeneration counter 3, recorded 2 | seek |
<!-- /generated: GAPS_TAPES -->
