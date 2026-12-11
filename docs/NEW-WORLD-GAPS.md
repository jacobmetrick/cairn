# The new world's gaps

Which route-A tapes (design 12.2; `docs/SCENARIO-INVENTORY.md`) the new world does not yet replay clean, and why,
ranked by how many tapes each gap stops first. Clean means: the dual run replayed the old tape clean, the recorded
seat's `.cairn` has as many steps as the old Playback's replay it recorded, and the new Playback replays it clean from
the start and from seeks at floors 19, 30 and 46; for a co-op run, every seat's `.cairn` (the coverage table in
`MIGRATION-MEASURES.md` counts the replay from the start only, hence 26 there and 25 here).

Made 2026-12-11 by `tools/migration-measures/rerecord-route-a.ps1` (its README): the re-records of cairn main 84fd3db
(Cairn Recorder 1.1.0, old Playback 0.9.115 for the dual run), replayed by Playback 0.4.0 (co-op seats), v0.114.0
headless and muted, lean envs, Workshop mods per tape. The tables are generated from `docs/measures/new-rerecord.tsv`,
`new-replay.tsv` and `old-resume-reloads.tsv`; a tape's cause is what the Playback says it stopped on, else its first
unported feature (console, mod screen, resume, mod state, co-op, in that order), else "seek" or "other". Rerun the
command after a Recorder or Playback change; the prose below is by hand.

<!-- generated: GAPS_TABLE -->
25 of 69 route-A tapes replay clean in the new world (from the start and from floors 19, 30 and 46); 44 do not.

| Rank | Gap | Tapes it stops first | Of those, the only gap the tape has | Other gaps the same tapes have |
|---:|---|---:|---:|---|
| 1 | Resumes: Session records, counters a resume resets, `ResumeReload` | 26 | 10 | co-op 12, mod state 6 |
| 2 | Console commands (design 11.3 step 5) | 11 | 5 | mod state 6 |
| 3 | Re-record: the dual run made no whole `.cairn` (old Playback or new Recorder) | 3 | 0 | mod state 3, co-op 2 |
| 4 | Mod-screen picks: a choice on a mod's own screen (11.3 step 5) | 2 | 0 | mod state 2, resume 1 |
| 5 | Seek: clean from the start, not from a checkpoint (counters or state the checkpoint does not restore) | 1 | 1 | — |
| 6 | Other (read the divergence) | 1 | 1 | — |
<!-- /generated: GAPS_TABLE -->

## The gaps, in order

Co-op is no longer a gap of its own (Playback 0.4.0, 2026-12-11): every seat's `.cairn` of the co-op runs without a
resume replays clean from the start, `743C77T9VBXN` (4 old tapes) and `UKZK8EKNGQ67` (4), 8 route-A tapes and 16 seat tapes,
and from seeks to floors 5 and 8 as well (a by-hand check in env `cn-coop`: the runs end before floor 19). The other
co-op runs stop on another gap: a resume (12, below), or a re-record that lost steps (`D206P7HKQDH4`, 2).

1. **Resumes (26 tapes, 10 with no other gap).** Every tape whose old recording spans more than one session replays
   clean up to its resume point and then differs at the next checksum, mostly "After player turn start"
   (`J342LPTVTCR2`: a choice the game does not ask for). The dual run replays straight through the old tape's resume:
   the old Playback reloads there, the game's counters restart (action IDs from 0, choice IDs from 0: records 870 of
   `29NTCMDF6R1Q`, 213 of `CBT4L75XT6UB`), and the new Recorder writes that as one continuous session with no marker,
   so the new Playback does not reset them. Either the Recorder marks a reload it sees in a replay (a Session record
   or counters at that point) or Playback resets counters where the action IDs restart; `ResumeReload` is not ported.
   12 of the 26 are co-op runs, every seat stopping at the same checksum; 4 of those are Spire Codex journals
   (`0HMKWXD21573` and `GF3JAA623YPV`, host and joiner) whose save and quit the inventory does not count: the old
   Playback's dual-run logs show it reloaded there (`old-resume-reloads.tsv`, from `old_resume_reloads.py`).
