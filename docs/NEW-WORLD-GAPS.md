# The new world's gaps

Which route-A tapes (design 12.2; `docs/SCENARIO-INVENTORY.md`) the new world does not yet replay clean, and why,
ranked by how many tapes each gap stops first. Clean means: the dual run replayed the old tape clean, the `.cairn`
has as many steps as the old Playback's replay, and the new Playback replays it clean from the start and from seeks at
floors 19, 30 and 46 (the coverage table in `MIGRATION-MEASURES.md` counts the replay from the start only, hence 18
there and 17 here).

Made 2026-12-11 by `tools/migration-measures/rerecord-route-a.ps1` (its README): cairn main 84fd3db, Cairn Recorder
1.1.0 and Playback 0.3.0 (Checkpoint key 6 written and applied), old Playback 0.9.115 for the dual run, v0.114.0
headless and muted, lean envs, Workshop mods per tape. The tables are generated from `docs/measures/new-rerecord.tsv`
and `new-replay.tsv`; a tape's cause is what the Playback says it stopped on, else its first unported feature (co-op,
console, mod screen, resume, mod state, in that order), else "seek" or "other". Rerun the command after a Recorder or
Playback change; the prose below is by hand.

<!-- generated: GAPS_TABLE -->
17 of 69 route-A tapes replay clean in the new world (from the start and from floors 19, 30 and 46); 52 do not.

| Rank | Gap | Tapes it stops first | Of those, the only gap the tape has | Other gaps the same tapes have |
|---:|---|---:|---:|---|
| 1 | Co-op: replaying (and seeking) a co-op seat | 22 | 12 | resume 8, mod state 4 |
| 2 | Resumes: Session records, counters a resume resets, `ResumeReload` | 14 | 10 | mod state 4 |
| 3 | Console commands (design 11.3 step 5) | 11 | 5 | mod state 6 |
| 4 | Mod-screen picks: a choice on a mod's own screen (11.3 step 5) | 2 | 0 | mod state 2, resume 1 |
| 5 | Re-record: the dual run made no whole `.cairn` (old Playback or new Recorder) | 1 | 0 | mod state 1 |
| 6 | Seek: clean from the start, not from a checkpoint (counters or state the checkpoint does not restore) | 1 | 1 | — |
| 7 | Other (read the divergence) | 1 | 1 | — |
<!-- /generated: GAPS_TABLE -->

## The gaps, in order

