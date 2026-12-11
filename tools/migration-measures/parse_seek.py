"""Seek times from an sts2-envs env's Cairn Playback logs (the method of GAME-SEEK.md: from the replay's first log line
to its first step on the floor).

Usage: python -I parse_seek.py ENV_DIR [OUT_TSV]
With OUT_TSV, writes the rows in the form tables.py reads (docs/measures/old-seek.tsv), keeping the `mark` of rows
already in that file; without it, prints the raw rows.
Cold (a replay from the start): the floor's start is its kept room-entry save fFFF-rRECORD in the seek cache; the time is
to the first step after that record. Warm / sim (a replay that starts from a save): the time to its first step.
"""
import collections, datetime, glob, hashlib, os, re, sys

env = sys.argv[1]
work = os.path.join(env, r'host\AppData\Roaming\SlayTheSpire2\cairn-playback')
logs = sorted(glob.glob(os.path.join(work, 'logs', '*.log')))
STEP = re.compile(r'^(\d\d:\d\d:\d\d\.\d+) #(\d+) step \d+:')
TS = re.compile(r'^(\d\d:\d\d:\d\d\.\d+) ')


def t(s):
    return datetime.datetime.strptime(s, '%H:%M:%S.%f')


def secs(a, b):
    d = (t(b) - t(a)).total_seconds()
    return d + 86400 if d < 0 else d


# Kept saves per tape: floor -> record.
kept = {}
for d in glob.glob(os.path.join(work, 'seek-cache', '*')):
    floors = {}
    for f in os.listdir(d):
        m = re.match(r'f(\d+)-r(\d+)', f)
        if m:
            floors[int(m[1])] = int(m[2])
    kept[os.path.basename(d)] = floors

rows = []
for log in logs:
    tape = re.sub(r'_\d{8}-\d{6}\.log$', '', os.path.basename(log))
    lines = open(log, encoding='utf-8', errors='replace').read().splitlines()
    first = next((TS.match(l)[1] for l in lines if TS.match(l)), None)
    steps = [(STEP.match(l)[1], int(STEP.match(l)[2])) for l in lines if STEP.match(l)]
    if not first or not steps:
        continue
    text = '\n'.join(lines[:40])
    m = re.search(r'Seek by the game.s saves: kept save at floor (\d+) \(record #(\d+)\) for floor (\d+)', text)
    s = re.search(r'Seek by simulation[^\n]*', text)
    start = re.search(r'Starting from a save at record #(\d+)', text)
    if m:
        rows.append((tape, 'warm (kept game save)', int(m[3]), int(m[1]), round(secs(first, steps[0][0]), 1), os.path.basename(log)))
    elif start:
        fl = re.search(r'floor (\d+)', s[0]) if s else None
        rows.append((tape, 'simulator save', int(fl[1]) if fl else -1, None, round(secs(first, steps[0][0]), 1),
                     (s[0][:100] if s else '') + ' | ' + os.path.basename(log)))
    else:
        # Cold: the tape's kept saves (cache key: game version and the first 20 hex of the tape's SHA-256).
        path = next(iter(glob.glob(os.path.join(env, 'tapes', '**', tape + '.spgn'), recursive=True)), None)
        if not path:
            continue
        h = hashlib.sha256(open(path, 'rb').read()).hexdigest()[:20]
        floors = next((f for k, f in kept.items() if k.endswith(h)), None)
        if not floors:
            continue
        last = max(floors)
        for want in (19, 30, 46, last):
            if want not in floors:
                continue
            rec = floors[want]
            at = next((ts for ts, r in steps if r > rec), None)
            if at:
                rows.append((tape, 'cold (fast-forward from the start)', want, want, round(secs(first, at), 1),
                             f'last floor {last}' if want == last else ''))
if len(sys.argv) < 3:
    for r in rows:
        print('\t'.join(str(x) for x in r))
    sys.exit(0)

out = sys.argv[2]
marks = {}
if os.path.exists(out):
    import csv
    for m in csv.DictReader(open(out, encoding='utf-8'), delimiter='\t'):
        marks[(m['tape'], m['method'], m['floor'])] = m['mark']
norm = []
for tape, kind, floor, _, sec, note in rows:
    method = 'cold' if kind.startswith('cold') else 'warm' if kind.startswith('warm') else 'sim'
    last = ''
    fl = str(floor)
    if method == 'cold' and str(note).startswith('last floor'):
        last, fl = str(floor), 'last'
    elif method == 'warm' and floor == 99:  # --cairn-check-gameseek=99: the last kept room
        fl = 'last'
    norm.append((tape, method, fl, last, f'{sec:.1f}', marks.get((tape, method, fl), '')))
order = {'cold': 0, 'sim': 1, 'warm': 2}
norm.sort(key=lambda r: (r[0], order[r[1]], 999 if r[2] == 'last' else int(r[2])))
with open(out, 'w', encoding='utf-8', newline='\n') as f:
    f.write('tape\tmethod\tfloor\tlast_floor\tseconds\tmark\n')
    for r in norm:
        f.write('\t'.join(r) + '\n')
print(f'{len(norm)} seek rows to {out}')