2. **Console commands (11 tapes, 5 with no other gap).** The Recorder does not record console commands yet
   (`recorder/CLAUDE.md`, "Not ported yet": every `.cairn` says `console commands 0`), so the replay misses their
   effect: a fight that the command won never ends ("CombatEnd ... the game did not reach this point"), or the state
   differs on leaving Neow. Needs the Recorder's kinds 15/17 and Playback's console replay (11.3 step 5).
3. **Re-record (3 tapes).** `D666EULNXUTP` (Acts from the Past + Act Toggler 2): the old Playback itself diverged in the
   dual env at RunStart (run RNG UpFront counter 118, recorded 249), so only 21 of 235 steps were recorded. The old
   baseline was clean; the difference is likely Act Toggler's settings, which the dual env does not carry (the mod's own
   config, not a tape matter). Needs the env to carry the mod's config, then a `-Only D666EULNXUTP` re-record.
   `D206P7HKQDH4` (co-op with Downfall, host and joiner tapes): both seats replay clean, but the recorded seat's
   `.cairn` has 33 steps where the old Playback's replay had 35; not looked into yet (a decision the Recorder does not
   write in a modded co-op run).
4. **Mod-screen picks (2 tapes).** `VW1VLVVB5EQU` stops at an ARAM: Mayhem rune screen waiting for a choice the tape
   does not have; `BMK3VTXB1KD8` replays "clean" over 2 steps where the old tape has 3 (the pick left out). The
   Recorder does not record mod-screen choices yet.
5. **Seek (1 tape).** `2Q8ER2S6B9XM` replays clean from the start and from floors 19 and 30, but from floor 46 the room
   entry differs: run RNG CombatCardGeneration counter 3, recorded 2. A counter the floor-46 checkpoint does not
   restore (or restores from the wrong point).
6. **Other (1 tape).** `25_11_2026_1P` (the only daily run): the state differs on leaving Neow, then 7 divergences.
   Not looked into yet.

Mod state (kind 14, Boundary key 30) blocks no tape first: the modded solo tapes that are not stopped by another gap
(`17LQB799MZ2F`, `X8B4MJULDAGS`, `9CA8VNJCMAEZ`) replay clean with their mods installed.

## Every tape not clean