1. **Co-op (22 tapes, 12 with no other gap).** Every co-op seat's `.cairn` is refused at once: "a co-op tape: seeking
   co-op tapes is not built yet" (`Seek.cs`; `CheckpointLoad` refuses a save with two players). The dual run
   recorded each seat (the recorded seat's tape in `tapes\playback\`, the other seat's in `playback\extra\`), so
   the tapes are ready for when Playback seeks and replays co-op (11.3 step 5).
2. **Resumes (14 tapes, 10 with no other gap).** Every solo tape whose old recording spans more than one session
   replays clean up to its resume point and then differs at the next checksum, mostly "After player turn start"
   (`J342LPTVTCR2`: a choice the game does not ask for). The dual run replays straight through the old tape's resume:
   the old Playback reloads there, the game's counters restart (action IDs from 0, choice IDs from 0: records 870 of
   `29NTCMDF6R1Q`, 213 of `CBT4L75XT6UB`), and the new Recorder writes that as one continuous session with no marker,
   so the new Playback does not reset them. Either the Recorder marks a reload it sees in a replay (a Session record
   or counters at that point) or Playback resets counters where the action IDs restart; `ResumeReload` is not ported.
3. **Console commands (11 tapes, 5 with no other gap).** The Recorder does not record console commands yet
   (`recorder/CLAUDE.md`, "Not ported yet": every `.cairn` says `console commands 0`), so the replay misses their
   effect: a fight that the command won never ends ("CombatEnd ... the game did not reach this point"), or the state
   differs on leaving Neow. Needs the Recorder's kinds 15/17 and Playback's console replay (11.3 step 5).
4. **Mod-screen picks (2 tapes).** `VW1VLVVB5EQU` stops at an ARAM: Mayhem rune screen waiting for a choice the tape
   does not have; `BMK3VTXB1KD8` replays "clean" over 2 steps where the old tape has 3 (the pick left out). The
   Recorder does not record mod-screen choices yet.
5. **Re-record (1 tape).** `D666EULNXUTP` (Acts from the Past + Act Toggler 2): the old Playback itself diverged in the
   dual env at RunStart (run RNG UpFront counter 118, recorded 249), so only 21 of 235 steps were recorded. The old
   baseline was clean; the difference is likely Act Toggler's settings, which the dual env does not carry (the mod's own
   config, not a tape matter). Needs the env to carry the mod's config, then a `-Only D666EULNXUTP` re-record.
6. **Seek (1 tape).** `2Q8ER2S6B9XM` replays clean from the start and from floors 19 and 30, but from floor 46 the room
   entry differs: run RNG CombatCardGeneration counter 3, recorded 2. A counter the floor-46 checkpoint does not
   restore (or restores from the wrong point).
7. **Other (1 tape).** `25_11_2026_1P` (the only daily run): the state differs on leaving Neow, then 7 divergences.
   Not looked into yet.

Mod state (kind 14, Boundary key 30) blocks no tape first: the modded solo tapes that are not stopped by another gap
(`17LQB799MZ2F`, `X8B4MJULDAGS`, `9CA8VNJCMAEZ`) replay clean with their mods installed.

## Every tape not clean

<!-- generated: GAPS_TAPES -->
| Tape | Players | Has | New result (from the start) | First divergence | Cause |
|---|---:|---|---|---|---|
| `0HMKWXD21573-1796037475.jsonl` | 2 | co-op | refused - | a co-op tape: seeking co-op tapes is not built yet | co-op |
| `0HMKWXD21573-1796037475_joiner.jsonl` | 2 | co-op | refused - | a co-op tape: seeking co-op tapes is not built yet | co-op |
| `0HMKWXD21573_host_cairn.spgn` | 2 | co-op, resume | refused - | a co-op tape: seeking co-op tapes is not built yet | co-op |
| `0HMKWXD21573_joiner_cairn.spgn` | 2 | co-op, resume | refused - | a co-op tape: seeking co-op tapes is not built yet | co-op |
| `4G3Q4R4AM4TA_20261127T203248Z_abandoned.spgn` | 2 | co-op, resume | refused - | a co-op tape: seeking co-op tapes is not built yet | co-op |
| `743C77T9VBXN-1796181296.jsonl` | 2 | co-op | refused - | a co-op tape: seeking co-op tapes is not built yet | co-op |
| `743C77T9VBXN-1796181296_joiner.jsonl` | 2 | co-op | refused - | a co-op tape: seeking co-op tapes is not built yet | co-op |
| `743C77T9VBXN_host_inprogress.spgn` | 2 | co-op | refused - | a co-op tape: seeking co-op tapes is not built yet | co-op |
| `743C77T9VBXN_joiner_inprogress.spgn` | 2 | co-op | refused - | a co-op tape: seeking co-op tapes is not built yet | co-op |
| `D206P7HKQDH4_NECROBINDER_Standard_4_v0_114_0_inprogress_host.spgn` | 2 | co-op, mod state | refused - | a co-op tape: seeking co-op tapes is not built yet | co-op |
| `D206P7HKQDH4_NECROBINDER_Standard_4_v0_114_0_inprogress_joiner.spgn` | 2 | co-op, mod state | refused - | a co-op tape: seeking co-op tapes is not built yet | co-op |
| `DWSUAJT21GCM_DEFECT_Standard_4_v0_114_0_inprogress_host.spgn` | 2 | co-op, mod state, resume | refused - | a co-op tape: seeking co-op tapes is not built yet | co-op |
| `DWSUAJT21GCM_DEFECT_Standard_4_v0_114_0_inprogress_joiner.spgn` | 2 | co-op, mod state, resume | refused - | a co-op tape: seeking co-op tapes is not built yet | co-op |
| `GF3JAA623YPV-1796029376.jsonl` | 2 | co-op | refused - | a co-op tape: seeking co-op tapes is not built yet | co-op |
| `GF3JAA623YPV-1796029376_joiner.jsonl` | 2 | co-op | refused - | a co-op tape: seeking co-op tapes is not built yet | co-op |
| `UKZK8EKNGQ67-1796183851.jsonl` | 2 | co-op | refused - | a co-op tape: seeking co-op tapes is not built yet | co-op |
| `UKZK8EKNGQ67-1796183852_joiner.jsonl` | 2 | co-op | refused - | a co-op tape: seeking co-op tapes is not built yet | co-op |
| `UKZK8EKNGQ67_host_inprogress.spgn` | 2 | co-op | refused - | a co-op tape: seeking co-op tapes is not built yet | co-op |
| `UKZK8EKNGQ67_joiner_inprogress.spgn` | 2 | co-op | refused - | a co-op tape: seeking co-op tapes is not built yet | co-op |
| `XR89EH8MLT1J_20261127T194430Z_abandoned.spgn` | 2 | co-op, resume | refused - | a co-op tape: seeking co-op tapes is not built yet | co-op |
| `cairn.spgn` | 2 | co-op, resume | refused - | a co-op tape: seeking co-op tapes is not built yet | co-op |
| `cairn.spgn` | 2 | co-op, resume | refused - | a co-op tape: seeking co-op tapes is not built yet | co-op |
| `0QMW9DE588F4_20261127T004716Z_victory.spgn` | 1 | resume | 1-divergences 845/845 | record #2404 (step 752) state checksum: after After player turn start the game's state differs from the recording (checksum 2022434648, recorded 2248018632, record #2404); later differences are counted in the log | resume |
| `29NTCMDF6R1Q_20261125T171001Z_victory.spgn` | 1 | resume | 1-divergences 667/667 | record #872 (step 280) state checksum: after Exiting rest site room the game's state differs from the recording (checksum 2059322783, recorded 3003373707, record #872); later differences are counted in the log | resume |
| `4B4ZBNTFM1FB_NECROBINDER_Standard_1_v0_114_0_inprogress.spgn` | 1 | mod state, resume | 1-divergences 68/68 | record #189 (step 49) state checksum: after After player turn start the game's state differs from the recording (checksum 1825498929, recorded 477674838, record #189); later differences are counted in the log | resume |
| `753HAH1CM4TA_20261128T040057Z_abandoned.spgn` | 1 | resume | 1-divergences 873/873 | record #1804 (step 546) state checksum: after After player turn start the game's state differs from the recording (checksum 1127525119, recorded 3735284589, record #1804); later differences are counted in the log | resume |
| `9LJM56441HVB_20261126T034349Z_victory.spgn` | 1 | resume | 1-divergences 740/740 | record #1549 (step 486) state checksum: after After player turn start the game's state differs from the recording (checksum 286833580, recorded 3437050709, record #1549); later differences are counted in the log | resume |
| `ATG47Z09J41Q_20261204T074611Z_abandoned.spgn` | 1 | mod state, resume | 1-divergences 83/83 | record #293 (step 77) state checksum: after After player turn start the game's state differs from the recording (checksum 3285738213, recorded 3050404950, record #293); later differences are counted in the log | resume |
| `CBT4L75XT6UB_20261128T014437Z_defeat.spgn` | 1 | resume | 1-divergences 217/217 | record #189 (step 51) state checksum: after After player turn start the game's state differs from the recording (checksum 999363770, recorded 284997104, record #189); later differences are counted in the log | resume |
| `ER0ZY92QYFGU_20261127T054608Z_victory.spgn` | 1 | resume | 1-divergences 1354/1354 | record #1090 (step 386) state checksum: after After player turn start the game's state differs from the recording (checksum 3218190962, recorded 3520948534, record #1090); later differences are counted in the log | resume |
| `F575183ZBYHX_REGENT_Standard_1_v0_114_0_inprogress.spgn` | 1 | mod state, resume | 1-divergences 75/75 | record #148 (step 39) state checksum: after After player turn start the game's state differs from the recording (checksum 4065363235, recorded 762783622, record #148); later differences are counted in the log | resume |
| `F93W0Y8BBTWQ_20261128T220148Z_victory.spgn` | 1 | resume | 1-divergences 861/861 | record #667 (step 216) state checksum: after After player turn start the game's state differs from the recording (checksum 2515306457, recorded 1827541203, record #667); later differences are counted in the log | resume |
| `H6X4CRBL4B9A_GUARDIAN_GUARDIAN_Standard_0_v0_114_0_inprogress.spgn` | 1 | mod state, resume | 1-divergences 131/131 | record #326 (step 94) state checksum: after After player turn start the game's state differs from the recording (checksum 4051635870, recorded 1827756950, record #326); later differences are counted in the log | resume |
| `J342LPTVTCR2_20261129T035516Z_defeat.spgn` | 1 | resume | 1-divergences 25/200 | record #82 (step 25) choice: the tape has a choice (index [3]) but the game is not asking for one | resume |
| `N01X283TK851_20261204T025839Z_abandoned.spgn` | 1 | resume | 1-divergences 189/189 | record #588 (step 162) state checksum: after After player turn start the game's state differs from the recording (checksum 3278143630, recorded 992924026, record #588); later differences are counted in the log | resume |
| `VA5WX19WNGX0_IRONCLAD_Standard_0_v0_114_0_inprogress.spgn` | 1 | resume | 1-divergences 103/103 | record #307 (step 80) state checksum: after After player turn start the game's state differs from the recording (checksum 1658222241, recorded 3631218237, record #307); later differences are counted in the log | resume |
| `188_20261210T035538Z_abandoned.spgn` | 1 | console | 1-divergences 1/13 | record #17 (step 1) CombatEnd floor 2 CombatRoom: the game did not reach this point | console |
| `188_REGENT_Standard_0_v0_114_0_inprogress.spgn` | 1 | console, mod state | 1-divergences 1/98 | record #17 (step 1) CombatEnd floor 2 CombatRoom: the game did not reach this point | console |
| `366_FOOL_Standard_0_v0_114_0_inprogress.spgn` | 1 | console, mod state | 1-divergences 1/69 | record #17 (step 1) CombatEnd floor 2 CombatRoom: the game did not reach this point | console |
| `9LJM56441HVB_20261209T210927Z_defeat.spgn` | 1 | console | 1-divergences 17/17 | record #64 (step 17) CombatEnd floor 4 CombatRoom: the game did not reach this point | console |
| `9LJM56441HVB_20261209T223945Z_defeat.spgn` | 1 | console | 2-divergences 24/43 | record #63 (step 18) state checksum: after After player turn phase one end the game's state differs from the recording (checksum 3709506118, recorded 2465586291, record #63); later differences are counted in the log | console |
| `L865GRZWSP5A_20261208T115952Z_victory.spgn` | 1 | console, mod state | 8-divergences 3/350 | record #8 (step 1) state checksum: after Exiting event room EVENT.NEOW the game's state differs from the recording (checksum 3255907127, recorded 1766299799, record #8); later differences are counted in the log | console |
| `L865GRZWSP5A_20261210T040951Z_abandoned.spgn` | 1 | console, mod state | 8-divergences 3/67 | record #8 (step 1) state checksum: after Exiting event room EVENT.NEOW the game's state differs from the recording (checksum 3255907127, recorded 1766299799, record #8); later differences are counted in the log | console |
| `L865GRZWSP5A_20261210T041407Z_abandoned.spgn` | 1 | console, mod state | 8-divergences 3/111 | record #8 (step 1) state checksum: after Exiting event room EVENT.NEOW the game's state differs from the recording (checksum 3255907127, recorded 1766299799, record #8); later differences are counted in the log | console |
| `TP82NXS6L4Y2_DEFECT_Dread_10_v0_114_0_inprogress.spgn` | 1 | console, mod state | 1-divergences 109/156 | record #407 (step 109) CombatEnd floor 8 CombatRoom: the game did not reach this point | console |
| `U06H12P1TCXE_20261205T011612Z_defeat.spgn` | 1 | console | 12-divergences 38/50 | record #11 (step 3) state checksum: after Exiting event room EVENT.NEOW the game's state differs from the recording (checksum 2181483437, recorded 2236070431, record #11); later differences are counted in the log | console |
| `VA5WX19WNGX0_20261209T230723Z_defeat.spgn` | 1 | console | 1-divergences 71/71 | record #266 (step 71) RunEnd floor 6 CombatRoom: the run did not end | console |
| `BMK3VTXB1KD8_20261206T043438Z_abandoned.spgn` | 1 | mod state, mod-screen | clean 2/2 | the .cairn has 2 steps, the old tape 3: the Recorder left some out | mod-screen |
| `VW1VLVVB5EQU_NECROBINDER_Standard_1_v0_114_0_inprogress.spgn` | 1 | mod state, mod-screen, resume | 1-divergences 3/200 | record #11 (step 3) mod screen: HextechRuneSelectionScreen is waiting for a choice the tape does not have (_completionSource); the replay stops here rather than close it | mod-screen |
| `D666EULNXUTP_DEFECT_Standard_1_v0_114_0_inprogress.spgn` | 1 | mod state | no replay | 10-divergences 21/235 (record #2 (step 0) RunStart floor 0: run RNG UpFront counter 118, recorded 249) | re-record |
| `2Q8ER2S6B9XM_20261129T033211Z_victory.spgn` | 1 | — | clean 651/651 | from floor 46: record #1927 (step 593) RoomEnter floor 46 CombatRoom: run RNG CombatCardGeneration counter 3, recorded 2 | seek |
| `25_11_2026_1P_20261125T025909Z_defeat.spgn` | 1 | — | 7-divergences 18/117 | record #10 (step 3) state checksum: after Exiting event room EVENT.NEOW the game's state differs from the recording (checksum 2434908392, recorded 206956805, record #10); later differences are counted in the log | other |
<!-- /generated: GAPS_TAPES -->
