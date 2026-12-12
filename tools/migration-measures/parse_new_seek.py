"""The new Playback's seek times (design 12.1) from an sts2-envs env of the new world: the seek measure files its check
writes (checks/ of Playback's storage, checks_dirs.py: seek-*.tsv: tape, floor, target, seconds, result, ...), one seek per launch
(run-new-seek.ps1). The time is from opening the tape to the room being ready for its first decision.

Usage: python -I parse_new_seek.py ENV_DIR [OUT_TSV]
With OUT_TSV writes docs/measures/new-seek.tsv (tape, floor, seconds; floor as asked: 19, 30, 46 or last, the last
launch of each kept); without it prints the rows. A seek that was not clean is left out and reported.
"""
import csv, glob, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))  # python -I leaves the script folder out
from checks_dirs import check_files

env = sys.argv[1]
rows = {}
bad = []
for f in sorted(check_files(env, 'seek-*.tsv'), key=os.path.basename):
    with open(f, encoding='utf-8') as fh:
        for r in csv.DictReader(fh, delimiter='\t'):
            if r['result'] != 'clean':
                bad.append(f"{os.path.basename(f)}: {r['tape']} {r['target']}: {r['result']}")
                continue
            rows[(r['tape'], r['target'])] = r
order = {'19': 0, '30': 1, '46': 2, 'last': 3}
out = sorted(rows.values(), key=lambda r: (r['tape'], order.get(r['target'], 9), r['target']))
lines = ['tape\tfloor\tseconds'] + [f"{r['tape']}\t{r['target']}\t{float(r['seconds']):.1f}" for r in out]
if len(sys.argv) > 2:
    with open(sys.argv[2], 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('\n'.join(lines) + '\n')
    print(f'{len(out)} seek(s) written to {sys.argv[2]}')
else:
    print('\n'.join(lines))
for b in bad:
    print('not clean:', b, file=sys.stderr)
sys.exit(1 if bad else 0)
