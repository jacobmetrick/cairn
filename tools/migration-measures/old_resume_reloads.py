"""Which old tapes the old Playback reloaded at a resume during the route-A dual run (rerecord-route-a.ps1).

The dual run replays each old tape with the old Playback while the new Recorder records the replay. Where the old tape
has a save and quit, the old Playback reloads the run there (its ResumeReload: "ID counters reset for the resume"), so
the game's action and choice IDs restart, and the new Recorder writes that as one continuous session. Such a .cairn
has the resume gap (NEW-WORLD-GAPS.md) even when the inventory cannot see a resume on the old tape (a Spire Codex
journal has no session count in spgn-info). This reads the old Playback's replay logs of the dual-run envs.

Usage: python -I old_resume_reloads.py ENV_DIR[;ENV_DIR...] OUT_TSV
Writes OUT_TSV (docs/measures/old-resume-reloads.tsv): stem (the old tape's file name without extension, as the old
Playback names its log), reloads (the most "reset for the resume" lines in one replay log of that tape). Only tapes
with a reload are listed.
"""
import glob, os, re, sys

envs, out = sys.argv[1].split(';'), sys.argv[2]
reloads = {}
for env in envs:
    logs = os.path.join(env, r'host\AppData\Roaming\SlayTheSpire2\cairn-playback\logs')
    for f in glob.glob(os.path.join(logs, '*.log')):
        m = re.match(r'(.+)_\d{8}-\d{6}\.log$', os.path.basename(f))
        if not m:
            continue
        with open(f, encoding='utf-8', errors='replace') as fh:
            n = sum(1 for line in fh if 'reset for the resume' in line)
        if n:
            reloads[m[1]] = max(n, reloads.get(m[1], 0))
with open(out, 'w', encoding='utf-8', newline='\n') as fh:
    fh.write('stem\treloads\n' + ''.join(f'{k}\t{v}\n' for k, v in sorted(reloads.items())))
print(f'{len(reloads)} old tape(s) reloaded at a resume, written to {out}')