<!-- generated: GAPS_TAPES -->
| Tape | Players | Has | New result (from the start) | First divergence | Cause |
|---|---:|---|---|---|---|
| `0HMKWXD21573-1796037475.jsonl` | 2 | co-op, resume | 1-divergences 87/87; 1-divergences 88/88 | record #181 (step 74) state checksum: after After player turn start the game's state differs from the recording (checksum 3380705776, recorded 2614186297, record #181); later differences are counted in the log | resume |
| `0HMKWXD21573-1796037475_joiner.jsonl` | 2 | co-op, resume | 1-divergences 88/88; 1-divergences 87/87 | record #181 (step 75) state checksum: after After player turn start the game's state differs from the recording (checksum 3380705776, recorded 2614186297, record #181); later differences are counted in the log | resume |
| `0HMKWXD21573_host_cairn.spgn` | 2 | co-op, resume | 1-divergences 87/87; 1-divergences 88/88 | record #181 (step 74) state checksum: after After player turn start the game's state differs from the recording (checksum 3380705776, recorded 2614186297, record #181); later differences are counted in the log | resume |
| `0HMKWXD21573_joiner_cairn.spgn` | 2 | co-op, resume | 1-divergences 88/88; 1-divergences 87/87 | record #181 (step 75) state checksum: after After player turn start the game's state differs from the recording (checksum 3380705776, recorded 2614186297, record #181); later differences are counted in the log | resume |
| `0QMW9DE588F4_20261127T004716Z_victory.spgn` | 1 | resume | 1-divergences 845/845 | record #2404 (step 752) state checksum: after After player turn start the game's state differs from the recording (checksum 2022434648, recorded 2248018632, record #2404); later differences are counted in the log | resume |
| `29NTCMDF6R1Q_20261125T171001Z_victory.spgn` | 1 | resume | 1-divergences 667/667 | record #872 (step 280) state checksum: after Exiting rest site room the game's state differs from the recording (checksum 2059322783, recorded 3003373707, record #872); later differences are counted in the log | resume |
| `4B4ZBNTFM1FB_NECROBINDER_Standard_1_v0_114_0_inprogress.spgn` | 1 | mod state, resume | 1-divergences 68/68 | record #189 (step 49) state checksum: after After player turn start the game's state differs from the recording (checksum 1825498929, recorded 477674838, record #189); later differences are counted in the log | resume |
| `4G3Q4R4AM4TA_20261127T203248Z_abandoned.spgn` | 2 | co-op, resume | 1-divergences 328/328; 1-divergences 328/328 | record #695 (step 282) state checksum: after After player turn start the game's state differs from the recording (checksum 1680126642, recorded 2943378851, record #695); later differences are counted in the log | resume |
| `753HAH1CM4TA_20261128T040057Z_abandoned.spgn` | 1 | resume | 1-divergences 873/873 | record #1804 (step 546) state checksum: after After player turn start the game's state differs from the recording (checksum 1127525119, recorded 3735284589, record #1804); later differences are counted in the log | resume |
| `9LJM56441HVB_20261126T034349Z_victory.spgn` | 1 | resume | 1-divergences 740/740 | record #1549 (step 486) state checksum: after After player turn start the game's state differs from the recording (checksum 286833580, recorded 3437050709, record #1549); later differences are counted in the log | resume |
| `ATG47Z09J41Q_20261204T074611Z_abandoned.spgn` | 1 | mod state, resume | 1-divergences 83/83 | record #293 (step 77) state checksum: after After player turn start the game's state differs from the recording (checksum 3285738213, recorded 3050404950, record #293); later differences are counted in the log | resume |
| `CBT4L75XT6UB_20261128T014437Z_defeat.spgn` | 1 | resume | 1-divergences 217/217 | record #189 (step 51) state checksum: after After player turn start the game's state differs from the recording (checksum 999363770, recorded 284997104, record #189); later differences are counted in the log | resume |
| `DWSUAJT21GCM_DEFECT_Standard_4_v0_114_0_inprogress_host.spgn` | 2 | co-op, mod state, resume | 1-divergences 120/120; 1-divergences 118/118 | record #224 (step 89) state checksum: after After player turn start the game's state differs from the recording (checksum 2292600045, recorded 1748978298, record #224); later differences are counted in the log | resume |
| `DWSUAJT21GCM_DEFECT_Standard_4_v0_114_0_inprogress_joiner.spgn` | 2 | co-op, mod state, resume | 1-divergences 118/118; 1-divergences 120/120 | record #224 (step 88) state checksum: after After player turn start the game's state differs from the recording (checksum 2292600045, recorded 1748978298, record #224); later differences are counted in the log | resume |
| `ER0ZY92QYFGU_20261127T054608Z_victory.spgn` | 1 | resume | 1-divergences 1354/1354 | record #1090 (step 386) state checksum: after After player turn start the game's state differs from the recording (checksum 3218190962, recorded 3520948534, record #1090); later differences are counted in the log | resume |
| `F575183ZBYHX_REGENT_Standard_1_v0_114_0_inprogress.spgn` | 1 | mod state, resume | 1-divergences 75/75 | record #148 (step 39) state checksum: after After player turn start the game's state differs from the recording (checksum 4065363235, recorded 762783622, record #148); later differences are counted in the log | resume |
| `F93W0Y8BBTWQ_20261128T220148Z_victory.spgn` | 1 | resume | 1-divergences 861/861 | record #667 (step 216) state checksum: after After player turn start the game's state differs from the recording (checksum 2515306457, recorded 1827541203, record #667); later differences are counted in the log | resume |
| `GF3JAA623YPV-1796029376.jsonl` | 2 | co-op, resume | 1-divergences 210/210; 1-divergences 209/209 | record #490 (step 210) state checksum: after After player turn start the game's state differs from the recording (checksum 2878701855, recorded 4034803340, record #490); later differences are counted in the log | resume |
| `GF3JAA623YPV-1796029376_joiner.jsonl` | 2 | co-op, resume | 1-divergences 210/210; 1-divergences 210/210 | record #494 (step 210) state checksum: after After player turn start the game's state differs from the recording (checksum 2878701855, recorded 4034803340, record #494); later differences are counted in the log | resume |
| `H6X4CRBL4B9A_GUARDIAN_GUARDIAN_Standard_0_v0_114_0_inprogress.spgn` | 1 | mod state, resume | 1-divergences 131/131 | record #326 (step 94) state checksum: after After player turn start the game's state differs from the recording (checksum 4051635870, recorded 1827756950, record #326); later differences are counted in the log | resume |
| `J342LPTVTCR2_20261129T035516Z_defeat.spgn` | 1 | resume | 1-divergences 25/200 | record #82 (step 25) choice: the tape has a choice (index [3]) but the game is not asking for one | resume |
| `N01X283TK851_20261204T025839Z_abandoned.spgn` | 1 | resume | 1-divergences 189/189 | record #588 (step 162) state checksum: after After player turn start the game's state differs from the recording (checksum 3278143630, recorded 992924026, record #588); later differences are counted in the log | resume |
| `VA5WX19WNGX0_IRONCLAD_Standard_0_v0_114_0_inprogress.spgn` | 1 | resume | 1-divergences 103/103 | record #307 (step 80) state checksum: after After player turn start the game's state differs from the recording (checksum 1658222241, recorded 3631218237, record #307); later differences are counted in the log | resume |
| `XR89EH8MLT1J_20261127T194430Z_abandoned.spgn` | 2 | co-op, resume | 1-divergences 237/237; 1-divergences 237/237 | record #453 (step 183) state checksum: after After player turn start the game's state differs from the recording (checksum 1653303568, recorded 2171662602, record #453); later differences are counted in the log | resume |
| `cairn.spgn` | 2 | co-op, resume | 1-divergences 210/210; 1-divergences 209/209 | record #490 (step 210) state checksum: after After player turn start the game's state differs from the recording (checksum 2878701855, recorded 4034803340, record #490); later differences are counted in the log | resume |
| `cairn.spgn` | 2 | co-op, resume | 1-divergences 210/210; 1-divergences 210/210 | record #494 (step 210) state checksum: after After player turn start the game's state differs from the recording (checksum 2878701855, recorded 4034803340, record #494); later differences are counted in the log | resume |
| `188_20261210T035538Z_abandoned.spgn` | 1 | console | 1-divergences 2/15 | record #15 (step 2) console command: replaying console commands is not built yet in this Playback (design 11.3 step 5) | console |
| `188_REGENT_Standard_0_v0_114_0_inprogress.spgn` | 1 | console, mod state | 1-divergences 2/111 | record #15 (step 2) console command: replaying console commands is not built yet in this Playback (design 11.3 step 5) | console |
| `366_FOOL_Standard_0_v0_114_0_inprogress.spgn` | 1 | console, mod state | 1-divergences 2/83 | record #15 (step 2) console command: replaying console commands is not built yet in this Playback (design 11.3 step 5) | console |
| `9LJM56441HVB_20261209T210927Z_defeat.spgn` | 1 | console | 1-divergences 18/42 | record #62 (step 18) console command: replaying console commands is not built yet in this Playback (design 11.3 step 5) | console |
| `9LJM56441HVB_20261209T223945Z_defeat.spgn` | 1 | console | 1-divergences 18/48 | record #62 (step 18) console command: replaying console commands is not built yet in this Playback (design 11.3 step 5) | console |
| `L865GRZWSP5A_20261208T115952Z_victory.spgn` | 1 | console, mod state | 1-divergences 1/546 | record #6 (step 1) console command: replaying console commands is not built yet in this Playback (design 11.3 step 5) | console |
| `L865GRZWSP5A_20261210T040951Z_abandoned.spgn` | 1 | console, mod state | 1-divergences 1/71 | record #6 (step 1) console command: replaying console commands is not built yet in this Playback (design 11.3 step 5) | console |
| `L865GRZWSP5A_20261210T041407Z_abandoned.spgn` | 1 | console, mod state | 1-divergences 1/115 | record #6 (step 1) console command: replaying console commands is not built yet in this Playback (design 11.3 step 5) | console |
| `TP82NXS6L4Y2_DEFECT_Dread_10_v0_114_0_inprogress.spgn` | 1 | console, mod state | 1-divergences 110/162 | record #405 (step 110) console command: replaying console commands is not built yet in this Playback (design 11.3 step 5) | console |
| `U06H12P1TCXE_20261205T011612Z_defeat.spgn` | 1 | console | 1-divergences 3/51 | record #9 (step 3) console command: replaying console commands is not built yet in this Playback (design 11.3 step 5) | console |
| `VA5WX19WNGX0_20261209T230723Z_defeat.spgn` | 1 | console | 1-divergences 72/72 | record #266 (step 72) console command: replaying console commands is not built yet in this Playback (design 11.3 step 5) | console |
| `D206P7HKQDH4_NECROBINDER_Standard_4_v0_114_0_inprogress_host.spgn` | 2 | co-op, mod state | clean 33/33; clean 33/33 | the .cairn has 33 steps, the old tape 35: the Recorder left some out | re-record |
| `D206P7HKQDH4_NECROBINDER_Standard_4_v0_114_0_inprogress_joiner.spgn` | 2 | co-op, mod state | clean 33/33; clean 33/33 | the .cairn has 33 steps, the old tape 35: the Recorder left some out | re-record |
| `D666EULNXUTP_DEFECT_Standard_1_v0_114_0_inprogress.spgn` | 1 | mod state | no replay | 10-divergences 21/235 (record #2 (step 0) RunStart floor 0: run RNG UpFront counter 118, recorded 249) | re-record |
| `BMK3VTXB1KD8_20261206T043438Z_abandoned.spgn` | 1 | mod state, mod-screen | clean 2/2 | the .cairn has 2 steps, the old tape 3: the Recorder left some out | mod-screen |
| `VW1VLVVB5EQU_NECROBINDER_Standard_1_v0_114_0_inprogress.spgn` | 1 | mod state, mod-screen, resume | 1-divergences 3/200 | record #11 (step 3) mod screen: HextechRuneSelectionScreen is waiting for a choice the tape does not have (_completionSource); the replay stops here rather than close it | mod-screen |
| `2Q8ER2S6B9XM_20261129T033211Z_victory.spgn` | 1 | — | clean 651/651 | from floor 46: record #1927 (step 593) RoomEnter floor 46 CombatRoom: run RNG CombatCardGeneration counter 3, recorded 2 | seek |
| `25_11_2026_1P_20261125T025909Z_defeat.spgn` | 1 | — | 7-divergences 18/117 | record #10 (step 3) state checksum: after Exiting event room EVENT.NEOW the game's state differs from the recording (checksum 2434908392, recorded 206956805, record #10); later differences are counted in the log | other |
<!-- /generated: GAPS_TAPES -->
